using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MarkdownMini.Editors;

/// <summary>Theme-aware brushes and fonts shared by both editors.</summary>
public static class Palette
{
    private const string DefaultBodyFamilies = "fonts:Inter#Inter, $Default";
    private const string DefaultMonoFamilies = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace";

    /// <summary>Monospace for code inside the WYSIWYG view.</summary>
    public static readonly FontFamily MonoFont = new(DefaultMonoFamilies);

    /// <summary>WYSIWYG text, from settings. A font that isn't installed falls back to the default.</summary>
    public static FontFamily BodyFont => Family(ref _body, AppSettings.Current.WysiwygFont, DefaultBodyFamilies);

    /// <summary>The source view's font, from settings.</summary>
    public static FontFamily SourceFont => Family(ref _source, AppSettings.Current.SourceFont, DefaultMonoFamilies);

    public static double BodySize => AppSettings.Current.WysiwygFontSize;
    public static double SourceSize => AppSettings.Current.SourceFontSize;

    /// <summary>Changes whenever a setting that affects the WYSIWYG layout changes.</summary>
    public static (string? Family, double Size) WysiwygFontKey => (AppSettings.Current.WysiwygFont, BodySize);

    private static (string? Name, FontFamily Family)? _body, _source;

    private static FontFamily Family(ref (string? Name, FontFamily Family)? cache, string? name, string defaults)
    {
        if (cache is { } c && c.Name == name) return c.Family;
        var family = string.IsNullOrWhiteSpace(name) ? new FontFamily(defaults) : new FontFamily($"{name.Replace(",", "")}, {defaults}");
        cache = (name, family);
        return family;
    }

    public static double HeadingSize(int level) => level switch
    {
        1 => BodySize * 2.0,
        2 => BodySize * 1.6,
        3 => BodySize * 1.35,
        4 => BodySize * 1.15,
        5 => BodySize * 1.0,
        _ => BodySize * 0.9,
    };

    public static IBrush Brush(StyledElement element, string key)
    {
        var variant = (element as Control)?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant;
        if (Application.Current is { } app && app.TryGetResource(key, variant, out var value) && value is IBrush b)
            return b;
        return Brushes.Magenta;
    }

    public static IBrush Foreground(StyledElement e) => Brush(e, "MdForeground");
    public static IBrush Muted(StyledElement e) => Brush(e, "MdMuted");
    public static IBrush Accent(StyledElement e) => Brush(e, "MdAccent");
    public static IBrush CodeBackground(StyledElement e) => Brush(e, "MdCodeBackground");
}
