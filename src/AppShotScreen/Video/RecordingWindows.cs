using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AppShotScreen.Capture;

namespace AppShotScreen.Video;

internal static class WindowTools
{
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>La ventana se ve en pantalla pero no sale en el video (Windows 10 2004 o posterior).</summary>
    public static void ExcludeFromCapture(Window w) =>
        SetWindowDisplayAffinity(new WindowInteropHelper(w).Handle, WDA_EXCLUDEFROMCAPTURE);

    /// <summary>Los clics atraviesan la ventana y no le quita el foco a nadie.</summary>
    public static void ClickThrough(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public static void NoActivate(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public static void MovePx(Window w, int x, int y, int width, int height) =>
        Native.SetWindowPos(new WindowInteropHelper(w).Handle, IntPtr.Zero, x, y, width, height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

    public static (int W, int H) SizePx(Window w)
    {
        GetWindowRect(new WindowInteropHelper(w).Handle, out var r);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Coloca la ventana debajo de la zona (o encima, al lado, o en una esquina si no cabe).</summary>
    public static void PlaceOutside(Window w, PixelRect region)
    {
        var (width, height) = SizePx(w);
        var screen = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle(region.X, region.Y, region.Width, region.Height)).WorkingArea;
        const int gap = 10;
        int x = Math.Clamp(region.X + (region.Width - width) / 2, screen.Left, Math.Max(screen.Left, screen.Right - width));
        int y;
        if (region.Y + region.Height + gap + height <= screen.Bottom) y = region.Y + region.Height + gap;
        else if (region.Y - gap - height >= screen.Top) y = region.Y - gap - height;
        else
        {
            // Pantalla completa: abajo en el centro, encima de la barra de tareas. No sale en el video.
            y = screen.Bottom - height - 16;
        }
        MovePx(w, x, y, width, height);
    }
}

/// <summary>
/// Barra flotante de la grabación de video. Antes de empezar: elegir sonido del PC, micrófono, cámara
/// y efectos del puntero, y pulsar Grabar. Durante la grabación: tiempo, Pausa, Detener y Descartar.
/// No sale en el video.
/// </summary>
public sealed class VideoBarWindow : Window
{
    private static readonly Color Bg = Color.FromRgb(0x1F, 0x1F, 0x23), Off = Color.FromRgb(0x3A, 0x3A, 0x42),
        On = Color.FromRgb(0x2B, 0x4E, 0x9E), Red = Color.FromRgb(0xE5, 0x39, 0x35), Blue = Color.FromRgb(0x2F, 0x6F, 0xED);

    private readonly PixelRect _region;
    private readonly TextBlock _status;
    private readonly Ellipse _dot;
    private readonly Button _record, _pause, _stop, _cancel;
    private readonly DispatcherTimer _blink;
    private bool _recording;

    public event Action? StartRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;
    public event Action? CancelRequested;

    public ToggleOption SystemAudio { get; }
    public ToggleOption Microphone { get; }
    public ToggleOption Camera { get; }
    public ToggleOption Cursor { get; }

    public VideoBarWindow(PixelRect region, bool system, bool mic, bool camera, bool cursor, string hotkey)
    {
        _region = region;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = new SolidColorBrush(Bg);
        FontFamily = new FontFamily("Segoe UI");

        _dot = new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Red), Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock
        {
            Text = $"Listo para grabar  {region.Width}×{region.Height}",
            Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)), FontSize = 13, MinWidth = 150,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };

        SystemAudio = new ToggleOption("🔊 Sonido del PC", system, "Graba lo que suena en el PC (videos, llamadas, avisos)");
        Microphone = new ToggleOption("🎤 Micrófono", mic, "Graba tu voz con el micrófono predeterminado de Windows");
        Camera = new ToggleOption("📷 Cámara", camera, "Muestra tu cámara en un círculo dentro del video. Arrástralo para moverlo; la rueda cambia su tamaño");
        Cursor = new ToggleOption("🖱 Puntero y clics", cursor, "Resalta el puntero con un círculo amarillo y marca cada clic");

        _record = MakeButton("●  Grabar", Red);
        _record.ToolTip = $"Empieza tras una cuenta regresiva de 3 s  ·  {hotkey}";
        _record.Click += (_, _) => StartRequested?.Invoke();
        _pause = MakeButton("❚❚  Pausa", Off);
        _pause.Click += (_, _) => PauseRequested?.Invoke();
        _stop = MakeButton("■  Detener", Blue);
        _stop.ToolTip = $"Termina y guarda el video  ·  {hotkey}";
        _stop.Click += (_, _) => StopRequested?.Invoke();
        _cancel = MakeButton("✕", Off);
        _cancel.ToolTip = "Cancelar sin guardar";
        _cancel.Click += (_, _) => CancelRequested?.Invoke();
        _pause.Visibility = _stop.Visibility = Visibility.Collapsed;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 8) };
        row.Children.Add(_dot);
        row.Children.Add(_status);
        foreach (var t in new[] { SystemAudio, Microphone, Camera, Cursor }) row.Children.Add(t.Button);
        row.Children.Add(new Border { Width = 1, Background = new SolidColorBrush(Off), Margin = new Thickness(8, 2, 4, 2) });
        row.Children.Add(_record);
        row.Children.Add(_pause);
        row.Children.Add(_stop);
        row.Children.Add(_cancel);
        Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x3D, 0x45)), BorderThickness = new Thickness(1), Child = row };

        _blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _blink.Tick += (_, _) => _dot.Opacity = _dot.Opacity > 0.5 ? 0.25 : 1;

        MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not Button) DragMove(); };
        ShowActivated = false;
        SourceInitialized += (_, _) =>
        {
            WindowTools.ExcludeFromCapture(this);
            WindowTools.NoActivate(this); // pulsar sus botones no le quita el foco a la app que se graba
        };
        Loaded += (_, _) => WindowTools.PlaceOutside(this, _region);
        Closed += (_, _) => _blink.Stop();
    }

    internal Button RecordButton => _record;
    internal Button StopButton => _stop;
    internal Button PauseButton => _pause;

    public void SetCountdown() => _record.IsEnabled = false;

    public void SetRecording()
    {
        _recording = true;
        _record.Visibility = Visibility.Collapsed;
        _pause.Visibility = _stop.Visibility = Visibility.Visible;
        _cancel.ToolTip = "Descartar la grabación";
        _blink.Start();
        SetTime(TimeSpan.Zero, false);
    }

    public void SetTime(TimeSpan t, bool paused)
    {
        if (!_recording) return;
        _status.Text = (paused ? "En pausa  " : "Grabando  ") + (t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"));
        _pause.Content = paused ? "▶  Seguir" : "❚❚  Pausa";
        if (paused) { _blink.Stop(); _dot.Opacity = 1; _dot.Fill = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x00)); }
        else { if (!_blink.IsEnabled) _blink.Start(); _dot.Fill = new SolidColorBrush(Red); }
    }

    public void SetMessage(string text)
    {
        _recording = false; // que el contador de tiempo no tape el mensaje
        _status.Text = text;
        _blink.Stop();
        _dot.Opacity = 1;
        _pause.IsEnabled = _stop.IsEnabled = _cancel.IsEnabled = false;
    }

    internal static Button MakeButton(string text, Color bg) => new()
    {
        Content = text,
        Foreground = Brushes.White,
        Background = new SolidColorBrush(bg),
        BorderThickness = new Thickness(0),
        Padding = new Thickness(12, 7, 12, 7),
        Margin = new Thickness(4, 0, 0, 0),
        FontSize = 13,
        Cursor = System.Windows.Input.Cursors.Hand,
    };

    /// <summary>Botón que se enciende y apaga (azul = activado).</summary>
    public sealed class ToggleOption
    {
        public Button Button { get; }
        public bool IsOn { get; private set; }
        public event Action<bool>? Changed;

        public ToggleOption(string text, bool on, string tip)
        {
            Button = MakeButton(text, Off);
            Button.ToolTip = tip;
            Set(on);
            Button.Click += (_, _) => { Set(!IsOn); Changed?.Invoke(IsOn); };
        }

        public void Set(bool on)
        {
            IsOn = on;
            Button.Background = new SolidColorBrush(on ? On : Off);
            Button.Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9B, 0xA1, 0xB5));
            Button.Opacity = on ? 1 : 0.85;
        }
    }
}

