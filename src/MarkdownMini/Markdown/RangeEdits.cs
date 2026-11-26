namespace MarkdownMini.Markdown;

/// <summary>
/// Deleting, copying, formatting and replacing a selection that spans several blocks, and inserting blocks.
/// </summary>
/// <remarks>
/// The rules follow what established editors do (the W3C execCommand draft, CKEditor, ProseMirror):
/// <list type="bullet">
/// <item>What is left of the last block joins the block the selection started in, and takes its type; but if nothing
/// is left of the first block, the last block keeps its own type.</item>
/// <item>Text is never joined across the edge of a table cell or code block. A table that is wholly selected is
/// removed; otherwise the selected cells are emptied and the table keeps its shape.</item>
/// <item>A selection that ends at the very start of a block leaves that block alone.</item>
/// <item>A table pasted into a table overwrites cells; tables are never nested.</item>
/// </list>
/// </remarks>
internal static class RangeEdits
{
    // ================================================================== deleting

    /// <summary>Deletes the selection and returns where the caret goes, which is where replacement text goes too.</summary>
    public static DocPosition Delete(MarkdownDocument doc, DocRange range)
    {
        if (range.Cells is { } rect)
        {
            foreach (var (leaf, _, _) in range.Covered()) leaf.Text!.Delete(0, leaf.Length);
            return new DocPosition(rect.Table.Rows[rect.Top][rect.Left], 0);
        }
        if (range.IsWholeDocument)
        {
            var blank = new ParagraphBlock();
            doc.Blocks.Clear();
            doc.Blocks.Add(blank);
            return new DocPosition(blank.Text, 0);
        }

        var (first, last) = (range.First, range.Last);
        var hanging = range.IsHanging;
        var join = first.Flow is not null && last.Flow is not null && !hanging;

        // Which ends go away entirely? (A table at either end is wholly selected if its first / last row is.)
        var firstGone = first.Table is not null ? first.Row == 0 : first.IsAtomic || first.Code is not null && range.FirstOffset == 0;
        var lastGone = last.Table is { } lastTable ? last.Row == lastTable.Rows.Count - 1
            : last.IsAtomic || !join && !hanging && range.LastOffset == last.Length;
        // Nothing is left of the first block but something is left of the last one: that one stays instead.
        // (Not when it is nested under the first: "- [a" / "  - b]c" would leave an item without its first line.)
        var keepLast = join && range.FirstOffset == 0 && range.LastOffset < last.Length
            && !(first.Loc.Item is not null && IsWithin(last.Loc, first.Loc.Container));

        var levels = Levels(first);
        var items = new List<(Loc Loc, Block Head)>();
        for (var l = last.Loc; l is not null; l = l.Parent)
            if (l.Item is { } item && !levels.Any(x => ReferenceEquals(x.Loc.Item, item)))
                items.Add((l, item.Children[0]));
        // Blocks that may end up next to a different block, in which case two lists may have to be merged.
        var edges = new List<(List<Block> Container, Block Block, Block? Next)>();
        foreach (var (loc, block) in levels)
        {
            var i = loc.Container.IndexOf(block);
            edges.Add((loc.Container, block, NextOf(loc.Container, block)));
            if (i > 0) edges.Add((loc.Container, loc.Container[i - 1], block));
        }

        for (var i = range.FirstIndex + 1; i < range.LastIndex; i++)
        {
            var leaf = range.Leaves[i];
            if (!ReferenceEquals(leaf.Block, first.Block) && !ReferenceEquals(leaf.Block, last.Block)) Remove(leaf.Block, leaf.Loc);
        }
        foreach (var (leaf, from, to) in new[] { (first, range.FirstOffset, first.Length), (last, 0, range.LastOffset) })
        {
            if (leaf.Table is { } table) ClearRows(table, leaf == first ? leaf.Row : 0, leaf == first ? table.Rows.Count - 1 : leaf.Row);
            else if (leaf.Text is { } text) text.Delete(from, to - from);
            else if (leaf.Code is { } code)
            {
                var rest = code.Remove(from, to - from);
                // If a whole line was cut from the start, don't leave an empty line in its place.
                leaf.Code = leaf == last && to > 0 && rest.StartsWith('\n') ? rest[1..] : rest;
            }
        }

        Block? anchor = null; // the first block (or what replaced it), if it stays
        DocPosition caret;
        if (join && !keepLast)
        {
            anchor = first.Block;
            caret = new DocPosition(first.Key, range.FirstOffset);
            first.Flow!.Append(first.Block is HeadingBlock ? OneLine(last.Flow!) : last.Flow!);
            Remove(last.Block, last.Loc);
        }
        else if (keepLast || firstGone && !lastGone && last.Table is null)
        {
            caret = new DocPosition(last.Key, 0);
            Remove(first.Block, first.Loc);
        }
        else
        {
            if (lastGone) Remove(last.Block, last.Loc);
            if (firstGone)
            {
                var blank = new ParagraphBlock();
                first.Loc.Container[first.Loc.Container.IndexOf(first.Block)] = blank;
                anchor = blank;
                caret = new DocPosition(blank.Text, 0);
            }
            else
            {
                anchor = first.Block;
                caret = new DocPosition(first.Key, range.FirstOffset);
            }
        }

        RehomeHeadlessItems(items, levels, anchor, joined: join && !keepLast);
        foreach (var (container, block, next) in edges)
            if (container.Contains(block) && !ReferenceEquals(NextOf(container, block), next))
                MergeWithNext(container, container.IndexOf(block));
        return caret;
    }

