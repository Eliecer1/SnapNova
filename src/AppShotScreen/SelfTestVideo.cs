using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AppShotScreen.Capture;
using AppShotScreen.Services;
using AppShotScreen.Video;

namespace AppShotScreen;

/// <summary>Pruebas de la grabación de video: MP4 con audio, pausa, recorte, Biblioteca, reproductor y barra.</summary>
internal static class SelfTestVideo
{
    public static async Task RunAsync(string outDir, Action<string> ok, Action<string> fail)
    {
        string dir = Path.Combine(outDir, "videos");
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
        var settings = new Settings { Persist = false, SaveFolder = outDir, VideoFolder = dir };

        string? path = await RecordAsync(dir, ok, fail);
        if (path == null) return;
        await PauseAsync(dir, ok, fail);
        await TrimAsync(path, ok, fail);
        await LibraryAsync(settings, path, outDir, ok, fail);
        await PlayerAsync(path, outDir, ok, fail);
        await BarAsync(outDir, ok, fail);
        await FlowAsync(dir, ok, fail);

        bool hk = Hotkeys.Defaults.TryGetValue(Hotkeys.Video, out var combo) && combo == "Ctrl+Alt+R"
                  && Hotkeys.Defaults.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Hotkeys.Defaults.Count;
        if (hk) ok("video: atajo Ctrl+Alt+R sin choques con los demás");
        else fail("video: el atajo por defecto falta o choca con otro");
    }