/// <summary>Cuenta regresiva (3, 2, 1) en el centro de la zona. No sale en el video.</summary>
public sealed class CountdownWindow : Window
{
    private readonly TextBlock _number;
    private readonly PixelRect _region;

    public CountdownWindow(PixelRect region)
    {
        _region = region;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Width = Height = 170;
        _number = new TextBlock
        {
            FontSize = 96, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        Content = new Border { CornerRadius = new CornerRadius(85), Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x11, 0x12, 0x17)), Child = _number };
        SourceInitialized += (_, _) =>
        {
            WindowTools.ClickThrough(this);
            WindowTools.ExcludeFromCapture(this);
            var (w, h) = WindowTools.SizePx(this);
            WindowTools.MovePx(this, _region.X + (_region.Width - w) / 2, _region.Y + (_region.Height - h) / 2, w, h);
        };
    }

    /// <summary>Muestra 3, 2, 1 y se cierra. Devuelve false si se canceló.</summary>
    public async Task<bool> RunAsync(int seconds, Func<bool> cancelled)
    {
        Show();
        for (int i = seconds; i >= 1; i--)
        {
            _number.Text = i.ToString();
            for (int k = 0; k < 10; k++)
            {
                await Task.Delay(90);
                if (cancelled()) { Close(); return false; }
            }
        }
        Close();
        await Task.Delay(120); // que la ventana termine de desaparecer
        return true;
    }
}

