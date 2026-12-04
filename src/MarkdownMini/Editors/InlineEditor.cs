using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.Utilities;
using MarkdownMini.Markdown;
using MarkdownMini.Util;

namespace MarkdownMini.Editors;

public enum InlineEditorKind { Paragraph, Heading, TableCell }

public enum EditKind { Typing, Deleting, Format, Structure, Other }

/// <summary>A way to move the end of a selection.</summary>
public enum CaretMove { Left, Right, WordLeft, WordRight, Up, Down, LineStart, LineEnd, DocumentStart, DocumentEnd }

/// <summary>Callbacks from any view in the WYSIWYG editor to the document-level editor that owns it.</summary>
public interface IEditableViewHost
{
    void ViewFocused(IEditableView view);
    void Navigate(IEditableView from, NavDirection direction, double x);

    /// <summary>Whether a selection spans several views (which then show no caret or selection of their own).</summary>
    bool HasRange { get; }

    /// <summary>Extends the selection beyond <paramref name="view"/>. False if there is nothing beyond it.</summary>
    bool ExtendSelection(IEditableView view, CaretMove move);
    void SelectAll(IEditableView view);
}

/// <summary>Callbacks from an <see cref="InlineEditor"/> to the document-level editor that owns it.</summary>
public interface IInlineEditorHost : IEditableViewHost
{
    /// <summary>Applies <paramref name="mutate"/> to the editor's text (and the Markdown source behind it).</summary>
    void EditText(InlineEditor editor, EditKind kind, Action mutate, DirectTextEdit? direct);
    bool Enter(InlineEditor editor);
    bool BackspaceAtStart(InlineEditor editor);
    bool DeleteAtEnd(InlineEditor editor);
    bool Tab(InlineEditor editor, bool shift);
    void AfterSpaceTyped(InlineEditor editor);
    void PasteLines(InlineEditor editor, IReadOnlyList<string> lines);

    /// <summary>Pastes whole blocks, if that is what the clipboard holds.</summary>
    Task<bool> TryPasteBlocksAsync(InlineEditor editor, IClipboard clipboard);
    void EditLink(InlineEditor editor);
    void OpenLink(string url);
}

public enum NavDirection { Up, Down, Left, Right }

/// <summary>The part of a view that a selection spanning several views covers.</summary>
/// <param name="WholeCell">The view is a table cell, which is selected as a whole.</param>
/// <param name="Continues">The selection goes on after this view.</param>
public readonly record struct ViewRange(int From, int To, bool WholeCell, bool Continues);

/// <summary>A view in the WYSIWYG editor that can hold the caret.</summary>
public interface IEditableView
{
    Control Control { get; }
    int Length { get; }
    int CaretOffset { get; }

    /// <summary>Where the view's own selection was started (the caret is at its other end).</summary>
    int AnchorOffset { get; }
    void FocusAt(int offset);
    void FocusFrom(NavDirection direction, double x);
    void ClearSelection();
    void SelectRange(int anchor, int caret);

    /// <summary>Shows the view's part of a selection that spans several views.</summary>
    void ShowRange(ViewRange? range);

    /// <summary>The offset nearest to a point in the view.</summary>
    int OffsetAt(Point point);

    /// <summary>The offset at which the caret enters the view when moving in the given direction.</summary>
    int EntryOffset(NavDirection direction, double x);

    /// <summary>The offset a move leads to, or null if it leads out of the view. Vertical moves aim for <paramref name="x"/>.</summary>
    int? Move(int offset, CaretMove move, double x);
    Rect CaretRectAt(int offset);
}

/// <summary>
/// A small rich-text editor for one run of inline Markdown (a paragraph, heading or table cell).
/// It edits the <see cref="RichText"/> it is given in place.
/// </summary>
public sealed class InlineEditor : Control, IEditableView
{
    private const char ImageGlyph = '▣';

    /// <summary>Space between a table cell's edges and its text.</summary>
    public static readonly Thickness CellPadding = new(10, 5);

    private static (string Plain, RichText Rich)? _internalClipboard;

    private readonly IInlineEditorHost _host;
    private readonly DispatcherTimer _blink;
    private TextLayout? _layout;
    private double _layoutWidth = double.NaN;
    private int _caret;
    private int _anchor;
    private InlineStyle? _pendingStyle;
    private bool _caretVisible = true;
    private bool _selecting;
    private double _preferredX = double.NaN;
    private ViewRange? _range;
    private readonly InlineEditorInputClient _inputClient;