    /// <summary>Ventana con un contador que cambia, para tener algo que se mueva en el video.</summary>
    private static (Window Win, DispatcherTimer Timer, PixelRect Region) CounterWindow()
    {
        var label = new TextBlock { FontSize = 64, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x3A, 0x8F)) };
        grid.Children.Add(label);
        var win = new Window { Width = 480, Height = 270, Left = 140, Top = 140, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, Content = grid, ShowActivated = false };
        win.Show();
        int n = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => label.Text = (++n).ToString();
        timer.Start();
        win.UpdateLayout();
        var tl = grid.PointToScreen(new Point(0, 0));
        var br = grid.PointToScreen(new Point(grid.ActualWidth, grid.ActualHeight));
        return (win, timer, new PixelRect((int)tl.X, (int)tl.Y, (int)(br.X - tl.X), (int)(br.Y - tl.Y)));
    }

    private static async Task<string?> RecordAsync(string dir, Action<string> ok, Action<string> fail)
    {
        var (win, timer, region) = CounterWindow();
        try
        {
            await Task.Delay(300);
            // Zona de lado impar: el video debe salir con lados pares (requisito de H.264).
            region = region with { Width = region.Width | 1, Height = region.Height | 1 };
            string path = Path.Combine(dir, "Video_prueba.mp4");
            using var rec = new VideoRecorder(region, new VideoOptions { SystemAudio = true, Microphone = false, CursorEffects = true });
            var run = rec.RunAsync(path);
            await Task.Delay(3000);
            rec.Stop();
            await run;
            var (d, w, h) = await VideoLibrary.InfoAsync(path);
            bool even = w % 2 == 0 && h % 2 == 0 && w == (region.Width & ~1) && h == (region.Height & ~1);
            bool dur = d.TotalSeconds is > 2.6 and < 3.6;
            bool fps = rec.FramesWritten >= 70; // ~90 a 30 fps
            if (even && dur && fps) ok($"video: MP4 {w}×{h}, {d.TotalSeconds:0.0} s, {rec.FramesWritten} fotogramas, {new FileInfo(path).Length / 1024} KB");
            else fail($"video: tamaño {w}×{h} (zona {region.Width}×{region.Height}), duración {d.TotalSeconds:0.00} s, fotogramas {rec.FramesWritten}");
            return path;
        }
        catch (Exception ex) { fail("video: no se pudo grabar: " + ex.Message); return null; }
        finally { timer.Stop(); win.Close(); }
    }

    private static async Task PauseAsync(string dir, Action<string> ok, Action<string> fail)
    {
        var (win, timer, region) = CounterWindow();
        try
        {
            await Task.Delay(300);
            string path = Path.Combine(dir, "Video_pausa.mp4");
            using var rec = new VideoRecorder(region, new VideoOptions { SystemAudio = true });
            var run = rec.RunAsync(path);
            await Task.Delay(1200);
            rec.Pause();
            await Task.Delay(1500);
            rec.Resume();
            await Task.Delay(1200);
            rec.Stop();
            await run;
            var (d, _, _) = await VideoLibrary.InfoAsync(path);
            // 2,4 s grabados; la pausa de 1,5 s no debe aparecer.
            if (d.TotalSeconds is > 2.0 and < 3.0) ok($"video: la pausa no queda en el video ({d.TotalSeconds:0.0} s de 3,9 s reales)");
            else fail($"video: con pausa dura {d.TotalSeconds:0.00} s, esperado ~2,4 s");
            File.Delete(path);
        }
        catch (Exception ex) { fail("video pausa: " + ex.Message); }
        finally { timer.Stop(); win.Close(); }
    }

    private static async Task TrimAsync(string path, Action<string> ok, Action<string> fail)
    {
        try
        {
            string copy = Path.Combine(Path.GetDirectoryName(path)!, "Video_recorte.mp4");
            File.Copy(path, copy, true);
            await VideoLibrary.TrimAsync(copy, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2.0));
            var (d, _, _) = await VideoLibrary.InfoAsync(copy);
            bool noTemp = !Directory.GetFiles(Path.GetDirectoryName(path)!, "~*").Any();
            if (d.TotalSeconds is > 1.2 and < 1.8 && noTemp) ok($"video: recorte de 0,5 s a 2,0 s deja {d.TotalSeconds:0.0} s");
            else fail($"video: el recorte dura {d.TotalSeconds:0.00} s (esperado 1,5), temporales borrados={noTemp}");
        }
        catch (Exception ex) { fail("video recorte: " + ex.Message); }
    }

    private static async Task LibraryAsync(Settings settings, string path, string outDir, Action<string> ok, Action<string> fail)
    {
        string real = History.Folder;
        History.Folder = Path.Combine(outDir, "videos_historial");
        try
        {
            Directory.CreateDirectory(History.Folder);
            foreach (var f in Directory.GetFiles(History.Folder)) File.Delete(f);
            var img = System.Windows.Media.Imaging.BitmapSource.Create(40, 30, 96, 96, PixelFormats.Bgr32, null, new byte[40 * 30 * 4], 160);
            Editor.Exporter.Save(img, Path.Combine(History.Folder, "20260101_100000_000.png"));
            string? openedVideo = null;
            var lib = new LibraryWindow(settings, _ => { }, _ => { }, v => openedVideo = v);
            lib.Show();
            await lib.ReloadAsync();
            int videos = VideoLibrary.Recent(settings).Count;
            bool count = lib.TileCount == 1 + videos && videos >= 2;
            lib.Toggle(path);
            lib.Toggle(Path.Combine(History.Folder, "20260101_100000_000.png"));
            bool noCombine = lib.CombineSelected(true) == null;
            await Task.Delay(300);
            SelfTestV1Snap(lib, Path.Combine(outDir, "ui_biblioteca_videos.png"));
            lib.Close();
            if (count && noCombine) ok($"video: la Biblioteca muestra los {videos} videos junto a las capturas y no los combina");
            else fail($"video biblioteca: elementos={lib.TileCount} videos={videos} combinar bloqueado={noCombine}");
        }
        catch (Exception ex) { fail("video biblioteca: " + ex.Message); }
        finally { History.Folder = real; }
    }

    private static async Task PlayerAsync(string path, string outDir, Action<string> ok, Action<string> fail)
    {
        try
        {
            var w = new VideoWindow(path);
            w.Show();
            for (int i = 0; i < 50 && !w.IsMediaLoaded; i++) await Task.Delay(100);
            w.Bar.Start = 0.2;
            w.Bar.End = 0.8;
            await Task.Delay(500);
            SelfTestV1Snap(w, Path.Combine(outDir, "ui_video.png"));
            bool loaded = w.IsMediaLoaded && w.Duration.TotalSeconds > 2;
            bool range = Math.Abs((w.TrimEnd - w.TrimStart).TotalSeconds - w.Duration.TotalSeconds * 0.6) < 0.05;
            w.Close();
            if (loaded && range) ok($"video: el reproductor abre el MP4 ({w.Duration.TotalSeconds:0.0} s) y calcula el tramo a conservar");
            else fail($"video reproductor: cargado={loaded} tramo ok={range}");
        }
        catch (Exception ex) { fail("video reproductor: " + ex.Message); }
    }

    private static async Task BarAsync(string outDir, Action<string> ok, Action<string> fail)
    {
        try
        {
            var region = new PixelRect(200, 200, 800, 450);
            var bar = new VideoBarWindow(region, true, false, false, true, "Ctrl+Alt+R");
            bar.Show();
            await Task.Delay(200);
            SelfTestV1Snap(bar, Path.Combine(outDir, "ui_barra_video_lista.png"));
            bar.SetRecording();
            bar.SetTime(TimeSpan.FromSeconds(75), false);
            await Task.Delay(200);
            SelfTestV1Snap(bar, Path.Combine(outDir, "ui_barra_video_grabando.png"));
            var (_, bh) = WindowToolsSize(bar);
            bar.Close();
            if (bh > 20) ok("video: barra flotante lista y grabando");
            else fail("video: la barra no se mostró");
        }
        catch (Exception ex) { fail("video barra: " + ex.Message); }
    }

    private static async Task FlowAsync(string dir, Action<string> ok, Action<string> fail)
    {
        var (win, timer, region) = CounterWindow();
        try
        {
            await Task.Delay(300);
            var (path, opened, barShown) = await App.VideoFlowTestAsync(region, dir);
            double secs = path != null ? (await VideoLibrary.InfoAsync(path)).Duration.TotalSeconds : 0;
            // Cuenta regresiva de 3 s fuera del video: deben quedar ~2,5 s.
            if (barShown && opened && secs is > 1.8 and < 3.2) ok($"video: flujo completo con el atajo (barra, cuenta regresiva, grabar, detener, abrir): {secs:0.0} s");
            else fail($"video flujo: barra={barShown} ventana={opened} duración={secs:0.00} s");
        }
        catch (Exception ex) { fail("video flujo: " + ex.Message); }
        finally { timer.Stop(); win.Close(); }
    }

    private static (int, int) WindowToolsSize(Window w) => WindowTools.SizePx(w);

    /// <summary>Guarda una imagen de la ventana (para revisar la interfaz a ojo).</summary>
    private static void SelfTestV1Snap(Window w, string file)
    {
        try
        {
            var el = (FrameworkElement)w.Content;
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Max(1, el.ActualWidth), (int)Math.Max(1, el.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            rtb.Render(el);
            Editor.Exporter.Save(rtb, file);
        }
        catch { /* solo es para revisar */ }
    }
}
