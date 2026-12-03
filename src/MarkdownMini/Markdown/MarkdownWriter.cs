using System.Text;
using System.Text.RegularExpressions;

namespace MarkdownMini.Markdown;

/// <summary>Serializes the <see cref="MarkdownDocument"/> model back to CommonMark (plus pipe tables and strikethrough).</summary>
public static partial class MarkdownWriter
{
    private enum InlineContext { Paragraph, Heading, TableCell }

    public static string Write(MarkdownDocument doc)
    {
        var body = WriteBlocks(doc.Blocks, tight: false);
        return body.Length == 0 ? "" : body + "\n";
    }

    private static string WriteBlocks(List<Block> blocks, bool tight) => WriteSequence(blocks, tight, null);

    /// <summary>Writes consecutive sibling blocks; <paramref name="previous"/> is the sibling just before them, if any.</summary>
    public static string WriteSequence(IEnumerable<Block> blocks, bool tight, Block? previous)
    {
        var sb = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block is TextualBlock { IsVirtual: true }) continue;
            if (sb.Length > 0) sb.Append(Separator(previous, block, tight));
            sb.Append(WriteBlock(block, previous));
            previous = block;
        }
        return sb.ToString();
    }

    /// <summary>The text between two sibling blocks.</summary>
    public static string Separator(Block? previous, Block next, bool tight) =>
        tight && previous is TextualBlock && next is ListBlock list && CanInterruptParagraph(list) ? "\n" : "\n\n";

    /// <summary>
    /// CommonMark only lets a list start directly after a paragraph line if its first item has content and, for
    /// ordered lists, it starts at 1. Otherwise a blank line is needed.
    /// </summary>
    private static bool CanInterruptParagraph(ListBlock list) =>
        list.Items.Count > 0 && ModelCompare.Real(list.Items[0].Children).Count > 0
        && ModelCompare.Real(list.Items[0].Children)[0] is not CodeBlock
        && (!list.Ordered || list.Start == 1);

    /// <summary>One table row on a single line, without column padding.</summary>
    public static string WriteTableRow(TableBlock table, int row) =>
        "| " + string.Join(" | ", table.Rows[row].Select(c => WriteInlines(c, InlineContext.TableCell))) + " |";

    /// <summary>One list item (marker included), as the <paramref name="index"/>th item of <paramref name="list"/>.</summary>
    public static string WriteListItem(ListBlock list, ListItem item, int index)
    {
        var bullet = list.Bullet is '-' or '*' or '+' ? list.Bullet : '-';
        var delimiter = list.Delimiter is '.' or ')' ? list.Delimiter : '.';
        var marker = list.Ordered ? $"{list.Start + index}{delimiter} " : $"{bullet} ";
        var content = WriteBlocks(item.Children, list.Tight);
        return content.Length == 0 ? marker.TrimEnd() : Prefix(content, marker, new string(' ', marker.Length), "");
    }

    public static string WriteBlock(Block block, Block? previous) => block switch
    {
        HeadingBlock h => WriteHeading(h),
        ParagraphBlock p => WriteInlines(p.Text, InlineContext.Paragraph),
        RuleBlock => "---",
        CodeBlock c => WriteCode(c),
        HtmlBlock h => h.Html.TrimEnd('\n'),
        QuoteBlock q => Prefix(WriteBlocks(q.Children, tight: false), "> ", "> ", ">"),
        ListBlock l => WriteList(l, previous as ListBlock),
        TableBlock t => WriteTable(t),
        _ => "",
    };

    private static string WriteHeading(HeadingBlock h)
    {
        var content = WriteInlines(h.Text, InlineContext.Heading);
        if (content.EndsWith('#')) content = content[..^1] + "\\#";
        return new string('#', Math.Clamp(h.Level, 1, 6)) + (content.Length > 0 ? " " + content : "");
    }

    private static string WriteCode(CodeBlock c)
    {
        var longestRun = LongestRun(c.Code, '`');
        var useTilde = c.Info.Contains('`');
        var fence = useTilde
            ? new string('~', Math.Max(3, LongestRun(c.Code, '~') + 1))
            : new string('`', Math.Max(3, longestRun + 1));
        var code = c.Code.TrimEnd('\n');
        return fence + c.Info.Trim() + "\n" + (code.Length > 0 ? code + "\n" : "") + fence;
    }

    private static string WriteList(ListBlock list, ListBlock? previousList)
    {
        // Two adjacent lists of the same kind would merge into one; switching the marker keeps them apart.
        var bullet = list.Bullet is '-' or '*' or '+' ? list.Bullet : '-';
        var delimiter = list.Delimiter is '.' or ')' ? list.Delimiter : '.';
        if (previousList is not null && previousList.Ordered == list.Ordered)
        {
            var prevBullet = previousList.Bullet is '-' or '*' or '+' ? previousList.Bullet : '-';
            var prevDelimiter = previousList.Delimiter is '.' or ')' ? previousList.Delimiter : '.';
            if (!list.Ordered && bullet == prevBullet) bullet = bullet == '-' ? '*' : '-';
            if (list.Ordered && delimiter == prevDelimiter) delimiter = delimiter == '.' ? ')' : '.';
        }

        var sb = new StringBuilder();
        for (var i = 0; i < list.Items.Count; i++)
        {
            var marker = list.Ordered ? $"{list.Start + i}{delimiter} " : $"{bullet} ";
            var content = WriteBlocks(list.Items[i].Children, list.Tight);
            if (i > 0) sb.Append(list.Tight ? "\n" : "\n\n");
            sb.Append(content.Length == 0 ? marker.TrimEnd() : Prefix(content, marker, new string(' ', marker.Length), ""));
        }
        return sb.ToString();
    }

    private static string WriteTable(TableBlock t)
    {
        var cols = Math.Max(1, t.ColumnCount);
        var cells = t.Rows.Select(r => Enumerable.Range(0, cols).Select(c => c < r.Count ? WriteInlines(r[c], InlineContext.TableCell) : "").ToList()).ToList();
        var widths = Enumerable.Range(0, cols).Select(c => Math.Max(3, cells.Select(r => r[c].Length).DefaultIfEmpty(0).Max())).ToList();

        string Row(List<string> row) => "| " + string.Join(" | ", row.Select((s, c) => Pad(s, widths[c], c < t.Aligns.Count ? t.Aligns[c] : TableAlign.None))) + " |";

        var sb = new StringBuilder();
        sb.Append(Row(cells.Count > 0 ? cells[0] : [.. Enumerable.Repeat("", cols)]));
        sb.Append('\n');
        sb.Append("| " + string.Join(" | ", widths.Select((w, c) => (c < t.Aligns.Count ? t.Aligns[c] : TableAlign.None) switch
        {
            TableAlign.Left => ":" + new string('-', w - 1),
            TableAlign.Center => ":" + new string('-', w - 2) + ":",
            TableAlign.Right => new string('-', w - 1) + ":",
            _ => new string('-', w),
        })) + " |");
        foreach (var row in cells.Skip(1))
        {
            sb.Append('\n');
            sb.Append(Row(row));
        }
        return sb.ToString();
    }

    private static string Pad(string s, int width, TableAlign align)
    {
        var pad = width - s.Length;
        if (pad <= 0) return s;
        return align switch
        {
            TableAlign.Right => new string(' ', pad) + s,
            TableAlign.Center => new string(' ', pad / 2) + s + new string(' ', pad - pad / 2),
            _ => s + new string(' ', pad),
        };
    }

    private static string Prefix(string text, string first, string rest, string blank)
    {
        var lines = text.Split('\n');
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            if (lines[i].Length == 0 && i > 0) sb.Append(blank);
            else sb.Append(i == 0 ? first : rest).Append(lines[i]);
        }
        return sb.ToString();
    }

    private static int LongestRun(string s, char c)
    {
        int best = 0, cur = 0;
        foreach (var ch in s)
        {
            cur = ch == c ? cur + 1 : 0;
            best = Math.Max(best, cur);
        }
        return best;
    }

    // ---------------------------------------------------------------- inlines

    public static string WriteInlines(RichText text) => WriteInlines(text, InlineContext.Paragraph);

    private static string WriteInlines(RichText text, InlineContext context)
    {
        var i = 0;
        // Leading whitespace would be dropped (or worse, turn the paragraph into an indented code block).
        while (i < text.Length && text[i] is ' ' or '\t' or '\n' && !text.StyleAt(i).Code) i++;
        var end = text.Length;
        while (end > i && text[end - 1] is ' ' or '\t' or '\n' && !text.StyleAt(end - 1).Code) end--;
        if (end <= i) return "";

        // Effective emphasis per character. Whitespace keeps an attribute only when the text on both sides has it;
        // otherwise it sits outside those delimiters (CommonMark rejects delimiters with whitespace on the inner side).
        var bold = new bool[text.Length];
        var italic = new bool[text.Length];
        var strike = new bool[text.Length];
        for (var k = i; k < end; k++)
        {
            var s = text.StyleAt(k);
            if (!s.Code && text[k] is ' ' or '\t' or '\n')
            {
                var p = k - 1;
                while (p >= i && text[p] is ' ' or '\t' or '\n' && !text.StyleAt(p).Code) p--;
                var n = k + 1;
                while (n < end && text[n] is ' ' or '\t' or '\n' && !text.StyleAt(n).Code) n++;
                var ps = text.StyleAt(p);
                var ns = text.StyleAt(n);
                bold[k] = ps.Bold && ns.Bold;
                italic[k] = ps.Italic && ns.Italic;
                strike[k] = ps.Strikethrough && ns.Strikethrough;
            }
            else
            {
                bold[k] = s.Bold;
                italic[k] = s.Italic;
                strike[k] = s.Strikethrough;
            }
        }

        // Some emphasis boundaries (e.g. mid-word after punctuation) can't be expressed with *, _ or ~ delimiters.
        // Try progressively more conservative strategies and keep the first that reads back exactly.
        string? best = null;
        var bestErrors = int.MaxValue;
        foreach (var strategy in (EmphasisStrategy[])[EmphasisStrategy.Alternate, EmphasisStrategy.AsteriskOnly, EmphasisStrategy.Html])
        {
            var writer = new InlineEmitter(text, new Emphasis(bold, italic, strike), context, new StringBuilder(), strategy);
            writer.Emit(i, end, allowLinks: true);
            var candidate = writer.Output.ToString();
            var errors = CountMismatches(text, i, end, candidate);
            if (errors < bestErrors)
            {
                best = candidate;
                bestErrors = errors;
            }
            if (errors == 0) break;
        }
        return best!;
    }

    private enum EmphasisStrategy { Alternate, AsteriskOnly, Html }

    /// <summary>Per-character emphasis to write, by attribute: 'B'old, 'I'talic, 'S'trikethrough.</summary>
    private sealed record Emphasis(bool[] Bold, bool[] Italic, bool[] Strike)
    {
        public static readonly char[] Attributes = ['B', 'I', 'S'];

        public bool[] Of(char attr) => attr switch { 'B' => Bold, 'I' => Italic, _ => Strike };

        public bool Same(int a, int b) => Bold[a] == Bold[b] && Italic[a] == Italic[b] && Strike[a] == Strike[b];
    }

    /// <summary>Parses the written inline Markdown and counts non-whitespace characters whose text or style differ.</summary>
    private static int CountMismatches(RichText expected, int start, int end, string markdown)
    {
        var doc = MarkdownParser.Parse(markdown);
        var actual = doc.Blocks is [ParagraphBlock p] ? p.Text : doc.Blocks is [HeadingBlock h] ? h.Text : null;
        if (actual is null) return int.MaxValue - 1;
        var want = new List<(char, InlineStyle)>();
        for (var k = start; k < end; k++)
            if (!char.IsWhiteSpace(expected[k])) want.Add((expected[k], expected.StyleAt(k) with { Html = false }));
        var got = new List<(char, InlineStyle)>();
        for (var k = 0; k < actual.Length; k++)
            if (!char.IsWhiteSpace(actual[k])) got.Add((actual[k], actual.StyleAt(k) with { Html = false }));
        var errors = Math.Abs(want.Count - got.Count) * 10;
        for (var k = 0; k < Math.Min(want.Count, got.Count); k++)
            if (want[k] != got[k]) errors++;
        return errors;
    }

    /// <summary>Writes a range of rich text, opening and closing emphasis delimiters as properly nested pairs.</summary>
    private sealed class InlineEmitter(RichText text, Emphasis emphasis, InlineContext context, StringBuilder output, EmphasisStrategy strategy)
    {
        private readonly List<(char Attr, string Delimiter)> _open = [];
        private bool _lineStart = true;
        private int _escapeAt = -1;

        public StringBuilder Output => output;

        public void Emit(int start, int end, bool allowLinks)
        {
            var k = start;
            while (k < end)
            {
                var style = text.StyleAt(k);
                if (allowLinks && style.Link is { } link)
                {
                    var j = k + 1;
                    while (j < end && text.StyleAt(j).Link == link) j++;
                    // Emphasis covering the whole link stays outside it; the rest goes inside.
                    var (from, to) = (k, j);
                    bool All(char attr) => Enumerable.Range(from, to - from).All(m => emphasis.Of(attr)[m]);
                    var (allBold, allItalic, allStrike) = (All('B'), All('I'), All('S'));
                    Transition(allBold, allItalic, allStrike, k, end);
                    if (IsAutolink(text, k, j, link))
                        output.Append('<').Append(text.Text[k..j]).Append('>');
                    else
                    {
                        var innerBold = new bool[text.Length];
                        var innerItalic = new bool[text.Length];
                        var innerStrike = new bool[text.Length];
                        for (var m = k; m < j; m++)
                        {
                            innerBold[m] = emphasis.Bold[m] && !allBold;
                            innerItalic[m] = emphasis.Italic[m] && !allItalic;
                            innerStrike[m] = emphasis.Strike[m] && !allStrike;
                        }
                        var inner = new InlineEmitter(text, new Emphasis(innerBold, innerItalic, innerStrike), context, new StringBuilder(), strategy) { _lineStart = false };
                        inner.Emit(k, j, allowLinks: false);
                        inner.CloseAll();
                        output.Append('[').Append(inner.Output).Append("](").Append(Destination(link.Url, link.Title)).Append(')');
                    }
                    _lineStart = false;
                    k = j;
                    continue;
                }

                Transition(emphasis.Bold[k], emphasis.Italic[k], emphasis.Strike[k], k, end);
                k = EmitUnit(k, end);
            }
            CloseAll();
        }

        public void CloseAll()
        {
            for (var o = _open.Count - 1; o >= 0; o--) output.Append(_open[o].Delimiter);
            _open.Clear();
        }

        private bool IsOpen(char attr) => _open.Any(o => o.Attr == attr);

        private void Transition(bool wantBold, bool wantItalic, bool wantStrike, int k, int end)
        {
            bool Want(char attr) => attr switch { 'B' => wantBold, 'I' => wantItalic, _ => wantStrike };
            var reopen = new List<char>();
            void Close(char attr)
            {
                while (_open.Count > 0)
                {
                    var (top, delimiter) = _open[^1];
                    _open.RemoveAt(_open.Count - 1);
                    output.Append(delimiter);
                    if (top == attr) break;
                    reopen.Add(top);
                }
            }

            foreach (var attr in "SIB")
                if (IsOpen(attr) && !Want(attr)) Close(attr);

            var needed = Emphasis.Attributes.Where(a => Want(a) && !IsOpen(a) && !reopen.Contains(a)).ToList();
            needed.AddRange(reopen.Where(Want));
            // Open the attribute that lasts longer first, so it becomes the outer one and crossings are rarer.
            // (On a tie strikethrough goes outermost, then italic, matching how CommonMark reads "***x***".)
            foreach (var attr in needed.Distinct().OrderByDescending(a => RunEnd(a, k, end)).ThenBy(a => a switch { 'S' => 0, 'I' => 1, _ => 2 }).ToList())
            {
                // A delimiter directly after another '*' would merge into one run; switch to '_' there.
                var underscore = strategy == EmphasisStrategy.Alternate && output.Length > 0 && output[^1] == '*';
                var (opener, closer) = (attr, underscore, strategy == EmphasisStrategy.Html) switch
                {
                    ('S', _, true) => ("<del>", "</del>"),
                    ('S', _, _) => ("~~", "~~"),
                    ('B', _, true) => ("<strong>", "</strong>"),
                    (_, _, true) => ("<em>", "</em>"),
                    ('B', false, _) => ("**", "**"),
                    ('B', true, _) => ("__", "__"),
                    (_, false, _) => ("*", "*"),
                    _ => ("_", "_"),
                };
                output.Append(opener);
                _open.Add((attr, closer));
            }
        }

        private int RunEnd(char attr, int k, int end)
        {
            var arr = emphasis.Of(attr);
            var j = k;
            while (j < end && arr[j]) j++;
            return j;
        }

        private int EmitUnit(int k, int end)
        {
            var style = text.StyleAt(k);
            if (style.Image is { } img)
            {
                output.Append("![").Append(EscapeLinkText(img.Alt)).Append("](").Append(Destination(img.Url, img.Title)).Append(')');
                _lineStart = false;
                return k + 1;
            }
            if (style.Code)
            {
                var j = k + 1;
                while (j < end && text.StyleAt(j) == style && emphasis.Same(j, k)) j++;
                output.Append(CodeSpan(text.Text[k..j].Replace('\n', ' ')));
                _lineStart = false;
                return j;
            }
            if (style.Html)
            {
                var j = k + 1;
                while (j < end && text.StyleAt(j) == style) j++;
                output.Append(text.Text[k..j]);
                _lineStart = false;
                return j;
            }
            var c = text[k];
            if (c == '\n')
            {
                if (context == InlineContext.Paragraph)
                {
                    output.Append("\\\n");
                    _lineStart = true;
                }
                else output.Append(' ');
                k++;
                // Leading whitespace on the next line would be dropped by the parser anyway.
                while (_lineStart && k < end && text[k] is ' ' or '\t' && !text.StyleAt(k).Code) k++;
                return k;
            }
            AppendEscaped(output, text, k, end, _lineStart, context, ref _escapeAt);
            _lineStart = false;
            return k + 1;
        }
    }

    private static bool IsAutolink(RichText text, int start, int end, LinkTarget link)
    {
        if (link.Title is not null) return false;
        var s = text.Text[start..end];
        for (var k = start; k < end; k++)
            if (text.StyleAt(k) is { Bold: true } or { Italic: true } or { Strikethrough: true } or { Code: true } or { Image: not null } or { Html: true }) return false;
        if (s.Any(c => char.IsWhiteSpace(c) || c is '<' or '>')) return false;
        if (link.Url == s && AbsoluteUri().IsMatch(s)) return true;
        return link.Url == "mailto:" + s && s.Contains('@');
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*$")]
    private static partial Regex AbsoluteUri();

    private static string Destination(string url, string? title)
    {
        var dest = url.Length == 0 || url.Any(c => char.IsWhiteSpace(c) || c is '<' or '>') || !ParensBalanced(url)
            ? "<" + url.Replace("<", "\\<").Replace(">", "\\>") + ">"
            : url;
        return title is null ? dest : dest + " \"" + title.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static bool ParensBalanced(string s)
    {
        var depth = 0;
        foreach (var c in s)
        {
            if (c == '(') depth++;
            else if (c == ')' && --depth < 0) return false;
        }
        return depth == 0;
    }

    private static void AppendEscaped(StringBuilder sb, RichText text, int k, int end, bool lineStart, InlineContext context, ref int escapeAt)
    {
        var c = text[k];
        var prev = k > 0 ? text[k - 1] : ' ';
        var next = k + 1 < end ? text[k + 1] : ' ';
        switch (c)
        {
            case '\\' or '`' or '*' or '[' or ']' or '<':
                sb.Append('\\').Append(c);
                return;
            case '_':
                // Intraword underscores can't form emphasis: judge by the characters actually written around it
                // (a delimiter or HTML tag may sit between it and its neighbours in the text).
                if (sb.Length > 0 && char.IsLetterOrDigit(sb[^1]) && char.IsLetterOrDigit(next) && text.StyleAt(k + 1) == text.StyleAt(k))
                    sb.Append(c);
                else sb.Append("\\_");
                return;
            case '|' when context == InlineContext.TableCell:
                sb.Append("\\|");
                return;
            case '~' when next == '~' || (sb.Length > 0 && sb[^1] == '~')
                          || (k + 1 < end && text.StyleAt(k + 1).Strikethrough != text.StyleAt(k).Strikethrough)
                          || (k > 0 && text.StyleAt(k - 1).Strikethrough != text.StyleAt(k).Strikethrough):
                // A run of two tildes is a strikethrough delimiter, and so is one next to a "~~" we write.
                sb.Append("\\~");
                return;
            case '&':
                if (EntityLike().IsMatch(text.Text.AsSpan(k, Math.Min(34, end - k)))) sb.Append("\\&");
                else sb.Append(c);
                return;
        }

        if (k == escapeAt)
        {
            sb.Append('\\').Append(c);
            return;
        }

        if (lineStart && context != InlineContext.TableCell)
        {
            if (c is '#' or '>' or '-' or '+' or '=' or '~' || (c == '|' && context == InlineContext.Paragraph))
            {
                sb.Append('\\').Append(c);
                return;
            }
            if (char.IsAsciiDigit(c))
            {
                // "1. foo" at the start of a line would become a list item: escape the delimiter.
                var j = k;
                while (j < end && j - k < 10 && char.IsAsciiDigit(text[j])) j++;
                if (j < end && text[j] is '.' or ')' && (j + 1 >= end || text[j + 1] is ' ' or '\t' or '\n'))
                    escapeAt = j;
            }
        }

        sb.Append(c);
    }

    [GeneratedRegex(@"^&(#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});")]
    private static partial Regex EntityLike();

    private static string EscapeLinkText(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (c is '\\' or '[' or ']' or '`' or '*' or '_' or '<') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string CodeSpan(string content)
    {
        var n = 1;
        while (ContainsRunOfExactly(content, '`', n)) n++;
        var fence = new string('`', n);
        var pad = content.Length > 0 && (content[0] == '`' || content[^1] == '`' || (content[0] == ' ' && content[^1] == ' ' && content.Any(ch => ch != ' ')));
        return pad ? fence + " " + content + " " + fence : fence + content + fence;
    }

    private static bool ContainsRunOfExactly(string s, char c, int n)
    {
        var i = 0;
        while (i < s.Length)
        {
            if (s[i] != c) { i++; continue; }
            var j = i;
            while (j < s.Length && s[j] == c) j++;
            if (j - i == n) return true;
            i = j;
        }
        return false;
    }
}
