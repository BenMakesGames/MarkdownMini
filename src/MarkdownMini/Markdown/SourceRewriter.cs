using System.Text;

namespace MarkdownMini.Markdown;

/// <summary>A replacement of <see cref="Length"/> characters at <see cref="Offset"/> in the Markdown source.</summary>
public readonly record struct SourceEdit(int Offset, int Length, string Text);

/// <summary>How aggressively typed characters are backslash-escaped when inserted into the source.</summary>
public enum EscapeLevel { Smart, None, Full }

/// <summary>
/// Turns edits of the document model into edits of the Markdown source that touch as little of it as possible.
/// Callers verify the result by re-parsing (see <see cref="ModelCompare"/>) and fall back to broader rewrites.
/// </summary>
public static class SourceRewriter
{
    public static string Apply(string source, IReadOnlyList<SourceEdit> edits)
    {
        var sb = new StringBuilder(source);
        foreach (var e in edits.OrderByDescending(e => e.Offset))
            sb.Remove(e.Offset, e.Length).Insert(e.Offset, e.Text);
        return sb.ToString();
    }

    public static List<SourceEdit> WholeDocument(string source, MarkdownDocument doc) =>
        [new SourceEdit(0, source.Length, MarkdownWriter.Write(doc))];

    // ================================================================== structural diff

    /// <summary>
    /// Source edits that turn <paramref name="before"/> (which matches <paramref name="source"/>) into
    /// <paramref name="after"/>, rewriting only the smallest changed run of blocks or list items.
    /// </summary>
    public static List<SourceEdit> Diff(string source, MarkdownDocument before, MarkdownDocument after) =>
        TryDiff(source, before, after) ?? WholeDocument(source, after);

    /// <summary>
    /// Like <see cref="Diff"/>, but null when no local edit is possible. With <paramref name="recurse"/> false,
    /// changed top-level blocks are rewritten whole instead of descending into lists, quotes and tables.
    /// </summary>
    public static List<SourceEdit>? TryDiff(string source, MarkdownDocument before, MarkdownDocument after, bool recurse = true) =>
        DiffBlocks(source, before.Blocks, after.Blocks, tight: false, prefix: "", recurse);

