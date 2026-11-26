using System.Collections.Concurrent;
using Avalonia.Media.Imaging;

namespace MarkdownMini.Editors;

/// <summary>Loads (and caches) images referenced from Markdown: local paths relative to the document, file: URIs, or http(s).</summary>
public static class ImageLoader
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();

    static ImageLoader() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("MarkdownMini/1.0");

    public static string? Resolve(string url, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var abs) && abs.Scheme is "http" or "https" or "file")
            return abs.Scheme == "file" ? abs.LocalPath : abs.AbsoluteUri;
        if (Path.IsPathRooted(url)) return url;
        var decoded = Uri.UnescapeDataString(url.Split('#', '?')[0]);
        return Path.GetFullPath(Path.Combine(baseDirectory ?? Environment.CurrentDirectory, decoded));
    }

    public static Task<Bitmap?> LoadAsync(string url, string? baseDirectory)
    {
        var resolved = Resolve(url, baseDirectory);
        if (resolved is null) return Task.FromResult<Bitmap?>(null);
        // Local files are re-read when changed: key includes the timestamp.
        var key = resolved;
        if (!resolved.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            try { key += "|" + File.GetLastWriteTimeUtc(resolved).Ticks; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return Cache.GetOrAdd(key, _ => LoadCoreAsync(resolved));
    }

    private static async Task<Bitmap?> LoadCoreAsync(string resolved)
    {
        try
        {
            if (resolved.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || resolved.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await Http.GetByteArrayAsync(resolved).ConfigureAwait(false);
                return new Bitmap(new MemoryStream(bytes));
            }
            if (!File.Exists(resolved)) return null;
            await using var stream = File.OpenRead(resolved);
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms).ConfigureAwait(false);
            ms.Position = 0;
            return new Bitmap(ms);
        }
        catch (Exception)
        {
            // Unsupported format (e.g. SVG), network failure, etc.: callers show the alt text instead.
            return null;
        }
    }
}
