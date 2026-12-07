using System.Text;

namespace MarkdownMini.Markdown;

/// <summary>One hit: where it is in the Markdown source, and a line of context to show for it.</summary>
/// <param name="SourceStart">Start of the match in the Markdown source.</param>
/// <param name="SourceEnd">End (exclusive) of the match in the Markdown source.</param>
/// <param name="Line">1-based line number of <paramref name="SourceStart"/>.</param>
/// <param name="Context">Text around the match, on one line.</param>
/// <param name="ContextStart">Where the match starts in <paramref name="Context"/>.</param>
/// <param name="ContextLength">The match's length in <paramref name="Context"/>.</param>
public sealed record SearchMatch(int SourceStart, int SourceEnd, int Line, string Context, int ContextStart, int ContextLength);

/// <summary>
/// A Markdown document prepared for searching, either as its raw text or as the text it displays (formatting
/// delimiters, escapes, link targets and the like left out). Building one parses the document, so it is kept and
/// reused while only the query changes. Immutable, so it can be built and searched off the UI thread.
/// </summary>
public sealed class DocumentSearch
{
    /// <summary>Searching stops after this many matches.</summary>
    public const int MaxMatches = 1000;

    private const int ContextBefore = 24;
    private const int ContextAfter = 160;

    private readonly int[] _lineStarts;
    private readonly List<Segment> _segments;

    /// <summary>
    /// A run of searchable text: a paragraph, heading, table cell or code block (or, for a raw search, the whole
    /// document). Matches never span two segments. Starts/Ends give each character's source range, or -1.
    /// </summary>
    private sealed record Segment(string Text, int[]? Starts, int[]? Ends);

    private DocumentSearch(bool ignoreMarkup, int[] lineStarts, List<Segment> segments)
    {
        IgnoreMarkup = ignoreMarkup;
        _lineStarts = lineStarts;
        _segments = segments;
    }

    public bool IgnoreMarkup { get; }

