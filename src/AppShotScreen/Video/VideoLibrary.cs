using System.IO;
using System.Windows.Media.Imaging;
using AppShotScreen.Services;

namespace AppShotScreen.Video;

/// <summary>
/// Registro breve de cada grabación (cuánto tardó cada paso al detener) en %LOCALAPPDATA%\SnapNova\video.log,
/// para entender por qué en algún equipo tarda en guardar. Guarda solo las últimas 200 líneas.
/// </summary>
public static class VideoLog
{
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapNova", "video.log");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath).TakeLast(199).ToList() : new List<string>();
            lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}");
            File.WriteAllLines(FilePath, lines);
        }
        catch { /* el registro es un extra */ }
    }
}

/// <summary>Videos grabados con SnapNova: viven en Videos\SnapNova y aparecen en la Biblioteca junto a las capturas.</summary>
public static class VideoLibrary
{
    public static bool IsVideo(string path) => path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

    public static List<string> Recent(Settings settings)
    {
        try
        {
            if (!Directory.Exists(settings.VideoFolder)) return new List<string>();
            return Directory.GetFiles(settings.VideoFolder, "*.mp4")
                .Where(f => !Path.GetFileName(f).StartsWith("~", StringComparison.Ordinal)) // temporales de un recorte en curso
                .ToList();
        }
        catch { return new List<string>(); }
    }

    public static string NextPath(Settings settings)
    {
        Directory.CreateDirectory(settings.VideoFolder);
        string baseName = $"Video_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
        string path = Path.Combine(settings.VideoFolder, baseName + ".mp4");
        int i = 2;
        while (File.Exists(path)) path = Path.Combine(settings.VideoFolder, $"{baseName}_{i++}.mp4");
        return path;
    }

    /// <summary>Miniatura del video (la misma que muestra el Explorador de Windows); null si no se pudo.</summary>
    public static async Task<BitmapSource?> LoadThumbAsync(string path, uint size = 400)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.VideosView, size,
                Windows.Storage.FileProperties.ThumbnailOptions.ResizeThumbnail);
            if (thumb == null || thumb.Size == 0) return null;
            using var stream = thumb.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Duración, ancho y alto del video (desde las propiedades de Windows).</summary>
    public static async Task<(TimeSpan Duration, int Width, int Height)> InfoAsync(string path)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var p = await file.Properties.GetVideoPropertiesAsync();
        return (p.Duration, (int)p.Width, (int)p.Height);
    }

    /// <summary>
    /// Recorta el video: deja solo lo que hay entre <paramref name="start"/> y <paramref name="end"/>.
    /// Se escribe en un temporal y luego reemplaza al original, así nunca queda un archivo a medias.
    /// </summary>
    public static async Task TrimAsync(string path, TimeSpan start, TimeSpan end, IProgress<double>? progress = null)
    {
        var (duration, _, _) = await InfoAsync(path);
        string dir = Path.GetDirectoryName(path)!;
        string tmp = Path.Combine(dir, "~" + Path.GetFileNameWithoutExtension(path) + "_recorte.mp4");
        if (File.Exists(tmp)) File.Delete(tmp);

        var src = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(dir);
        var dst = await folder.CreateFileAsync(Path.GetFileName(tmp), Windows.Storage.CreationCollisionOption.ReplaceExisting);
        var profile = await Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(src);
        var transcoder = new Windows.Media.Transcoding.MediaTranscoder
        {
            TrimStartTime = start,
            TrimStopTime = end < duration ? end : TimeSpan.Zero, // instante en que termina (cero = hasta el final)
            HardwareAccelerationEnabled = true,
        };
        var prepared = await transcoder.PrepareFileTranscodeAsync(src, dst, profile);
        if (!prepared.CanTranscode)
        {
            try { await dst.DeleteAsync(); } catch { }
            throw new InvalidOperationException("Windows no pudo preparar el recorte: " + prepared.FailureReason);
        }
        var op = prepared.TranscodeAsync();
        if (progress != null) op.Progress = (_, p) => progress.Report(p / 100.0);
        try { await op; }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
        File.Move(tmp, path, overwrite: true);
        History.NotifyChanged();
    }
}
