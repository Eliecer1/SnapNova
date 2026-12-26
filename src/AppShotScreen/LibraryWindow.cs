using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AppShotScreen.Editor;
using AppShotScreen.Services;
using AppShotScreen.Video;

namespace AppShotScreen;

/// <summary>
/// Biblioteca: todas las capturas del historial. Un clic selecciona (se pueden marcar varias),
/// doble clic abre en el editor. Desde aquí se copian, eliminan o combinan en una sola imagen.
/// </summary>
public sealed class LibraryWindow : Window
{
    private readonly Settings _settings;
    private readonly Action<string> _openFile;
    private readonly Action<BitmapSource> _openImage;
    private readonly Action<string> _openVideo;
    private readonly WrapPanel _grid = new() { Margin = new Thickness(14, 8, 14, 14) };
    private readonly List<string> _selected = new(); // en el orden en que se marcaron
    private readonly Dictionary<string, Border> _tiles = new();
    private readonly TextBlock _info;
    private readonly Button _open, _copy, _combineV, _combineH, _delete;
    private int _loadVersion;

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public LibraryWindow(Settings settings, Action<string> openFile, Action<BitmapSource> openImage, Action<string>? openVideo = null)
    {
        _settings = settings;
        _openFile = openFile;
        _openImage = openImage;
        _openVideo = openVideo ?? (_ => { });
        Title = $"{Brand.Name} - Biblioteca";
        Icon = App.AppIconImage;
        Width = 1040;
        Height = 720;
        MinWidth = 720;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Res("Bg0");
        Foreground = Res("Text");
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;
        WindowFinder.UseDarkTitleBar(this);

        Button Btn(string text, string? icon, Action action, string tip, string style = "SoftButton")
        {
            var b = new Button { Content = text, Style = (Style)Application.Current.FindResource(style), ToolTip = tip };
            if (icon != null) b.Tag = Application.Current.FindResource(icon);
            b.Click += (_, _) => action();
            return b;
        }
        _open = Btn("Abrir", "IcoImage", OpenSelected, "Abre la captura en el editor (doble clic)");
        _copy = Btn("Copiar", "IcoCopy", CopySelected, "Copia la captura al portapapeles (con sus anotaciones)");
        _combineV = Btn("Combinar ↓", null, () => CombineSelected(true), "Une las capturas marcadas una debajo de otra, en el orden en que las marcaste");
        _combineH = Btn("Combinar →", null, () => CombineSelected(false), "Une las capturas marcadas una al lado de otra");
        _delete = Btn("Eliminar", null, () => DeleteSelected(), "Elimina del historial las capturas marcadas (Supr)");
        var folder = Btn("Carpeta", "IcoFolder", () =>
        {
            Directory.CreateDirectory(History.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{History.Folder}\"") { UseShellExecute = true });
        }, "Abre la carpeta del historial", "GhostButton");

