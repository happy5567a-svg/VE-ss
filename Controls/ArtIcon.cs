namespace GTScan.Controls;

/// <summary>
/// One of Max's Illustrated icons (Resources/Raw/badges/illustrated/*.png, full colour, never
/// recoloured) as a plain Image. Android decodes it at the size it's shown, off the UI thread;
/// no drawing code, no animation, no glow. Names are the file names without .png (ecm, obd_tech2 …).
/// </summary>
public sealed class ArtIcon : Image
{
    public static readonly BindableProperty ArtProperty =
        BindableProperty.Create(nameof(Art), typeof(string), typeof(ArtIcon), null,
            propertyChanged: (b, _, n) => ((ArtIcon)b).Show(n as string));

    public string? Art { get => (string?)GetValue(ArtProperty); set => SetValue(ArtProperty, value); }

    public ArtIcon()
    {
        Aspect = Aspect.AspectFit;
        InputTransparent = true;
    }

    public ArtIcon(string art, double size) : this()
    {
        WidthRequest = size;
        HeightRequest = size;
        Art = art;
    }

    // carfix1 (car test 12 Nov): the stream source threw ObjectDisposedException ("Cannot access
    // a closed Stream", MemoryStream via InputStreamAdapter) whenever a tile redrew, because
    // Android reads the stream again after MAUI has closed it. Each PNG is now copied once from
    // the app package to the cache folder and shown from that file. The old stream source stays
    // as the fallback when the copy can't be made.
    private static readonly Dictionary<string, Task<string?>> Files = new();

    // audit1: one ImageSource per picture, shared by every icon that shows it (the home screen rebuilds its tiles
    // often; each new Image then finds its picture straight away instead of loading it again).
    private static readonly Dictionary<string, ImageSource> Sources = new();

    private async void Show(string? art)
    {
        if (string.IsNullOrWhiteSpace(art)) { Source = null; return; }
        // Settings → Icon style picks the pack (illustrated, pixel art or neon); the name becomes
        // "pack/name" under badges/.
        string rel = ArtPacks.Resolve(art);
        lock (Sources)
        {
            if (Sources.TryGetValue(rel, out var ready)) { Source = ready; return; }
        }
        string? path = null;
        try
        {
            // audit1: no await when the copy is already done, so the picture is there on the first frame.
            var task = CachedFileAsync(rel);
            path = task.IsCompletedSuccessfully ? task.Result : await task;
        }
        catch (Exception ex) { Log($"{rel}: {ex.Message}"); }
        if (Art != art) return; // changed while the copy ran
        ImageSource? src = path is not null ? ImageSource.FromFile(path) : StreamSourceFor(rel);
        if (path is not null) lock (Sources) Sources[rel] = src!;
        else Log($"{rel}: shown from the app package (cache copy failed)");
        Source = src;
    }

    private static void Log(string text)
    {
#if ANDROID
        Android.Util.Log.Warn("GTScan", "Icon " + text);
#endif
    }

    // audit1: the cache folder is per build. It used to be shared by every build, so a picture changed in a new
    // build (like the pixel pack's E38 programming icon) kept showing the old copy until the app's data was cleared.
    private static readonly string CacheRoot = MakeCacheRoot();

    private static string MakeCacheRoot()
    {
        string build = typeof(ArtIcon).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];
        string root = Path.Combine(FileSystem.CacheDirectory, "badges");
        try
        {
            if (Directory.Exists(root))
                foreach (var old in Directory.GetDirectories(root))
                    if (Path.GetFileName(old) != build)
                        try { Directory.Delete(old, true); } catch { /* in use: next time */ }
        }
        catch { /* display only */ }
        return Path.Combine(root, build);
    }

    private static Task<string?> CachedFileAsync(string art)
    {
        lock (Files)
        {
            if (!Files.TryGetValue(art, out var task))
            {
                task = Task.Run(() => CopyToCacheAsync(art));
                Files[art] = task;
            }
            return task;
        }
    }

    private static async Task<string?> CopyToCacheAsync(string art)
    {
        try
        {
            // art is "pack/name.png": each pack gets its own cache folder.
            string path = Path.Combine(CacheRoot, art.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

            // Written under a temporary name and then moved into place, so a half-written
            // file (app killed mid-copy) is never shown.
            string tmp = path + ".tmp";
            using (var s = await FileSystem.OpenAppPackageFileAsync($"badges/{art}"))
            using (var f = File.Create(tmp))
                await s.CopyToAsync(f);
            File.Move(tmp, path, overwrite: true);
            return path;
        }
        catch (Exception ex)
        {
            Log($"{art}: copy failed: {ex.Message}");
            lock (Files) Files.Remove(art); // try again next time
            return null;
        }
    }

    // Fallback: the PNG bytes are read once per picture and kept; each Image decodes from memory.
    private static readonly Dictionary<string, byte[]> Bytes = new();

    private static ImageSource? StreamSourceFor(string art)
    {
        return ImageSource.FromStream(async ct =>
        {
            byte[]? data;
            lock (Bytes) Bytes.TryGetValue(art, out data);
            if (data is null)
            {
                try
                {
                    using var s = await FileSystem.OpenAppPackageFileAsync($"badges/{art}");
                    using var ms = new MemoryStream();
                    await s.CopyToAsync(ms, ct);
                    data = ms.ToArray();
                    lock (Bytes) Bytes[art] = data;
                }
                catch
                {
                    return Stream.Null;
                }
            }
            return new MemoryStream(data);
        });
    }
}