/// <summary>
/// La cámara en un círculo flotante (estilo Loom). Está en la pantalla, así que sale en el video
/// si queda dentro de la zona. Se arrastra para moverla; la rueda del ratón cambia su tamaño.
/// </summary>
public sealed class CameraBubbleWindow : Window
{
    private Windows.Media.Capture.MediaCapture? _capture;
    private Windows.Media.Capture.Frames.MediaFrameReader? _reader;
    private WriteableBitmap? _bitmap;
    private readonly ImageBrush _brush = new() { Stretch = Stretch.UniformToFill };
    private readonly Ellipse _circle;
    private readonly TextBlock _placeholder;
    private readonly PixelRect _region;
    private int _busy;

    public string? Error { get; private set; }

    public CameraBubbleWindow(PixelRect region)
    {
        _region = region;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        double size = Math.Clamp(Math.Min(region.Width, region.Height) / 4.0, 120, 260);
        Width = Height = size;
        // Como un espejo, igual que en las videollamadas.
        _brush.RelativeTransform = new ScaleTransform(-1, 1, 0.5, 0.5);
        _circle = new Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x25, 0x28, 0x33)), Stroke = Brushes.White, StrokeThickness = 3 };
        _placeholder = new TextBlock
        {
            Text = "Abriendo la cámara…", Foreground = Brushes.White, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16),
        };
        var grid = new Grid { Cursor = System.Windows.Input.Cursors.SizeAll, ToolTip = "Arrastra para mover · rueda = tamaño" };
        grid.Children.Add(_circle);
        grid.Children.Add(_placeholder);
        Content = grid;

        MouseLeftButtonDown += (_, _) => DragMove();
        MouseWheel += (_, e) =>
        {
            double s = Math.Clamp(Width + (e.Delta > 0 ? 20 : -20), 90, 480);
            Left -= (s - Width) / 2;
            Top -= (s - Height) / 2;
            Width = Height = s;
        };
        SourceInitialized += (_, _) =>
        {
            WindowTools.NoActivate(this);
            // Abajo a la izquierda, dentro de la zona.
            var (w, h) = WindowTools.SizePx(this);
            int margin = Math.Max(12, Math.Min(_region.Width, _region.Height) / 30);
            WindowTools.MovePx(this, _region.X + margin, _region.Y + _region.Height - h - margin, w, h);
        };
        Closed += async (_, _) => await StopCameraAsync();
    }

    public async Task<bool> StartAsync()
    {
        try
        {
            _capture = new Windows.Media.Capture.MediaCapture();
            await _capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video,
                MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu,
                SharingMode = Windows.Media.Capture.MediaCaptureSharingMode.ExclusiveControl,
            });
            var source = _capture.FrameSources.Values.FirstOrDefault(s => s.Info.MediaStreamType == Windows.Media.Capture.MediaStreamType.VideoPreview)
                ?? _capture.FrameSources.Values.FirstOrDefault(s => s.Info.MediaStreamType == Windows.Media.Capture.MediaStreamType.VideoRecord)
                ?? throw new InvalidOperationException("No se encontró ninguna cámara.");
            // Elegimos un tamaño moderado (720p o menos): el círculo es pequeño.
            var format = source.SupportedFormats
                .Where(f => f.VideoFormat.Width <= 1280 && f.VideoFormat.Width >= 320)
                .OrderByDescending(f => f.VideoFormat.Width)
                .ThenByDescending(f => f.FrameRate.Denominator == 0 ? 0 : f.FrameRate.Numerator / (double)f.FrameRate.Denominator)
                .FirstOrDefault();
            if (format != null) await source.SetFormatAsync(format);
            _reader = await _capture.CreateFrameReaderAsync(source, Windows.Media.MediaProperties.MediaEncodingSubtypes.Bgra8);
            _reader.FrameArrived += OnFrame;
            var status = await _reader.StartAsync();
            if (status != Windows.Media.Capture.Frames.MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException("La cámara no arrancó (" + status + "). ¿La está usando otra aplicación?");
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            Error = "Windows no deja usar la cámara. Actívala en Configuración › Privacidad › Cámara (\"Permitir que las aplicaciones de escritorio accedan a la cámara\").";
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        _placeholder.Text = "Sin cámara";
        await StopCameraAsync();
        return false;
    }

    private void OnFrame(Windows.Media.Capture.Frames.MediaFrameReader sender, Windows.Media.Capture.Frames.MediaFrameArrivedEventArgs args)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // aún pintando el anterior: lo saltamos
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var sb = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (sb == null) { _busy = 0; return; }
            using var bgra = sb.BitmapPixelFormat == Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8
                ? Windows.Graphics.Imaging.SoftwareBitmap.Copy(sb)
                : Windows.Graphics.Imaging.SoftwareBitmap.Convert(sb, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var buf = new Windows.Storage.Streams.Buffer((uint)(w * h * 4));
            bgra.CopyToBuffer(buf);
            var bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buf);
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (_bitmap == null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
                    {
                        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                        _brush.ImageSource = _bitmap;
                        _circle.Fill = _brush;
                        _placeholder.Visibility = Visibility.Collapsed;
                    }
                    _bitmap.WritePixels(new Int32Rect(0, 0, w, h), bytes, w * 4, 0);
                }
                finally { _busy = 0; }
            });
        }
        catch { _busy = 0; }
    }

    private async Task StopCameraAsync()
    {
        var reader = _reader;
        var capture = _capture;
        _reader = null;
        _capture = null;
        try
        {
            if (reader != null)
            {
                reader.FrameArrived -= OnFrame;
                await reader.StopAsync();
                reader.Dispose();
            }
        }
        catch { }
        capture?.Dispose();
    }
}