    /// <summary>Prepares <paramref name="source"/> for searching.</summary>
    /// <param name="ignoreMarkup">Search the displayed text rather than the Markdown.</param>
    public static DocumentSearch Build(string source, bool ignoreMarkup, CancellationToken cancel = default)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = source.IndexOf('\n'); i >= 0; i = source.IndexOf('\n', i + 1)) lineStarts.Add(i + 1);
        cancel.ThrowIfCancellationRequested();

        var segments = new List<Segment>();
        if (!ignoreMarkup) segments.Add(new Segment(source, null, null));
        else
        {
            var doc = MarkdownParser.Parse(source);
            cancel.ThrowIfCancellationRequested();
            Collect(source, doc.Blocks, segments, cancel);
        }
        return new DocumentSearch(ignoreMarkup, [.. lineStarts], segments);
    }

    private static void Collect(string source, List<Block> blocks, List<Segment> into, CancellationToken cancel)
    {
        foreach (var block in blocks)
        {
            cancel.ThrowIfCancellationRequested();
            switch (block)
            {
                case TextualBlock t:
                    into.Add(FromRichText(t.Text));
                    break;
                case CodeBlock c:
                    into.Add(FromCode(source, c, c.Code));
                    break;
                case HtmlBlock h:
                    into.Add(FromCode(source, h, h.Html));
                    break;
                case QuoteBlock q:
                    Collect(source, q.Children, into, cancel);
                    break;
                case ListBlock l:
                    foreach (var item in l.Items) Collect(source, item.Children, into, cancel);
                    break;
                case TableBlock table:
                    foreach (var row in table.Rows)
                        foreach (var cell in row) into.Add(FromRichText(cell));
                    break;
            }
        }
    }

    /// <summary>The displayed text: an image is its alt text, and a line break is a space.</summary>
    private static Segment FromRichText(RichText text)
    {
        var sb = new StringBuilder(text.Length);
        var starts = new List<int>(text.Length);
        var ends = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var piece = text.StyleAt(i).Image is { } image ? image.Alt : text[i] == RichText.HardBreak ? " " : text[i].ToString();
            foreach (var c in piece)
            {
                sb.Append(c);
                starts.Add(text.SourceStartAt(i));
                ends.Add(text.SourceEndAt(i));
            }
        }
        return new Segment(sb.ToString(), [.. starts], [.. ends]);
    }

    private static Segment FromCode(string source, Block block, string contents)
    {
        var starts = CodeSourceMap.Starts(source, block, contents);
        var ends = starts.Select(s => s < 0 ? -1 : s + 1).ToArray();
        return new Segment(contents, starts, ends);
    }

    /// <summary>
    /// Every occurrence of <paramref name="query"/>, in document order (at most <see cref="MaxMatches"/>).
    /// Throws <see cref="OperationCanceledException"/> once <paramref name="cancel"/> is cancelled.
    /// </summary>
    public List<SearchMatch> Find(string query, bool ignoreCase, CancellationToken cancel = default)
    {
        var matches = new List<SearchMatch>();
        if (query.Length == 0) return matches;
        if (IgnoreMarkup) query = query.Replace('\n', ' ').Replace('\t', ' ');
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var segment in _segments)
        {
            cancel.ThrowIfCancellationRequested();
            var text = segment.Text;
            for (var at = text.IndexOf(query, comparison); at >= 0; at = text.IndexOf(query, at + query.Length, comparison))
            {
                if (matches.Count % 64 == 0) cancel.ThrowIfCancellationRequested();
                if (Locate(segment, at, query.Length) is not var (start, end)) continue;
                matches.Add(MakeMatch(segment, at, query.Length, start, end));
                if (matches.Count >= MaxMatches) return matches;
            }
        }
        return matches;
    }

    /// <summary>The source range covering the matched characters, or null if none of them has a known position.</summary>
    private static (int Start, int End)? Locate(Segment segment, int at, int length)
    {
        if (segment.Starts is null || segment.Ends is null) return (at, at + length);
        int start = -1, end = -1;
        for (var i = at; i < at + length && start < 0; i++) start = segment.Starts[i];
        for (var i = at + length - 1; i >= at && end < 0; i--) end = segment.Ends[i];
        if (start < 0 || end < 0) return null;
        return (start, Math.Max(start, end));
    }

    private SearchMatch MakeMatch(Segment segment, int at, int length, int sourceStart, int sourceEnd)
    {
        var text = segment.Text;
        // Context: the rest of the line (for a raw search) or the block, trimmed to a window around the match.
        int from = at, to = at + length;
        var lineBound = segment.Starts is null;
        while (from > 0 && at - from < ContextBefore && !(lineBound && text[from - 1] == '\n')) from--;
        while (to < text.Length && to - at < ContextAfter && !(lineBound && text[to] == '\n')) to++;
        // Don't start mid-word unless the match itself does.
        if (from > 0 && from < at && !(lineBound && text[from - 1] == '\n'))
        {
            var space = text.IndexOf(' ', from, at - from);
            if (space >= 0) from = space + 1;
        }

        var startsLine = from == 0 || lineBound && text[from - 1] == '\n';
        var endsLine = to == text.Length || lineBound && text[to] == '\n';
        var before = (startsLine ? "" : "…") + Flatten(text[from..at]).TrimStart();
        var after = Flatten(text[(at + length)..to]).TrimEnd() + (endsLine ? "" : "…");
        var context = before + Flatten(text.Substring(at, length)) + after;
        return new SearchMatch(sourceStart, sourceEnd, LineOf(sourceStart), context, before.Length, length);
    }

    private static string Flatten(string s) => s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

    private int LineOf(int offset)
    {
        var i = Array.BinarySearch(_lineStarts, offset);
        return (i >= 0 ? i : ~i - 1) + 1;
    }
}
