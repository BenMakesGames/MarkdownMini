using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace MarkdownMini.Views;

/// <summary>
/// A menu icon: one vector glyph drawn in the menu item's own foreground, so it follows the theme and dims with a
/// disabled item. Create one per menu item (controls can't be shared); the <see cref="Glyph"/>s are shared.
/// </summary>
internal sealed class MenuIcon : Control
{
    /// <summary>Path data drawn in a <paramref name="Size"/>×<paramref name="Size"/> box, scaled to 16 px.</summary>
    internal sealed record Glyph(string Data, int Size)
    {
        private Geometry? _geometry;
        public Geometry Geometry => _geometry ??= Avalonia.Media.Geometry.Parse(Data);

        public MenuIcon Create() => new(this);
    }

    private const double Extent = 16;
    private readonly Glyph _glyph;

    static MenuIcon() => AffectsRender<MenuIcon>(TextElement.ForegroundProperty, IsEffectivelyEnabledProperty);

    private MenuIcon(Glyph glyph) => _glyph = glyph;

    protected override Size MeasureOverride(Size availableSize) => new(Extent, Extent);

    public override void Render(DrawingContext context)
    {
        var brush = TextElement.GetForeground(this) ?? Brushes.Black;
        var scale = Extent / _glyph.Size;
        using (context.PushOpacity(IsEffectivelyEnabled ? 1 : 0.45))
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            context.DrawGeometry(brush, null, _glyph.Geometry);
    }
}

/// <summary>
/// Icons from Fluent UI System Icons (https://github.com/microsoft/fluentui-system-icons, MIT licence; the
/// <c>@fluentui/svg-icons</c> 1.1.347 package), "Regular" style at 16 px where that size exists. Each is the
/// <c>d</c> of the named SVG's path, copied verbatim.
/// </summary>
internal static class MenuIcons
{
    /// <summary><c>document_add</c></summary>
    public static readonly MenuIcon.Glyph New = new("M6 1a2 2 0 0 0-2 2v2.2q.49-.13 1-.18V3a1 1 0 0 1 1-1h3v2.5c0 .83.67 1.5 1.5 1.5H13v7a1 1 0 0 1-1 1H9.74q-.47.58-1.08 1H12a2 2 0 0 0 2-2V5.41c0-.4-.16-.78-.44-1.06l-2.91-2.91A1.5 1.5 0 0 0 9.59 1zm6.8 4h-2.3a.5.5 0 0 1-.5-.5V2.2zM10 10.5a4.5 4.5 0 1 1-9 0 4.5 4.5 0 0 1 9 0m-4-2a.5.5 0 0 0-1 0V10H3.5a.5.5 0 0 0 0 1H5v1.5a.5.5 0 0 0 1 0V11h1.5a.5.5 0 0 0 0-1H6z", 16);

    /// <summary><c>folder_open</c></summary>
    public static readonly MenuIcon.Glyph Open = new("M2 4.5v4.6l.92-1.6A3 3 0 0 1 5.52 6h6.4c-.21-.58-.77-1-1.42-1H7a.5.5 0 0 1-.35-.15l-1.71-1.7A.5.5 0 0 0 4.59 3H3.5C2.67 3 2 3.67 2 4.5M7.07 14H3.5A2.5 2.5 0 0 1 1 11.5v-7A2.5 2.5 0 0 1 3.5 2h1.09c.4 0 .78.16 1.06.44L7.2 4h3.29a2.5 2.5 0 0 1 2.46 2.04 2.5 2.5 0 0 1 1.7 3.71l-1.58 2.75a3 3 0 0 1-2.6 1.5zM5.52 7A2 2 0 0 0 3.8 8L2.2 10.75A1.5 1.5 0 0 0 3.5 13h6.98a2 2 0 0 0 1.73-1l1.59-2.75A1.5 1.5 0 0 0 12.5 7z", 16);

    /// <summary><c>save</c></summary>
    public static readonly MenuIcon.Glyph Save = new("M4 3a1 1 0 0 0-1 1v8a1 1 0 0 0 1 1V9.5C4 8.67 4.67 8 5.5 8h5c.83 0 1.5.67 1.5 1.5V13a1 1 0 0 0 1-1V5.62a1 1 0 0 0-.3-.7L11.1 3.28a1 1 0 0 0-.71-.29H10v1.5C10 5.33 9.33 6 8.5 6h-2A1.5 1.5 0 0 1 5 4.5V3zm2 0v1.5c0 .28.22.5.5.5h2a.5.5 0 0 0 .5-.5V3zm5 10V9.5a.5.5 0 0 0-.5-.5h-5a.5.5 0 0 0-.5.5V13zM2 4c0-1.1.9-2 2-2h6.38a2 2 0 0 1 1.41.59l1.62 1.62A2 2 0 0 1 14 5.62V12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2z", 16);

    /// <summary><c>save_edit</c> (20 px)</summary>
    public static readonly MenuIcon.Glyph SaveAs = new("M15.81 10.55a1.87 1.87 0 1 1 2.64 2.64l-4.82 4.83a2 2 0 0 1-1.03.58l-1.5.37a.9.9 0 0 1-1.07-1.07l.37-1.5q.16-.6.58-1.02zM13.38 3a2 2 0 0 1 1.41.59l1.62 1.62A2 2 0 0 1 17 6.62v2.39q-.52.02-1 .22v-2.6a1 1 0 0 0-.3-.72L14.1 4.3a1 1 0 0 0-.71-.29H13v2.5c0 .83-.67 1.5-1.5 1.5h-4A1.5 1.5 0 0 1 6 6.5V4H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1v-4.5c0-.83.67-1.5 1.5-1.5h7q.61.02 1.03.41l-.7.71a.5.5 0 0 0-.33-.12h-7a.5.5 0 0 0-.5.5V16h3.48l-.05.16-.2.84H5a2 2 0 0 1-2-2V5c0-1.1.9-2 2-2zM7 6.5c0 .28.22.5.5.5h4a.5.5 0 0 0 .5-.5V4H7z", 20);

