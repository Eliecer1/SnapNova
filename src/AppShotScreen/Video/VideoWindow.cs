using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AppShotScreen.Editor;
using AppShotScreen.Services;

namespace AppShotScreen.Video;

/// <summary>
/// Reproduce un video grabado y permite recortar el inicio y el final: se arrastran los tiradores
/// de la línea de tiempo (o I / O en la posición actual) y se pulsa Recortar y guardar.
/// </summary>
public sealed class VideoWindow : Window
{
    private string _path;
    private readonly MediaElement _player = new()
    {
        LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform,
    };
    private readonly TrimBar _bar = new() { Height = 46, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _time, _range, _info, _busy;
    private readonly Button _play, _trim, _copy, _folder, _delete, _reset;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private bool _playing, _loaded;
    private TimeSpan _duration;

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public string FilePath => _path;
    internal TimeSpan Duration => _duration;
    internal bool IsMediaLoaded => _loaded;
    internal TrimBar Bar => _bar;

    public VideoWindow(string path)
    {
        _path = path;
        Title = $"{Brand.Name} - {Path.GetFileName(path)}";
        Icon = App.AppIconImage;
        Width = 980;
        Height = 720;
        MinWidth = 640;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Res("Bg0");
        Foreground = Res("Text");
        FontFamily = new FontFamily("Segoe UI");
        WindowFinder.UseDarkTitleBar(this);

        Button Btn(string text, string tip, Action action, string style = "SoftButton")
        {
            var b = new Button { Content = text, Style = (Style)Application.Current.FindResource(style), ToolTip = tip, Margin = new Thickness(6, 0, 0, 0) };
            b.Click += (_, _) => action();
            return b;
        }

        _info = new TextBlock { Foreground = Res("TextDim"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 12, 18, 8) };
        header.Children.Add(new TextBlock { Text = "Video", FontSize = 20, FontWeight = FontWeights.Bold });
        header.Children.Add(_info);

        var screen = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(10), Child = _player, ClipToBounds = true };
        screen.MouseLeftButtonUp += (_, _) => TogglePlay();

        _play = Btn("▶  Reproducir", "Reproducir o pausar (Espacio)", TogglePlay);
        _play.Margin = new Thickness(0);
        _time = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = Res("Text") };
        _range = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("TextDim") };
        var markIn = Btn("[  Inicio aquí", "Recorta todo lo anterior a la posición actual (I)", MarkStart, "GhostButton");
        var markOut = Btn("Final aquí  ]", "Recorta todo lo posterior a la posición actual (O)", MarkEnd, "GhostButton");
        _reset = Btn("Restablecer", "Vuelve al video completo", () => { _bar.Start = 0; _bar.End = 1; UpdateRange(); }, "GhostButton");
        var controls = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_range);
        right.Children.Add(markIn);
        right.Children.Add(markOut);
        right.Children.Add(_reset);
        DockPanel.SetDock(right, Dock.Right);
        controls.Children.Add(right);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_play);
        left.Children.Add(_time);
        controls.Children.Add(left);

        _trim = Btn("✂  Recortar y guardar", "Guarda el video solo con la parte marcada en azul (reemplaza al original)", () => _ = TrimAsync());
        _trim.Background = Res("Accent");
        _trim.Foreground = Brushes.White;
        _copy = Btn("Copiar archivo", "Copia el video para pegarlo en WhatsApp, un correo o una carpeta (Ctrl+C)", CopyFile);
        _folder = Btn("Mostrar en la carpeta", "Abre la carpeta con el video seleccionado", ShowInFolder);
        _delete = Btn("Eliminar", "Borra el video", Delete);
        _busy = new TextBlock { Foreground = Res("TextDim"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var actions = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var acts = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _delete, _folder, _copy, _trim }) acts.Children.Add(b);
        DockPanel.SetDock(acts, Dock.Right);
        actions.Children.Add(acts);
        actions.Children.Add(_busy);

        var bottom = new StackPanel { Margin = new Thickness(18, 0, 18, 16) };
        bottom.Children.Add(_bar);
        bottom.Children.Add(controls);
        bottom.Children.Add(actions);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Margin = new Thickness(18, 0, 18, 0), Child = screen });
        Content = root;

        _bar.Seek += f => SeekTo(f);
        _bar.RangeChanged += UpdateRange;
        _player.MediaOpened += (_, _) => OnOpened();
        _player.MediaEnded += (_, _) => { Pause(); SeekTo(_bar.Start); };
        _player.MediaFailed += (_, e) => _busy.Text = "No se pudo reproducir: " + e.ErrorException?.Message;
        _timer.Tick += (_, _) => OnTimer();
        KeyDown += OnKey;
        Closed += (_, _) => { _timer.Stop(); _player.Close(); };
        Load();
    }

    private void Load()
    {
        _loaded = false;
        _player.Source = new Uri(_path);
        _player.Play();
        _player.Pause();
        _timer.Start();
        _ = LoadInfoAsync();
    }

    private async Task LoadInfoAsync()
    {
        try
        {
            var (d, w, h) = await VideoLibrary.InfoAsync(_path);
            double mb = new FileInfo(_path).Length / 1024.0 / 1024.0;
            _info.Text = $"{Path.GetFileName(_path)}   ·   {w}×{h}   ·   {Fmt(d)}   ·   {mb:0.0} MB";
        }
        catch { _info.Text = Path.GetFileName(_path); }
    }

    private void OnOpened()
    {
        _duration = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan : TimeSpan.Zero;
        _loaded = true;
        _bar.Start = 0;
        _bar.End = 1;
        UpdateRange();
        OnTimer();
    }

    private void OnTimer()
    {
        if (!_loaded || _duration <= TimeSpan.Zero) return;
        var pos = _player.Position;
        _bar.Position = pos.TotalSeconds / _duration.TotalSeconds;
        _time.Text = $"{Fmt(pos)} / {Fmt(_duration)}";
        // Al reproducir, nos detenemos en el final marcado: así se ve cómo quedará el recorte.
        if (_playing && _bar.End < 0.999 && _bar.Position >= _bar.End) { Pause(); SeekTo(_bar.End); }
    }

    private void TogglePlay()
    {
        if (!_loaded) return;
        if (_playing) { Pause(); return; }
        if (_bar.Position >= _bar.End - 0.002 || _bar.Position < _bar.Start) SeekTo(_bar.Start);
        _player.Play();
        _playing = true;
        _play.Content = "❚❚  Pausa";
    }

    private void Pause()
    {
        _player.Pause();
        _playing = false;
        _play.Content = "▶  Reproducir";
    }

    private void SeekTo(double fraction)
    {
        if (!_loaded) return;
        _player.Position = TimeSpan.FromSeconds(Math.Clamp(fraction, 0, 1) * _duration.TotalSeconds);
        OnTimer();
    }

    private void MarkStart()
    {
        if (!_loaded) return;
        _bar.Start = Math.Min(_bar.Position, _bar.End - 0.01);
        UpdateRange();
    }

    private void MarkEnd()
    {
        if (!_loaded) return;
        _bar.End = Math.Max(_bar.Position, _bar.Start + 0.01);
        UpdateRange();
    }

    internal TimeSpan TrimStart => TimeSpan.FromSeconds(_bar.Start * _duration.TotalSeconds);
    internal TimeSpan TrimEnd => TimeSpan.FromSeconds(_bar.End * _duration.TotalSeconds);
    private bool HasTrim => _bar.Start > 0.0005 || _bar.End < 0.9995;

    private void UpdateRange()
    {
        _range.Text = HasTrim ? $"Queda {Fmt(TrimStart)} – {Fmt(TrimEnd)}  ({Fmt(TrimEnd - TrimStart)})   " : "Arrastra los extremos azules para recortar   ";
        _trim.IsEnabled = HasTrim;
        _reset.IsEnabled = HasTrim;
    }

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss\.f");

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space) { TogglePlay(); e.Handled = true; }
        else if (e.Key == Key.I) MarkStart();
        else if (e.Key == Key.O) MarkEnd();
        else if (e.Key == Key.Left) SeekTo(_bar.Position - 2 / Math.Max(1, _duration.TotalSeconds));
        else if (e.Key == Key.Right) SeekTo(_bar.Position + 2 / Math.Max(1, _duration.TotalSeconds));
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) CopyFile();
        else if (e.Key == Key.Escape) Close();
    }

    internal async Task<bool> TrimAsync()
    {
        if (!_loaded || !HasTrim) return false;
        var start = TrimStart;
        var end = TrimEnd;
        Pause();
        SetBusy(true, "Recortando…");
        // El reproductor tiene el archivo abierto: lo soltamos para poder reemplazarlo.
        _player.Close();
        _player.Source = null;
        _loaded = false;
        await Task.Delay(150);
        bool ok = false;
        try
        {
            await VideoLibrary.TrimAsync(_path, start, end, new Progress<double>(p => _busy.Text = $"Recortando… {p:P0}"));
            ok = true;
            ToastWindow.Show("Video recortado", $"{Path.GetFileName(_path)}  ·  dura {Fmt(end - start)}");
        }
        catch (Exception ex)
        {
            ToastWindow.Show("No se pudo recortar el video", ex.Message);
        }
        SetBusy(false, ok ? "Recorte guardado." : "");
        Load();
        return ok;
    }

    private void SetBusy(bool busy, string text)
    {
        _busy.Text = text;
        foreach (var b in new[] { _play, _trim, _copy, _folder, _delete, _reset }) b.IsEnabled = !busy;
        _bar.IsEnabled = !busy;
        if (!busy) UpdateRange();
    }

    private void CopyFile()
    {
        if (CopyToClipboard(_path)) ToastWindow.Show("Video copiado", "Pégalo en WhatsApp, un correo o una carpeta con Ctrl+V.");
    }

    internal static bool CopyToClipboard(string path)
    {
        for (int i = 0; i < 8; i++)
        {
            try
            {
                Clipboard.SetFileDropList(new StringCollection { path });
                return true;
            }
            catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(80); }
        }
        ToastWindow.Show("No se pudo copiar", "Otra aplicación tiene ocupado el portapapeles. Inténtalo de nuevo.");
        return false;
    }

    private void ShowInFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_path}\"") { UseShellExecute = true });

    private void Delete()
    {
        if (MessageBox.Show(this, "¿Eliminar este video?", Brand.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _player.Close();
        _player.Source = null;
        try
        {
            File.Delete(_path);
            History.NotifyChanged();
            Close();
        }
        catch (Exception ex) { ToastWindow.Show("No se pudo eliminar", ex.Message); Load(); }
    }
}

/// <summary>Línea de tiempo con la zona que se conserva (azul), dos tiradores y la posición actual.</summary>
public sealed class TrimBar : FrameworkElement
{
    private const double HandleW = 12;
    private double _start, _end = 1, _pos;
    private enum Drag { None, Start, End, Seek }
    private Drag _drag;

    public event Action<double>? Seek;
    public event Action? RangeChanged;

    public double Start { get => _start; set { _start = Math.Clamp(value, 0, _end); InvalidateVisual(); } }
    public double End { get => _end; set { _end = Math.Clamp(value, _start, 1); InvalidateVisual(); } }
    public double Position { get => _pos; set { _pos = Math.Clamp(value, 0, 1); InvalidateVisual(); } }

    public TrimBar()
    {
        Cursor = Cursors.Hand;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    private double TrackW => Math.Max(1, ActualWidth - HandleW * 2);
    private double X(double f) => HandleW + f * TrackW;
    private double F(double x) => Math.Clamp((x - HandleW) / TrackW, 0, 1);

    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight;
        var accent = (Brush)Application.Current.FindResource("Accent");
        dc.DrawRoundedRectangle((Brush)Application.Current.FindResource("Bg2"), null, new Rect(HandleW, 8, TrackW, h - 16), 6, 6);
        var keep = accent.Clone();
        keep.Opacity = IsEnabled ? 0.45 : 0.2;
        dc.DrawRectangle(keep, null, new Rect(X(_start), 8, Math.Max(0, X(_end) - X(_start)), h - 16));
        foreach (double f in new[] { _start, _end })
        {
            double x = f == _start ? X(f) - HandleW : X(f);
            dc.DrawRoundedRectangle(accent, null, new Rect(x, 2, HandleW, h - 4), 4, 4);
            dc.DrawLine(new Pen(Brushes.White, 1.5), new Point(x + HandleW / 2, h / 2 - 7), new Point(x + HandleW / 2, h / 2 + 7));
        }
        double px = X(_pos);
        dc.DrawLine(new Pen(Brushes.White, 2), new Point(px, 0), new Point(px, h));
        dc.DrawEllipse(Brushes.White, null, new Point(px, 3), 4, 4);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x = e.GetPosition(this).X;
        if (Math.Abs(x - (X(_start) - HandleW / 2)) <= HandleW) _drag = Drag.Start;
        else if (Math.Abs(x - (X(_end) + HandleW / 2)) <= HandleW) _drag = Drag.End;
        else { _drag = Drag.Seek; Seek?.Invoke(F(x)); }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        double x = e.GetPosition(this).X;
        if (_drag == Drag.None)
        {
            bool onHandle = Math.Abs(x - (X(_start) - HandleW / 2)) <= HandleW || Math.Abs(x - (X(_end) + HandleW / 2)) <= HandleW;
            Cursor = onHandle ? Cursors.SizeWE : Cursors.Hand;
            return;
        }
        double f = F(x);
        switch (_drag)
        {
            case Drag.Start: Start = Math.Min(f, _end - 0.005); Seek?.Invoke(_start); RangeChanged?.Invoke(); break;
            case Drag.End: End = Math.Max(f, _start + 0.005); Seek?.Invoke(_end); RangeChanged?.Invoke(); break;
            case Drag.Seek: Seek?.Invoke(f); break;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _drag = Drag.None;
        ReleaseMouseCapture();
    }
}