    /// <summary>
    /// The source edit that makes the same change as <see cref="Delete"/> by just cutting out the selected text, or
    /// null if it isn't that simple. (It may still not read back as intended, which the caller has to check.)
    /// </summary>
    public static SourceEdit? DirectDelete(DocRange range)
    {
        if (range.Cells is not null || range.IsHanging || range.First.Flow is not { } a || range.Last.Flow is not { } b) return null;
        if (range.FirstOffset == 0 || range.LastOffset == b.Length) return null;
        // Only between siblings: elsewhere, something of the last block's container may be left to tidy up.
        var (x, y) = (range.First.Loc, range.Last.Loc);
        var siblings = ReferenceEquals(x.Container, y.Container)
            || x.Item is not null && ReferenceEquals(x.ParentBlock, y.ParentBlock) && y.Container.Count == 1;
        if (!siblings) return null;
        var from = a.SourceEndAt(range.FirstOffset - 1);
        var to = b.SourceStartAt(range.LastOffset);
        return from >= 0 && to > from ? new SourceEdit(from, to - from, "") : null;
    }

    private static void ClearRows(TableBlock table, int from, int to)
    {
        for (var r = from; r <= to; r++)
            foreach (var cell in table.Rows[r]) cell.Delete(0, cell.Length);
    }

    /// <summary>
    /// Deals with list items that lost their first line. Their remaining blocks move up to the block the selection
    /// started in, as when Backspace joins an item onto the line above; or, if that block is gone, up one level.
    /// </summary>
    private static void RehomeHeadlessItems(List<(Loc Loc, Block Head)> items, List<(Loc Loc, Block Block)> levels, Block? anchor, bool joined)
    {
        var moved = new List<Block>();
        for (var i = 0; i < items.Count; i++)
        {
            var (loc, head) = items[i];
            var (item, list) = (loc.Item!, (ListBlock)loc.ParentBlock!);
            if (item.Children.Count == 0 || ReferenceEquals(item.Children[0], head)) continue;
            var startsWithList = item.Children[0] is ListBlock;
            if (anchor is null)
            {
                if (startsWithList) Unwrap(list, item);
                continue;
            }
            if (!startsWithList && !(joined && i == 0)) continue;
            moved.AddRange(item.Children);
            item.Children.Clear();
            Prune(loc);
        }
        if (moved.Count == 0 || anchor is null) return;

        // Not into a quote that the moved blocks weren't in.
        var level = levels.FindLastIndex(x => x.Loc.ParentBlock is QuoteBlock && !IsWithin(items[0].Loc, x.Loc.Container)) + 1;
        var container = levels[level].Loc.Container;
        var at = container.IndexOf(level == 0 ? anchor : levels[level].Block) + 1;
        container.InsertRange(at, moved);
        for (var i = at + moved.Count - 1; i >= at - 1; i--) MergeWithNext(container, i);
    }

