namespace MarkdownMini.Markdown;

/// <summary>Where a block sits: the list holding it, and the block (and list item) that list belongs to.</summary>
internal sealed record Loc(List<Block> Container, Loc? Parent, Block? ParentBlock, ListItem? Item);

/// <summary>A place in the document: an offset in the <see cref="Leaf"/> with the given <see cref="Leaf.Key"/>.</summary>
internal readonly record struct DocPosition(object Key, int Offset);

/// <summary>
/// Something the caret can be in: a paragraph, heading, table cell, code or HTML block, or an atomic block (a rule
/// or an image on its own line). The key is the text of a paragraph, heading or cell, and otherwise the block.
/// </summary>
internal sealed record Leaf(object Key, Block Block, Loc Loc, int Row = -1, int Column = -1)
{
    public TableBlock? Table => Block as TableBlock;

    /// <summary>The text of a paragraph, heading or table cell.</summary>
    public RichText? Text => Key as RichText;

    /// <summary>The text of a paragraph or heading, i.e. text that can be joined onto another leaf's.</summary>
    public RichText? Flow => Table is null ? Text : null;

    /// <summary>The contents of a code or HTML block.</summary>
    public string? Code
    {
        get => Block switch { CodeBlock c => c.Code, HtmlBlock h => h.Html, _ => null };
        set
        {
            if (Block is CodeBlock c) c.Code = value ?? "";
            else if (Block is HtmlBlock h) h.Html = value ?? "";
        }
    }

    public bool IsAtomic => Text is null && Code is null;

    public int Length => Text?.Length ?? Code?.Length ?? 0;

    /// <summary>Every place the caret can be, in document order.</summary>
    public static List<Leaf> All(List<Block> blocks)
    {
        var leaves = new List<Leaf>();
        Collect(blocks, new Loc(blocks, null, null, null), leaves);
        return leaves;
    }

    private static void Collect(List<Block> blocks, Loc loc, List<Leaf> into)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ParagraphBlock { Text.IsSingleImage: true }:
                    into.Add(new Leaf(block, block, loc));
                    break;
                case TextualBlock t:
                    into.Add(new Leaf(t.Text, t, loc));
                    break;
                case QuoteBlock q:
                    Collect(q.Children, new Loc(q.Children, loc, q, null), into);
                    break;
                case ListBlock l:
                    foreach (var item in l.Items) Collect(item.Children, new Loc(item.Children, loc, l, item), into);
                    break;
                case TableBlock t:
                    for (var r = 0; r < t.Rows.Count; r++)
                        for (var c = 0; c < t.Rows[r].Count; c++)
                            into.Add(new Leaf(t.Rows[r][c], t, loc, r, c));
                    break;
                default:
                    into.Add(new Leaf(block, block, loc));
                    break;
            }
        }
    }
}

/// <summary>A rectangle of cells in one table (both ends inclusive).</summary>
internal sealed record CellRect(TableBlock Table, int Top, int Left, int Bottom, int Right);

/// <summary>
/// A selection that spans more than one <see cref="Leaf"/>. Ends in the same table select the rectangle of cells
/// between them; an end in a table that the other end is outside of selects whole rows, so cells are never half
/// selected.
/// </summary>
internal sealed class DocRange
{
    private DocRange(List<Leaf> leaves, int first, int firstOffset, int last, int lastOffset, CellRect? cells)
    {
        Leaves = leaves;
        FirstIndex = first;
        FirstOffset = firstOffset;
        LastIndex = last;
        LastOffset = lastOffset;
        Cells = cells;
    }

    /// <summary>All the document's leaves.</summary>
    public List<Leaf> Leaves { get; }
    public int FirstIndex { get; }
    public int LastIndex { get; }
    public Leaf First => Leaves[FirstIndex];
    public Leaf Last => Leaves[LastIndex];

    /// <summary>Where the selection starts in <see cref="First"/>.</summary>
    public int FirstOffset { get; }

    /// <summary>Where the selection ends in <see cref="Last"/>.</summary>
    public int LastOffset { get; }

    /// <summary>Set when the selection is a rectangle of cells in one table.</summary>
    public CellRect? Cells { get; }

    /// <summary>The selection between two positions, or null if they are in the same leaf (or not in the document).</summary>
    public static DocRange? Resolve(MarkdownDocument doc, DocPosition anchor, DocPosition head)
    {
        var leaves = Leaf.All(doc.Blocks);
        var a = leaves.FindIndex(l => ReferenceEquals(l.Key, anchor.Key));
        var h = leaves.FindIndex(l => ReferenceEquals(l.Key, head.Key));
        if (a < 0 || h < 0 || a == h) return null;

        var (first, firstOffset, last, lastOffset) = a < h ? (a, anchor.Offset, h, head.Offset) : (h, head.Offset, a, anchor.Offset);
        var (f, l) = (leaves[first], leaves[last]);
        if (f.Table is { } table && ReferenceEquals(table, l.Table))
        {
            var rect = new CellRect(table, f.Row, Math.Min(f.Column, l.Column), l.Row, Math.Max(f.Column, l.Column));
            first -= f.Column - rect.Left;
            last += rect.Right - l.Column;
            return new DocRange(leaves, first, 0, last, leaves[last].Length, rect);
        }
        if (f.Table is { } firstTable)
        {
            first -= f.Column;
            firstOffset = 0;
            System.Diagnostics.Debug.Assert(ReferenceEquals(leaves[first].Table, firstTable));
        }
        if (l.Table is { } lastTable)
        {
            last += lastTable.Rows[l.Row].Count - 1 - l.Column;
            lastOffset = leaves[last].Length;
        }
        firstOffset = Math.Clamp(firstOffset, 0, leaves[first].Length);
        lastOffset = Math.Clamp(lastOffset, 0, leaves[last].Length);
        return new DocRange(leaves, first, firstOffset, last, lastOffset, null);
    }

    /// <summary>The selected part of every leaf the selection reaches.</summary>
    public IEnumerable<(Leaf Leaf, int From, int To)> Covered()
    {
        for (var i = FirstIndex; i <= LastIndex; i++)
        {
            var leaf = Leaves[i];
            if (Cells is { } rect && (leaf.Column < rect.Left || leaf.Column > rect.Right)) continue;
            yield return (leaf, i == FirstIndex ? FirstOffset : 0, i == LastIndex ? LastOffset : leaf.Length);
        }
    }

    public bool IsWholeDocument => Cells is null && FirstIndex == 0 && FirstOffset == 0
        && LastIndex == Leaves.Count - 1 && LastOffset == Last.Length;

    /// <summary>
    /// The selection ends at the very start of its last block, so that block doesn't look selected. (Except when all
    /// that is selected is the break between two blocks.)
    /// </summary>
    public bool IsHanging => Cells is null && Last is { IsAtomic: false, Table: null } && LastOffset == 0
        && Covered().Any(c => c.Leaf.IsAtomic || c.Leaf.Table is not null || c.To > c.From);
}