    /// <summary><c>dismiss</c></summary>
    public static readonly MenuIcon.Glyph Close = new("m2.59 2.72.06-.07a.5.5 0 0 1 .63-.06l.07.06L8 7.29l4.65-4.64a.5.5 0 0 1 .7.7L8.71 8l4.64 4.65c.18.17.2.44.06.63l-.06.07a.5.5 0 0 1-.63.06l-.07-.06L8 8.71l-4.65 4.64a.5.5 0 0 1-.7-.7L7.29 8 2.65 3.35a.5.5 0 0 1-.06-.63l.06-.07z", 16);

    /// <summary><c>document_copy</c></summary>
    public static readonly MenuIcon.Glyph CopyPath = new("M7 1a2 2 0 0 0-2 2v8c0 1.1.9 2 2 2h5a2 2 0 0 0 2-2V4.41c0-.4-.16-.78-.44-1.06l-1.92-1.91A1.5 1.5 0 0 0 10.59 1zm5 11H7a1 1 0 0 1-1-1V3a1 1 0 0 1 1-1h3v1.5c0 .83.67 1.5 1.5 1.5H13v6a1 1 0 0 1-1 1m.8-8h-1.3a.5.5 0 0 1-.5-.5V2.2zM3 4a1 1 0 0 1 1-1v8a3 3 0 0 0 3 3h5a1 1 0 0 1-1 1H6.79C4.69 15 3 13.3 3 11.21z", 16);

    /// <summary><c>chevron_left</c></summary>
    public static readonly MenuIcon.Glyph ChevronLeft = new("M10.35 3.15c.2.2.2.5 0 .7L6.21 8l4.14 4.15a.5.5 0 0 1-.7.7l-4.5-4.5a.5.5 0 0 1 0-.7l4.5-4.5c.2-.2.5-.2.7 0", 16);

    /// <summary><c>chevron_right</c></summary>
    public static readonly MenuIcon.Glyph ChevronRight = new("M5.65 3.15a.5.5 0 0 0 0 .7L9.79 8l-4.14 4.15a.5.5 0 0 0 .7.7l4.5-4.5a.5.5 0 0 0 0-.7l-4.5-4.5a.5.5 0 0 0-.7 0", 16);

    /// <summary><c>folder_arrow_right</c></summary>
    public static readonly MenuIcon.Glyph RevealFile = new("M2 4.5V6h3.59a.5.5 0 0 0 .35-.15L7.29 4.5 5.94 3.15A.5.5 0 0 0 5.59 3H3.5C2.67 3 2 3.67 2 4.5m-1 0A2.5 2.5 0 0 1 3.5 2h2.09c.4 0 .78.16 1.06.44L8.2 4h4.29A2.5 2.5 0 0 1 15 6.5v.76a6 6 0 0 0-1-.66v-.1c0-.83-.67-1.5-1.5-1.5H8.2L6.66 6.56A1.5 1.5 0 0 1 5.59 7H2v4.5c0 .83.67 1.5 1.5 1.5h2.7q.16.52.4 1H3.5A2.5 2.5 0 0 1 1 11.5zM11.5 7a4.5 4.5 0 1 1 0 9 4.5 4.5 0 0 1 0-9m2.35 4.85a.5.5 0 0 0 .15-.35.5.5 0 0 0-.15-.35l-2-2a.5.5 0 0 0-.7.7L12.29 11H9.5a.5.5 0 0 0 0 1h2.8l-1.15 1.15a.5.5 0 0 0 .7.7z", 16);

    /// <summary><c>settings</c></summary>
    public static readonly MenuIcon.Glyph Settings = new("M8 6a2 2 0 1 0 0 4 2 2 0 0 0 0-4M7 8a1 1 0 1 1 2 0 1 1 0 0 1-2 0m3.62-3.6a.7.7 0 0 1-.83-.57l-.26-1.42a.4.4 0 0 0-.27-.28 6 6 0 0 0-2.52 0 .4.4 0 0 0-.27.29L6.2 3.83l-.03.11a.7.7 0 0 1-.9.43L3.9 3.88a.4.4 0 0 0-.38.1q-.86.96-1.26 2.17-.06.23.1.38l1.1.93a.7.7 0 0 1 0 1.08l-1.1.93q-.16.16-.1.38.4 1.21 1.26 2.17.17.16.38.1l1.36-.49.11-.03a.7.7 0 0 1 .83.57l.26 1.41q.05.23.27.29a6 6 0 0 0 2.52 0 .4.4 0 0 0 .27-.29l.26-1.41.03-.11a.7.7 0 0 1 .9-.43l1.37.49q.21.06.38-.1.86-.96 1.26-2.17a.4.4 0 0 0-.1-.38l-1.1-.93-.09-.08a.7.7 0 0 1 .08-1l1.1-.93q.18-.16.11-.38-.4-1.21-1.26-2.17a.4.4 0 0 0-.38-.1l-1.36.49zM4 4.98l.94.33a1.7 1.7 0 0 0 2.25-1.3l.18-.97a5 5 0 0 1 1.26 0l.18.97a1.7 1.7 0 0 0 2.25 1.3l.94-.33q.39.5.63 1.08l-.75.64a1.7 1.7 0 0 0 0 2.6l.75.64q-.24.59-.63 1.08l-.94-.33a1.7 1.7 0 0 0-2.25 1.3l-.18.97a5 5 0 0 1-1.26 0l-.18-.97a1.7 1.7 0 0 0-2.25-1.3l-.94.33q-.39-.5-.63-1.08l.75-.64a1.7 1.7 0 0 0 0-2.6l-.75-.64q.24-.58.63-1.08", 16);

