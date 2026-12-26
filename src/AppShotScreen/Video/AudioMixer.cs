using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

// WasapiCapture y WasapiLoopbackCapture siguen funcionando; la API nueva de NAudio 3 no aporta nada aquí.
#pragma warning disable CS0618

namespace AppShotScreen.Video;

/// <summary>
/// Captura el sonido del PC (loopback de WASAPI) y el micrófono, y los mezcla a 48 kHz estéreo.
/// Cada fuente se puede silenciar en cualquier momento. Si una fuente no envía nada (el loopback
/// no manda datos mientras no suena nada), la mezcla entrega silencio: el audio nunca se atrasa.
/// </summary>
internal sealed class AudioMixer : IDisposable
{
    private sealed class Source : IDisposable
    {
        public required IWaveIn Capture;
        public required BufferedWaveProvider Buffer;
        public required VolumeSampleProvider Volume;
        public void Dispose()
        {
            try { Capture.StopRecording(); } catch { }
            Capture.Dispose();
        }
    }

    private readonly List<Source> _sources = new();
    private readonly MixingSampleProvider _mix;
    private Source? _system, _mic;
    private volatile bool _paused;

    public string? SystemError { get; private set; }
    public string? MicError { get; private set; }
    public bool HasSystem => _system != null;
    public bool HasMic => _mic != null;

    public AudioMixer(bool system, bool mic)
    {
        _mix = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Mp4Writer.AudioRate, Mp4Writer.AudioChannels)) { ReadFully = true };
        if (system)
        {
            try { _system = Add(new WasapiLoopbackCapture()); }
            catch (Exception ex) { SystemError = ex.Message; }
        }
        if (mic)
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                if (!en.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) throw new InvalidOperationException("No hay micrófono conectado.");
                _mic = Add(new WasapiCapture(en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)));
            }
            catch (Exception ex) { MicError = ex.Message; }
        }
    }

    private Source Add(IWaveIn capture)
    {
        var buffer = new BufferedWaveProvider(capture.WaveFormat, TimeSpan.FromSeconds(3))
        {
            ReadFully = true,
            DiscardOnBufferOverflow = true,
        };
        ISampleProvider p = buffer.ToSampleProvider();
        if (p.WaveFormat.Channels == 1) p = new MonoToStereoSampleProvider(p);
        else if (p.WaveFormat.Channels > 2) p = new FirstTwoChannels(p);
        if (p.WaveFormat.SampleRate != Mp4Writer.AudioRate) p = new WdlResamplingSampleProvider(p, Mp4Writer.AudioRate);
        var volume = new VolumeSampleProvider(p);
        var src = new Source { Capture = capture, Buffer = buffer, Volume = volume };
        capture.DataAvailable += (_, e) => { if (!_paused) buffer.AddSamples(e.Buffer, 0, e.BytesRecorded); };
        _mix.AddMixerInput(volume);
        _sources.Add(src);
        return src;
    }

    public bool SystemMuted { set { if (_system != null) _system.Volume.Volume = value ? 0f : 1f; } }
    public bool MicMuted { set { if (_mic != null) _mic.Volume.Volume = value ? 0f : 1.0f; } }

    public void Start()
    {
        foreach (var s in _sources) s.Capture.StartRecording();
    }

    public void Pause() => _paused = true;

    public void Resume()
    {
        foreach (var s in _sources) s.Buffer.ClearBuffer();
        _paused = false;
    }

    /// <summary>
    /// Si una fuente acumuló más de lo debido (el reloj de la tarjeta va algo más rápido),
    /// tira lo que sobra para que el audio no se vaya atrasando respecto a la imagen.
    /// </summary>
    public void TrimLatency(TimeSpan max)
    {
        foreach (var s in _sources)
        {
            var extra = s.Buffer.BufferedDuration - max;
            if (extra <= TimeSpan.Zero) continue;
            int bytes = (int)(extra.TotalSeconds * s.Buffer.WaveFormat.AverageBytesPerSecond);
            bytes -= bytes % s.Buffer.WaveFormat.BlockAlign;
            if (bytes > 0) s.Buffer.Read(new byte[bytes]);
        }
    }

    /// <summary>Lee <paramref name="frames"/> fotogramas de audio mezclado como PCM de 16 bits.</summary>
    public byte[] ReadPcm16(int frames)
    {
        var f = new float[frames * Mp4Writer.AudioChannels];
        int read = _mix.Read(f);
        var pcm = new byte[f.Length * 2];
        for (int i = 0; i < read; i++)
        {
            int v = (int)(Math.Clamp(f[i], -1f, 1f) * 32767f);
            pcm[i * 2] = (byte)v;
            pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return pcm;
    }

    public void Dispose()
    {
        foreach (var s in _sources) s.Dispose();
        _sources.Clear();
    }

    /// <summary>Tarjetas con más de dos canales (5.1, 7.1): nos quedamos con izquierdo y derecho.</summary>
    private sealed class FirstTwoChannels : ISampleProvider
    {
        private readonly ISampleProvider _src;
        private float[] _buf = Array.Empty<float>();
        public WaveFormat WaveFormat { get; }
        public FirstTwoChannels(ISampleProvider src)
        {
            _src = src;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 2);
        }
        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            int ch = _src.WaveFormat.Channels, frames = buffer.Length / 2;
            if (_buf.Length < frames * ch) _buf = new float[frames * ch];
            int got = _src.Read(_buf.AsSpan(0, frames * ch)) / ch;
            for (int i = 0; i < got; i++)
            {
                buffer[i * 2] = _buf[i * ch];
                buffer[i * 2 + 1] = _buf[i * ch + 1];
            }
            return got * 2;
        }
    }
}