    /// <summary>
    /// Text an input method is composing (an IME, or emoji picked in the Windows emoji panel, which stay
    /// uncommitted until the panel closes). It is shown at the caret, underlined, but isn't part of
    /// <see cref="Text"/>: the input method commits it as ordinary text input. Offsets everywhere else are offsets
    /// into <see cref="Text"/>; <see cref="ToDisplay"/> and <see cref="FromDisplay"/> convert to and from the layout.
    /// </summary>
    private string? _preedit;
    private int _preeditCursor;

    static InlineEditor()
    {
        // Being an input method client is what lets IMEs and the Windows emoji panel insert text here.
        TextInputMethodClientRequestedEvent.AddClassHandler<InlineEditor>((editor, e) => e.Client = editor._inputClient);
    }

    public InlineEditor(IInlineEditorHost host, RichText text, InlineEditorKind kind, int headingLevel = 0)
    {
        _host = host;
        Text = text;
        Kind = kind;
        HeadingLevel = headingLevel;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        _blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        _blink.Tick += (_, _) =>
        {
            _caretVisible = !_caretVisible;
            InvalidateVisual();
        };
        ActualThemeVariantChanged += (_, _) => InvalidateLayout();
        _inputClient = new InlineEditorInputClient(this);
        // Scrolling moves the caret on screen; the IME's candidate window and the emoji panel follow it.
        EffectiveViewportChanged += (_, _) => { if (IsFocused) _inputClient.Changed(); };
        Tapped += (_, _) => _inputClient.RequestInputPane();
    }

    public RichText Text { get; }
    public InlineEditorKind Kind { get; }
    public int HeadingLevel { get; }
    public TextualBlock? Block { get; init; }
    public TableBlock? Table { get; init; }
    public int Row { get; init; }
    public int Column { get; init; }
    public bool IsHeaderCell { get; init; }
    public TextAlignment Alignment { get; init; } = TextAlignment.Left;
    public double MaxLayoutWidth { get; init; } = double.PositiveInfinity;
    public string? Placeholder { get; set; }

    public Control Control => this;
    public int Length => Text.Length;
    public int CaretOffset => _caret;
    public int AnchorOffset => _anchor;
    public int SelectionStart => Math.Min(_caret, _anchor);
    public int SelectionEnd => Math.Max(_caret, _anchor);
    public bool HasSelection => _caret != _anchor;

    /// <summary>Whether the selection spans several views, so this one shows no caret or selection of its own.</summary>
    internal bool InCrossBlockSelection => _host.HasRange;

    private double BaseFontSize => Kind == InlineEditorKind.Heading ? Palette.HeadingSize(HeadingLevel) : Palette.BodySize;
    private bool BaseBold => Kind == InlineEditorKind.Heading || IsHeaderCell;
    private double LineHeight => BaseFontSize * (Kind == InlineEditorKind.Heading ? 1.25 : 1.5);

    // ------------------------------------------------------------------ layout & rendering