    /// <summary><c>cut</c></summary>
    public static readonly MenuIcon.Glyph Cut = new("M11.78 1.08c.23.16.29.47.14.7L9.21 5.85l-.61-.91 2.48-3.72a.5.5 0 0 1 .7-.14m-.95 9.01q.32-.09.67-.09a2.5 2.5 0 1 1-1.57.55L8 7.65l-1.93 2.9a2.5 2.5 0 1 1-.9-.46l2.22-3.35-3.3-4.96a.5.5 0 0 1 .83-.56zM3 12.5a1.5 1.5 0 1 0 3 0 1.5 1.5 0 0 0-3 0m7 0a1.5 1.5 0 1 0 3 0 1.5 1.5 0 0 0-3 0", 16);

    /// <summary><c>copy</c></summary>
    public static readonly MenuIcon.Glyph Copy = new("M5 6H3.5C2.67 6 2 6.67 2 7.5v5c0 .83.67 1.5 1.5 1.5h4c.83 0 1.5-.67 1.5-1.5V12h1v.5A2.5 2.5 0 0 1 7.5 15h-4A2.5 2.5 0 0 1 1 12.5v-5A2.5 2.5 0 0 1 3.5 5H5zm7.5-5A2.5 2.5 0 0 1 15 3.5v5a2.5 2.5 0 0 1-2.5 2.5h-4A2.5 2.5 0 0 1 6 8.5v-5A2.5 2.5 0 0 1 8.5 1zm-4 1C7.67 2 7 2.67 7 3.5v5c0 .83.67 1.5 1.5 1.5h4c.83 0 1.5-.67 1.5-1.5v-5c0-.83-.67-1.5-1.5-1.5z", 16);

    /// <summary><c>clipboard_paste</c></summary>
    public static readonly MenuIcon.Glyph Paste = new("M4.09 2H3.5A1.5 1.5 0 0 0 2 3.5v10A1.5 1.5 0 0 0 3.5 15h2.61v-1H3.5a.5.5 0 0 1-.5-.5v-10a.5.5 0 0 1 .5-.5h.59c.2.58.76 1 1.41 1h3c.65 0 1.2-.42 1.41-1h.59a.5.5 0 0 1 .5.5V5h1V3.5A1.5 1.5 0 0 0 10.5 2h-.59c-.2-.58-.76-1-1.41-1h-3c-.65 0-1.2.42-1.41 1m.91.5c0-.28.22-.5.5-.5h3a.5.5 0 0 1 0 1h-3a.5.5 0 0 1-.5-.5M8.5 6C7.67 6 7 6.67 7 7.5v6c0 .83.67 1.5 1.5 1.5h4c.83 0 1.5-.67 1.5-1.5v-6c0-.83-.67-1.5-1.5-1.5zM8 7.5c0-.28.22-.5.5-.5h4c.28 0 .5.22.5.5v6a.5.5 0 0 1-.5.5h-4a.5.5 0 0 1-.5-.5z", 16);

    /// <summary><c>delete</c></summary>
    public static readonly MenuIcon.Glyph Delete = new("M7 3h2a1 1 0 0 0-2 0M6 3a2 2 0 1 1 4 0h4a.5.5 0 0 1 0 1h-.56l-1.2 8.84A2.5 2.5 0 0 1 9.74 15h-3.5a2.5 2.5 0 0 1-2.48-2.16L2.57 4H2a.5.5 0 0 1 0-1zm1 3.5a.5.5 0 0 0-1 0v5a.5.5 0 0 0 1 0zM9.5 6c.28 0 .5.22.5.5v5a.5.5 0 0 1-1 0v-5c0-.28.22-.5.5-.5m-4.74 6.7c.1.75.74 1.3 1.49 1.3h3.5a1.5 1.5 0 0 0 1.5-1.3L12.42 4H3.57z", 16);

    /// <summary><c>text_bold</c></summary>
    public static readonly MenuIcon.Glyph Bold = new("M4 3.1C4 2.5 4.5 2 5.1 2h3c2.1 0 3.4 1.4 3.4 3.4 0 .9-.3 2-.7 2.6.8.6 1.4 1.2 1.4 2.5 0 2.7-2.1 3.5-3.6 3.5H5.1c-.6 0-1.1-.5-1.1-1.1zM6 9v3h2.4c.7 0 1.5-.5 1.5-1.5S9.1 9 8.4 9zm0-2h2.2c.9 0 1.5-.7 1.5-1.5S9.1 4 8.3 4H6z", 16);

    /// <summary><c>text_italic</c></summary>
    public static readonly MenuIcon.Glyph Italic = new("M13 2H7a.5.5 0 0 0 0 1h2.47L5.66 13H3a.5.5 0 0 0 0 1h6a.5.5 0 0 0 0-1H6.73l3.81-10H13a.5.5 0 0 0 0-1", 16);

