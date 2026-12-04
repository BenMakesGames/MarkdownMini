using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Rendering;

namespace MarkdownMini.Editors;

/// <summary>
/// AvaloniaEdit's input method client with preedit support added. AvaloniaEdit's own client ignores the text an
/// input method is composing, which on Windows makes it invisible (Avalonia hides the IME's composition window;
/// the emoji panel composes every emoji picked until it closes). Everything else goes to AvaloniaEdit's client.
/// </summary>
internal sealed class SourceInputClient(SourceEditor owner) : TextInputMethodClient
{
    private TextInputMethodClient? _inner;

    /// <summary>Wraps <paramref name="inner"/>, the client AvaloniaEdit's text area offered.</summary>
    public void Wrap(TextInputMethodClient inner)
    {
        if (ReferenceEquals(inner, _inner)) return;
        if (_inner is { } old)
        {
            old.TextViewVisualChanged -= OnTextViewVisualChanged;
            old.CursorRectangleChanged -= OnCursorRectangleChanged;
            old.SurroundingTextChanged -= OnSurroundingTextChanged;
            old.SelectionChanged -= OnSelectionChanged;
            old.ResetRequested -= OnResetRequested;
            old.InputPaneActivationRequested -= OnInputPaneActivationRequested;
        }
        _inner = inner;
        inner.TextViewVisualChanged += OnTextViewVisualChanged;
        inner.CursorRectangleChanged += OnCursorRectangleChanged;
        inner.SurroundingTextChanged += OnSurroundingTextChanged;
        inner.SelectionChanged += OnSelectionChanged;
        inner.ResetRequested += OnResetRequested;
        inner.InputPaneActivationRequested += OnInputPaneActivationRequested;
    }

    private void OnTextViewVisualChanged(object? sender, EventArgs e) => RaiseTextViewVisualChanged();
    private void OnCursorRectangleChanged(object? sender, EventArgs e) => RaiseCursorRectangleChanged();
    private void OnSurroundingTextChanged(object? sender, EventArgs e) => RaiseSurroundingTextChanged();
    private void OnSelectionChanged(object? sender, EventArgs e) => RaiseSelectionChanged();
    private void OnResetRequested(object? sender, EventArgs e) => RequestReset();
    private void OnInputPaneActivationRequested(object? sender, EventArgs e) => RaiseInputPaneActivationRequested();

    public override Visual TextViewVisual => _inner?.TextViewVisual ?? owner.TextArea;

    public override bool SupportsPreedit => true;

    public override bool SupportsSurroundingText => _inner?.SupportsSurroundingText ?? false;

    public override string SurroundingText => _inner?.SurroundingText ?? "";

    public override Rect CursorRectangle => _inner?.CursorRectangle ?? default;

    public override TextSelection Selection
    {
        get => _inner?.Selection ?? default;
        set { if (_inner is not null) _inner.Selection = value; }
    }

    public override void SetPreeditText(string? preeditText) => owner.SetPreedit(preeditText, null);

    public override void SetPreeditText(string? preeditText, int? cursorPos) => owner.SetPreedit(preeditText, cursorPos);

    public override void ExecuteContextMenuAction(ContextMenuAction action) => _inner?.ExecuteContextMenuAction(action);
}

/// <summary>
/// Shows the text an input method is composing at the offset where it will be inserted, underlined, with a caret
/// inside it. It takes no room in the document: the input method commits it as ordinary text input.
/// </summary>
internal sealed class PreeditGenerator : VisualLineElementGenerator
{
    public string? Text { get; private set; }
    public int Cursor { get; private set; }
    public int Offset { get; private set; }

    /// <summary>Sets the composition; false if nothing changed.</summary>
    public bool Set(string? text, int cursor, int offset)
    {
        if (text == Text && cursor == Cursor && (text is null || offset == Offset)) return false;
        (Text, Cursor, Offset) = (text, cursor, offset);
        return true;
    }

    public override int GetFirstInterestedOffset(int startOffset) =>
        Text is not null && Offset >= startOffset && Offset <= CurrentContext.Document.TextLength ? Offset : -1;

    public override VisualLineElement? ConstructElement(int offset) =>
        Text is not null && offset == Offset ? new PreeditElement(Text, Cursor) : null;

    private sealed class PreeditElement(string text, int cursor) : VisualLineElement(1, 0)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context)
        {
            var props = TextRunProperties.Clone();
            props.SetTextDecorations(TextDecorations.Underline);
            return new PreeditRun(FormattedTextElement.PrepareText(TextFormatter.Current, text, props), props, cursor);
        }
    }

    private sealed class PreeditRun(TextLine line, TextRunProperties properties, int cursor) : DrawableTextRun
    {
        public override TextRunProperties Properties => properties;
        public override Size Size => new(line.WidthIncludingTrailingWhitespace, line.Height);
        public override double Baseline => line.Baseline;

        public override void Draw(DrawingContext drawingContext, Point origin)
        {
            line.Draw(drawingContext, origin);
            // The text area's own caret is hidden while composing: it would sit before the composition.
            var x = line.GetDistanceFromCharacterHit(new CharacterHit(cursor));
            drawingContext.FillRectangle(properties.ForegroundBrush ?? Brushes.Black, new Rect(origin.X + x - 0.5, origin.Y, 1.5, line.Height));
        }
    }
}