    public void InvalidateLayout()
    {
        _layout = null;
        _layoutWidth = double.NaN;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private TextLayout EnsureLayout(double width)
    {
        if (_layout is not null && (width.Equals(_layoutWidth) || (double.IsInfinity(width) && double.IsInfinity(_layoutWidth))))
            return _layout;

        _layout?.Dispose();
        var fg = Kind == InlineEditorKind.Heading && HeadingLevel >= 6 ? Palette.Muted(this) : Palette.Foreground(this);
        var accent = Palette.Accent(this);
        var muted = Palette.Muted(this);
        var codeBg = Palette.CodeBackground(this);
        var size = BaseFontSize;
        var baseTypeface = new Typeface(Palette.BodyFont, FontStyle.Normal, BaseBold ? FontWeight.Bold : FontWeight.Normal);

        TextRunProperties Properties(InlineStyle style, bool underline)
        {
            var weight = style.Bold || BaseBold ? FontWeight.Bold : FontWeight.Normal;
            var fontStyle = style.Italic ? FontStyle.Italic : FontStyle.Normal;
            var family = style.Code || style.Html ? Palette.MonoFont : Palette.BodyFont;
            var runSize = style.Code || style.Html ? size * 0.88 : size;
            IBrush brush = style.Link is not null || style.Image is not null ? accent : style.Html ? muted : fg;
            TextDecorationCollection? decorations = (underline || style.Link is not null, style.Strikethrough) switch
            {
                (true, true) => [.. TextDecorations.Underline, .. TextDecorations.Strikethrough],
                (true, false) => TextDecorations.Underline,
                (false, true) => TextDecorations.Strikethrough,
                _ => null,
            };
            return new GenericTextRunProperties(new Typeface(family, fontStyle, weight), runSize, decorations, brush, style.Code ? codeBg : null);
        }

        var at = PreeditAt;
        var preeditLength = _preedit?.Length ?? 0;
        var overrides = new List<ValueSpan<TextRunProperties>>();
        foreach (var (start, length, style) in Text.Runs())
        {
            if (style == InlineStyle.Plain) continue;
            var props = Properties(style, false);
            var end = start + length;
            // A run the composition sits inside is split around it.
            if (start < at) overrides.Add(new ValueSpan<TextRunProperties>(start, Math.Min(end, at) - start, props));
            if (end > at) overrides.Add(new ValueSpan<TextRunProperties>(Math.Max(start, at) + preeditLength, end - Math.Max(start, at), props));
        }

        var display = Text.Text.Replace(RichText.ObjectChar, ImageGlyph);
        if (_preedit is not null)
        {
            display = display.Insert(at, _preedit);
            overrides.Add(new ValueSpan<TextRunProperties>(at, preeditLength, Properties(TypingStyle(), true)));
            overrides.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        var maxWidth = Math.Min(width, MaxLayoutWidth);
        _layout = new TextLayout(display, baseTypeface, size, fg, Alignment, TextWrapping.Wrap, TextTrimming.None,
            null, FlowDirection.LeftToRight, double.IsFinite(maxWidth) ? Math.Max(1, maxWidth) : double.PositiveInfinity,
            double.PositiveInfinity, LineHeight, 0, 0, null, overrides);
        _layoutWidth = width;
        return _layout;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var layout = EnsureLayout(availableSize.Width);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : layout.WidthIncludingTrailingWhitespace + 2;
        return new Size(width, Math.Max(layout.Height, LineHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureLayout(finalSize.Width);
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        var layout = EnsureLayout(Bounds.Width);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var brush = Palette.Brush(this, "MdSelection");
        if (_range is { WholeCell: true })
            context.FillRectangle(brush, new Rect(Bounds.Size).Inflate(CellPadding));
        else
        {
            var (from, to) = _range is { } range ? (Math.Min(range.From, Text.Length), Math.Min(range.To, Text.Length)) : (SelectionStart, SelectionEnd);
            if (to > from && !(_range is null && _host.HasRange))
                foreach (var rect in layout.HitTestTextRange(ToDisplay(from), ToDisplay(to) - ToDisplay(from)))
                    context.FillRectangle(brush, rect.Width < 4 ? rect.WithWidth(4) : rect);
            // The line break at the end is selected too.
            if (_range is { Continues: true })
                context.FillRectangle(brush, CaretRectAt(Text.Length).WithWidth(BaseFontSize / 3));
        }

        if (Text.IsEmpty && _preedit is null && Placeholder is not null)
        {
            using var ph = new TextLayout(Placeholder, new Typeface(Palette.BodyFont, FontStyle.Italic, BaseBold ? FontWeight.Bold : FontWeight.Normal),
                BaseFontSize, Palette.Muted(this), Alignment, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, null,
                FlowDirection.LeftToRight, Math.Max(1, Bounds.Width), double.PositiveInfinity, LineHeight);
            ph.Draw(context, new Point(0, 0));
        }

        layout.Draw(context, new Point(0, 0));

        if (IsFocused && _caretVisible && !_host.HasRange)
        {
            var caret = CaretRect();
            context.FillRectangle(Palette.Foreground(this), new Rect(Math.Max(0, caret.X - 0.5), caret.Y, 1.5, caret.Height));
        }
    }

    /// <summary>Where the caret is drawn: inside the composition while there is one.</summary>
    internal Rect CaretRect() => _preedit is null ? CaretRectAt(_caret) : DisplayRectAt(PreeditAt + _preeditCursor);

    public Rect CaretRectAt(int offset) => DisplayRectAt(ToDisplay(Math.Min(offset, Text.Length)));

    private Rect DisplayRectAt(int displayOffset)
    {
        var layout = EnsureLayout(Bounds.Width);
        var rect = layout.HitTestTextPosition(displayOffset);
        if (rect.Height <= 0) rect = rect.WithHeight(LineHeight);
        return rect;
    }

    // ------------------------------------------------------------------ input method composition

    /// <summary>Where in <see cref="Text"/> the composition is shown.</summary>
    private int PreeditAt => Math.Min(_caret, Text.Length);

    /// <summary>The layout offset of an offset into <see cref="Text"/>.</summary>
    private int ToDisplay(int offset) => _preedit is not null && offset > PreeditAt ? offset + _preedit.Length : offset;

    /// <summary>The offset into <see cref="Text"/> of a layout offset; a point inside the composition maps to where it is shown.</summary>
    private int FromDisplay(int offset) =>
        _preedit is null || offset <= PreeditAt ? offset : Math.Max(PreeditAt, offset - _preedit.Length);

    /// <summary>Shows (or, given null or "", removes) the text an input method is composing.</summary>
    internal void SetPreedit(string? text, int? cursor)
    {
        text = string.IsNullOrEmpty(text) ? null : text;
        var cursorAt = text is null ? 0 : Math.Clamp(cursor ?? text.Length, 0, text.Length);
        if (text == _preedit && cursorAt == _preeditCursor) return;
        _preedit = text;
        _preeditCursor = cursorAt;
        _caretVisible = true;
        InvalidateLayout();
        _inputClient.CursorMoved();
    }

    // ------------------------------------------------------------------ IEditableView

    public void FocusAt(int offset)
    {
        _caret = _anchor = Math.Clamp(offset, 0, Text.Length);
        _pendingStyle = null;
        _preferredX = double.NaN;
        Focus();
        CaretMoved();
    }

    public void FocusFrom(NavDirection direction, double x)
    {
        FocusAt(EntryOffset(direction, x));
        if (direction is NavDirection.Up or NavDirection.Down) _preferredX = x;
    }

    public int EntryOffset(NavDirection direction, double x)
    {
        if (direction is NavDirection.Left or NavDirection.Right || double.IsNaN(x))
            return direction is NavDirection.Right or NavDirection.Down ? 0 : Text.Length;
        var layout = EnsureLayout(Bounds.Width > 0 ? Bounds.Width : double.PositiveInfinity);
        var lines = layout.TextLines;
        if (lines.Count == 0) return 0;
        var y = direction == NavDirection.Down ? lines[0].Height / 2 : layout.Height - lines[^1].Height / 2;
        return Math.Clamp(FromDisplay(layout.HitTestPoint(new Point(x, y)).TextPosition), 0, Text.Length);
    }

    public int? Move(int offset, CaretMove move, double x)
    {
        switch (move)
        {
            case CaretMove.Left or CaretMove.WordLeft:
                return offset == 0 ? null : move == CaretMove.Left ? PreviousPosition(offset) : PreviousWordBoundary(offset);
            case CaretMove.Right or CaretMove.WordRight:
                return offset == Text.Length ? null : move == CaretMove.Right ? NextPosition(offset) : NextWordBoundary(offset);
            case CaretMove.LineStart:
                return LineStart(offset);
            case CaretMove.LineEnd:
                return LineEnd(offset);
            case CaretMove.Up or CaretMove.Down:
                return AdjacentLine(offset, move == CaretMove.Up ? -1 : 1, x);
            default:
                return move == CaretMove.DocumentStart ? 0 : Text.Length;
        }
    }

    /// <summary>The offset on the line above or below that is nearest to <paramref name="x"/>; null if there is no such line.</summary>
    private int? AdjacentLine(int offset, int direction, double x)
    {
        var layout = EnsureLayout(Bounds.Width);
        var target = layout.GetLineIndexFromCharacterIndex(ToDisplay(offset), false) + direction;
        if (target < 0 || target >= layout.TextLines.Count) return null;
        var caret = CaretRectAt(offset);
        var y = direction < 0 ? caret.Top - 2 : caret.Bottom + 2;
        return Math.Clamp(FromDisplay(layout.HitTestPoint(new Point(x, y)).TextPosition), 0, Text.Length);
    }

    public void ShowRange(ViewRange? range)
    {
        if (_range == range) return;
        _range = range;
        InvalidateVisual();
    }

    public int OffsetAt(Point point) => HitTest(point);

    public void SelectRange(int anchor, int caret) => Select(anchor, caret);

    public void ClearSelection()
    {
        if (!HasSelection) return;
        _anchor = _caret;
        InvalidateVisual();
    }

    public void Select(int start, int end)
    {
        _anchor = Math.Clamp(start, 0, Text.Length);
        _caret = Math.Clamp(end, 0, Text.Length);
        CaretMoved();
    }

    // ------------------------------------------------------------------ focus & caret

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _caretVisible = true;
        _blink.Start();
        _host.ViewFocused(this);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _blink.Stop();
        _selecting = false;
        InvalidateVisual();
    }

    private void CaretMoved(bool keepPreferredX = false)
    {
        if (!keepPreferredX) _preferredX = double.NaN;
        _caretVisible = true;
        if (IsFocused) _blink.Stop();
        if (IsFocused) _blink.Start();
        InvalidateVisual();
        if (Bounds.Width > 0)
        {
            var r = CaretRect();
            this.BringIntoView(r.Inflate(new Thickness(0, 8)));
        }
        if (IsFocused) _inputClient.Changed();
    }

    private void SetCaret(int position, bool extend, bool keepPreferredX = false)
    {
        _caret = Math.Clamp(position, 0, Text.Length);
        if (!extend) _anchor = _caret;
        _pendingStyle = null;
        CaretMoved(keepPreferredX);
    }

    private int HitTest(Point p)
    {
        var layout = EnsureLayout(Bounds.Width);
        return Math.Clamp(FromDisplay(layout.HitTestPoint(p).TextPosition), 0, Text.Length);
    }

    // ------------------------------------------------------------------ editing primitives

    private void Changed()
    {
        _layout = null;
        _layoutWidth = double.NaN;
        InvalidateMeasure();
        CaretMoved();
    }

    /// <summary>
    /// Runs an edit through the host, which applies it to the Markdown source. <paramref name="direct"/>
    /// describes plain text replacements so they can be applied in place.
    /// </summary>
    private void Edit(EditKind kind, Action mutate, DirectTextEdit? direct, int caret, int? anchor = null)
    {
        var pending = _pendingStyle;
        _host.EditText(this, kind, mutate, direct);
        _caret = Math.Clamp(caret, 0, Text.Length);
        _anchor = Math.Clamp(anchor ?? caret, 0, Text.Length);
        Changed();
        _pendingStyle = pending;
    }

    private bool IsCell => Kind == InlineEditorKind.TableCell;

    /// <summary>Style that text typed at the caret should get.</summary>
    public InlineStyle TypingStyle() => _pendingStyle ?? Text.TypingStyleAt(SelectionStart);

    public void InsertText(string s, InlineStyle? style = null)
    {
        if (s.Length == 0) return;
        var st = style ?? TypingStyle();
        int start = SelectionStart, end = SelectionEnd;
        // One typed symbol, even if it takes several UTF-16 units (an emoji), is typing, which undo groups.
        Edit(StringInfo.GetNextTextElementLength(s) == s.Length ? EditKind.Typing : EditKind.Other, () =>
        {
            Text.Delete(start, end - start);
            Text.Insert(start, s, st);
        }, new DirectTextEdit(Text, start, end, s, IsCell), start + s.Length);
    }

    public void InsertRich(RichText rich)
    {
        int start = SelectionStart, end = SelectionEnd;
        _pendingStyle = null;
        Edit(EditKind.Other, () =>
        {
            Text.Delete(start, end - start);
            Text.Insert(start, rich);
        }, null, start + rich.Length);
    }

    public void DeleteSelection()
    {
        if (!HasSelection) return;
        DeleteRange(SelectionStart, SelectionEnd);
    }

    private void DeleteRange(int start, int end)
    {
        if (end <= start) return;
        _pendingStyle = null;
        Edit(EditKind.Deleting, () => Text.Delete(start, end - start), new DirectTextEdit(Text, start, end, "", IsCell), start);
    }

    public bool AllSelected(Func<InlineStyle, bool> predicate) => Text.All(SelectionStart, SelectionEnd - SelectionStart, predicate);

    public void ToggleBold() => ToggleStyle(s => s.Bold, (s, on) => s with { Bold = on });
    public void ToggleItalic() => ToggleStyle(s => s.Italic, (s, on) => s with { Italic = on });
    public void ToggleStrikethrough() => ToggleStyle(s => s.Strikethrough, (s, on) => s with { Strikethrough = on });
    public void ToggleCode() => ToggleStyle(s => s.Code, (s, on) => s with { Code = on });

    private void ToggleStyle(Func<InlineStyle, bool> get, Func<InlineStyle, bool, InlineStyle> set)
    {
        if (!HasSelection)
        {
            var current = TypingStyle();
            _pendingStyle = set(current, !get(current));
            InvalidateVisual();
            return;
        }
        var on = !AllSelected(get);
        int start = SelectionStart, end = SelectionEnd, caret = _caret, anchor = _anchor;
        Edit(EditKind.Format, () => Text.ApplyStyle(start, end - start, s => s.Image is not null || s.Html ? s : set(s, on)), null, caret, anchor);
    }

    /// <summary>The extent of the link around the caret (or selection), if any.</summary>
    public (int Start, int End, LinkTarget Link)? LinkAtCaret()
    {
        int probe;
        if (HasSelection) probe = SelectionStart;
        else if (_caret < Text.Length && Text.StyleAt(_caret).Link is not null) probe = _caret;
        else if (_caret > 0 && Text.StyleAt(_caret - 1).Link is not null) probe = _caret - 1;
        else return null;
        if (probe >= Text.Length) return null;
        var link = Text.StyleAt(probe).Link;
        if (link is null) return null;
        var s = probe;
        while (s > 0 && Text.StyleAt(s - 1).Link == link) s--;
        var e = probe;
        while (e < Text.Length && Text.StyleAt(e).Link == link) e++;
        return (s, e, link);
    }

    public void SetLink(int start, int end, LinkTarget? link)
    {
        Edit(EditKind.Format, () => Text.ApplyStyle(start, end - start, s => s with { Link = link }), null, _caret, _anchor);
    }

    public void ReplaceRange(int start, int end, RichText replacement)
    {
        Edit(EditKind.Other, () =>
        {
            Text.Delete(start, end - start);
            Text.Insert(start, replacement);
        }, null, start + replacement.Length);
    }

    public ImageInfo? ImageAt(int index) => index >= 0 && index < Text.Length ? Text.StyleAt(index).Image : null;

    public void ReplaceImage(int index, ImageInfo? image)
    {
        Edit(EditKind.Other, () =>
        {
            if (image is null) Text.Delete(index, 1);
            else Text.ReplaceStyle(index, Text.StyleAt(index) with { Image = image });
        }, null, index + (image is null ? 0 : 1));
    }

    // ------------------------------------------------------------------ clipboard

    public async Task CopyAsync()
    {
        if (!HasSelection) return;
        var slice = Text.Slice(SelectionStart, SelectionEnd - SelectionStart);
        var plain = slice.ToPlainText();
        _internalClipboard = (plain, slice);
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(plain);
    }

    public async Task CutAsync()
    {
        await CopyAsync();
        DeleteSelection();
    }

    public async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        if (await _host.TryPasteBlocksAsync(this, clipboard)) return;
        var text = await clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text)) return;
        if (CopiedText(text) is { } rich)
        {
            InsertRich(rich);
            return;
        }
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length == 1 || Kind != InlineEditorKind.Paragraph)
            InsertText(string.Join(" ", lines), TypingStyle());
        else
            _host.PasteLines(this, lines);
    }

    /// <summary>The formatted text that was copied from a view, if <paramref name="plain"/> (from the clipboard) is that text.</summary>
    internal static RichText? CopiedText(string plain) => _internalClipboard is { } clip && clip.Plain == plain ? clip.Rich.Clone() : null;

    // ------------------------------------------------------------------ keyboard

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || string.IsNullOrEmpty(e.Text)) return;
        var text = new string(e.Text.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length == 0) return;
        InsertText(text);
        e.Handled = true;
        if (text == " ") _host.AfterSpaceTyped(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var mods = e.KeyModifiers;
        var cmd = (mods & PlatformKeys.Command) != 0;
        var shift = (mods & KeyModifiers.Shift) != 0;
        var word = (mods & PlatformKeys.Word) != 0;
        e.Handled = true;

        switch (e.Key)
        {
            case Key.Left:
                if (HasSelection && !shift) SetCaret(SelectionStart, false);
                else if (_caret == 0 && !shift) _host.Navigate(this, NavDirection.Left, double.NaN);
                else if (_caret == 0) _host.ExtendSelection(this, word ? CaretMove.WordLeft : CaretMove.Left);
                else SetCaret(word ? PreviousWordBoundary(_caret) : PreviousPosition(_caret), shift);
                break;
            case Key.Right:
                if (HasSelection && !shift) SetCaret(SelectionEnd, false);
                else if (_caret == Text.Length && !shift) _host.Navigate(this, NavDirection.Right, double.NaN);
                else if (_caret == Text.Length) _host.ExtendSelection(this, word ? CaretMove.WordRight : CaretMove.Right);
                else SetCaret(word ? NextWordBoundary(_caret) : NextPosition(_caret), shift);
                break;
            case Key.Up:
                MoveVertical(-1, shift);
                break;
            case Key.Down:
                MoveVertical(1, shift);
                break;
            case Key.Home when cmd && shift:
                _host.ExtendSelection(this, CaretMove.DocumentStart);
                break;
            case Key.End when cmd && shift:
                _host.ExtendSelection(this, CaretMove.DocumentEnd);
                break;
            case Key.Home:
                SetCaret(cmd ? 0 : LineStart(_caret), shift);
                break;
            case Key.End:
                SetCaret(cmd ? Text.Length : LineEnd(_caret), shift);
                break;
            case Key.Back:
                if (HasSelection) DeleteSelection();
                else if (_caret == 0) _host.BackspaceAtStart(this);
                else DeleteRange(word ? PreviousWordBoundary(_caret) : BackspaceTarget(_caret), _caret);
                break;
            case Key.Delete:
                if (HasSelection) DeleteSelection();
                else if (_caret == Text.Length) _host.DeleteAtEnd(this);
                else DeleteRange(_caret, word ? NextWordBoundary(_caret) : NextPosition(_caret));
                break;
            case Key.Enter:
                if (shift && Kind == InlineEditorKind.Paragraph)
                    InsertText(RichText.HardBreak.ToString(), TypingStyle() with { Code = false });
                else
                {
                    if (HasSelection) DeleteSelection();
                    _host.Enter(this);
                }
                break;
            case Key.Tab:
                _host.Tab(this, shift);
                break;
            case Key.A when cmd:
                _host.SelectAll(this);
                break;
            case Key.B when cmd:
                ToggleBold();
                break;
            case Key.I when cmd:
                ToggleItalic();
                break;
            case Key.X when cmd && shift:
                ToggleStrikethrough();
                break;
            case Key.OemTilde when cmd:
                ToggleCode();
                break;
            case Key.K when cmd:
                _host.EditLink(this);
                break;
            case Key.C when cmd:
                _ = CopyAsync();
                break;
            case Key.X when cmd:
                _ = CutAsync();
                break;
            case Key.V when cmd:
                _ = PasteAsync();
                break;
            case Key.Insert when shift:
                _ = PasteAsync();
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void MoveVertical(int direction, bool extend)
    {
        var x = double.IsNaN(_preferredX) ? CaretRect().X : _preferredX;
        if (AdjacentLine(_caret, direction, x) is not { } target)
        {
            if (extend) _host.ExtendSelection(this, direction < 0 ? CaretMove.Up : CaretMove.Down);
            else _host.Navigate(this, direction < 0 ? NavDirection.Up : NavDirection.Down, x);
            return;
        }
        SetCaret(target, extend, keepPreferredX: true);
        _preferredX = x;
    }

    private int LineStart(int pos)
    {
        var layout = EnsureLayout(Bounds.Width);
        var line = layout.TextLines[layout.GetLineIndexFromCharacterIndex(ToDisplay(pos), false)];
        return FromDisplay(line.FirstTextSourceIndex);
    }

    private int LineEnd(int pos)
    {
        var layout = EnsureLayout(Bounds.Width);
        var line = layout.TextLines[layout.GetLineIndexFromCharacterIndex(ToDisplay(pos), false)];
        var end = FromDisplay(line.FirstTextSourceIndex + line.Length);
        var lineStart = FromDisplay(line.FirstTextSourceIndex);
        // Stay before the trailing hard break / wrap whitespace.
        while (end > lineStart && end <= Text.Length && end > 0 && (Text[end - 1] == '\n' || (end < Text.Length && Text[end - 1] == ' ')))
            end--;
        return Math.Min(end, Text.Length);
    }

    /// <summary>The start of the user-perceived character (grapheme cluster) before <paramref name="pos"/>, so that an emoji with a skin tone, a flag or an accented letter is stepped over whole.</summary>
    private int PreviousPosition(int pos)
    {
        if (pos <= 0) return 0;
        var text = Text.Text.AsSpan(0, Math.Min(pos, Text.Length));
        var start = 0;
        while (true)
        {
            var next = start + StringInfo.GetNextTextElementLength(text[start..]);
            if (next >= text.Length) return start;
            start = next;
        }
    }

    /// <summary>The end of the grapheme cluster that starts at <paramref name="pos"/>.</summary>
    private int NextPosition(int pos)
    {
        if (pos >= Text.Length) return Text.Length;
        return pos + Math.Max(1, StringInfo.GetNextTextElementLength(Text.Text.AsSpan(pos)));
    }

    /// <summary>
    /// Where Backspace at <paramref name="pos"/> deletes back to. Like browsers, it removes an emoji sequence whole
    /// (a skin tone or a family emoji is one symbol to the user) but other clusters one code point at a time,
    /// so a letter and the accent typed after it can be taken apart again.
    /// </summary>
    private int BackspaceTarget(int pos)
    {
        var start = PreviousPosition(pos);
        foreach (var c in Text.Text.AsSpan(start, pos - start))
            if (char.IsSurrogate(c) || c is '\u200D' or '\uFE0F' or '\u20E3')
                return start;
        return pos >= 2 && char.IsLowSurrogate(Text[pos - 1]) && char.IsHighSurrogate(Text[pos - 2]) ? pos - 2 : pos - 1;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'';

    private int PreviousWordBoundary(int pos)
    {
        var p = pos;
        while (p > 0 && !IsWordChar(Text[p - 1])) p--;
        while (p > 0 && IsWordChar(Text[p - 1])) p--;
        return p;
    }

    private int NextWordBoundary(int pos)
    {
        var p = pos;
        while (p < Text.Length && !IsWordChar(Text[p])) p++;
        while (p < Text.Length && IsWordChar(Text[p])) p++;
        return p;
    }

    private (int Start, int End) WordAt(int pos)
    {
        if (Text.IsEmpty) return (0, 0);
        var p = Math.Min(pos, Text.Length - 1);
        if (!IsWordChar(Text[p]) && p > 0 && IsWordChar(Text[p - 1])) p--;
        if (!IsWordChar(Text[p])) return (p, p + 1);
        var s = p;
        while (s > 0 && IsWordChar(Text[s - 1])) s--;
        var e = p;
        while (e < Text.Length && IsWordChar(Text[e])) e++;
        return (s, e);
    }

    // ------------------------------------------------------------------ mouse

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var pos = HitTest(point.Position);

        if (point.Properties.IsRightButtonPressed)
        {
            if (!HasSelection || pos < SelectionStart || pos > SelectionEnd)
            {
                Focus();
                SetCaret(pos, false);
            }
            else Focus();
            e.Handled = true; // the caret is where it should be; the page would move it (the menu opens on release)
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;
        Focus();
        e.Handled = true;

        var cmd = (e.KeyModifiers & PlatformKeys.Command) != 0;
        if (cmd && pos < Text.Length && Text.StyleAt(pos).Link is { } link)
        {
            _host.OpenLink(link.Url);
            return;
        }

        if (e.ClickCount == 2)
        {
            var (s, end) = WordAt(pos);
            Select(s, end);
            return;
        }
        if (e.ClickCount >= 3)
        {
            Select(0, Text.Length);
            return;
        }

        SetCaret(pos, (e.KeyModifiers & KeyModifiers.Shift) != 0);
        _selecting = true;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_selecting)
        {
            SetCaret(HitTest(p), true);
            return;
        }
        // Tooltip for links and images.
        var layout = EnsureLayout(Bounds.Width);
        var hit = layout.HitTestPoint(p);
        var index = FromDisplay(hit.TextPosition);
        string? tip = null;
        if (hit.IsInside && index < Text.Length)
        {
            var style = Text.StyleAt(index);
            if (style.Image is { } img) tip = $"Image: {img.Alt}\n{img.Url}";
            if (style.Link is { } link) tip = (tip is null ? "" : tip + "\n") + $"{link.Url}\n{PlatformKeys.CommandLabel}+Click to open";
        }
        if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_selecting)
        {
            _selecting = false;
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _selecting = false;
    }
}