    /// <summary><c>text_strikethrough</c></summary>
    public static readonly MenuIcon.Glyph Strikethrough = new("M5 5.1q.01-.84.84-1.46C6.39 3.25 7.19 3 8.1 3c1.3 0 2.38.56 2.76 1.24a.5.5 0 0 0 .88-.48C11.12 2.64 9.6 2 8.1 2c-1.09 0-2.1.3-2.84.83A2.8 2.8 0 0 0 4 5.1c0 .72.3 1.37.79 1.9H6.5C5.55 6.6 5 5.83 5 5.1M13.5 8a.5.5 0 0 1 0 1h-2.34c.52.5.84 1.15.84 1.9 0 .9-.51 1.69-1.26 2.23C10 13.67 9 14 7.9 14c-1.62 0-3-.65-3.72-1.72a.5.5 0 0 1 .84-.56C5.5 12.45 6.52 13 7.9 13c.9 0 1.7-.27 2.25-.68.56-.4.85-.92.85-1.42 0-.78-.63-1.53-1.78-1.9H2.5a.5.5 0 0 1 0-1z", 16);

    /// <summary><c>code</c></summary>
    public static readonly MenuIcon.Glyph InlineCode = new("M10.03 1.32a.5.5 0 0 1 .94.36l-5 13a.5.5 0 0 1-.94-.36zM3.65 4.65a.5.5 0 0 1 .7.7L1.71 8l2.64 2.65a.5.5 0 0 1-.7.7l-3-3a.5.5 0 0 1 0-.7zm8 0c.2-.2.5-.2.7 0l3 3c.2.2.2.5 0 .7l-3 3a.5.5 0 0 1-.7-.7L14.29 8l-2.64-2.65a.5.5 0 0 1 0-.7", 16);

    /// <summary><c>link</c></summary>
    public static readonly MenuIcon.Glyph Link = new("M9.5 4h1a3.5 3.5 0 0 1 .2 7H9.5a.5.5 0 0 1-.1-.99h.1l1-.01a2.5 2.5 0 0 0 .16-5H9.5a.5.5 0 0 1-.09-1zh1zm-4 0h1a.5.5 0 0 1 .09 1H5.5a2.5 2.5 0 0 0-.16 5H6.5a.5.5 0 0 1 .09 1H5.5a3.5 3.5 0 0 1-.2-7zh1zm0 3h5a.5.5 0 0 1 .09 1H5.5a.5.5 0 0 1-.09-1z", 16);

    /// <summary><c>link_edit</c></summary>
    public static readonly MenuIcon.Glyph EditLink = new("M10.5 3H9.4a.5.5 0 0 0 .1 1h1.16c.81.06 1.52.5 1.94 1.14q.52-.18 1.06-.13A3.5 3.5 0 0 0 10.5 3m.49 3.39-.61.61H5.5a.5.5 0 0 1-.09-1h5.09a.5.5 0 0 1 .49.39m2.15-.36q-.09 0-.18.04-.35.12-.62.38L9.06 9.73l-1.01 1.01q-.54.54-.73 1.3l-.3 1.2a.6.6 0 0 0 .73.74l1.22-.3q.74-.2 1.29-.73l4.28-4.29a1.56 1.56 0 0 0-1.4-2.63M6.5 3H5.3a3.5 3.5 0 0 0 .2 7h1l.09-.01a.5.5 0 0 0-.1-1H5.35A2.5 2.5 0 0 1 5.5 4h1.09a.5.5 0 0 0-.1-1", 16);

    /// <summary><c>open</c></summary>
    public static readonly MenuIcon.Glyph OpenLink = new("M4.5 3C3.67 3 3 3.67 3 4.5v7c0 .83.67 1.5 1.5 1.5h7c.83 0 1.5-.67 1.5-1.5V9.27a.5.5 0 0 1 1 0v2.23a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 11.5v-7A2.5 2.5 0 0 1 4.5 2h2.23a.5.5 0 0 1 0 1zm4.27-.5c0-.28.22-.5.5-.5h4.23c.28 0 .5.22.5.5v4.23a.5.5 0 0 1-1 0V3.71L9.62 7.08a.5.5 0 1 1-.7-.7L12.29 3H9.27a.5.5 0 0 1-.5-.5", 16);

    /// <summary><c>link_dismiss</c></summary>
    public static readonly MenuIcon.Glyph RemoveLink = new("M10.5 3H9.41a.5.5 0 0 0 .09 1h1.16a2.5 2.5 0 0 1 2.32 2.2q.54.15 1.02.4v-.1A3.5 3.5 0 0 0 10.5 3M6.6 9q-.24.48-.4 1h-.7a3.5 3.5 0 0 1-.2-7h1.2a.5.5 0 0 1 .09 1H5.5a2.5 2.5 0 0 0-.16 5H6.6m4.12-2.95q-1.33.2-2.38.95H5.5a.5.5 0 0 1-.09-1h5.09a1 1 0 0 1 .22.05M11.5 16a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9m1.85-6.35c.2.2.2.5 0 .7l-1.14 1.15 1.14 1.15a.5.5 0 0 1-.7.7l-1.15-1.14-1.15 1.14a.5.5 0 0 1-.7-.7l1.14-1.15-1.14-1.15a.5.5 0 0 1 .7-.7l1.15 1.14 1.15-1.14c.2-.2.5-.2.7 0", 16);

