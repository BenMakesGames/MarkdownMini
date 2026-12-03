using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Markdown;
using MarkdownMini.Util;

namespace MarkdownMini.Editors;

/// <summary>Callbacks from non-text block views (code, rule, image) to the owning editor.</summary>
public interface IBlockViewHost : IEditableViewHost
{
    void EditBlock(EditKind kind, Action mutate);
    void RemoveBlock(Block block, bool focusNext);
    void InsertParagraphAfter(Block block);
    void ReplaceWithParagraph(Block block);
    void EditImage(ParagraphBlock block);
    string? BaseDirectory { get; }
}

/// <summary>An atomic, focusable block (horizontal rule or image) that is selected as a whole.</summary>
public abstract class AtomicBlockView : Border, IEditableView
{
    protected readonly IBlockViewHost Host;

    protected AtomicBlockView(IBlockViewHost host, Block block)
    {
        Host = host;
        Block = block;
        Focusable = true;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(2);
        BorderBrush = Brushes.Transparent;
        CornerRadius = new CornerRadius(4);
        Cursor = new Cursor(StandardCursorType.Arrow);
    }

    public Block Block { get; }
    public Control Control => this;
    public int Length => 0;
    public int CaretOffset => 0;
    public int AnchorOffset => 0;
    public void FocusAt(int offset) => Focus();
    public void FocusFrom(NavDirection direction, double x) => Focus();
    public void ClearSelection() { }
    public void SelectRange(int anchor, int caret) => Focus();
    public void ShowRange(ViewRange? range) => Background = range is null ? Brushes.Transparent : Palette.Brush(this, "MdSelection");
    public int OffsetAt(Point point) => 0;
    public int EntryOffset(NavDirection direction, double x) => 0;
    public int? Move(int offset, CaretMove move, double x) => move is CaretMove.LineStart or CaretMove.LineEnd ? 0 : null;
    public Rect CaretRectAt(int offset) => new(Bounds.Size);

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        BorderBrush = Palette.Brush(this, "MdFocusOutline");
        Host.ViewFocused(this);
        this.BringIntoView();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        BorderBrush = Brushes.Transparent;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        e.Handled = true;
        var shift = e.KeyModifiers == KeyModifiers.Shift;
        switch (e.Key)
        {
            case Key.Up when shift: Host.ExtendSelection(this, CaretMove.Up); break;
            case Key.Down when shift: Host.ExtendSelection(this, CaretMove.Down); break;
            case Key.Left when shift: Host.ExtendSelection(this, CaretMove.Left); break;
            case Key.Right when shift: Host.ExtendSelection(this, CaretMove.Right); break;
            case Key.A when e.KeyModifiers == PlatformKeys.Command: Host.SelectAll(this); break;
            case Key.Up: Host.Navigate(this, NavDirection.Up, double.NaN); break;
            case Key.Down: Host.Navigate(this, NavDirection.Down, double.NaN); break;
            case Key.Left: Host.Navigate(this, NavDirection.Left, double.NaN); break;
            case Key.Right: Host.Navigate(this, NavDirection.Right, double.NaN); break;
            case Key.Back: Host.RemoveBlock(Block, focusNext: false); break;
            case Key.Delete: Host.RemoveBlock(Block, focusNext: true); break;
            case Key.Enter: Host.InsertParagraphAfter(Block); break;
            default: e.Handled = false; break;
        }
    }
}

public sealed class RuleView : AtomicBlockView
{
    public RuleView(IBlockViewHost host, RuleBlock block) : base(host, block)
    {
        Padding = new Thickness(0, 10);
        Margin = new Thickness(0, 4, 0, 12);
        var line = new Border { Height = 2 };
        Child = line;
        void Apply() => line.Background = Palette.Brush(this, "MdQuoteBorder");
        ActualThemeVariantChanged += (_, _) => Apply();
        AttachedToVisualTree += (_, _) => Apply();
    }
}

