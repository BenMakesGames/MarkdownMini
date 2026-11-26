using MarkdownMini.Markdown;

namespace MarkdownMini.Editors;

/// <summary>Structural list operations: indent, outdent, and joining a line onto the one above it.</summary>
public sealed partial class WysiwygEditor
{
    /// <summary>The list and item whose first line is <paramref name="block"/>, if it is one.</summary>
    private static (ListBlock List, ListItem Item)? ItemHead(Block block, Loc loc) =>
        loc.ParentBlock is ListBlock list && loc.Item is { } item && item.Children.Count > 0 && ReferenceEquals(item.Children[0], block)
            ? (list, item)
            : null;

    /// <summary>
    /// What Backspace at the start of <paramref name="line"/> does when it joins the line onto the one above:
    /// <paramref name="line"/> is appended to <c>Target</c> by <c>Run</c>. Null when Backspace does something else
    /// there (outdent, unquote, turn a heading into a paragraph, ...).
    /// </summary>
    private static (TextualBlock Target, Func<(object Key, int Offset)?> Run)? JoinOntoPrevious(TextualBlock line, Loc loc)
    {
        if (ItemHead(line, loc) is { } head) return JoinItem(head.List, head.Item, line, loc);
        var idx = loc.Container.IndexOf(line);
        if (line is HeadingBlock || idx <= 0 || LastTextDeep(loc.Container[idx - 1]) is not { } target) return null;
        return (target, () =>
        {
            var offset = target.Text.Length;
            target.Text.Append(line.Text);
            loc.Container.RemoveAt(idx);
            MergeWithNext(loc.Container, idx - 1); // the line may have been all that kept two lists apart
            return (target.Text, offset);
        });
    }

    /// <summary>
    /// Deletes a list item that has a line above it in the same list (the previous item, or the parent item for a
    /// first nested item): its first line joins that line, and the item's other blocks follow it there. Null for
    /// the first item of a top-level list.
    /// </summary>
    private static (TextualBlock Target, Func<(object Key, int Offset)?> Run)? JoinItem(ListBlock list, ListItem item, TextualBlock line, Loc loc)
    {
        var idx = list.Items.IndexOf(item);
        List<Block> dest;
        int at;
        if (idx > 0)
        {
            dest = list.Items[idx - 1].Children;
            at = dest.Count;
        }
        else if (loc.Parent!.Item is { } parentItem)
        {
            dest = parentItem.Children;
            at = dest.IndexOf(list);
        }
        else return null;
        if (at == 0 || LastTextDeep(dest[at - 1]) is not { } target) return null;

        return (target, () =>
        {
            var offset = target.Text.Length;
            target.Text.Append(line.Text);
            item.Children.RemoveAt(0);
            list.Items.Remove(item);
            if (list.Items.Count == 0) loc.Parent!.Container.Remove(list);
            var rest = item.Children;
            dest.InsertRange(at, rest);
            if (rest.Count > 0) MergeWithNext(dest, at + rest.Count - 1);
            MergeWithNext(dest, at - 1);
            return (target.Text, offset);
        });
    }

    private static void MergeWithNext(List<Block> container, int i) => RangeEdits.MergeWithNext(container, i);

    /// <summary>Moves a list item one level out; a top-level item leaves the list and becomes ordinary blocks.</summary>
    private static void OutdentItem(ListBlock list, ListItem item, Loc itemLoc)
    {
        var listLoc = itemLoc.Parent!;
        var idx = list.Items.IndexOf(item);
        var after = list.Items.Skip(idx + 1).ToList();
        list.Items.RemoveRange(idx, list.Items.Count - idx);

        if (listLoc.Item is { } parentItem && listLoc.ParentBlock is ListBlock parentList)
        {
            if (after.Count > 0)
            {
                var rest = list.CloneEmpty();
                rest.Start = 1;
                rest.Items.AddRange(after);
                item.Children.Add(rest);
            }
            if (list.Items.Count == 0) parentItem.Children.Remove(list);
            parentList.Items.Insert(parentList.Items.IndexOf(parentItem) + 1, item);
            return;
        }

        var container = listLoc.Container;
        var at = container.IndexOf(list);
        container.RemoveAt(at);
        var insert = new List<Block>();
        if (list.Items.Count > 0) insert.Add(list);
        insert.AddRange(item.Children);
        if (after.Count > 0)
        {
            var rest = list.CloneEmpty();
            rest.Start = list.Start + idx; // numbering carries on where the item that left was
            rest.Items.AddRange(after);
            insert.Add(rest);
        }
        container.InsertRange(at, insert);
    }

    private static bool IndentItem(ListBlock list, ListItem item)
    {
        var idx = list.Items.IndexOf(item);
        if (idx <= 0) return false;
        var prev = list.Items[idx - 1];
        list.Items.RemoveAt(idx);
        var nl = list.CloneEmpty();
        nl.Start = 1;
        nl.Items.Add(item);
        prev.Children.Add(nl);
        MergeWithNext(prev.Children, prev.Children.Count - 2);
        return true;
    }
}
