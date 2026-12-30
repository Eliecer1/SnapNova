using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using AppShotScreen.Capture;
using AppShotScreen.Services;

namespace AppShotScreen;

/// <summary>
/// Diagnóstico: SnapNova.exe --videoclicktest carpeta [mic] [pausa]
/// Recorre la grabación pulsando los botones de la barra con clics de ratón de verdad
/// (como lo haría una persona) y anota cuánto tarda en detenerse.
/// </summary>
internal static class SelfTestVideoClicks
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    private const uint LEFTDOWN = 0x02, LEFTUP = 0x04;

    private static void RealClick(Button b)
    {
        var p = b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
        SetCursorPos((int)p.X, (int)p.Y);
        Thread.Sleep(60);
        mouse_event(LEFTDOWN, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        mouse_event(LEFTUP, 0, 0, 0, IntPtr.Zero);
    }

    public static async Task<int> RunAsync(string dir, bool mic, bool pause)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        var app = (App)Application.Current;
        var region = new PixelRect(200, 150, 640, 360);
        var flow = app.RecordRegionForTestAsync(region, new Settings { Persist = false, VideoFolder = dir, VideoMicrophone = mic, VideoSystemAudio = true });
        await Task.Delay(800);
        var bar = app._activeVideoBar;
        if (bar == null) { log.Add("FAIL no apareció la barra"); File.WriteAllLines(Path.Combine(dir, "clics.log"), log); return 1; }
        RealClick(bar.RecordButton);
        log.Add("clic en Grabar");
        await Task.Delay(3000 + 2000);
        if (pause)
        {
            RealClick(bar.PauseButton);
            log.Add("clic en Pausa");
            await Task.Delay(1000);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        RealClick(bar.StopButton);
        log.Add("clic en Detener");
        var done = await Task.WhenAny(flow, Task.Delay(10000));
        log.Add(done == flow ? $"OK se detuvo en {sw.ElapsedMilliseconds} ms, video={flow.Result}" : "FAIL a los 10 s seguía grabando");
        File.WriteAllLines(Path.Combine(dir, "clics.log"), log);
        return done == flow && flow.Result != null ? 0 : 1;
    }
}