    private static List<SourceEdit>? DiffBlocks(string src, List<Block> oldAll, List<Block> newAll, bool tight, string? prefix, bool recurse = true)
    {
        var o = ModelCompare.Real(oldAll);
        var n = ModelCompare.Real(newAll);
        var pre = 0;
        while (pre < o.Count && pre < n.Count && ModelCompare.BlockEqual(o[pre], n[pre])) pre++;
        var suf = 0;
        while (suf < o.Count - pre && suf < n.Count - pre && ModelCompare.BlockEqual(o[^(suf + 1)], n[^(suf + 1)])) suf++;
        var om = o.GetRange(pre, o.Count - pre - suf);
        var nm = n.GetRange(pre, n.Count - pre - suf);
        if (om.Count == 0 && nm.Count == 0) return [];

        if (recurse && om.Count == 1 && nm.Count == 1 && DiffInside(src, om[0], nm[0]) is { } inner) return inner;
        if (prefix is null) return null;

        var previous = pre > 0 ? n[pre - 1] : null;
        if (recurse && om.Count > 1 && om.Count == nm.Count && DiffPairs(src, om, nm, previous, prefix) is { } pairs) return pairs;
        if (om.Count > 0)
        {
            if (!om.All(b => b.HasSource)) return null;
            var start = BlockStart(src, om[0]);
            var end = om[^1].SourceEnd;
            while (end < src.Length && src[end] is ' ' or '\t') end++;
            // Text between the replaced blocks that isn't part of any block (link reference definitions) is kept.
            var kept = new List<string>();
            for (var i = 0; i + 1 < om.Count; i++)
                kept.AddRange(NonBlockLines(src, om[i].SourceEnd, BlockStart(src, om[i + 1])));
            var text = "";
            if (nm.Count > 0) text = MarkdownWriter.WriteSequence(nm, tight, previous);
            else if (pre > 0 && o[pre - 1].HasSource) start = GapStart(src, start, o[pre - 1].SourceEnd);
            else if (suf > 0 && o[^suf].HasSource && NonBlockLines(src, end, BlockStart(src, o[^suf])).Count == 0) end = BlockStart(src, o[^suf]);
            else if (prefix.Length > 0) return null; // the container would become empty: let the caller rewrite it
            else if (kept.Count == 0 && string.IsNullOrWhiteSpace(src[end..])) end = src.Length; // the whole document
            if (kept.Count > 0) text += (text.Length > 0 || start > 0 ? "\n\n" : "") + string.Join("\n", kept);
            return [new SourceEdit(start, end - start, Indent(text, prefix))];
        }

        var body = MarkdownWriter.WriteSequence(nm, tight, previous);
        if (pre > 0 && o[pre - 1].HasSource)
            return [new SourceEdit(o[pre - 1].SourceEnd, 0, Indent(MarkdownWriter.Separator(n[pre - 1], nm[0], tight) + body, prefix))];
        if (suf > 0 && o[pre].HasSource)
            return [new SourceEdit(BlockStart(src, o[pre]), 0, Indent(body + MarkdownWriter.Separator(nm[^1], n[pre + nm.Count], tight), prefix))];
        if (o.Count > 0 || prefix.Length > 0) return null;
        // The document had no blocks (but perhaps link reference definitions).
        return string.IsNullOrWhiteSpace(src) ? [new SourceEdit(0, src.Length, body + "\n")] : [new SourceEdit(0, 0, body + "\n\n")];
    }

    /// <summary>Rewrites only the blocks that differ, when blocks were changed but none were added or removed.</summary>
    private static List<SourceEdit>? DiffPairs(string src, List<Block> o, List<Block> n, Block? previous, string prefix)
    {
        var edits = new List<SourceEdit>();
        for (var i = 0; i < o.Count; i++)
        {
            if (ModelCompare.BlockEqual(o[i], n[i])) continue;
            if (DiffInside(src, o[i], n[i]) is { } inner)
            {
                edits.AddRange(inner);
                continue;
            }
            if (!o[i].HasSource) return null;
            var start = BlockStart(src, o[i]);
            var end = o[i].SourceEnd;
            while (end < src.Length && src[end] is ' ' or '\t') end++;
            edits.Add(new SourceEdit(start, end - start, Indent(MarkdownWriter.WriteBlock(n[i], i > 0 ? n[i - 1] : previous), prefix)));
        }
        return edits;
    }

    private static List<SourceEdit>? DiffInside(string src, Block ob, Block nb)
    {
        switch (ob, nb)
        {
            case (QuoteBlock oq, QuoteBlock nq) when ob.HasSource:
                return DiffBlocks(src, oq.Children, nq.Children, tight: false, ContainerPrefix(src, oq.Children));
            case (ListBlock ol, ListBlock nl) when ob.HasSource && ModelCompare.ListHeaderEqual(ol, nl) && ol.Tight == nl.Tight:
                return DiffItems(src, ol, nl);
            case (TableBlock ot, TableBlock nt) when ob.HasSource && ot.Aligns.SequenceEqual(nt.Aligns) && ot.RowSources.Count == ot.Rows.Count:
                return DiffRows(src, ot, nt);
            default:
                return null;
        }
    }