    /// <summary><c>image</c></summary>
    public static readonly MenuIcon.Glyph Image = new("M11.5 5.5a1 1 0 1 1-2 0 1 1 0 0 1 2 0M2 4.5A2.5 2.5 0 0 1 4.5 2h7A2.5 2.5 0 0 1 14 4.5v7a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 11.5zM4.5 3C3.67 3 3 3.67 3 4.5v7q0 .35.15.65L6.8 8.49a1.7 1.7 0 0 1 2.4 0l3.65 3.66q.15-.3.15-.65v-7c0-.83-.67-1.5-1.5-1.5zm7.65 9.85L8.5 9.2a.7.7 0 0 0-1 0l-3.65 3.65q.3.15.65.15h7q.35 0 .65-.15", 16);

    /// <summary><c>image_add</c> (20 px)</summary>
    public static readonly MenuIcon.Glyph InsertImage = new("M10 5.5a4.5 4.5 0 1 1-9 0 4.5 4.5 0 0 1 9 0m-4-2a.5.5 0 0 0-1 0V5H3.5a.5.5 0 0 0 0 1H5v1.5a.5.5 0 0 0 1 0V6h1.5a.5.5 0 0 0 0-1H6zm8 .5h-3.2q-.15-.52-.4-1H14a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3v-3.6q.48.25 1 .4V14q0 .56.28 1.02l4.67-4.59a1.5 1.5 0 0 1 2.1 0l4.67 4.59Q16 14.56 16 14V6a2 2 0 0 0-2-2m0 3.5a1.5 1.5 0 1 1-3 0 1.5 1.5 0 0 1 3 0m-1 0a.5.5 0 1 0-1 0 .5.5 0 0 0 1 0m-8.01 8.23A2 2 0 0 0 6 16h8a2 2 0 0 0 1.01-.27l-4.66-4.58a.5.5 0 0 0-.7 0z", 20);

    /// <summary><c>image_edit</c></summary>
    public static readonly MenuIcon.Glyph EditImage = new("M11.5 5.5a1 1 0 1 1-2 0 1 1 0 0 1 2 0M2 4.5A2.5 2.5 0 0 1 4.5 2h7A2.5 2.5 0 0 1 14 4.5v1.56a3 3 0 0 0-1-.02V4.5c0-.83-.67-1.5-1.5-1.5h-7C3.67 3 3 3.67 3 4.5v7q0 .35.15.64L6.8 8.5a1.7 1.7 0 0 1 2.4 0l.34.34-.7.71-.35-.34a.7.7 0 0 0-.99 0l-3.65 3.65q.3.15.65.15h1.8l-.25 1H4.5A2.5 2.5 0 0 1 2 11.5zM13.26 7a1.6 1.6 0 0 0-.92.45l-4.3 4.3q-.52.52-.71 1.25l-.01.03-.3 1.21a.6.6 0 0 0 .73.74l1.22-.3q.74-.2 1.29-.73l4.28-4.29a1.56 1.56 0 0 0-1.28-2.65", 16);

    /// <summary><c>image_off</c> (20 px)</summary>
    public static readonly MenuIcon.Glyph RemoveImage = new("M2.85 2.15a.5.5 0 1 0-.7.7l1.4 1.41A3 3 0 0 0 3 6v8a3 3 0 0 0 3 3h8q.99-.01 1.74-.55l1.4 1.4a.5.5 0 0 0 .71-.7zm6.56 7.97a2 2 0 0 0-.46.31l-4.67 4.59A2 2 0 0 1 4 14V6a2 2 0 0 1 .28-1.02zM6 16a2 2 0 0 1-1.01-.27l4.66-4.58c.2-.2.5-.2.7 0l4.66 4.58A2 2 0 0 1 14 16zM16 6v7.88l.9.9A3 3 0 0 0 17 14V6a3 3 0 0 0-3-3H6a3 3 0 0 0-.78.1l.9.9H14a2 2 0 0 1 2 2m-2 1.5a1.5 1.5 0 1 0-3 0 1.5 1.5 0 0 0 3 0m-1 0a.5.5 0 1 1-1 0 .5.5 0 0 1 1 0", 20);

    /// <summary><c>text_header_1</c> (20 px)</summary>
    public static readonly MenuIcon.Glyph ParagraphStyle = new("M16.55 4a.5.5 0 0 1 .45.5v11a.5.5 0 0 1-1 0V6.73a9 9 0 0 1-2.22 2.19.5.5 0 1 1-.56-.84 6.8 6.8 0 0 0 2.83-3.8.5.5 0 0 1 .5-.28M2.5 4c.28 0 .5.22.5.5V9h6V4.5a.5.5 0 1 1 1 0v11a.5.5 0 0 1-1 0V10H3v5.5a.5.5 0 0 1-1 0v-11c0-.28.22-.5.5-.5", 20);

    /// <summary><c>text_paragraph</c></summary>
    public static readonly MenuIcon.Glyph Paragraph = new("M2.5 3a.5.5 0 0 0 0 1h11a.5.5 0 0 0 0-1zm9 11a.5.5 0 0 0 .5-.5V6h1v7.5a.5.5 0 0 0 1 0V6h.5a.5.5 0 0 0 0-1H11a3 3 0 1 0 0 6v2.5c0 .28.22.5.5.5M10 6.27A2 2 0 0 1 11 6v4a2 2 0 0 1-2-2 2 2 0 0 1 1-1.73M7.54 6H2.5a.5.5 0 0 0 0 1h4.63q.14-.53.4-1m-.41 3q.14.53.4 1H2.5a.5.5 0 0 1 0-1z", 16);

