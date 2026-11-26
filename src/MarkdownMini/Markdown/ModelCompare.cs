namespace MarkdownMini.Markdown;

/// <summary>
/// Structural comparison of document models, used to verify that an edit to the Markdown source produces exactly
/// the document the editor intended, and to copy source positions from a fresh parse into the live model.
/// </summary>
/// <remarks>
/// Differences Markdown cannot represent are ignored: virtual (blank) paragraphs, leading/trailing whitespace of
/// a run of text, bullet characters and list tightness (which Markdown can't always express; see
/// <see cref="SameTightness(Block, Block)"/>).
/// </remarks>
public static class ModelCompare
{
    public static List<Block> Real(IEnumerable<Block> blocks) => [.. blocks.Where(b => b is not TextualBlock { IsVirtual: true })];

    public static bool Equal(MarkdownDocument a, MarkdownDocument b) => SequenceEqual(a.Blocks, b.Blocks);

    public static bool SequenceEqual(IEnumerable<Block> a, IEnumerable<Block> b)
    {
        var x = Real(a);
        var y = Real(b);
        if (x.Count != y.Count) return false;
        for (var i = 0; i < x.Count; i++)
            if (!BlockEqual(x[i], y[i])) return false;
        return true;
    }

    /// <summary>Whether every list agrees on tightness, for blocks already known to be <see cref="BlockEqual"/>.</summary>
    public static bool SameTightness(Block a, Block b) => (a, b) switch
    {
        (ListBlock l, ListBlock m) => l.Tight == m.Tight && l.Items.Zip(m.Items).All(p => SameTightness(p.First.Children, p.Second.Children)),
        (QuoteBlock q, QuoteBlock r) => SameTightness(q.Children, r.Children),
        _ => true,
    };

    public static bool SameTightness(IEnumerable<Block> a, IEnumerable<Block> b) => Real(a).Zip(Real(b)).All(p => SameTightness(p.First, p.Second));

    public static bool BlockEqual(Block a, Block b) => (a, b) switch
    {
        (ParagraphBlock p, ParagraphBlock q) => TextEqual(p.Text, q.Text),
        (HeadingBlock h, HeadingBlock g) => h.Level == g.Level && TextEqual(h.Text, g.Text),
        (CodeBlock c, CodeBlock d) => c.Info.Trim() == d.Info.Trim() && c.Code.TrimEnd('\n') == d.Code.TrimEnd('\n'),
        (HtmlBlock h, HtmlBlock g) => h.Html.TrimEnd('\n') == g.Html.TrimEnd('\n'),
        (RuleBlock, RuleBlock) => true,
        (QuoteBlock q, QuoteBlock r) => SequenceEqual(q.Children, r.Children),
        (ListBlock l, ListBlock m) => ListHeaderEqual(l, m) && l.Items.Count == m.Items.Count
            && l.Items.Zip(m.Items).All(p => ItemEqual(p.First, p.Second)),
        (TableBlock t, TableBlock u) => t.Aligns.SequenceEqual(u.Aligns) && t.Rows.Count == u.Rows.Count
            && t.Rows.Zip(u.Rows).All(r => r.First.Count == r.Second.Count && r.First.Zip(r.Second).All(c => TextEqual(c.First, c.Second))),
        _ => false,
    };

    public static bool ListHeaderEqual(ListBlock l, ListBlock m) => l.Ordered == m.Ordered && (!l.Ordered || l.Start == m.Start);

    public static bool ItemEqual(ListItem a, ListItem b) => SequenceEqual(a.Children, b.Children);

    /// <summary>
    /// Compares text and formatting. Whitespace is compared loosely, the way it renders: runs of spaces collapse,
    /// whitespace at the edges or next to a hard line break is ignored, and its formatting doesn't matter.
    /// </summary>
    public static bool TextEqual(RichText a, RichText b) => Normalize(a).SequenceEqual(Normalize(b));

