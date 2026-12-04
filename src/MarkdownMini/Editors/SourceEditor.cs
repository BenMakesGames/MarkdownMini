using Avalonia;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MarkdownMini.Editors;

/// <summary>
/// Raw Markdown editing with a light preview: heading lines are larger and bold, emphasis is rendered bold/italic
/// while the delimiters stay visible (muted).
/// </summary>
public sealed class SourceEditor : TextEditor
{
    private readonly MarkdownColorizer _colorizer;
    private readonly SourceInputClient _inputClient;
    private readonly PreeditGenerator _preedit = new();

    protected override Type StyleKeyOverride => typeof(TextEditor);

    public SourceEditor()
    {
        _inputClient = new SourceInputClient(this);
        TextArea.TextView.ElementGenerators.Add(_preedit);
        // The text area offers AvaloniaEdit's client as the request bubbles up through here; offer ours instead.
        AddHandler(TextInputMethodClientRequestedEvent, (_, e) =>
        {
            if (e.Client is { } client && !ReferenceEquals(client, _inputClient))
            {
                _inputClient.Wrap(client);
                e.Client = _inputClient;
            }
        }, RoutingStrategies.Bubble);
        ApplyFont();
        WordWrap = true;
        ShowLineNumbers = false;
        Padding = new Thickness(24, 16);
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.HighlightCurrentLine = false;
        Options.AllowScrollBelowDocument = true;
        _colorizer = new MarkdownColorizer(this);
        TextArea.TextView.LineTransformers.Add(_colorizer);
        Document.TextChanged += (_, _) =>
        {
            // While hidden (WYSIWYG mode) there's no point re-parsing for highlighting on every keystroke.
            if (this.IsAttachedToVisualTree()) Reparse();
            else _stale = true;
        };
        ActualThemeVariantChanged += (_, _) => ApplyTheme();
        AttachedToVisualTree += (_, _) =>
        {
            AppSettings.Changed += OnSettingsChanged;
            ApplyFont();
            ApplyTheme();
            if (_stale) Reparse();
        };
        DetachedFromVisualTree += (_, _) => AppSettings.Changed -= OnSettingsChanged;
    }

    private bool _stale = true;

    private void OnSettingsChanged(object? sender, EventArgs e) => ApplyFont();

    private void ApplyFont()
    {
        if (FontFamily != Palette.SourceFont) FontFamily = Palette.SourceFont;
        if (FontSize != Palette.SourceSize) FontSize = Palette.SourceSize;
    }

    private void ApplyTheme()
    {
        Background = Palette.Brush(this, "MdEditorBackground");
        Foreground = Palette.Foreground(this);
        TextArea.SelectionBrush = Palette.Brush(this, "MdSelection");
        TextArea.SelectionForeground = null;
        TextArea.Caret.CaretBrush = CaretBrush();
        TextArea.TextView.Redraw();
    }

    // While composing, the caret is drawn inside the composition instead (see PreeditGenerator).
    private IBrush CaretBrush() => _preedit.Text is null ? Palette.Foreground(this) : Brushes.Transparent;

    /// <summary>Shows (or, given null or "", removes) the text an input method is composing, at the caret.</summary>
    internal void SetPreedit(string? text, int? cursor)
    {
        text = string.IsNullOrEmpty(text) ? null : text;
        var cursorAt = text is null ? 0 : Math.Clamp(cursor ?? text.Length, 0, text.Length);
        if (!_preedit.Set(text, cursorAt, TextArea.Caret.Offset)) return;
        TextArea.Caret.CaretBrush = CaretBrush();
        TextArea.TextView.Redraw();
    }

    /// <summary>The text an input method is composing, if any (for tests).</summary>
    internal string? Preedit => _preedit.Text;

    public void SetTextPreservingUndo(string text)
    {
        if (Document.Text == text) return;
        Document.Replace(0, Document.TextLength, text);
    }

    private void Reparse()
    {
        _stale = false;
        _colorizer.Update(Document.Text);
        TextArea.TextView.Redraw();
    }

    private sealed class MarkdownColorizer(SourceEditor owner) : DocumentColorizingTransformer
    {
        private readonly List<(int Start, int End, int Level)> _headings = [];
        private readonly List<(int Start, int End, char Kind, int DelimiterLength)> _emphasis = [];

        public void Update(string text)
        {
            _headings.Clear();
            _emphasis.Clear();
            MarkdownDocument ast;
            try
            {
                ast = Markdig.Markdown.Parse(text, Markdown.MarkdownParser.Pipeline);
            }
            catch (Exception)
            {
                return;
            }
            foreach (var block in ast.Descendants())
            {
                if (block is HeadingBlock h)
                    _headings.Add((h.Span.Start, h.Span.End, h.Level));
            }
            foreach (var em in ast.Descendants<EmphasisInline>())
                _emphasis.Add((em.Span.Start, em.Span.End, em.DelimiterChar == '~' ? 'S' : em.DelimiterCount >= 2 ? 'B' : 'I', em.DelimiterCount));
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            int lineStart = line.Offset, lineEnd = line.EndOffset;
            if (lineEnd <= lineStart) return;
            var text = CurrentContext.Document.GetText(lineStart, lineEnd - lineStart);

            foreach (var (start, end, level) in _headings)
            {
                if (end < lineStart || start >= lineEnd) continue;
                var size = Palette.HeadingSize(level) * owner.FontSize / Palette.BodySize;
                ChangeLinePart(lineStart, lineEnd, e =>
                {
                    e.TextRunProperties.SetFontRenderingEmSize(size);
                    e.TextRunProperties.SetTypeface(WithWeight(e.TextRunProperties.Typeface, FontWeight.Bold));
                });
                // Mute the leading #'s of ATX headings.
                var trimmed = text.TrimStart(' ');
                var hashes = trimmed.Length - trimmed.TrimStart('#').Length;
                if (hashes > 0)
                {
                    var hashStart = lineStart + (text.Length - trimmed.Length);
                    ChangeLinePart(hashStart, hashStart + hashes, e => e.TextRunProperties.SetForegroundBrush(Palette.Muted(owner)));
                }
            }

            foreach (var (start, endInclusive, kind, delim) in _emphasis)
            {
                var end = endInclusive + 1;
                if (end <= lineStart || start >= lineEnd) continue;
                if (kind == 'S')
                {
                    // Strike through the content only: struck delimiters are hard to read.
                    var s = Math.Max(start + delim, lineStart);
                    var e2 = Math.Min(end - delim, lineEnd);
                    if (e2 > s) ChangeLinePart(s, e2, e => e.TextRunProperties.SetTextDecorations(TextDecorations.Strikethrough));
                }
                else
                {
                    ChangeLinePart(Math.Max(start, lineStart), Math.Min(end, lineEnd), e =>
                    {
                        var tf = e.TextRunProperties.Typeface;
                        e.TextRunProperties.SetTypeface(kind == 'B' ? WithWeight(tf, FontWeight.Bold) : new Typeface(tf.FontFamily, FontStyle.Italic, tf.Weight));
                    });
                }
                // Delimiters stay visible, just muted.
                if (start >= lineStart && start + delim <= lineEnd)
                    ChangeLinePart(start, start + delim, e => e.TextRunProperties.SetForegroundBrush(Palette.Muted(owner)));
                if (end - delim >= lineStart && end <= lineEnd)
                    ChangeLinePart(end - delim, end, e => e.TextRunProperties.SetForegroundBrush(Palette.Muted(owner)));
            }
        }

        private static Typeface WithWeight(Typeface tf, FontWeight weight) => new(tf.FontFamily, tf.Style, weight);
    }
}
