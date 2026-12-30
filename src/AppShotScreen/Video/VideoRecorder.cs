using System.Diagnostics;
using System.Runtime.InteropServices;
using AppShotScreen.Capture;
using Drawing = System.Drawing;

namespace AppShotScreen.Video;

/// <summary>Qué incluye una grabación de video.</summary>
public sealed class VideoOptions
{
    public bool SystemAudio { get; set; } = true;
    public bool Microphone { get; set; }
    /// <summary>Círculo amarillo alrededor del puntero y ondas al hacer clic.</summary>
    public bool CursorEffects { get; set; } = true;
    public int Fps { get; set; } = 30;
}

/// <summary>
/// Graba una zona de la pantalla a MP4 (H.264) con el puntero y, si se pide, el sonido del PC y el micrófono.
/// Se puede pausar y reanudar; las pausas no quedan en el video.
/// </summary>
public sealed class VideoRecorder : IDisposable
{
    /// <summary>Tamaño máximo del video (los codificadores H.264 no aceptan más). Las zonas mayores se reducen.</summary>
    private const int MaxWidth = 3840, MaxHeight = 2160;

    private readonly PixelRect _region;
    private readonly VideoOptions _options;
    private readonly int _outW, _outH;
    private readonly Stopwatch _clock = new();
    private readonly object _clockLock = new();
    private TimeSpan _pausedTotal;
    private TimeSpan _pausedAt;
    private volatile bool _paused, _stop;
    private AudioMixer? _audio;
    private Mp4Writer? _writer;
    private readonly List<(int X, int Y, long At, bool Right)> _clicks = new();

    public event Action<double>? Tick;

    /// <summary>Avisos que no detienen la grabación (por ejemplo, no hay micrófono).</summary>
    public List<string> Warnings { get; } = new();

    public int Width => _outW;
    public int Height => _outH;
    public int FramesWritten { get; private set; }
    public bool IsPaused => _paused;

    public VideoRecorder(PixelRect region, VideoOptions options)
    {
        _region = region;
        _options = options;
        double scale = Math.Min(1.0, Math.Min((double)MaxWidth / region.Width, (double)MaxHeight / region.Height));
        // H.264 necesita lados pares.
        _outW = Math.Max(2, (int)(region.Width * scale) & ~1);
        _outH = Math.Max(2, (int)(region.Height * scale) & ~1);
    }

    /// <summary>Tiempo grabado, sin contar las pausas.</summary>
    public TimeSpan Elapsed
    {
        get
        {
            lock (_clockLock)
                return (_paused ? _pausedAt : _clock.Elapsed) - _pausedTotal;
        }
    }

    public bool SystemAudioMuted { set { if (_audio != null) _audio.SystemMuted = value; } }
    public bool MicrophoneMuted { set { if (_audio != null) _audio.MicMuted = value; } }
    public bool HasMicrophone => _audio?.HasMic == true;
    public bool CursorEffects { set => _options.CursorEffects = value; }

    public void Pause()
    {
        lock (_clockLock)
        {
            if (_paused) return;
            _pausedAt = _clock.Elapsed;
            _paused = true;
        }
        _audio?.Pause();
    }

    public void Resume()
    {
        lock (_clockLock)
        {
            if (!_paused) return;
            _pausedTotal += _clock.Elapsed - _pausedAt;
            _paused = false;
        }
        _audio?.Resume();
    }

    private TimeSpan? _stoppedAt;
    private readonly TaskCompletionSource _stopSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Stop()
    {
        _stoppedAt ??= Elapsed; // el audio termina justo donde termina la imagen
        _stop = true;
        _stopSignal.TrySetResult();
    }

    /// <summary>Graba hasta <see cref="Stop"/> y deja el MP4 cerrado en <paramref name="path"/>.</summary>
    public async Task RunAsync(string path)
    {
        bool wantAudio = _options.SystemAudio || _options.Microphone;
        if (wantAudio)
        {
            _audio = new AudioMixer(_options.SystemAudio, _options.Microphone);
            if (_audio.SystemError != null) Warnings.Add("No se pudo grabar el sonido del PC: " + _audio.SystemError);
            if (_audio.MicError != null) Warnings.Add("No se pudo usar el micrófono: " + _audio.MicError);
            if (!_audio.HasSystem && !_audio.HasMic)
            {
                _audio.Dispose();
                _audio = null;
            }
        }

        _writer = new Mp4Writer(path, _outW, _outH, _options.Fps, _audio != null);
        _clock.Start();
        _audio?.Start();

        var video = Task.Factory.StartNew(VideoLoop, TaskCreationOptions.LongRunning);
        var audio = _audio != null ? Task.Factory.StartNew(AudioLoop, TaskCreationOptions.LongRunning) : Task.CompletedTask;
        var clicks = Task.Factory.StartNew(ClickLoop, TaskCreationOptions.LongRunning);

        double lastTick = -1;
        while (!_stop)
        {
            await Task.WhenAny(Task.Delay(200), _stopSignal.Task);
            double s = Math.Floor(Elapsed.TotalSeconds);
            if (s != lastTick) { lastTick = s; Tick?.Invoke(Elapsed.TotalSeconds); }
            if (video.IsFaulted) break;
        }
        Stop();
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(video, audio, clicks).ConfigureAwait(false);
        long loops = sw.ElapsedMilliseconds;
        _audio?.Dispose();
        long audioOff = sw.ElapsedMilliseconds;
        await Task.Run(() => _writer.Finish()); // propaga errores del codificador
        VideoLog.Write($"grabado {Elapsed.TotalSeconds:0.0} s, {FramesWritten} fotogramas, {_outW}x{_outH}, audio={(_audio != null)} mic={HasMicrophone}; " +
                       $"al detener: hilos {loops} ms, cerrar audio {audioOff - loops} ms, cerrar MP4 {sw.ElapsedMilliseconds - audioOff} ms");
    }