    private static List<(char Char, InlineStyle? Style)> Normalize(RichText t)
    {
        var result = new List<(char, InlineStyle?)>();
        var pendingSpace = false;
        for (var i = 0; i < t.Length; i++)
        {
            var c = t[i];
            var style = t.StyleAt(i);
            if (!style.Code && c is ' ' or '\t')
            {
                pendingSpace = true;
                continue;
            }
            if (c == '\n' && !style.Code)
            {
                pendingSpace = false;
                result.Add(('\n', null));
                continue;
            }
            if (pendingSpace && result.Count > 0 && result[^1].Item1 != '\n') result.Add((' ', null));
            pendingSpace = false;
            result.Add((c, style));
        }
        while (result.Count > 0 && result[^1].Item1 == '\n') result.RemoveAt(result.Count - 1);
        while (result.Count > 0 && result[0].Item1 == '\n') result.RemoveAt(0);
        return result;
    }

    /// <summary>Copies source positions (and source-only details like bullets) from <paramref name="parsed"/>, which must be <see cref="Equal"/>.</summary>
    public static void Adopt(MarkdownDocument model, MarkdownDocument parsed) => AdoptSequence(model.Blocks, parsed.Blocks);

    private static void AdoptSequence(List<Block> model, List<Block> parsed)
    {
        foreach (var b in model)
        {
            if (b is not TextualBlock { IsVirtual: true } v) continue;
            // A blank paragraph has no source; forget where its text used to be.
            v.SourceStart = v.SourceEnd = -1;
            v.Text.AdoptSourceFrom(new RichText());
            v.Text.ContentStart = v.Text.ContentEnd = -1;
        }
        var x = Real(model);
        var y = Real(parsed);
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++) AdoptBlock(x[i], y[i]);
    }

    /// <summary>Moves every source position in <paramref name="block"/> by <paramref name="delta"/>.</summary>
    public static void Shift(Block block, int delta)
    {
        if (block.SourceStart >= 0) block.SourceStart += delta;
        if (block.SourceEnd >= 0) block.SourceEnd += delta;
        switch (block)
        {
            case TextualBlock t:
                t.Text.ShiftSource(delta);
                break;
            case QuoteBlock q:
                foreach (var c in q.Children) Shift(c, delta);
                break;
            case ListBlock l:
                foreach (var item in l.Items)
                {
                    if (item.SourceStart >= 0) item.SourceStart += delta;
                    if (item.SourceEnd >= 0) item.SourceEnd += delta;
                    foreach (var c in item.Children) Shift(c, delta);
                }
                break;
            case TableBlock tb:
                for (var r = 0; r < tb.RowSources.Count; r++)
                    tb.RowSources[r] = (tb.RowSources[r].Start + delta, tb.RowSources[r].End + delta);
                if (tb.DelimiterEnd >= 0) tb.DelimiterEnd += delta;
                foreach (var cell in tb.Rows.SelectMany(r => r)) cell.ShiftSource(delta);
                break;
        }
    }

    internal static void AdoptBlock(Block m, Block p)
    {
        m.SourceStart = p.SourceStart;
        m.SourceEnd = p.SourceEnd;
        switch (m, p)
        {
            case (TextualBlock t, TextualBlock u):
                t.Text.AdoptSourceFrom(u.Text);
                break;
            case (CodeBlock c, CodeBlock d):
                c.Fenced = d.Fenced;
                break;
            case (QuoteBlock q, QuoteBlock r):
                AdoptSequence(q.Children, r.Children);
                break;
            case (ListBlock l, ListBlock k):
                l.Bullet = k.Bullet;
                l.Delimiter = k.Delimiter;
                // Tightness is not adopted: Markdown sometimes forces a blank line (an empty first item can't
                // interrupt a paragraph), and adopting it would leave the list loose after the item is filled.
                for (var i = 0; i < Math.Min(l.Items.Count, k.Items.Count); i++)
                {
                    l.Items[i].SourceStart = k.Items[i].SourceStart;
                    l.Items[i].SourceEnd = k.Items[i].SourceEnd;
                    AdoptSequence(l.Items[i].Children, k.Items[i].Children);
                }
                break;
            case (TableBlock t, TableBlock u):
                t.RowSources.Clear();
                t.RowSources.AddRange(u.RowSources);
                t.DelimiterEnd = u.DelimiterEnd;
                for (var r = 0; r < Math.Min(t.Rows.Count, u.Rows.Count); r++)
                    for (var c = 0; c < Math.Min(t.Rows[r].Count, u.Rows[r].Count); c++)
                        t.Rows[r][c].AdoptSourceFrom(u.Rows[r][c]);
                break;
        }
    }
}