    private static List<SourceEdit>? DiffItems(string src, ListBlock ol, ListBlock nl)
    {
        var o = ol.Items;
        var n = nl.Items;
        var pre = 0;
        while (pre < o.Count && pre < n.Count && ModelCompare.ItemEqual(o[pre], n[pre])) pre++;
        var suf = 0;
        while (suf < o.Count - pre && suf < n.Count - pre && ModelCompare.ItemEqual(o[^(suf + 1)], n[^(suf + 1)])) suf++;
        var om = o.GetRange(pre, o.Count - pre - suf);
        var nm = n.GetRange(pre, n.Count - pre - suf);
        if (om.Count == 0 && nm.Count == 0) return [];

        if (om.Count == 1 && nm.Count == 1 && ContainerPrefix(src, om[0].Children) is { } itemPrefix
            && DiffBlocks(src, om[0].Children, nm[0].Children, ol.Tight, itemPrefix) is { } inner)
            return inner;

        var listPrefix = TransformedLinePrefix(src, ol.SourceStart);
        if (om.Count > 1 && om.Count == nm.Count)
        {
            // Items were changed but none were added or removed: rewrite only the ones that differ.
            var edits = new List<SourceEdit>();
            for (var i = 0; i < om.Count; i++)
            {
                if (ModelCompare.ItemEqual(om[i], nm[i])) continue;
                if (ContainerPrefix(src, om[i].Children) is { } p && DiffBlocks(src, om[i].Children, nm[i].Children, ol.Tight, p) is { } within)
                    edits.AddRange(within);
                else if (om[i].SourceStart >= 0 && om[i].SourceEnd >= 0)
                    edits.Add(new SourceEdit(om[i].SourceStart, om[i].SourceEnd - om[i].SourceStart,
                        Indent(MarkdownWriter.WriteListItem(nl, nm[i], pre + i), listPrefix)));
                else return null;
            }
            return edits;
        }
        var separator = ol.Tight ? "\n" : "\n\n";
        string Items() => string.Join(separator, nm.Select((item, i) => MarkdownWriter.WriteListItem(nl, item, pre + i)));

        if (om.Count > 0)
        {
            if (om.Any(i => i.SourceStart < 0 || i.SourceEnd < 0)) return null;
            var start = om[0].SourceStart;
            var end = om[^1].SourceEnd;
            var text = "";
            if (nm.Count > 0) text = Items();
            else if (pre > 0 && o[pre - 1].SourceEnd >= 0) start = o[pre - 1].SourceEnd;
            else if (suf > 0 && o[^suf].SourceStart >= 0) end = o[^suf].SourceStart;
            else return null;
            return [new SourceEdit(start, end - start, Indent(text, listPrefix))];
        }
        if (pre > 0 && o[pre - 1].SourceEnd >= 0)
            return [new SourceEdit(o[pre - 1].SourceEnd, 0, Indent(separator + Items(), listPrefix))];
        if (suf > 0 && o[pre].SourceStart >= 0)
            return [new SourceEdit(o[pre].SourceStart, 0, Indent(Items() + separator, listPrefix))];
        return null;
    }

    /// <summary>Rewrites only the changed table rows (unpadded); the header and delimiter rows are left alone.</summary>
    private static List<SourceEdit>? DiffRows(string src, TableBlock ot, TableBlock nt)
    {
        static bool RowEqual(List<RichText> a, List<RichText> b) =>
            a.Count == b.Count && a.Zip(b).All(p => ModelCompare.TextEqual(p.First, p.Second));

        var o = ot.Rows;
        var n = nt.Rows;
        if (o.Count == 0 || n.Count == 0 || !RowEqual(o[0], n[0]) && (o[0].Count != n[0].Count)) return null;
        var pre = 0;
        while (pre < o.Count && pre < n.Count && RowEqual(o[pre], n[pre])) pre++;
        var suf = 0;
        while (suf < o.Count - pre && suf < n.Count - pre && RowEqual(o[^(suf + 1)], n[^(suf + 1)])) suf++;
        if (pre == o.Count && pre == n.Count) return [];
        if (ot.RowSources.Any(r => r.Start < 0) || ot.DelimiterEnd < 0) return null;

        var prefix = TransformedLinePrefix(src, ot.RowSources[0].Start);
        int LineEnd(int row) => row == 0 ? ot.DelimiterEnd : ot.RowSources[row].End;
        var middle = Enumerable.Range(pre, n.Count - pre - suf).Select(r => MarkdownWriter.WriteTableRow(nt, r)).ToList();
        var oldCount = o.Count - pre - suf;

        if (pre == 0)
        {
            // The header row changed: replace just its line.
            if (oldCount < 1 || middle.Count < 1 || middle.Count != oldCount) return null;
        }
        if (oldCount > 0 && middle.Count == oldCount)
        {
            var edits = new List<SourceEdit>();
            for (var i = 0; i < oldCount; i++)
            {
                var (start, end) = ot.RowSources[pre + i];
                edits.Add(new SourceEdit(start, end - start, middle[i]));
            }
            return edits;
        }
        if (pre == 0) return null;
        var from = LineEnd(pre - 1);
        var to = oldCount > 0 ? ot.RowSources[pre + oldCount - 1].End : from;
        var text = string.Concat(middle.Select(m => "\n" + prefix + m));
        return [new SourceEdit(from, to - from, text)];
    }