public sealed class ImageView : AtomicBlockView
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _fallback = new() { TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic };

    public ImageView(IBlockViewHost host, ParagraphBlock block) : base(host, block)
    {
        Margin = new Thickness(-2, 0, 0, 12);
        Padding = new Thickness(2);
        HorizontalAlignment = HorizontalAlignment.Left;
        var info = block.Text.StyleAt(0).Image!;
        _fallback.Text = $"🖼 {(info.Alt.Length > 0 ? info.Alt : info.Url)} (loading…)";
        Child = new Panel { Children = { _image, _fallback } };
        ToolTip.SetTip(this, string.IsNullOrEmpty(info.Title) ? info.Url : $"{info.Title}\n{info.Url}");
        ActualThemeVariantChanged += (_, _) => _fallback.Foreground = Palette.Muted(this);
        AttachedToVisualTree += (_, _) => _fallback.Foreground = Palette.Muted(this);
        _ = LoadAsync(info);
    }

    private async Task LoadAsync(ImageInfo info)
    {
        Bitmap? bmp = await ImageLoader.LoadAsync(info.Url, Host.BaseDirectory);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (bmp is not null)
            {
                _image.Source = bmp;
                _image.MaxWidth = bmp.Size.Width;
                _image.MaxHeight = bmp.Size.Height;
                _fallback.IsVisible = false;
            }
            else
                _fallback.Text = $"🖼 {(info.Alt.Length > 0 ? info.Alt : "image")} — could not load {info.Url}";
        });
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2 && Block is ParagraphBlock p) Host.EditImage(p);
    }
}

/// <summary>Fenced/indented code blocks and raw HTML blocks: plain monospace text editing.</summary>
public sealed class CodeView : Border, IEditableView
{
    private readonly IBlockViewHost _host;
    private readonly TextBox _box;

    public CodeView(IBlockViewHost host, Block block)
    {
        _host = host;
        Block = block;
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12, 8);
        Margin = new Thickness(0, 0, 0, 14);

        _box = new TextBox
        {
            Text = block is CodeBlock c ? c.Code : ((HtmlBlock)block).Html,
            AcceptsReturn = true,
            NewLine = "\n", // the default (Environment.NewLine) is "\r\n" on Windows; the Markdown source uses "\n"
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = Palette.MonoFont,
            FontSize = Palette.BodySize * 0.9,
            IsUndoEnabled = false,
            ContextFlyout = null,
            ClearSelectionOnLostFocus = false, // it may be part of a selection that spans several blocks
        };
        _box.Classes.Add("bare");
        _box.TextChanged += (_, _) =>
        {
            var text = _box.Text ?? "";
            var current = Block is CodeBlock cb ? cb.Code : ((HtmlBlock)Block).Html;
            if (text == current) return;
            _host.EditBlock(EditKind.Typing, () =>
            {
                if (Block is CodeBlock code) code.Code = text;
                else ((HtmlBlock)Block).Html = text;
            });
        };
        _box.GotFocus += (_, _) => _host.ViewFocused(this);
        _box.AddHandler(KeyDownEvent, OnBoxKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(_box);
        Control label;
        if (block is CodeBlock codeBlock)
        {
            var info = new TextBox { Text = codeBlock.Info, PlaceholderText = "language", FontSize = 11, Width = 90, IsUndoEnabled = false, VerticalAlignment = VerticalAlignment.Top, ContextFlyout = null };
            info.Classes.Add("bare");
            info.Classes.Add("info");
            info.TextChanged += (_, _) =>
            {
                var text = (info.Text ?? "").Trim();
                if (text == codeBlock.Info) return;
                _host.EditBlock(EditKind.Typing, () => codeBlock.Info = text);
            };
            label = info;
        }
        else label = new TextBlock { Text = "HTML", FontSize = 11, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 2) };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        Child = grid;

