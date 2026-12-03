using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdBlock = Markdig.Syntax.Block;

namespace MarkdownMini.Markdown;

/// <summary>
/// Converts Markdown text into the editable <see cref="MarkdownDocument"/> model. Every block, list item and
/// character records its position in the source, so edits can be applied back to the source surgically.
/// </summary>
public sealed class MarkdownParser
{
    /// <summary>
    /// CommonMark plus pipe tables and <c>~~strikethrough~~</c>; no other extensions are enabled.
    /// </summary>
    public static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .UsePreciseSourceLocation()
        .Build();

    private readonly string _source;

    private MarkdownParser(string source) => _source = source;

    public static MarkdownDocument Parse(string markdown)
    {
        var ast = Markdig.Markdown.Parse(markdown, Pipeline);
        var doc = new MarkdownDocument();
        new MarkdownParser(markdown).ConvertBlocks(ast, doc.Blocks);
        return doc;
    }

    // ------------------------------------------------------------------ spans

    /// <summary>Converts a Markdig span to [start, end) with trailing line breaks trimmed.</summary>
    private (int Start, int End) Range(SourceSpan span)
    {
        if (span.Start < 0 || span.End < span.Start - 1) return (-1, -1);
        var start = Math.Min(span.Start, _source.Length);
        var end = Math.Min(span.End + 1, _source.Length);
        while (end > start && _source[end - 1] is '\n' or '\r') end--;
        return (start, end);
    }

    private T WithSource<T>(T block, MdBlock source) where T : Block
    {
        (block.SourceStart, block.SourceEnd) = Range(source.Span);
        return block;
    }

    // ------------------------------------------------------------------ blocks

    private void ConvertBlocks(ContainerBlock container, List<Block> output)
    {
        foreach (var block in container)
        {
            var converted = ConvertBlock(block);
            if (converted is not null) output.Add(converted);
        }
    }

    private Block? ConvertBlock(MdBlock block)
    {
        switch (block)
        {
            case Markdig.Syntax.HeadingBlock h:
            {
                var text = ConvertInlines(h.Inline);
                var (s, e) = Range(h.Span);
                if (text.ContentStart < 0 && h.IsSetext == false)
                {
                    // Empty ATX heading ("#"): content would go after the hashes.
                    text.ContentStart = text.ContentEnd = e;
                }
                return WithSource(new HeadingBlock(h.Level, text), h);
            }
            case Markdig.Syntax.ParagraphBlock p:
            {
                var text = ConvertInlines(p.Inline);
                (text.ContentStart, text.ContentEnd) = Range(p.Span);
                return WithSource(new ParagraphBlock(text), p);
            }
            case Markdig.Syntax.ThematicBreakBlock:
                return WithSource(new RuleBlock(), block);
            case Markdig.Syntax.HtmlBlock html:
                return WithSource(new HtmlBlock { Html = LinesToString(html.Lines) }, html);
            case FencedCodeBlock fenced:
                return WithSource(new CodeBlock
                {
                    Info = (fenced.Info ?? "") + (string.IsNullOrEmpty(fenced.Arguments) ? "" : " " + fenced.Arguments),
                    Code = LinesToString(fenced.Lines),
                }, fenced);
            case Markdig.Syntax.CodeBlock code:
                return WithSource(new CodeBlock { Code = LinesToString(code.Lines), Fenced = false }, code);
            case Markdig.Syntax.QuoteBlock quote:
            {
                var q = new QuoteBlock();
                ConvertBlocks(quote, q.Children);
                return WithSource(q, quote);
            }
            case Markdig.Syntax.ListBlock list:
            {
                var l = new ListBlock
                {
                    Ordered = list.IsOrdered,
                    Bullet = list.IsOrdered ? '-' : list.BulletType,
                    Delimiter = list.IsOrdered ? list.OrderedDelimiter : '.',
                    Tight = !list.IsLoose,
                    Start = list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? start : 1,
                };
                foreach (var child in list)
                {
                    if (child is not ListItemBlock itemBlock) continue;
                    var item = new ListItem();
                    (item.SourceStart, item.SourceEnd) = Range(itemBlock.Span);
                    ConvertBlocks(itemBlock, item.Children);
                    l.Items.Add(item);
                }
                return WithSource(l, list);
            }
            case Table table:
                return WithSource(ConvertTable(table), table);
            case LinkReferenceDefinitionGroup:
            case LinkReferenceDefinition:
            case BlankLineBlock:
                // Reference definitions are resolved into the links themselves; they stay untouched in the source.
                return null;
            case LeafBlock leaf:
                return WithSource(new ParagraphBlock(new RichText(LinesToString(leaf.Lines))), leaf);
            case ContainerBlock other:
            {
                var children = new List<Block>();
                ConvertBlocks(other, children);
                return children.FirstOrDefault();
            }
            default:
                return null;
        }
    }