    /// <summary>Replaces a list item that starts with a nested list by that list's items.</summary>
    private static void Unwrap(ListBlock list, ListItem item)
    {
        var nested = (ListBlock)item.Children[0];
        var at = list.Items.IndexOf(item);
        if (at < 0) return;
        list.Items.RemoveAt(at);
        list.Items.InsertRange(at, nested.Items);
        nested.Items[^1].Children.AddRange(item.Children.Skip(1));
    }

    /// <summary>The containers around a leaf, innermost first, each with the block in it that leads to the leaf.</summary>
    private static List<(Loc Loc, Block Block)> Levels(Leaf leaf)
    {
        var result = new List<(Loc, Block)>();
        var block = leaf.Block;
        for (var loc = leaf.Loc; loc is not null; loc = loc.Parent)
        {
            result.Add((loc, block));
            block = loc.ParentBlock!;
        }
        return result;
    }

    private static bool IsWithin(Loc? loc, List<Block> container)
    {
        for (; loc is not null; loc = loc.Parent)
            if (ReferenceEquals(loc.Container, container)) return true;
        return false;
    }

    private static Block? NextOf(List<Block> container, Block block)
    {
        var i = container.IndexOf(block);
        return i >= 0 && i + 1 < container.Count ? container[i + 1] : null;
    }

    private static void Remove(Block block, Loc loc)
    {
        loc.Container.Remove(block);
        Prune(loc);
    }

    /// <summary>Removes the quote, or the list item (and list), that owns <paramref name="loc"/> if nothing is left in it.</summary>
    private static void Prune(Loc loc)
    {
        if (loc.Container.Count > 0 || loc.Parent is not { } parent) return;
        if (loc.ParentBlock is ListBlock list)
        {
            list.Items.Remove(loc.Item!);
            if (list.Items.Count > 0) return;
        }
        parent.Container.Remove(loc.ParentBlock!);
        Prune(parent);
    }

    /// <summary>
    /// Joins <c>container[i + 1]</c> onto <c>container[i]</c> when both are lists of the same kind, so an edit never
    /// leaves two such lists side by side.
    /// </summary>
    public static void MergeWithNext(List<Block> container, int i)
    {
        if (i < 0 || i + 1 >= container.Count || container[i] is not ListBlock a || container[i + 1] is not ListBlock b || a.Ordered != b.Ordered) return;
        a.Items.AddRange(b.Items);
        container.RemoveAt(i + 1);
    }

    /// <summary>
    /// A paragraph left with just an image is an atomic block, identified by the block instead of its text. Call this
    /// once an edit is complete.
    /// </summary>
    public static DocPosition Settle(MarkdownDocument doc, DocPosition position) =>
        Find(doc, position.Key) is { } leaf ? position with { Key = leaf.Key } : position;

    private static Leaf? Find(MarkdownDocument doc, object key) => Leaf.All(doc.Blocks)
        .FirstOrDefault(l => ReferenceEquals(l.Key, key) || l.Block is TextualBlock t && ReferenceEquals(t.Text, key));

    /// <summary>The same text without line breaks, for headings and table cells.</summary>
    private static RichText OneLine(RichText text)
    {
        var result = text.Clone();
        for (var i = 0; i < result.Length; i++)
        {
            if (result[i] != RichText.HardBreak) continue;
            var style = result.StyleAt(i);
            result.Delete(i, 1);
            result.Insert(i, " ", style);
        }
        return result;
    }

