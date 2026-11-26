using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MarkdownMini.Editors;

/// <summary>Theme-aware brushes and fonts shared by both editors.</summary>
public static class Palette
{
    public static readonly FontFamily BodyFont = new("fonts:Inter#Inter, $Default");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");
    public const double BodySize = 15;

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
