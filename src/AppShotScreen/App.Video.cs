using System.IO;
using System.Windows;
using AppShotScreen.Capture;
using AppShotScreen.Editor;
using AppShotScreen.Services;
using AppShotScreen.Video;

namespace AppShotScreen;

public partial class App
{
    /// <summary>Lo que hace el atajo de video mientras hay una grabación preparada o en curso (empezar o detener).</summary>
    private Action? _videoHotkeyAction;

    private void OnVideoHotkey()
    {
        if (_videoHotkeyAction != null) _videoHotkeyAction();
        else _ = CaptureVideoAsync();
    }

    /// <summary>
    /// Graba la pantalla a MP4: se elige una zona, una ventana (clic) o la pantalla completa (Enter);
    /// en la barra flotante se activan sonido, micrófono, cámara y efectos del puntero; Grabar hace
    /// una cuenta regresiva de 3 s. Al terminar se abre el video para revisarlo o recortarlo.
    /// </summary>
    private async Task CaptureVideoAsync()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            var overlay = await SelectAsync(hint: "Grabar video: arrastra la zona, haz clic en una ventana o pulsa Enter para la pantalla completa  ·  Esc = cancelar");
            if (overlay.SelectedScreenRect is not { } region) return;
            region = FitToMonitorIfWholeDesktop(region);
            if (region.Width < 16 || region.Height < 16) return;
            await Task.Delay(200);
            await RecordRegionAsync(region);
        }
        finally
        {
            _capturing = false;
        }
    }

    /// <summary>Barra, cuenta regresiva, grabación y apertura del video, para una zona ya elegida. Devuelve la ruta del video (o null).</summary>
    private async Task<string?> RecordRegionAsync(PixelRect region)
    {
        RegionFrameWindow? frame = null;
        VideoBarWindow? bar = null;
        CameraBubbleWindow? camera = null;
        VideoRecorder? recorder = null;
        string? path = null;
        bool keep = false;
        try
        {
            string hotkey = Hotkeys.Display(Hotkeys.Get(_settings, Hotkeys.Video));

            frame = new RegionFrameWindow(region);
            bar = new VideoBarWindow(region, _settings.VideoSystemAudio, _settings.VideoMicrophone, _settings.VideoCamera, _settings.VideoCursorEffects, hotkey);
            _activeVideoBar = bar;
            frame.Show();
            bar.Show();

            // ── Preparación: el usuario elige qué grabar y pulsa Grabar ──
            var decision = new TaskCompletionSource<bool>();
            bar.StartRequested += () => decision.TrySetResult(true);
            bar.CancelRequested += () => decision.TrySetResult(false);
            _videoHotkeyAction = () => decision.TrySetResult(true);

            async Task SetCamera(bool on)
            {
                if (on && camera == null)
                {
                    camera = new CameraBubbleWindow(region);
                    camera.Show();
                    if (!await camera.StartAsync())
                    {
                        ToastWindow.Show("No se pudo abrir la cámara", camera.Error);
                        camera.Close();
                        camera = null;
                        bar!.Camera.Set(false);
                    }
                }
                else if (!on && camera != null)
                {
                    camera.Close();
                    camera = null;
                }
            }
            void SaveOptions()
            {
                _settings.VideoSystemAudio = bar!.SystemAudio.IsOn;
                _settings.VideoMicrophone = bar.Microphone.IsOn;
                _settings.VideoCamera = bar.Camera.IsOn;
                _settings.VideoCursorEffects = bar.Cursor.IsOn;
                try { _settings.Save(); } catch { /* no crítico */ }
            }
            bar.Camera.Changed += on => { SaveOptions(); _ = SetCamera(on); };
            bar.SystemAudio.Changed += on => { SaveOptions(); if (recorder != null) recorder.SystemAudioMuted = !on; };
            bar.Microphone.Changed += on =>
            {
                SaveOptions();
                if (recorder == null) return;
                if (on && !recorder.HasMicrophone) ToastWindow.Show("El micrófono no se puede añadir a mitad de la grabación", "Actívalo antes de pulsar Grabar.");
                recorder.MicrophoneMuted = !on;
            };
            bar.Cursor.Changed += on => { SaveOptions(); if (recorder != null) recorder.CursorEffects = on; };
            if (bar.Camera.IsOn) await SetCamera(true);

            if (!await decision.Task) return null;

            // ── Cuenta regresiva ──
            bar.SetCountdown();
            bool cancelled = false;
            bar.CancelRequested += () => cancelled = true;
            _videoHotkeyAction = null;
            if (!await new CountdownWindow(region).RunAsync(3, () => cancelled) || cancelled) return null;

            // ── Grabación ──
            // El audio se abre aunque esté silenciado, para poder activarlo a mitad de la grabación.
            var options = new VideoOptions
            {
                SystemAudio = true,
                Microphone = bar.Microphone.IsOn, // el micrófono solo se abre si se pidió (Windows muestra que está en uso)
                CursorEffects = bar.Cursor.IsOn,
            };
            recorder = new VideoRecorder(region, options);
            path = VideoLibrary.NextPath(_settings);
            bool discard = false;
            var rec = recorder;
            var b = bar;
            // Al detener, la barra lo dice enseguida: cerrar el MP4 tarda un momento y no debe parecer colgada.
            void RequestStop()
            {
                rec.Stop();
                b.SetMessage("■  Guardando el video…");
                frame?.Hide(); // el marco rojo ya no hace falta: así se ve que la grabación terminó
            }
            bar.StopRequested += RequestStop;
            bar.CancelRequested += () =>
            {
                // Pausamos mientras se pregunta, para que el diálogo no quede en el video.
                bool wasPaused = rec.IsPaused;
                rec.Pause();
                if (MessageBox.Show("¿Descartar esta grabación? El video no se guardará.", Brand.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    if (!wasPaused) rec.Resume();
                    return;
                }
                discard = true;
                rec.Stop();
            };
            bar.PauseRequested += () =>
            {
                if (rec.IsPaused) rec.Resume(); else rec.Pause();
                b.SetTime(rec.Elapsed, rec.IsPaused);
            };
            recorder.Tick += _ => Dispatcher.BeginInvoke(() => b.SetTime(rec.Elapsed, rec.IsPaused));
            _videoHotkeyAction = RequestStop;

            var run = recorder.RunAsync(path);
            recorder.SystemAudioMuted = !bar.SystemAudio.IsOn;
            recorder.MicrophoneMuted = !bar.Microphone.IsOn;
            bar.SetRecording();
            await run;
            _videoHotkeyAction = null;

            if (discard || recorder.FramesWritten == 0) return null;
            keep = true;
            foreach (var w in recorder.Warnings) ToastWindow.Show("Aviso de la grabación", w);
            History.NotifyChanged();
            frame.Close(); frame = null;
            bar.Close(); bar = null;
            camera?.Close(); camera = null;
            // Dejamos que la barra desaparezca de verdad antes de crear el reproductor, que en algunos
            // equipos tarda un poco en arrancar y bloquearía el repintado.
            await Task.Delay(80);
            var open = System.Diagnostics.Stopwatch.StartNew();
            OpenVideo(path);
            VideoLog.Write($"abrir el reproductor {open.ElapsedMilliseconds} ms");
            return path;
        }
        catch (Exception ex)
        {
            ToastWindow.Show("No se pudo grabar el video", ex.Message);
            return null;
        }
        finally
        {
            _videoHotkeyAction = null;
            recorder?.Dispose();
            frame?.Close();
            bar?.Close();
            camera?.Close();
            if (!keep && path != null)
            {
                try { File.Delete(path); } catch { /* en uso */ }
            }
        }
    }

    /// <summary>
    /// Para las pruebas: recorre el flujo completo sobre una zona (barra, atajo para empezar, cuenta
    /// regresiva, grabar, atajo para detener) y dice si se abrió la ventana del video.
    /// </summary>
    internal async Task<string?> RecordRegionForTestAsync(PixelRect region, Settings settings)
    {
        _settings = settings;
        var path = await RecordRegionAsync(region);
        _videoWindow?.Close();
        return path;
    }

    internal static async Task<(string? Path, bool WindowOpened, bool BarShown)> VideoFlowTestAsync(PixelRect region, string videoFolder)
    {
        var app = (App)Current;
        var old = app._settings;
        app._settings = new Settings { Persist = false, VideoFolder = videoFolder, VideoCamera = false, VideoMicrophone = false };
        try
        {
            var flow = app.RecordRegionAsync(region);
            await Task.Delay(700);
            bool barShown = app._videoHotkeyAction != null;
            app._videoHotkeyAction?.Invoke(); // como pulsar el atajo: empieza (con cuenta regresiva)
            await Task.Delay(3000 + 2500);
            app._videoHotkeyAction?.Invoke(); // otra vez: detiene
            string? path = await flow;
            bool opened = app._videoWindow != null && path != null && app._videoWindow.FilePath == path;
            app._videoWindow?.Close();
            return (path, opened, barShown);
        }
        finally { app._settings = old; }
    }

    /// <summary>Enter en la selección devuelve todo el escritorio; con varios monitores grabamos solo el del puntero.</summary>
    private static PixelRect FitToMonitorIfWholeDesktop(PixelRect r)
    {
        var vs = ScreenCapture.VirtualScreen;
        if (r != vs || System.Windows.Forms.Screen.AllScreens.Length < 2) return r;
        var b = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
        return new PixelRect(b.X, b.Y, b.Width, b.Height);
    }

    private VideoWindow? _videoWindow;
    internal VideoBarWindow? _activeVideoBar; // para las pruebas

    /// <summary>Abre el video en la ventana de revisión y recorte (una sola, como el editor).</summary>
    private void OpenVideo(string path)
    {
        if (_videoWindow != null && !string.Equals(_videoWindow.FilePath, path, StringComparison.OrdinalIgnoreCase))
        {
            _videoWindow.Close();
            _videoWindow = null;
        }
        if (_videoWindow == null)
        {
            _videoWindow = new VideoWindow(path);
            _videoWindow.Closed += (_, _) => _videoWindow = null;
        }
        _videoWindow.Show();
        if (_videoWindow.WindowState == WindowState.Minimized) _videoWindow.WindowState = WindowState.Normal;
        _videoWindow.Activate();
    }
}