    private static bool IsGapChar(char c) => c is ' ' or '\t' or '\n' or '\r' or '>';

    /// <summary>Walks back from <paramref name="pos"/> over blank lines and quote markers, but no further than <paramref name="limit"/>.</summary>
    private static int GapStart(string src, int pos, int limit)
    {
        var k = pos;
        while (k > limit && IsGapChar(src[k - 1])) k--;
        return k;
    }

    /// <summary>Lines between blocks that hold something other than blank space and quote markers (e.g. link definitions).</summary>
    private static List<string> NonBlockLines(string src, int from, int to)
    {
        var result = new List<string>();
        if (from < 0 || to <= from) return result;
        foreach (var line in src[from..to].Split('\n'))
        {
            var trimmed = line.TrimStart(' ', '\t', '>').TrimEnd('\r');
            if (trimmed.Length > 0) result.Add(trimmed);
        }
        return result;
    }

    /// <summary>Indented code's span starts after its indentation; everything else starts where its span does.</summary>
    private static int BlockStart(string src, Block b)
    {
        var start = b.SourceStart;
        if (b is CodeBlock { Fenced: false })
            for (var k = 0; k < 4 && start > 0 && src[start - 1] == ' '; k++) start--;
        return start;
    }

    /// <summary>The prefix (quote markers / indentation) that continuation lines of blocks in this container need.</summary>
    private static string? ContainerPrefix(string src, List<Block> children)
    {
        var reference = ModelCompare.Real(children).FirstOrDefault(b => b.HasSource);
        return reference is null ? null : TransformedLinePrefix(src, BlockStart(src, reference));
    }

    /// <summary>
    /// The text between the start of the line and <paramref name="offset"/>, with list markers turned into spaces,
    /// e.g. "> 1. " becomes ">    ".
    /// </summary>
    public static string TransformedLinePrefix(string src, int offset)
    {
        if (offset <= 0) return "";
        var lineStart = src.LastIndexOf('\n', offset - 1) + 1;
        var sb = new StringBuilder();
        for (var i = lineStart; i < offset; i++)
            sb.Append(src[i] is '>' or ' ' or '\t' ? src[i] : ' ');
        return sb.ToString();
    }

    /// <summary>Puts <paramref name="prefix"/> in front of every line but the first (blank lines get it without trailing spaces).</summary>
    private static string Indent(string text, string prefix)
    {
        if (prefix.Length == 0 || !text.Contains('\n')) return text;
        var lines = text.Split('\n');
        var sb = new StringBuilder(lines[0]);
        for (var i = 1; i < lines.Length; i++)
        {
            sb.Append('\n');
            if (lines[i].Length == 0 && i < lines.Length - 1) sb.Append(prefix.TrimEnd());
            else sb.Append(prefix).Append(lines[i]);
        }
        return sb.ToString();
    }