    private TableBlock ConvertTable(Table table)
    {
        var t = new TableBlock();
        var columnCount = table.OfType<TableRow>().Select(r => r.Count).DefaultIfEmpty(1).Max();
        for (var c = 0; c < columnCount; c++)
        {
            var def = c < table.ColumnDefinitions.Count ? table.ColumnDefinitions[c] : null;
            t.Aligns.Add(def?.Alignment switch
            {
                TableColumnAlign.Left => TableAlign.Left,
                TableColumnAlign.Center => TableAlign.Center,
                TableColumnAlign.Right => TableAlign.Right,
                _ => TableAlign.None,
            });
        }

        foreach (var rowObj in table)
        {
            if (rowObj is not TableRow row) continue;
            var cells = new List<RichText>();
            foreach (var cellObj in row)
            {
                var text = new RichText();
                if (cellObj is TableCell cell)
                {
                    foreach (var inner in cell)
                    {
                        if (inner is LeafBlock { Inline: not null } leaf)
                        {
                            if (!text.IsEmpty) text.Append(" ", InlineStyle.Plain);
                            text.Append(ConvertInlines(leaf.Inline));
                        }
                    }
                    (text.ContentStart, text.ContentEnd) = Range(cell.Span);
                }
                cells.Add(text);
            }
            while (cells.Count < columnCount) cells.Add(new RichText());
            t.Rows.Add(cells);
        }

        if (t.Rows.Count == 0) t.Rows.Add([.. Enumerable.Range(0, columnCount).Select(_ => new RichText())]);
        LocateRows(t, table.Span);
        return t;
    }

    /// <summary>
    /// Records each row's line. Pipe-table rows are consecutive lines (header, delimiter, body rows), all with the
    /// same container prefix as the header line.
    /// </summary>
    private void LocateRows(TableBlock t, SourceSpan span)
    {
        var (start, _) = Range(span);
        if (start < 0) return;
        var lineStart = start > 0 ? _source.LastIndexOf('\n', start - 1) + 1 : 0;
        var prefixLength = start - lineStart;
        var lines = new List<(int Start, int End)>();
        var pos = lineStart;
        while (lines.Count < t.Rows.Count + 1 && pos <= _source.Length)
        {
            var end = _source.IndexOf('\n', pos);
            if (end < 0) end = _source.Length;
            var contentEnd = end > pos && _source[end - 1] == '\r' ? end - 1 : end;
            lines.Add((Math.Min(pos + prefixLength, contentEnd), contentEnd));
            pos = end + 1;
        }
        if (lines.Count < t.Rows.Count + 1) return;
        t.RowSources.Add(lines[0]);
        t.DelimiterEnd = lines[1].End;
        for (var r = 1; r < t.Rows.Count; r++) t.RowSources.Add(lines[r + 1]);
    }