    private void VideoLoop()
    {
        using var src = new Drawing.Bitmap(_region.Width, _region.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(src);
        bool scaled = _outW != _region.Width || _outH != _region.Height;
        using var outBmp = scaled ? new Drawing.Bitmap(_outW, _outH, Drawing.Imaging.PixelFormat.Format32bppArgb) : null;
        using var og = outBmp != null ? Drawing.Graphics.FromImage(outBmp) : null;
        if (og != null) og.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;

        var pixels = new byte[_outW * _outH * 4];
        long frameTicks = 10_000_000L / _options.Fps;
        long next = 0;
        long lastWritten = -1;

        while (!_stop)
        {
            if (_paused) { Thread.Sleep(15); continue; }
            long t = Elapsed.Ticks;
            if (t < next)
            {
                int ms = (int)((next - t) / 10_000);
                if (ms > 1) Thread.Sleep(ms - 1); else Thread.Yield();
                continue;
            }

            try { g.CopyFromScreen(_region.X, _region.Y, 0, 0, new Drawing.Size(_region.Width, _region.Height), Drawing.CopyPixelOperation.SourceCopy); }
            catch (System.ComponentModel.Win32Exception) { Thread.Sleep(30); continue; } // pantalla bloqueada (UAC, Ctrl+Alt+Supr)
            if (_options.CursorEffects) DrawEffects(g);
            ScreenCapture.DrawCursor(g, _region);

            var bmp = src;
            if (og != null) { og.DrawImage(src, 0, 0, _outW, _outH); bmp = outBmp!; }
            var data = bmp.LockBits(new Drawing.Rectangle(0, 0, _outW, _outH), Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < _outH; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * _outW * 4, _outW * 4);
            }
            finally { bmp.UnlockBits(data); }

            // Instante redondeado a la rejilla de fotogramas: duraciones regulares aunque la captura tarde algo más.
            long stamp = t / frameTicks * frameTicks;
            if (stamp <= lastWritten) stamp = lastWritten + frameTicks;
            _writer!.WriteVideo(pixels, stamp, frameTicks);
            lastWritten = stamp;
            FramesWritten++;
            next = stamp + frameTicks;
        }
    }

    private void AudioLoop()
    {
        long written = 0; // fotogramas de audio escritos
        // Leemos con un pequeño retraso para que los datos ya hayan llegado de la tarjeta.
        var delay = TimeSpan.FromMilliseconds(120);
        while (!_stop)
        {
            Thread.Sleep(20);
            if (_paused) continue;
            _audio!.TrimLatency(TimeSpan.FromMilliseconds(400));
            long target = (long)((Elapsed - delay).TotalSeconds * Mp4Writer.AudioRate);
            int frames = (int)Math.Min(target - written, Mp4Writer.AudioRate); // como mucho 1 s de una vez
            if (frames <= 0) continue;
            var pcm = _audio.ReadPcm16(frames);
            _writer!.WriteAudio(pcm, written * 10_000_000L / Mp4Writer.AudioRate);
            written += frames;
        }
        // Completa hasta el final de la imagen para que el video no termine mudo de golpe.
        long end = (long)((_stoppedAt ?? Elapsed).TotalSeconds * Mp4Writer.AudioRate);
        while (written < end)
        {
            int frames = (int)Math.Min(end - written, Mp4Writer.AudioRate / 10);
            _writer!.WriteAudio(_audio!.ReadPcm16(frames), written * 10_000_000L / Mp4Writer.AudioRate);
            written += frames;
        }
    }

    // ── Efectos del puntero ──

    private const long ClickTicks = 4_500_000; // 0,45 s

    private void ClickLoop()
    {
        bool wasL = false, wasR = false;
        while (!_stop)
        {
            Thread.Sleep(8);
            bool l = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool r = (GetAsyncKeyState(0x02) & 0x8000) != 0;
            if ((l && !wasL) || (r && !wasR))
            {
                GetCursorPos(out var p);
                lock (_clicks) _clicks.Add((p.X, p.Y, Elapsed.Ticks, r && !wasR && !(l && !wasL)));
            }
            wasL = l;
            wasR = r;
        }
    }

    /// <summary>Para las pruebas: un clic como si el usuario lo hubiera hecho ahora.</summary>
    internal void AddClick(int x, int y, bool right = false) { lock (_clicks) _clicks.Add((x, y, Elapsed.Ticks, right)); }

    private void DrawEffects(Drawing.Graphics g)
    {
        GetCursorPos(out var p);
        int cx = p.X - _region.X, cy = p.Y - _region.Y;
        const int r = 26;
        using (var halo = new Drawing.SolidBrush(Drawing.Color.FromArgb(90, 255, 214, 0)))
            g.FillEllipse(halo, cx - r, cy - r, r * 2, r * 2);

        long now = Elapsed.Ticks;
        lock (_clicks)
        {
            _clicks.RemoveAll(c => now - c.At > ClickTicks);
            foreach (var c in _clicks)
            {
                double k = Math.Clamp((now - c.At) / (double)ClickTicks, 0, 1);
                float radius = (float)(16 + 34 * k);
                int alpha = (int)(230 * (1 - k));
                var color = c.Right ? Drawing.Color.FromArgb(alpha, 47, 111, 237) : Drawing.Color.FromArgb(alpha, 229, 57, 53);
                using var pen = new Drawing.Pen(color, 5f);
                float x = c.X - _region.X, y = c.Y - _region.Y;
                g.DrawEllipse(pen, x - radius, y - radius, radius * 2, radius * 2);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _audio?.Dispose();
        _writer?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
}