    /// <summary><c>text_bullet_list_ltr</c></summary>
    public static readonly MenuIcon.Glyph BulletedList = new("M2 4.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2M2 9a1 1 0 1 0 0-2 1 1 0 0 0 0 2m1 3.5a1 1 0 1 1-2 0 1 1 0 0 1 2 0M5.5 3a.5.5 0 0 0 0 1h9a.5.5 0 0 0 0-1zM5 8c0-.28.22-.5.5-.5h9a.5.5 0 0 1 0 1h-9A.5.5 0 0 1 5 8m.5 4a.5.5 0 0 0 0 1h9a.5.5 0 0 0 0-1z", 16);

    /// <summary><c>text_number_list_ltr</c></summary>
    public static readonly MenuIcon.Glyph NumberedList = new("M3.68 1.01c.2.04.33.21.33.4v3.3c0 .22-.19.4-.42.4a.4.4 0 0 1-.43-.4V2.58q-.27.24-.67.44a.44.44 0 0 1-.57-.19.4.4 0 0 1 .2-.55A2.5 2.5 0 0 0 3.2 1.23c.1-.17.29-.26.48-.22M2.15 7.06a.4.4 0 0 1 0-.59h.01l.11-.1.28-.17c.24-.13.6-.26 1.03-.26h.01c.32 0 .67.09.95.29q.46.31.48.95c0 .45-.2.76-.48.99-.22.17-.5.3-.72.4l-.1.06q-.4.17-.61.39a1 1 0 0 0-.15.22H4.6c.23 0 .42.18.42.4s-.19.42-.42.42H2.46a.4.4 0 0 1-.43-.41q.02-.76.44-1.19c.26-.27.6-.44.87-.57l.12-.06q.34-.15.53-.3.18-.13.18-.35-.01-.21-.14-.3a1 1 0 0 0-.45-.12 1.3 1.3 0 0 0-.82.3.44.44 0 0 1-.6 0m.94 5.88c0-.23.2-.41.43-.41.3 0 .46-.08.54-.15a.3.3 0 0 0 .1-.25c0-.16-.15-.42-.64-.42-.35 0-.53.08-.62.13l-.07.07v-.02.02a.44.44 0 0 1-.57.16.4.4 0 0 1-.19-.55l.01-.02.09-.12q.09-.11.26-.22.35-.26 1.1-.28c.87 0 1.47.56 1.5 1.22q.01.46-.35.84c.24.23.36.54.34.84C5 14.44 4.4 15 3.52 15q-.74-.02-1.1-.28a1 1 0 0 1-.34-.34v-.01h-.01a.4.4 0 0 1 .2-.56c.2-.1.44-.03.55.16l.08.07c.09.05.27.14.62.14.49 0 .64-.27.65-.43a.3.3 0 0 0-.11-.25c-.08-.07-.25-.15-.54-.15a.4.4 0 0 1-.43-.4M7.5 3a.5.5 0 0 0 0 1h6a.5.5 0 0 0 0-1zm0 4a.5.5 0 0 0 0 1h6a.5.5 0 0 0 0-1zm0 4a.5.5 0 0 0 0 1h6a.5.5 0 0 0 0-1z", 16);

    /// <summary><c>text_quote</c></summary>
    public static readonly MenuIcon.Glyph Quote = new("M11 4a1 1 0 1 1 0 2 1 1 0 0 1 0-2m.89 2.8a7.3 7.3 0 0 1-2.24 4.35.5.5 0 0 0 .7.7C12.47 9.73 13 7.6 13 5a2 2 0 1 0-1.11 1.8M5 4a1 1 0 1 1 0 2 1 1 0 0 1 0-2m.89 2.8a7.3 7.3 0 0 1-2.24 4.35.5.5 0 0 0 .7.7C6.47 9.73 7 7.6 7 5a2 2 0 1 0-1.11 1.8", 16);

    /// <summary><c>code_block</c></summary>
    public static readonly MenuIcon.Glyph CodeBlock = new("M4.5 2A2.5 2.5 0 0 0 2 4.5v7A2.5 2.5 0 0 0 4.5 14h7a2.5 2.5 0 0 0 2.5-2.5v-7A2.5 2.5 0 0 0 11.5 2zM3 4.5C3 3.67 3.67 3 4.5 3h7c.83 0 1.5.67 1.5 1.5v7c0 .83-.67 1.5-1.5 1.5h-7A1.5 1.5 0 0 1 3 11.5zm6.85 1.15a.5.5 0 1 0-.7.7L10.79 8 9.15 9.65a.5.5 0 0 0 .7.7l2-2a.5.5 0 0 0 0-.7zm-3 .7a.5.5 0 0 0-.7-.7l-2 2a.5.5 0 0 0 0 .7l2 2a.5.5 0 0 0 .7-.7L5.21 8z", 16);

    /// <summary><c>line_horizontal_1</c></summary>
    public static readonly MenuIcon.Glyph HorizontalRule = new("M2 7.5c0-.28.22-.5.5-.5h11a.5.5 0 0 1 0 1h-11a.5.5 0 0 1-.5-.5", 16);

