using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using MarkdownMini.Markdown;
using MarkdownMini.Util;
using MarkdownMini.Views;

namespace MarkdownMini.Editors;

/// <summary>Right-click menu and the block-level commands it exposes.</summary>
public sealed partial class WysiwygEditor
{
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_range is not null && _rangeFocus is { } focused)
        {
            var rangeMenu = new ContextMenu { ItemsSource = BuildRangeMenu() };
            rangeMenu.Closed += (_, _) => { if (ReferenceEquals(_rangeFocus, focused)) RefocusRange(); };
            rangeMenu.Open(this);
            e.Handled = true;
            return;
        }
        var view = (e.Source as Control)?.GetSelfAndVisualAncestors().OfType<IEditableView>().FirstOrDefault() ?? _current;
        if (view is null && _focusables.Count > 0) view = _focusables[^1];
        if (view is null) return;
        if (view is AtomicBlockView atomic) atomic.Focus();

        var menu = new ContextMenu { ItemsSource = BuildMenu(view) };
        menu.Closed += (_, _) =>
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            if (view.Control.IsAttachedToVisualTree() && !view.Control.IsKeyboardFocusWithin && (focused is null || focused is ContextMenu || focused is MenuItem))
                (view is CodeView code ? code.TextBox : view.Control).Focus(); // keeps the selection
        };
        menu.Open(view.Control);
        e.Handled = true;
    }

    private static MenuItem Item(string header, Action action, KeyGesture? gesture = null, bool enabled = true, MenuIcon.Glyph? icon = null)
    {
        var item = new MenuItem { Header = header, InputGesture = gesture, IsEnabled = enabled, Icon = icon?.Create() };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Sub(string header, MenuIcon.Glyph? icon, params IEnumerable<object> items) =>
        new() { Header = header, Icon = icon?.Create(), ItemsSource = items.ToList() };

    /// <summary>The menu for a selection that spans several blocks.</summary>
    private List<object> BuildRangeMenu() =>
    [
        Item("Cut", () => _ = CutRangeAsync(), PlatformKeys.Gesture(Key.X), icon: MenuIcons.Cut),
        Item("Copy", () => _ = CopyRangeAsync(), PlatformKeys.Gesture(Key.C), icon: MenuIcons.Copy),
        Item("Paste", () => _ = PasteOverRangeAsync(), PlatformKeys.Gesture(Key.V), icon: MenuIcons.Paste),
        Item("Delete", DeleteRange, new KeyGesture(Key.Delete), icon: MenuIcons.Delete),
        new Separator(),
        Item("Bold", ToggleRangeBold, PlatformKeys.Gesture(Key.B), icon: MenuIcons.Bold),
        Item("Italic", ToggleRangeItalic, PlatformKeys.Gesture(Key.I), icon: MenuIcons.Italic),
        Item("Strikethrough", ToggleRangeStrikethrough, PlatformKeys.Gesture(Key.X, KeyModifiers.Shift), icon: MenuIcons.Strikethrough),
        Item("Inline code", ToggleRangeCode, PlatformKeys.Gesture(Key.OemTilde), icon: MenuIcons.InlineCode),
    ];

    private List<object> BuildMenu(IEditableView view)
    {
        var items = new List<object>();
        var located = Locate(view);

        switch (view)
        {
            case InlineEditor ie:
            {
                items.Add(Item("Cut", () => _ = ie.CutAsync(), PlatformKeys.Gesture(Key.X), ie.HasSelection, icon: MenuIcons.Cut));
                items.Add(Item("Copy", () => _ = ie.CopyAsync(), PlatformKeys.Gesture(Key.C), ie.HasSelection, icon: MenuIcons.Copy));
                items.Add(Item("Paste", () => _ = ie.PasteAsync(), PlatformKeys.Gesture(Key.V), icon: MenuIcons.Paste));
                items.Add(new Separator());
                items.Add(Item("Bold", ie.ToggleBold, PlatformKeys.Gesture(Key.B), icon: MenuIcons.Bold));
                items.Add(Item("Italic", ie.ToggleItalic, PlatformKeys.Gesture(Key.I), icon: MenuIcons.Italic));
                items.Add(Item("Strikethrough", ie.ToggleStrikethrough, PlatformKeys.Gesture(Key.X, KeyModifiers.Shift), icon: MenuIcons.Strikethrough));
                items.Add(Item("Inline code", ie.ToggleCode, PlatformKeys.Gesture(Key.OemTilde), icon: MenuIcons.InlineCode));
                var link = ie.LinkAtCaret();
                items.Add(Item(link is null ? "Link…" : "Edit link…", () => _ = EditLinkAsync(ie), PlatformKeys.Gesture(Key.K), icon: link is null ? MenuIcons.Link : MenuIcons.EditLink));
                if (link is { } l)
                {
                    items.Add(Item("Open link", () => OpenLink(l.Link.Url), icon: MenuIcons.OpenLink));
                    items.Add(Item("Remove link", () => ie.SetLink(l.Start, l.End, null), icon: MenuIcons.RemoveLink));
                }
                var imageIndex = ie.ImageAt(ie.CaretOffset) is not null ? ie.CaretOffset : ie.ImageAt(ie.CaretOffset - 1) is not null ? ie.CaretOffset - 1 : -1;
                if (imageIndex >= 0)
                {
                    items.Add(Item("Edit image…", () => _ = EditInlineImageAsync(ie, imageIndex), icon: MenuIcons.EditImage));
                    items.Add(Item("Remove image", () => ie.ReplaceImage(imageIndex, null), icon: MenuIcons.RemoveImage));
                }

                if (ie.Table is { } table)
                {
                    items.Add(new Separator());
                    items.Add(TableMenu(table, ie.Row, ie.Column));
                }
                else if (ie.Block is { } block && located is { } loc)
                {
                    items.Add(new Separator());
                    var isHeading = block is HeadingBlock;
                    var level = (block as HeadingBlock)?.Level ?? 0;
                    var styles = new List<object> { Check(Item("Normal text", () => SetBlockStyle(block, 0)), !isHeading) };
                    for (var h = 1; h <= 6; h++)
                    {
                        var hl = h;
                        styles.Add(Check(Item($"Heading {h}", () => SetBlockStyle(block, hl)), level == h));
                    }
                    items.Add(Sub("Paragraph style", MenuIcons.ParagraphStyle, styles));
                    var itemList = ItemHead(block, loc.Loc)?.List;
                    items.Add(Check(Item("Bulleted list", () => ToggleList(block, ordered: false), icon: MenuIcons.BulletedList), itemList is { Ordered: false }));
                    items.Add(Check(Item("Numbered list", () => ToggleList(block, ordered: true), icon: MenuIcons.NumberedList), itemList is { Ordered: true }));
                    items.Add(Check(Item("Block quote", () => ToggleQuote(block), icon: MenuIcons.Quote), loc.Loc.ParentBlock is QuoteBlock));
                }
                break;
            }
            case CodeView code:
            {
                var tb = code.TextBox;
                items.Add(Item("Cut", tb.Cut, PlatformKeys.Gesture(Key.X), tb.SelectionStart != tb.SelectionEnd, icon: MenuIcons.Cut));
                items.Add(Item("Copy", tb.Copy, PlatformKeys.Gesture(Key.C), tb.SelectionStart != tb.SelectionEnd, icon: MenuIcons.Copy));
                items.Add(Item("Paste", tb.Paste, PlatformKeys.Gesture(Key.V), icon: MenuIcons.Paste));
                items.Add(new Separator());
                items.Add(Item(code.Block is HtmlBlock ? "Convert HTML to paragraph" : "Convert to paragraph", () => ReplaceWithParagraph(code.Block), icon: MenuIcons.Paragraph));
                items.Add(Item(code.Block is HtmlBlock ? "Delete HTML block" : "Delete code block", () => RemoveBlock(code.Block, focusNext: true), icon: MenuIcons.Delete));
                break;
            }
            case ImageView image:
            {
                var para = (ParagraphBlock)image.Block;
                items.Add(Item("Edit image…", () => EditImage(para), icon: MenuIcons.EditImage));
                items.Add(Item("Delete image", () => RemoveBlock(para, focusNext: true), icon: MenuIcons.Delete));
                break;
            }
            case RuleView rule:
                items.Add(Item("Delete horizontal rule", () => RemoveBlock(rule.Block, focusNext: true), icon: MenuIcons.Delete));
                break;
        }

        if (located is { } at)
        {
            if (items.Count > 0) items.Add(new Separator());
            items.Add(Item("New paragraph above", () => InsertParagraphBefore(at.Block), icon: MenuIcons.ParagraphAbove));
            items.Add(Item("New paragraph below", () => InsertParagraphAfter(at.Block), icon: MenuIcons.ParagraphBelow));
            items.Add(Sub("Insert", MenuIcons.Insert,
                Item("Table (3 × 3)", () => InsertBlockNear(view, TableBlock.Create(3, 2)), icon: MenuIcons.Table),
                Item("Table…", () => _ = InsertTableAsync(view), icon: MenuIcons.InsertTable),
                Item("Image…", () => _ = InsertImageAsync(view), icon: MenuIcons.InsertImage),
                Item("Horizontal rule", () => InsertBlockNear(view, new RuleBlock()), icon: MenuIcons.HorizontalRule),
                Item("Code block", () => InsertBlockNear(view, new CodeBlock()), icon: MenuIcons.CodeBlock),
                Item("Bulleted list", () => InsertListNear(view, ordered: false), icon: MenuIcons.BulletedList),
                Item("Numbered list", () => InsertListNear(view, ordered: true), icon: MenuIcons.NumberedList),
                Item("Block quote", () => InsertQuoteNear(view), icon: MenuIcons.Quote)));
        }
        return items;
    }

    private static MenuItem Check(MenuItem item, bool isChecked)
    {
        item.ToggleType = MenuItemToggleType.Radio;
        item.IsChecked = isChecked;
        return item;
    }

    private MenuItem TableMenu(TableBlock table, int row, int col) => Sub("Table", MenuIcons.Table,
        Item("Insert row above", () => TableEdit(table, () => { var r = Math.Max(1, row); InsertRow(table, r); return (r, col); }), enabled: row > 0, icon: MenuIcons.RowAbove),
        Item("Insert row below", () => TableEdit(table, () => { InsertRow(table, row + 1); return (row + 1, col); }), icon: MenuIcons.RowBelow),
        Item("Insert column left", () => TableEdit(table, () => { InsertColumn(table, col); return (row, col); }), icon: MenuIcons.ColumnLeft),
        Item("Insert column right", () => TableEdit(table, () => { InsertColumn(table, col + 1); return (row, col + 1); }), icon: MenuIcons.ColumnRight),
        new Separator(),
        Item("Delete row", () => DeleteRow(table, row), icon: MenuIcons.DeleteRow),
        Item("Delete column", () => DeleteColumn(table, col), icon: MenuIcons.DeleteColumn),
        new Separator(),
        Sub("Align column", MenuIcons.AlignColumn,
            Check(Item("Default", () => TableEdit(table, () => { table.Aligns[col] = TableAlign.None; return (row, col); })), table.Aligns[col] == TableAlign.None),
            Check(Item("Left", () => TableEdit(table, () => { table.Aligns[col] = TableAlign.Left; return (row, col); })), table.Aligns[col] == TableAlign.Left),
            Check(Item("Center", () => TableEdit(table, () => { table.Aligns[col] = TableAlign.Center; return (row, col); })), table.Aligns[col] == TableAlign.Center),
            Check(Item("Right", () => TableEdit(table, () => { table.Aligns[col] = TableAlign.Right; return (row, col); })), table.Aligns[col] == TableAlign.Right)),
        new Separator(),
        Item("Delete table", () => RemoveBlock(table, focusNext: true), icon: MenuIcons.DeleteTable));

    // ---------------------------------------------------------------- table operations

    private void TableEdit(TableBlock table, Func<(int Row, int Col)> edit) => Structural(() =>
    {
        var (r, c) = edit();
        r = Math.Clamp(r, 0, table.Rows.Count - 1);
        c = Math.Clamp(c, 0, table.ColumnCount - 1);
        return (table.Rows[r][c], 0);
    });

    internal static void InsertRow(TableBlock table, int index) =>
        table.Rows.Insert(Math.Clamp(index, 1, table.Rows.Count), [.. Enumerable.Range(0, table.ColumnCount).Select(_ => new RichText())]);

    internal static void InsertColumn(TableBlock table, int index)
    {
        index = Math.Clamp(index, 0, table.ColumnCount);
        table.Aligns.Insert(index, TableAlign.None);
        foreach (var row in table.Rows) row.Insert(index, new RichText());
    }

    private void DeleteRow(TableBlock table, int row)
    {
        if (table.Rows.Count <= 1)
        {
            RemoveBlock(table, focusNext: true);
            return;
        }
        TableEdit(table, () => { table.Rows.RemoveAt(row); return (Math.Min(row, table.Rows.Count - 1), 0); });
    }

    private void DeleteColumn(TableBlock table, int col)
    {
        if (table.ColumnCount <= 1)
        {
            RemoveBlock(table, focusNext: true);
            return;
        }
        TableEdit(table, () =>
        {
            table.Aligns.RemoveAt(col);
            foreach (var row in table.Rows) row.RemoveAt(col);
            return (0, Math.Min(col, table.ColumnCount - 1));
        });
    }

    // ---------------------------------------------------------------- block commands

    private void SetBlockStyle(TextualBlock block, int headingLevel)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var offset = _current is InlineEditor ie && ReferenceEquals(ie.Text, block.Text) ? ie.CaretOffset : 0;
        Structural(() =>
        {
            var idx = loc.Container.IndexOf(block);
            loc.Container[idx] = headingLevel == 0 ? new ParagraphBlock(block.Text) : new HeadingBlock(headingLevel, block.Text);
            return (block.Text, offset);
        });
    }

    private void ToggleList(TextualBlock block, bool ordered)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var offset = _current is InlineEditor ie && ReferenceEquals(ie.Text, block.Text) ? ie.CaretOffset : 0;
        Structural(() =>
        {
            if (ItemHead(block, loc) is { } head)
            {
                if (head.List.Ordered == ordered) OutdentItem(head.List, head.Item, loc);
                else head.List.Ordered = ordered;
                return (block.Text, offset);
            }
            var idx = loc.Container.IndexOf(block);
            var newItem = new ListItem();
            newItem.Children.Add(block is HeadingBlock ? new ParagraphBlock(block.Text) : block);
            var nl = new ListBlock { Ordered = ordered };
            nl.Items.Add(newItem);
            loc.Container[idx] = nl;
            MergeWithNext(loc.Container, idx - 1);
            return (block.Text, offset);
        });
    }

    private void ToggleQuote(TextualBlock block)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var offset = _current is InlineEditor ie && ReferenceEquals(ie.Text, block.Text) ? ie.CaretOffset : 0;
        Structural(() =>
        {
            if (loc.ParentBlock is QuoteBlock quote && loc.Parent is { } quoteLoc)
            {
                // Split the quote around this block.
                var idx = quote.Children.IndexOf(block);
                var after = quote.Children.Skip(idx + 1).ToList();
                quote.Children.RemoveRange(idx, quote.Children.Count - idx);
                var qi = quoteLoc.Container.IndexOf(quote);
                var insert = new List<Block> { block };
                if (after.Count > 0)
                {
                    var rest = new QuoteBlock();
                    rest.Children.AddRange(after);
                    insert.Add(rest);
                }
                quoteLoc.Container.InsertRange(qi + 1, insert);
                if (quote.Children.Count == 0) quoteLoc.Container.Remove(quote);
                return (block.Text, offset);
            }
            var i = loc.Container.IndexOf(block);
            if (i > 0 && loc.Container[i - 1] is QuoteBlock prevQuote)
            {
                prevQuote.Children.Add(block);
                loc.Container.RemoveAt(i);
            }
            else
            {
                var q = new QuoteBlock();
                q.Children.Add(block);
                loc.Container[i] = q;
            }
            return (block.Text, offset);
        });
    }

    /// <summary>Inserts a block after the block containing <paramref name="view"/> (replacing it if it is an empty paragraph).</summary>
    private void InsertBlockNear(IEditableView view, Block newBlock)
    {
        if (Locate(view) is not { } at) return;
        Structural(() =>
        {
            var container = at.Loc.Container;
            var idx = container.IndexOf(at.Block);
            if (at.Block is ParagraphBlock { Text.IsEmpty: true }) container[idx] = newBlock;
            else container.Insert(++idx, newBlock);
            // Keep somewhere to type after non-text blocks.
            if (newBlock is not TextualBlock && (idx + 1 >= container.Count || container[idx + 1] is not TextualBlock))
                container.Insert(idx + 1, new ParagraphBlock());
            return newBlock switch
            {
                TableBlock t => (t.Rows[0][0], int.MaxValue),
                ListBlock l => (KeyOf(l.Items[0].Children[0]), 0),
                QuoteBlock q => (KeyOf(q.Children[0]), 0),
                RuleBlock => (container[idx + 1] is { } next ? KeyOf(next) : newBlock, 0),
                _ => (KeyOf(newBlock), 0),
            };
        });
    }

    private void InsertListNear(IEditableView view, bool ordered)
    {
        var list = new ListBlock { Ordered = ordered };
        var item = new ListItem();
        item.Children.Add(new ParagraphBlock());
        list.Items.Add(item);
        InsertBlockNear(view, list);
    }

    private void InsertQuoteNear(IEditableView view)
    {
        var quote = new QuoteBlock();
        quote.Children.Add(new ParagraphBlock());
        InsertBlockNear(view, quote);
    }

    private async Task InsertTableAsync(IEditableView view)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var result = await Views.Dialogs.PromptAsync(owner, "Insert table", "Insert",
            new Views.DialogField("Columns", "3"), new Views.DialogField("Body rows", "2"));
        if (result is null) return;
        var cols = int.TryParse(result[0], out var c) ? Math.Clamp(c, 1, 50) : 3;
        var rows = int.TryParse(result[1], out var r) ? Math.Clamp(r, 0, 500) : 2;
        InsertBlockNear(view, TableBlock.Create(cols, rows));
    }

    private async Task InsertImageAsync(IEditableView view)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var info = await ImageDialogAsync(owner, null);
        if (info is null || info.Url.Length == 0) return;
        var p = new ParagraphBlock(new RichText(RichText.ObjectChar.ToString(), InlineStyle.Plain with { Image = info }));
        InsertBlockNear(view, p);
    }

    private async Task EditInlineImageAsync(InlineEditor editor, int index)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || editor.ImageAt(index) is not { } info) return;
        var result = await ImageDialogAsync(owner, info);
        if (result is null) return;
        editor.ReplaceImage(index, result.Url.Length == 0 ? null : result);
    }
}