        _info = new TextBlock { Foreground = Res("TextDim"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _open, _copy, _combineV, _combineH, _delete, folder }) actions.Children.Add(b);
        var bar = new DockPanel { Margin = new Thickness(18, 12, 18, 4) };
        DockPanel.SetDock(actions, Dock.Right);
        bar.Children.Add(actions);
        var titles = new StackPanel { Orientation = Orientation.Horizontal };
        titles.Children.Add(new TextBlock { Text = "Biblioteca", FontSize = 20, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        titles.Children.Add(_info);
        bar.Children.Add(titles);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _grid });
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) DeleteSelected(true);
            else if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter) OpenSelected();
        };
        History.Changed += OnHistoryChanged;
        Closed += (_, _) => History.Changed -= OnHistoryChanged;
        _ = ReloadAsync();
    }

    private void OnHistoryChanged() => Dispatcher.BeginInvoke(() => { _ = ReloadAsync(); });

    internal int TileCount => _tiles.Count;
    internal IReadOnlyList<string> Selected => _selected;

    /// <summary>Carga las miniaturas poco a poco para que la ventana aparezca al instante.</summary>
    internal async Task ReloadAsync()
    {
        int version = ++_loadVersion;
        // Capturas y videos juntos, del más reciente al más antiguo.
        var files = History.Recent(int.MaxValue).Concat(VideoLibrary.Recent(_settings))
            .OrderByDescending(f => { try { return File.GetLastWriteTime(f); } catch { return DateTime.MinValue; } })
            .ToList();
        _grid.Children.Clear();
        _tiles.Clear();
        _selected.RemoveAll(f => !files.Contains(f));
        UpdateBar(files.Count);

        foreach (var file in files)
        {
            BitmapSource? thumb = VideoLibrary.IsVideo(file) ? await VideoLibrary.LoadThumbAsync(file) ?? Placeholder() : await Task.Run(() =>
            {
                try
                {
                    // Si la captura tiene anotaciones guardadas, se ve tal como quedó en el editor.
                    if (EditStore.LoadThumb(file) is { } edited) return edited;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 400;
                    bmp.UriSource = new Uri(file);
                    bmp.EndInit();
                    bmp.Freeze();
                    return (BitmapSource)bmp;
                }
                catch { return null; }
            });
            if (version != _loadVersion) return; // empezó otra recarga
            if (thumb == null) continue;
            var tile = Tile(file, thumb);
            _tiles[file] = tile;
            _grid.Children.Add(tile);
        }
        RefreshSelectionVisuals();
    }

    private Border Tile(string file, BitmapSource thumb)
    {
        var img = new Image { Source = thumb, Stretch = Stretch.UniformToFill, Width = 220, Height = 138 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var picture = new Border { Width = 220, Height = 138, Background = Res("Bg2"), Child = img, Clip = new RectangleGeometry(new Rect(0, 0, 220, 138), 9, 9) };
        var badge = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Res("Accent"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var layers = new Grid();
        layers.Children.Add(picture);
        bool video = VideoLibrary.IsVideo(file);
        if (video)
        {
            // Botón de reproducir en el centro y etiqueta VIDEO, para distinguirlos de las capturas.
            layers.Children.Add(new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L14,8 L0,16 Z"), Fill = Brushes.White, Margin = new Thickness(4, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            layers.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), Padding = new Thickness(6, 1, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7, 7, 0, 0),
                Child = new TextBlock { Text = "VIDEO", Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.Bold },
            });
        }
        layers.Children.Add(badge);
        var stack = new StackPanel();
        stack.Children.Add(layers);
        stack.Children.Add(new TextBlock
        {
            Text = File.GetLastWriteTime(file).ToString("d MMM yyyy  HH:mm"), FontSize = 11.5, Foreground = Res("TextDim"), Margin = new Thickness(2, 6, 0, 0),
        });
        var tile = new Border
        {
            Margin = new Thickness(5), Padding = new Thickness(5), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = stack, Tag = badge,
        };
        tile.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Open(file); return; }
            Toggle(file);
        };
        tile.ContextMenu = video ? VideoMenu(file) : TileMenu(file);
        return tile;
    }

    private void Open(string file)
    {
        if (VideoLibrary.IsVideo(file)) _openVideo(file);
        else _openFile(file);
    }

    /// <summary>Miniatura gris para un video sin vista previa (por ejemplo, aún escribiéndose).</summary>
    private static BitmapSource Placeholder()
    {
        var bmp = BitmapSource.Create(16, 10, 96, 96, PixelFormats.Bgr32, null, Enumerable.Repeat((byte)0x30, 16 * 10 * 4).ToArray(), 16 * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Clic derecho en un video: reproducir y recortar, copiar el archivo, verlo en su carpeta o eliminarlo.</summary>
    private ContextMenu VideoMenu(string file)
    {
        var menu = new ContextMenu();
        void Item(string header, Action action, string? tip = null)
        {
            var mi = new MenuItem { Header = header, ToolTip = tip };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Item("Reproducir y recortar", () => _openVideo(file));
        Item("Copiar archivo", () => { if (VideoWindow.CopyToClipboard(file)) ToastWindow.Show("Video copiado", "Pégalo en WhatsApp, un correo o una carpeta con Ctrl+V."); },
            "Para pegarlo en WhatsApp, un correo o una carpeta");
        Item("Mostrar en la carpeta", () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }));
        menu.Items.Add(new Separator());
        Item("Eliminar", () =>
        {
            _selected.Clear();
            _selected.Add(file);
            DeleteSelected();
        });
        return menu;
    }

    /// <summary>Clic derecho en una captura: copiarla con sus anotaciones, abrirla o eliminarla.</summary>
    private ContextMenu TileMenu(string file)
    {
        var menu = new ContextMenu();
        void Item(string header, Action action, string? tip = null)
        {
            var mi = new MenuItem { Header = header, ToolTip = tip };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Item("Copiar con anotaciones", () => CopyFile(file, annotated: true), "Copia la captura tal como quedó en el editor");
        Item("Copiar original", () => CopyFile(file, annotated: false), "Copia la captura sin anotaciones");
        menu.Items.Add(new Separator());
        Item("Abrir en el editor", () => _openFile(file));
        Item("Eliminar", () =>
        {
            _selected.Clear();
            _selected.Add(file);
            DeleteSelected();
        });
        return menu;
    }

    internal static bool CopyFile(string file, bool annotated)
    {
        try
        {
            Exporter.CopyToClipboard(annotated ? EditStore.RenderEdited(file) : ImageTools.Load(file));
            ToastWindow.Show(annotated && EditStore.Exists(file) ? "Captura copiada con sus anotaciones" : "Captura copiada al portapapeles");
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ToastWindow.Show("No se pudo copiar", "Otra aplicación tiene ocupado el portapapeles. Inténtalo de nuevo.");
        }
        catch (Exception ex) { ToastWindow.Show("No se pudo copiar", ex.Message); }
        return false;
    }

    internal void Toggle(string file)
    {
        if (!_selected.Remove(file)) _selected.Add(file);
        RefreshSelectionVisuals();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (var (file, tile) in _tiles)
        {
            int index = _selected.IndexOf(file);
            tile.BorderBrush = index >= 0 ? Res("Accent") : Brushes.Transparent;
            tile.Background = index >= 0 ? Res("Bg1") : Brushes.Transparent;
            var badge = (Border)tile.Tag;
            badge.Visibility = index >= 0 ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)badge.Child).Text = (index + 1).ToString();
        }
        UpdateBar(_tiles.Count);
    }

    private void UpdateBar(int total)
    {
        int n = _selected.Count;
        _info.Text = n == 0 ? $"   {total} elementos  ·  clic para marcar, doble clic para abrir" : $"   {n} marcado{(n == 1 ? "" : "s")} de {total}";
        _open.IsEnabled = _copy.IsEnabled = n == 1;
        // Combinar une imágenes: no aplica a los videos.
        _combineV.IsEnabled = _combineH.IsEnabled = n >= 2 && !_selected.Any(VideoLibrary.IsVideo);
        _delete.IsEnabled = n >= 1;
    }

    private void OpenSelected()
    {
        if (_selected.Count == 1) Open(_selected[0]);
    }

    private void CopySelected()
    {
        if (_selected.Count != 1) return;
        if (VideoLibrary.IsVideo(_selected[0]))
        {
            if (VideoWindow.CopyToClipboard(_selected[0])) ToastWindow.Show("Video copiado", "Pégalo en WhatsApp, un correo o una carpeta con Ctrl+V.");
            return;
        }
        CopyFile(_selected[0], annotated: true);
    }

    /// <summary>Une las capturas marcadas (en el orden en que se marcaron) y abre el resultado en el editor.</summary>
    internal BitmapSource? CombineSelected(bool vertical)
    {
        if (_selected.Count < 2 || _selected.Any(VideoLibrary.IsVideo)) return null;
        try
        {
            var combined = ImageTools.Combine(_selected.Select(ImageTools.Load).ToList(), vertical);
            _openImage(combined);
            return combined;
        }
        catch (Exception ex)
        {
            ToastWindow.Show("No se pudieron combinar", ex.Message);
            return null;
        }
    }

    internal void DeleteSelected(bool confirm = true)
    {
        if (_selected.Count == 0) return;
        int n = _selected.Count;
        int videos = _selected.Count(VideoLibrary.IsVideo);
        string what = videos == 0 ? (n == 1 ? "esta captura del historial" : $"{n} capturas del historial")
            : videos == n ? (n == 1 ? "este video" : $"{n} videos") : $"{n} elementos (incluye {videos} video{(videos == 1 ? "" : "s")})";
        if (confirm && MessageBox.Show(this, $"¿Eliminar {what}?",
                Brand.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var file in _selected.ToList())
        {
            try
            {
                File.Delete(file);
                if (!VideoLibrary.IsVideo(file)) EditStore.Delete(file);
            }
            catch { /* en uso: se queda */ }
        }
        _selected.Clear();
        _ = ReloadAsync();
    }
}