    /// <summary><c>add</c></summary>
    public static readonly MenuIcon.Glyph Insert = new("M8 2c.28 0 .5.22.5.5v5h5a.5.5 0 0 1 0 1h-5v5a.5.5 0 0 1-1 0v-5h-5a.5.5 0 0 1 0-1h5v-5c0-.28.22-.5.5-.5", 16);

    /// <summary><c>layout_add_above</c></summary>
    public static readonly MenuIcon.Glyph ParagraphAbove = new("M13.5 6c.28 0 .5.22.5.5v5a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 11.5v-5c0-.28.22-.5.5-.5zM3 11.5c0 .83.67 1.5 1.5 1.5h7c.83 0 1.5-.67 1.5-1.5V7H3zM13.5 2a.5.5 0 0 1 0 1h-11a.5.5 0 0 1 0-1z", 16);

    /// <summary><c>layout_add_below</c></summary>
    public static readonly MenuIcon.Glyph ParagraphBelow = new("M13.5 13a.5.5 0 0 1 0 1h-11a.5.5 0 0 1 0-1zm-2-11A2.5 2.5 0 0 1 14 4.5v5a.5.5 0 0 1-.5.5h-11a.5.5 0 0 1-.5-.5v-5A2.5 2.5 0 0 1 4.5 2zm-7 1C3.67 3 3 3.67 3 4.5V9h10V4.5c0-.83-.67-1.5-1.5-1.5z", 16);

    /// <summary><c>table</c></summary>
    public static readonly MenuIcon.Glyph Table = new("M2 4.5A2.5 2.5 0 0 1 4.5 2h7A2.5 2.5 0 0 1 14 4.5v7a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 11.5zM6 13h4v-2H6zm-1-2H3v.5c0 .83.67 1.5 1.5 1.5H5zm1-1h4V6H6zM5 6H3v4h2zm1-1h4V3H6zM5 3h-.5C3.67 3 3 3.67 3 4.5V5h2zm8 3h-2v4h2zm0 5h-2v2h.5c.83 0 1.5-.67 1.5-1.5zm0-6v-.5c0-.83-.67-1.5-1.5-1.5H11v2z", 16);

    /// <summary><c>table_add</c></summary>
    public static readonly MenuIcon.Glyph InsertTable = new("M4.5 2A2.5 2.5 0 0 0 2 4.5v7A2.5 2.5 0 0 0 4.5 14h1.76A5.5 5.5 0 0 1 6 7.34V6h1.34a5.5 5.5 0 0 1 6.66.26V4.5A2.5 2.5 0 0 0 11.5 2zM3 11h2v2h-.5A1.5 1.5 0 0 1 3 11.5zm0-5h2v4H3zm7-1H6V3h4zM4.5 3H5v2H3v-.5C3 3.67 3.67 3 4.5 3M13 4.5V5h-2V3h.5c.83 0 1.5.67 1.5 1.5M10.5 15a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9m0-7c.28 0 .5.22.5.5V10h1.5a.5.5 0 0 1 0 1H11v1.5a.5.5 0 0 1-1 0V11H8.5a.5.5 0 0 1 0-1H10V8.5c0-.28.22-.5.5-.5", 16);

    /// <summary><c>table_stack_above</c></summary>
    public static readonly MenuIcon.Glyph RowAbove = new("M2.5 2a.5.5 0 0 0 0 1h11a.5.5 0 0 0 0-1zm9 12a2.5 2.5 0 0 0 2.5-2.5v-5a.5.5 0 0 0-.5-.5h-11a.5.5 0 0 0-.5.5v5A2.5 2.5 0 0 0 4.5 14zM3 7h2v3H3zm3 0h4v3H6zm5 0h2v3h-2zm-1 6H6v-2h4zm-5 0h-.5A1.5 1.5 0 0 1 3 11.5V11h2zm6 0v-2h2v.5c0 .83-.67 1.5-1.5 1.5z", 16);

    /// <summary><c>table_stack_below</c></summary>
    public static readonly MenuIcon.Glyph RowBelow = new("M13.5 14a.5.5 0 0 0 0-1h-11a.5.5 0 0 0 0 1zm-9-12A2.5 2.5 0 0 0 2 4.5v5c0 .28.22.5.5.5h11a.5.5 0 0 0 .5-.5v-5A2.5 2.5 0 0 0 11.5 2zM13 9h-2V6h2zm-3 0H6V6h4zM5 9H3V6h2zm1-6h4v2H6zm5 0h.5c.83 0 1.5.67 1.5 1.5V5h-2zM5 3v2H3v-.5C3 3.67 3.67 3 4.5 3z", 16);

    /// <summary><c>table_stack_left</c></summary>
    public static readonly MenuIcon.Glyph ColumnLeft = new("M2 13.5a.5.5 0 0 0 1 0v-11a.5.5 0 0 0-1 0zm12-9A2.5 2.5 0 0 0 11.5 2h-5a.5.5 0 0 0-.5.5v11c0 .28.22.5.5.5h5a2.5 2.5 0 0 0 2.5-2.5zM7 13v-2h3v2zm0-3V6h3v4zm0-5V3h3v2zm6 1v4h-2V6zm0 5v.5c0 .83-.67 1.5-1.5 1.5H11v-2zm0-6h-2V3h.5c.83 0 1.5.67 1.5 1.5z", 16);