    // ================================================================== direct text edits

    /// <summary>
    /// Candidate source edits for replacing characters [<paramref name="start"/>, <paramref name="end"/>) of
    /// <paramref name="before"/> with <paramref name="inserted"/>, best first. <paramref name="expected"/> is the
    /// text after the edit (used to decide escaping). Candidates must be verified by the caller.
    /// </summary>
    public static List<SourceEdit> TextEditCandidates(string src, RichText before, int start, int end, string inserted,
        RichText expected, bool tableCell)
    {
        var results = new List<SourceEdit>();
        var anchors = new List<(int Offset, int Length, string Lead)>();

        if (end > start)
        {
            var from = int.MaxValue;
            var to = -1;
            for (var k = start; k < end; k++)
            {
                if (before.SourceStartAt(k) < 0) return results;
                from = Math.Min(from, before.SourceStartAt(k));
                to = Math.Max(to, before.SourceEndAt(k));
            }
            anchors.Add((from, to - from, ""));
        }
        else
        {
            var last = start - 1;
            while (last >= 0 && before.SourceEndAt(last) < 0) last--;
            // Characters typed after the last mapped one (e.g. trailing spaces) sit right after it in the source.
            if (last >= 0) anchors.Add((before.SourceEndAt(last) + (start - 1 - last), 0, ""));
            if (start < before.Length && before.SourceStartAt(start) >= 0) anchors.Add((before.SourceStartAt(start), 0, ""));
            if (start == before.Length && before.ContentEnd >= 0) anchors.Add((before.ContentEnd, 0, ""));
            if (start == 0 && before.ContentStart >= 0) anchors.Add((before.ContentStart, 0, ""));
            if (before.IsBlank && before.ContentStart >= 0)
            {
                anchors.Add((before.ContentStart + 1, 0, ""));
                anchors.Add((before.ContentEnd, 0, " "));
            }
        }

        var lineStart = before.ContentStart >= 0 ? before.ContentStart : anchors.Count > 0 ? anchors[0].Offset : 0;
        var prefix = TransformedLinePrefix(src, Math.Min(lineStart, src.Length));
        var code = inserted.Length > 0 && expected.StyleAt(start).Code;
        var levels = code ? [EscapeLevel.None] : new[] { EscapeLevel.Smart, EscapeLevel.None, EscapeLevel.Full };

        foreach (var (offset, length, lead) in anchors.Distinct())
        {
            if (offset < 0 || offset + length > src.Length) continue;
            foreach (var level in levels)
            {
                var text = lead + Escape(inserted, expected, start, level, tableCell, prefix);
                var edit = new SourceEdit(offset, length, text);
                if (!results.Contains(edit)) results.Add(edit);
            }
        }
        return results;
    }

    private const string AsciiPunctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    private static string Escape(string s, RichText expected, int at, EscapeLevel level, bool tableCell, string prefix)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\n')
            {
                sb.Append("\\\n").Append(prefix);
                continue;
            }
            var pos = at + i;
            char? prev = pos > 0 ? expected[pos - 1] : null;
            char? next = pos + 1 < expected.Length ? expected[pos + 1] : null;
            var escape = level switch
            {
                EscapeLevel.Full => AsciiPunctuation.Contains(c),
                EscapeLevel.Smart => c switch
                {
                    '\\' or '`' or '[' or ']' => true,
                    '*' => !IsSpace(prev) || !IsSpace(next),
                    '_' => prev is not { } p || !char.IsLetterOrDigit(p),
                    '<' => !IsSpace(next),
                    '|' => tableCell,
                    '#' or '>' or '-' or '+' or '=' => prev is null or '\n',
                    '~' => prev is null or '\n' or '~' || next == '~',
                    _ => false,
                },
                _ => false,
            };
            if (escape) sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool IsSpace(char? c) => c is null or ' ' or '\t' or '\n';
}