        void Apply()
        {
            Background = Palette.CodeBackground(this);
            _box.Foreground = Palette.Foreground(this);
            _box.SelectionBrush = Palette.Brush(this, "MdSelection");
            _box.SelectionForegroundBrush = _box.Foreground;
            if (label is TextBlock tb) tb.Foreground = Palette.Muted(this);
            else if (label is TextBox t) t.Foreground = Palette.Muted(this);
        }
        ActualThemeVariantChanged += (_, _) => Apply();
        AttachedToVisualTree += (_, _) => Apply();
    }

    public Block Block { get; }
    public Control Control => this;
    public int Length => (_box.Text ?? "").Length;
    public int CaretOffset => _box.SelectionEnd;
    public int AnchorOffset => _box.SelectionStart;
    public TextBox TextBox => _box;

    public void FocusAt(int offset)
    {
        _box.Focus();
        _box.CaretIndex = Math.Clamp(offset, 0, (_box.Text ?? "").Length);
    }

    public void FocusFrom(NavDirection direction, double x) => FocusAt(EntryOffset(direction, double.NaN));

    public void ClearSelection() => _box.ClearSelection();

    public void SelectRange(int anchor, int caret)
    {
        _box.SelectionStart = anchor;
        _box.SelectionEnd = caret;
    }

    public void ShowRange(ViewRange? range)
    {
        if (range is { } r)
        {
            SelectRange(r.From, r.To);
            _box.CaretBrush = Brushes.Transparent;
        }
        else
        {
            ClearSelection();
            _box.ClearValue(TextBox.CaretBrushProperty);
        }
    }

    private TextPresenter? Presenter => _box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();

    public int OffsetAt(Point point) => Presenter is { } presenter && this.TranslatePoint(point, presenter) is { } p
        ? Math.Clamp(presenter.TextLayout.HitTestPoint(p).TextPosition, 0, Length)
        : 0;

    public Rect CaretRectAt(int offset)
    {
        if (Presenter is not { } presenter || presenter.TranslatePoint(default, this) is not { } origin) return new Rect(Bounds.Size);
        return presenter.TextLayout.HitTestTextPosition(Math.Clamp(offset, 0, Length)).Translate(origin);
    }

    public int EntryOffset(NavDirection direction, double x)
    {
        if (direction is NavDirection.Left or NavDirection.Right || double.IsNaN(x))
            return direction is NavDirection.Down or NavDirection.Right ? 0 : Length;
        return OffsetAt(CaretRectAt(direction == NavDirection.Down ? 0 : Length).Center.WithX(x));
    }

    public int? Move(int offset, CaretMove move, double x)
    {
        var text = _box.Text ?? "";
        switch (move)
        {
            case CaretMove.Left or CaretMove.WordLeft:
                if (offset == 0) return null;
                var p = offset - 1;
                if (move == CaretMove.WordLeft)
                    while (p > 0 && !(char.IsLetterOrDigit(text[p]) && !char.IsLetterOrDigit(text[p - 1]))) p--;
                return p;
            case CaretMove.Right or CaretMove.WordRight:
                if (offset == text.Length) return null;
                var n = offset + 1;
                if (move == CaretMove.WordRight)
                    while (n < text.Length && !(char.IsLetterOrDigit(text[n - 1]) && !char.IsLetterOrDigit(text[n]))) n++;
                return n;
            case CaretMove.LineStart:
                return offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
            case CaretMove.LineEnd:
                return text.IndexOf('\n', offset) is var end and >= 0 ? end : text.Length;
            case CaretMove.Up:
                if (!text[..offset].Contains('\n')) return null;
                return OffsetAt(new Point(x, CaretRectAt(offset).Top - 2));
            case CaretMove.Down:
                if (!text[offset..].Contains('\n')) return null;
                return OffsetAt(new Point(x, CaretRectAt(offset).Bottom + 2));
            default:
                return move == CaretMove.DocumentStart ? 0 : text.Length;
        }
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        var text = _box.Text ?? "";
        var caret = _box.CaretIndex;
        var noSel = _box.SelectionStart == _box.SelectionEnd;
        var plain = e.KeyModifiers == KeyModifiers.None;

        if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
        {
            // Extending the selection out of the code block.
            var head = _box.SelectionEnd;
            var word = (e.KeyModifiers & PlatformKeys.Word) != 0;
            var cmd = (e.KeyModifiers & PlatformKeys.Command) != 0;
            CaretMove? move = e.Key switch
            {
                Key.Up when !text[..head].Contains('\n') => CaretMove.Up,
                Key.Down when !text[head..].Contains('\n') => CaretMove.Down,
                Key.Left when head == 0 => word ? CaretMove.WordLeft : CaretMove.Left,
                Key.Right when head == text.Length => word ? CaretMove.WordRight : CaretMove.Right,
                Key.Home when cmd => CaretMove.DocumentStart,
                Key.End when cmd => CaretMove.DocumentEnd,
                _ => null,
            };
            if (move is { } m && _host.ExtendSelection(this, m)) e.Handled = true;
            return;
        }
        if (e.Key == Key.A && e.KeyModifiers == PlatformKeys.Command)
        {
            _host.SelectAll(this);
            e.Handled = true;
            return;
        }
        if (!plain || !noSel) return;
        switch (e.Key)
        {
            case Key.Up when !text[..caret].Contains('\n'):
                _host.Navigate(this, NavDirection.Up, double.NaN);
                e.Handled = true;
                break;
            case Key.Down when !text[caret..].Contains('\n'):
                _host.Navigate(this, NavDirection.Down, double.NaN);
                e.Handled = true;
                break;
            case Key.Left when caret == 0:
                _host.Navigate(this, NavDirection.Left, double.NaN);
                e.Handled = true;
                break;
            case Key.Right when caret == text.Length:
                _host.Navigate(this, NavDirection.Right, double.NaN);
                e.Handled = true;
                break;
            case Key.Back when text.Length == 0:
                _host.ReplaceWithParagraph(Block);
                e.Handled = true;
                break;
        }
    }
}