    /// <summary><c>table_stack_right</c></summary>
    public static readonly MenuIcon.Glyph ColumnRight = new("M14 2.5a.5.5 0 0 0-1 0v11a.5.5 0 0 0 1 0zm-12 9A2.5 2.5 0 0 0 4.5 14h5a.5.5 0 0 0 .5-.5v-11a.5.5 0 0 0-.5-.5h-5A2.5 2.5 0 0 0 2 4.5zM9 3v2H6V3zm0 3v4H6V6zm0 5v2H6v-2zm-6-1V6h2v4zm0-5v-.5C3 3.67 3.67 3 4.5 3H5v2zm0 6h2v2h-.5A1.5 1.5 0 0 1 3 11.5z", 16);

    /// <summary><c>table_delete_row</c></summary>
    public static readonly MenuIcon.Glyph DeleteRow = new("M13 2.5c0 .83-.67 1.5-1.5 1.5H11V2.5a.5.5 0 0 0-1 0V4H6V2.5a.5.5 0 0 0-1 0V4h-.5A1.5 1.5 0 0 1 3 2.5a.5.5 0 0 0-1 0A2.5 2.5 0 0 0 4.5 5h7A2.5 2.5 0 0 0 14 2.5a.5.5 0 0 0-1 0m1 11a2.5 2.5 0 0 0-2.5-2.5h-7A2.5 2.5 0 0 0 2 13.5a.5.5 0 0 0 1 0c0-.83.67-1.5 1.5-1.5H5v1.5a.5.5 0 0 0 1 0V12h4v1.5a.5.5 0 0 0 1 0V12h.5c.83 0 1.5.67 1.5 1.5a.5.5 0 0 0 1 0M9.85 6.15c.2.2.2.5 0 .7L8.71 8l1.14 1.15a.5.5 0 0 1-.7.7L8 8.71 6.85 9.85a.5.5 0 0 1-.7-.7L7.29 8 6.15 6.85a.5.5 0 1 1 .7-.7L8 7.29l1.15-1.14c.2-.2.5-.2.7 0M14.5 8a.5.5 0 0 1-.5.5h-3.38l-.07-.07-.43-.43.44-.44.06-.06H14c.28 0 .5.22.5.5m-9.05.43-.07.07H2a.5.5 0 0 1 0-1h3.38l.06.06.44.44z", 16);

    /// <summary><c>table_delete_column</c></summary>
    public static readonly MenuIcon.Glyph DeleteColumn = new("M8 1.5c.28 0 .5.22.5.5v3.38l-.07.07-.43.43-.44-.44-.06-.06V2c0-.28.22-.5.5-.5m.43 9.05.07.07V14a.5.5 0 0 1-1 0v-3.38l.06-.06.44-.44zM2.5 3C3.33 3 4 3.67 4 4.5V5H2.5a.5.5 0 0 0 0 1H4v4H2.5a.5.5 0 0 0 0 1H4v.5c0 .83-.67 1.5-1.5 1.5a.5.5 0 0 0 0 1A2.5 2.5 0 0 0 5 11.5v-7A2.5 2.5 0 0 0 2.5 2a.5.5 0 0 0 0 1m11-1A2.5 2.5 0 0 0 11 4.5v7a2.5 2.5 0 0 0 2.5 2.5.5.5 0 0 0 0-1 1.5 1.5 0 0 1-1.5-1.5V11h1.5a.5.5 0 0 0 0-1H12V6h1.5a.5.5 0 0 0 0-1H12v-.5c0-.83.67-1.5 1.5-1.5a.5.5 0 0 0 0-1M6.15 6.15c.2-.2.5-.2.7 0L8 7.29l1.15-1.14a.5.5 0 1 1 .7.7L8.71 8l1.14 1.15a.5.5 0 0 1-.7.7L8 8.71 6.85 9.85a.5.5 0 0 1-.7-.7L7.29 8 6.15 6.85a.5.5 0 0 1 0-.7", 16);

    /// <summary><c>text_align_left</c></summary>
    public static readonly MenuIcon.Glyph AlignColumn = new("M1 3.5c0-.28.22-.5.5-.5h9a.5.5 0 0 1 0 1h-9a.5.5 0 0 1-.5-.5m0 4c0-.28.22-.5.5-.5h13a.5.5 0 0 1 0 1h-13a.5.5 0 0 1-.5-.5m0 4c0-.28.22-.5.5-.5h5a.5.5 0 0 1 0 1h-5a.5.5 0 0 1-.5-.5", 16);

    /// <summary><c>table_dismiss</c></summary>
    public static readonly MenuIcon.Glyph DeleteTable = new("M2 4.5A2.5 2.5 0 0 1 4.5 2h7A2.5 2.5 0 0 1 14 4.5v1.76A5.5 5.5 0 0 0 7.34 6H6v1.34A5.5 5.5 0 0 0 6.26 14H4.5A2.5 2.5 0 0 1 2 11.5zM5 11H3v.5c0 .83.67 1.5 1.5 1.5H5zm0-5H3v4h2zm1-1h4V3H6zM5 3h-.5C3.67 3 3 3.67 3 4.5V5h2zm8 2v-.5c0-.83-.67-1.5-1.5-1.5H11v2zm2 5.5a4.5 4.5 0 1 1-9 0 4.5 4.5 0 0 1 9 0m-2.65-1.15a.5.5 0 0 0-.7-.7L10.5 9.79 9.35 8.65a.5.5 0 1 0-.7.7l1.14 1.15-1.14 1.15a.5.5 0 0 0 .7.7l1.15-1.14 1.15 1.14a.5.5 0 0 0 .7-.7l-1.14-1.15z", 16);
}