    private static string LinesToString(Markdig.Helpers.StringLineGroup lines)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines.Lines[i].Slice.ToString());
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ inlines

    private readonly List<int> _breakIndices = [];

    private RichText ConvertInlines(ContainerInline? container)
    {
        var text = new RichText();
        _breakIndices.Clear();
        if (container is not null) AppendInlines(container, InlineStyle.Plain, text);

        // A line break's source form runs from the end of the previous character (covering trailing spaces of a
        // hard break) to the start of the next one (covering the next line's "> " or indentation).
        foreach (var k in _breakIndices)
        {
            if (k >= text.Length) continue;
            var start = text.SourceStartAt(k);
            var end = text.SourceEndAt(k);
            if (k > 0 && text.SourceEndAt(k - 1) >= 0 && text.SourceEndAt(k - 1) <= start) start = text.SourceEndAt(k - 1);
            if (k + 1 < text.Length && text.SourceStartAt(k + 1) >= end) end = text.SourceStartAt(k + 1);
            text.SetSource(k, start, end);
        }

        // Markdig keeps trailing whitespace of paragraphs in some edge cases; normalize it away.
        while (text.Length > 0 && text[text.Length - 1] is ' ' or '\n' && !text.StyleAt(text.Length - 1).Code)
            text.Delete(text.Length - 1, 1);

        if (container is not null && text.Length > 0)
        {
            var first = Enumerable.Range(0, text.Length).Select(text.SourceStartAt).FirstOrDefault(v => v >= 0, -1);
            var last = Enumerable.Range(0, text.Length).Select(text.SourceEndAt).LastOrDefault(v => v >= 0, -1);
            text.ContentStart = first;
            text.ContentEnd = last;
        }
        return text;
    }

    private void AppendInlines(ContainerInline container, InlineStyle style, RichText output)
    {
        // Plain <em>/<i>/<strong>/<b>/<del>/<s> tags are inline HTML; treat them as formatting.
        int boldTags = 0, italicTags = 0, strikeTags = 0;
        foreach (var inline in container)
        {
            if (inline is HtmlInline html && EmphasisTag(html.Tag) is ({ } kind, var isClosing))
            {
                var delta = isClosing ? -1 : 1;
                switch (kind)
                {
                    case 'B': boldTags = Math.Max(0, boldTags + delta); break;
                    case 'I': italicTags = Math.Max(0, italicTags + delta); break;
                    default: strikeTags = Math.Max(0, strikeTags + delta); break;
                }
                continue;
            }
            var effective = style with
            {
                Bold = style.Bold || boldTags > 0,
                Italic = style.Italic || italicTags > 0,
                Strikethrough = style.Strikethrough || strikeTags > 0,
            };
            AppendInline(inline, effective, output);
        }
    }

    /// <summary>'B', 'I' or 'S' for a bare formatting tag, else null.</summary>
    private static (char? Kind, bool Closing) EmphasisTag(string tag) => tag.ToLowerInvariant() switch
    {
        "<strong>" or "<b>" => ('B', false),
        "</strong>" or "</b>" => ('B', true),
        "<em>" or "<i>" => ('I', false),
        "</em>" or "</i>" => ('I', true),
        "<del>" or "<s>" or "<strike>" => ('S', false),
        "</del>" or "</s>" or "</strike>" => ('S', true),
        _ => (null, false),
    };

    private void AppendInline(Inline inline, InlineStyle style, RichText output)
    {
        var (spanStart, spanEnd) = (inline.Span.Start, inline.Span.End + 1);
        switch (inline)
        {
            case LiteralInline literal:
                AppendMapped(output, literal.Content.ToString(), style, spanStart, spanEnd);
                break;
            case EmphasisInline emphasis:
            {
                var s = emphasis.DelimiterChar == '~' ? style with { Strikethrough = true }
                    : emphasis.DelimiterCount >= 2 ? style with { Bold = true } : style with { Italic = true };
                AppendInlines(emphasis, s, output);
                break;
            }
            case CodeInline code:
            {
                var fence = 0;
                while (spanStart + fence < spanEnd && spanStart + fence < _source.Length && _source[spanStart + fence] == '`') fence++;
                AppendMapped(output, code.Content, style with { Code = true }, spanStart + fence, spanEnd - fence);
                break;
            }
            case AutolinkInline auto:
                AppendMapped(output, auto.Url, style with { Link = new LinkTarget(auto.IsEmail ? "mailto:" + auto.Url : auto.Url, null) }, spanStart + 1, spanEnd - 1);
                break;
            case LinkInline { IsImage: true } image:
            {
                var alt = new StringBuilder();
                CollectPlainText(image, alt);
                output.Append(RichText.ObjectChar.ToString(), style with { Image = new ImageInfo(image.Url ?? "", alt.ToString(), NullIfEmpty(image.Title)) });
                output.SetSource(output.Length - 1, spanStart, spanEnd);
                break;
            }
            case LinkInline link:
                AppendInlines(link, style with { Link = new LinkTarget(link.Url ?? "", NullIfEmpty(link.Title)) }, output);
                break;
            case LineBreakInline lineBreak:
                _breakIndices.Add(output.Length);
                output.Append(lineBreak.IsHard ? "\n" : " ", style with { Code = false });
                output.SetSource(output.Length - 1, spanStart, spanEnd);
                break;
            case HtmlEntityInline entity:
            {
                var transcoded = entity.Transcoded.ToString();
                output.Append(transcoded, style);
                for (var k = output.Length - transcoded.Length; k < output.Length; k++) output.SetSource(k, spanStart, spanEnd);
                break;
            }
            case HtmlInline html:
                AppendMapped(output, html.Tag, style with { Html = true }, spanStart, spanEnd);
                break;
            case ContainerInline other:
                AppendInlines(other, style, output);
                break;
        }
    }

    /// <summary>
    /// Appends <paramref name="content"/> and maps each character to its source form within [srcStart, srcEnd),
    /// stepping over backslash escapes and whitespace that the parser trimmed. Unalignable characters get -1.
    /// </summary>
    private void AppendMapped(RichText output, string content, InlineStyle style, int srcStart, int srcEnd)
    {
        var first = output.Length;
        output.Append(content, style);
        if (srcStart < 0) return;
        srcEnd = Math.Min(srcEnd, _source.Length);
        var j = srcStart;
        var k = 0;
        while (k < content.Length && j < srcEnd)
        {
            var c = content[k];
            var s = _source[j];
            if (s == c || (s == '\n' && c == ' '))
            {
                output.SetSource(first + k, j, j + 1);
                j++;
                k++;
            }
            else if (s == '\\' && j + 1 < srcEnd && _source[j + 1] == c)
            {
                output.SetSource(first + k, j, j + 2);
                j += 2;
                k++;
            }
            else if (s is ' ' or '\t' or '\n' or '\r')
                j++;
            else
                break;
        }
    }

    private static void CollectPlainText(ContainerInline container, StringBuilder sb)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline l: sb.Append(l.Content.ToString()); break;
                case CodeInline c: sb.Append(c.Content); break;
                case LineBreakInline: sb.Append(' '); break;
                case HtmlEntityInline e: sb.Append(e.Transcoded.ToString()); break;
                case ContainerInline ci: CollectPlainText(ci, sb); break;
            }
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