    // ================================================================== copying

    /// <summary>The selected content, as blocks of its own.</summary>
    public static List<Block> Copy(MarkdownDocument doc, DocRange range)
    {
        if (range.Cells is { } rect) return [SubTable(rect)];

        var blocks = doc.Clone().Blocks;
        var leaves = Leaf.All(blocks);
        var (first, last) = (leaves[range.FirstIndex], leaves[range.LastIndex]);
        var items = new List<(Loc Loc, Block Head)>();
        for (var l = first.Loc; l is not null; l = l.Parent)
        {
            if (l.Item is not { } item) continue;
            var list = (ListBlock)l.ParentBlock!;
            list.Start += list.Items.IndexOf(item);
            items.Add((l, item.Children[0]));
        }

        // Whole rows; the header row always comes along, so that they make a table.
        if (last.Table is { } lastTable) lastTable.Rows.RemoveRange(last.Row + 1, lastTable.Rows.Count - last.Row - 1);
        else if (last.Text is { } text) text.Delete(range.LastOffset, text.Length - range.LastOffset);
        else if (last.Code is { } code) last.Code = code[..range.LastOffset];
        if (first.Table is { } firstTable) firstTable.Rows.RemoveRange(1, Math.Max(0, first.Row - 1));
        else if (first.Text is { } text) text.Delete(0, range.FirstOffset);
        else if (first.Code is { } code) first.Code = code[range.FirstOffset..];

        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            var isEnd = ReferenceEquals(leaf.Block, first.Block) || ReferenceEquals(leaf.Block, last.Block);
            // An end in which nothing is selected (only the break before or after it).
            var empty = leaf is { IsAtomic: false, Table: null }
                && (i == range.LastIndex && range.LastOffset == 0 || i == range.FirstIndex && range.FirstOffset > 0 && leaf.Length == 0);
            if (empty || !isEnd && (i < range.FirstIndex || i > range.LastIndex)) Remove(leaf.Block, leaf.Loc);
        }
        foreach (var (loc, head) in items)
            if (loc.Item!.Children is [ListBlock start, ..] && !ReferenceEquals(start, head))
                Unwrap((ListBlock)loc.ParentBlock!, loc.Item);
        blocks.ForEach(ClearSource);
        return blocks;
    }

    private static TableBlock SubTable(CellRect rect)
    {
        var table = new TableBlock();
        var columns = Enumerable.Range(rect.Left, rect.Right - rect.Left + 1).ToList();
        table.Aligns.AddRange(columns.Select(c => rect.Table.Aligns[c]));
        for (var r = rect.Top; r <= rect.Bottom; r++)
            table.Rows.Add([.. columns.Select(c => rect.Table.Rows[r][c].Clone())]);
        ClearSource(table);
        return table;
    }

    public static string ToMarkdown(IEnumerable<Block> blocks)
    {
        var doc = new MarkdownDocument();
        doc.Blocks.AddRange(blocks);
        return MarkdownWriter.Write(doc).TrimEnd('\n');
    }

    /// <summary>Forgets where blocks came from: a copy has no place in the source yet.</summary>
    private static void ClearSource(Block block)
    {
        block.SourceStart = block.SourceEnd = -1;
        switch (block)
        {
            case TextualBlock t:
                Clear(t.Text);
                break;
            case QuoteBlock q:
                q.Children.ForEach(ClearSource);
                break;
            case ListBlock l:
                foreach (var item in l.Items)
                {
                    item.SourceStart = item.SourceEnd = -1;
                    item.Children.ForEach(ClearSource);
                }
                break;
            case TableBlock t:
                t.RowSources.Clear();
                t.DelimiterEnd = -1;
                foreach (var cell in t.Rows.SelectMany(r => r)) Clear(cell);
                break;
        }

        static void Clear(RichText text) => text.AdoptSourceFrom(new RichText());
    }

    // ================================================================== formatting

    /// <summary>Turns a style on for the selected text, or off if all of it already has it.</summary>
    public static void ToggleStyle(DocRange range, Func<InlineStyle, bool> get, Func<InlineStyle, bool, InlineStyle> set)
    {
        var spans = range.Covered().Where(c => c.Leaf.Text is not null && c.To > c.From).ToList();
        var on = spans.Any(c => Enumerable.Range(c.From, c.To - c.From).Any(i =>
            c.Leaf.Text!.StyleAt(i) is var style && !char.IsWhiteSpace(c.Leaf.Text[i]) && Styleable(style) && !get(style)));
        foreach (var (leaf, from, to) in spans)
            leaf.Text!.ApplyStyle(from, to - from, s => Styleable(s) ? set(s, on) : s);

        static bool Styleable(InlineStyle s) => s.Image is null && !s.Html;
    }

    // ================================================================== inserting

    /// <summary>Inserts plain text and returns where the caret goes.</summary>
    public static DocPosition InsertText(MarkdownDocument doc, DocPosition at, string text)
    {
        if (Find(doc, at.Key) is not { } leaf) return at;
        if (leaf.Code is { } code)
        {
            leaf.Code = code.Insert(at.Offset, text);
            return at with { Offset = at.Offset + text.Length };
        }
        if (at.Key is not RichText rich) return Insert(doc, at, [new ParagraphBlock(new RichText(text))]);
        rich.Insert(at.Offset, text, rich.TypingStyleAt(at.Offset));
        return at with { Offset = at.Offset + text.Length };
    }

    /// <summary>Inserts blocks (which must not belong to a document yet) and returns where the caret goes.</summary>
    public static DocPosition Insert(MarkdownDocument doc, DocPosition at, List<Block> blocks)
    {
        if (blocks.Count == 0 || Find(doc, at.Key) is not { } leaf) return at;
        blocks.ForEach(FillEmpty);
        if (leaf.Code is not null) return InsertText(doc, at, ToMarkdown(blocks));
        if (leaf.Table is { } table)
        {
            return blocks is [TableBlock pasted]
                ? Overlay(table, leaf.Row, leaf.Column, pasted)
                : InsertInline(at, OneLine(Flatten(blocks)));
        }
        if (at.Key is not RichText) return InsertAfter(leaf, blocks, new RichText());
        if (blocks is [ParagraphBlock { Text.IsSingleImage: false } only])
            return InsertInline(at, leaf.Block is HeadingBlock ? OneLine(only.Text) : only.Text);
        return Splice(leaf with { Key = at.Key }, at.Offset, blocks);
    }

    private static DocPosition InsertInline(DocPosition at, RichText inserted)
    {
        ((RichText)at.Key).Insert(at.Offset, inserted);
        return at with { Offset = at.Offset + inserted.Length };
    }

    /// <summary>Splits a paragraph or heading and inserts blocks in between.</summary>
    private static DocPosition Splice(Leaf leaf, int offset, List<Block> blocks)
    {
        var text = leaf.Text!;
        var tail = text.SplitOff(offset);

        if (blocks is [ListBlock pasted] && leaf.Loc.ParentBlock is ListBlock list && ReferenceEquals(leaf.Loc.Container[0], leaf.Block))
        {
            // A list pasted into a list: its items become items of that list.
            var at = list.Items.IndexOf(leaf.Loc.Item!);
            if (text.IsEmpty && leaf.Loc.Container.Count == 1) list.Items.RemoveAt(at);
            else at++;
            var items = pasted.Items.ToList();
            var end = EndOf(items[^1].Children);
            if (!tail.IsEmpty)
            {
                var rest = new ListItem();
                rest.Children.Add(new ParagraphBlock(tail));
                items.Add(rest);
            }
            list.Items.InsertRange(at, items);
            return end;
        }

        if (!text.IsEmpty && blocks[0] is ParagraphBlock { Text.IsSingleImage: false } lead)
        {
            text.Append(leaf.Block is HeadingBlock ? OneLine(lead.Text) : lead.Text);
            blocks = blocks.GetRange(1, blocks.Count - 1);
        }
        return InsertAfter(leaf, blocks, tail);
    }

    /// <summary>Inserts blocks after a leaf's block (or in place of it, if it is empty), followed by the rest of its text.</summary>
    private static DocPosition InsertAfter(Leaf leaf, List<Block> blocks, RichText tail)
    {
        var caret = EndOf(blocks);
        blocks = [.. blocks];
        if (!tail.IsEmpty)
        {
            if (blocks[^1] is ParagraphBlock { Text.IsSingleImage: false } last) last.Text.Append(tail);
            else blocks.Add(new ParagraphBlock(tail));
        }
        var container = leaf.Loc.Container;
        var at = container.IndexOf(leaf.Block);
        if (leaf.Flow is { IsEmpty: true }) container.RemoveAt(at);
        else at++;
        container.InsertRange(at, blocks);
        MergeWithNext(container, at + blocks.Count - 1);
        MergeWithNext(container, at - 1);
        return caret;
    }

    /// <summary>The end of the last place the caret can be in <paramref name="blocks"/>.</summary>
    private static DocPosition EndOf(List<Block> blocks)
    {
        var leaf = Leaf.All(blocks)[^1];
        return new DocPosition(leaf.Key, leaf.Length);
    }

    /// <summary>Puts an empty paragraph in every empty quote and list item, so there is somewhere for the caret to be.</summary>
    private static void FillEmpty(Block block)
    {
        switch (block)
        {
            case QuoteBlock q:
                if (q.Children.Count == 0) q.Children.Add(new ParagraphBlock());
                q.Children.ForEach(FillEmpty);
                break;
            case ListBlock l:
                foreach (var item in l.Items)
                {
                    if (item.Children.Count == 0) item.Children.Add(new ParagraphBlock());
                    item.Children.ForEach(FillEmpty);
                }
                break;
        }
    }

    /// <summary>All the text in <paramref name="blocks"/> as one run.</summary>
    private static RichText Flatten(List<Block> blocks)
    {
        var result = new RichText();
        foreach (var leaf in Leaf.All(blocks))
        {
            var part = leaf.Block is ParagraphBlock p ? p.Text
                : leaf.Text ?? new RichText(string.Join(' ', (leaf.Code ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)), InlineStyle.Plain with { Code = true });
            if (part.IsEmpty) continue;
            if (!result.IsEmpty) result.Append(" ", InlineStyle.Plain);
            result.Append(part);
        }
        return result;
    }

    // ------------------------------------------------------------------ tables

    /// <summary>Overwrites cells with a pasted table's, from the given cell on, growing the table if necessary.</summary>
    private static DocPosition Overlay(TableBlock table, int row, int column, TableBlock pasted)
    {
        while (table.ColumnCount < column + pasted.ColumnCount)
        {
            table.Aligns.Add(TableAlign.None);
            foreach (var r in table.Rows) r.Add(new RichText());
        }
        while (table.Rows.Count < row + pasted.Rows.Count)
            table.Rows.Add([.. Enumerable.Range(0, table.ColumnCount).Select(_ => new RichText())]);
        return Fill(new CellRect(table, row, column, row + pasted.Rows.Count - 1, column + pasted.ColumnCount - 1), pasted);
    }

    /// <summary>Fills the given cells with a pasted table's, cropping or repeating it to fit.</summary>
    public static DocPosition Fill(CellRect rect, TableBlock pasted)
    {
        for (var r = rect.Top; r <= rect.Bottom; r++)
            for (var c = rect.Left; c <= rect.Right; c++)
                rect.Table.Rows[r][c] = pasted.Rows[(r - rect.Top) % pasted.Rows.Count][(c - rect.Left) % pasted.ColumnCount].Clone();
        var last = rect.Table.Rows[rect.Bottom][rect.Right];
        return new DocPosition(last, last.Length);
    }
}
