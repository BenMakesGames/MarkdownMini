using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Markdown;
using MarkdownMini.Util;

namespace MarkdownMini.Editors;

/// <summary>
/// Selections that span several blocks. A selection inside one block belongs to that block's view; as soon as it
/// leaves the view, this takes over: the views only paint their part of it, and keys and text are handled here
/// (before they reach the focused view) until the selection is cleared.
/// </summary>
public sealed partial class WysiwygEditor
{
    /// <summary>What a multi-block selection puts on the clipboard next to the plain text, so that pasting it keeps its structure.</summary>
    private static readonly DataFormat<string> BlocksFormat = DataFormat.CreateStringApplicationFormat("MarkdownMini.Blocks");

    private readonly HashSet<IEditableView> _painted = [];
    private DocRange? _range;
    private (IEditableView View, int Offset) _rangeAnchor;
    private (IEditableView View, int Offset) _rangeHead;
    private IEditableView? _rangeFocus;
    private readonly SurrogateJoiner _surrogates = new();
    private double _rangeX = double.NaN;

    private IPointer? _dragPointer;
    private Point _dragStart;
    private bool _dragging;
    private Point _dragPoint;
    private readonly DispatcherTimer _dragScroll = new() { Interval = TimeSpan.FromMilliseconds(25) };

    private void InitializeSelection()
    {
        AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPreviewPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPreviewPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnPreviewTextInput, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, e) =>
        {
            // Focus went somewhere else in the document, e.g. to a code block's language box.
            if (_rangeFocus is { } focus && IsMine(e) && !((Visual)e.Source!).GetSelfAndVisualAncestors().Contains(focus.Control)) ClearRange();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();
    }

    /// <summary>Whether a selection spans several blocks.</summary>
    public bool HasRange => _range is not null;

    /// <summary>The selection, if it spans several blocks.</summary>
    internal DocRange? Range => _range;

    /// <summary>Events from popups opened over the editor also pass through it; those aren't for the document.</summary>
    private bool IsMine(RoutedEventArgs e) => e.Source is Visual v && this.IsVisualAncestorOf(v);

    // ================================================================== the selection

    private DocPosition PositionOf((IEditableView View, int Offset) at) => new(_keysByView[at.View], at.Offset);

    /// <summary>Selects from <paramref name="anchor"/> to <paramref name="head"/>, which may be in the same block.</summary>
    private void SetSelection((IEditableView View, int Offset) anchor, (IEditableView View, int Offset) head)
    {
        if (ReferenceEquals(anchor.View, head.View))
        {
            ClearRange();
            if (!ReferenceEquals(_current, anchor.View)) anchor.View.FocusAt(anchor.Offset);
            anchor.View.SelectRange(anchor.Offset, head.Offset);
            return;
        }
        if (DocRange.Resolve(_doc, PositionOf(anchor), PositionOf(head)) is not { } range) return;
        if (_current is null) anchor.View.FocusAt(anchor.Offset);
        _rangeFocus = _current;
        _range = range;
        _rangeAnchor = anchor;
        _rangeHead = head;

        var stale = _painted.ToHashSet();
        foreach (var (leaf, from, to) in range.Covered())
        {
            if (!_viewsByKey.TryGetValue(leaf.Key, out var view)) continue;
            view.ShowRange(new ViewRange(from, to, WholeCell: leaf.Table is not null, Continues: !ReferenceEquals(leaf, range.Last)));
            stale.Remove(view);
            _painted.Add(view);
        }
        foreach (var view in stale)
        {
            view.ShowRange(null);
            _painted.Remove(view);
        }
        _rangeFocus?.Control.InvalidateVisual(); // it doesn't show a caret now
    }

    private void ClearRange()
    {
        if (_range is null) return;
        _range = null;
        foreach (var view in _painted) view.ShowRange(null);
        _painted.Clear();
        _rangeFocus?.Control.InvalidateVisual();
        _rangeFocus = null;
        _rangeX = double.NaN;
    }

    /// <summary>Gives the keyboard focus back to the view that had it.</summary>
    private void RefocusRange()
    {
        if (_rangeFocus is not { } view) return;
        var x = _rangeX;
        view.FocusAt(view.CaretOffset);
        SetSelection(_rangeAnchor, _rangeHead); // a code block doesn't keep showing its part of it
        _rangeX = x;
    }

    /// <summary>The views are about to be replaced.</summary>
    private void ForgetRange()
    {
        _range = null;
        _rangeFocus = null;
        _rangeX = double.NaN;
        _painted.Clear();
        EndDrag();
    }

    /// <summary>Replaces the selection by the caret, at its start or end.</summary>
    private void CollapseRange(bool toEnd)
    {
        if (_range is not { } range) return;
        var (leaf, offset) = toEnd ? (range.Last, range.LastOffset) : (range.First, range.FirstOffset);
        ClearRange();
        if (_viewsByKey.TryGetValue(leaf.Key, out var view)) view.FocusAt(offset);
    }

    public void SelectAll(IEditableView view)
    {
        // In a table cell or code block, first select just that.
        var isPart = view is InlineEditor { Table: not null } or CodeView;
        var all = Math.Abs(view.CaretOffset - view.AnchorOffset) == view.Length;
        if (_focusables.Count < 2 || _range is null && isPart && !all) view.SelectRange(0, view.Length);
        else SetSelection((_focusables[0], 0), (_focusables[^1], _focusables[^1].Length));
    }

    public bool ExtendSelection(IEditableView view, CaretMove move) => MoveHead((view, view.AnchorOffset), (view, view.CaretOffset), move);

    /// <summary>Moves the end of the selection that isn't anchored. False if there is nowhere to move it to.</summary>
    private bool MoveHead((IEditableView View, int Offset) anchor, (IEditableView View, int Offset) head, CaretMove move)
    {
        var vertical = move is CaretMove.Up or CaretMove.Down;
        var x = _rangeX;
        if (vertical && double.IsNaN(x)) x = head.View.Control.TranslatePoint(head.View.CaretRectAt(head.Offset).TopLeft, _root)?.X ?? 0;

        (IEditableView View, int Offset)? target = move switch
        {
            CaretMove.DocumentStart => (_focusables[0], 0),
            CaretMove.DocumentEnd => (_focusables[^1], _focusables[^1].Length),
            _ when head.View is InlineEditor { Table: not null } cell => MoveFromCell(cell, anchor.View, move),
            _ when head.View.Move(head.Offset, move, LocalX(head.View)) is { } offset => (head.View, offset),
            _ => Neighbour(_focusables.IndexOf(head.View)),
        };
        if (target is not { } to)
        {
            // Nothing further: take the rest of this block.
            to = (head.View, move is CaretMove.Up or CaretMove.Left or CaretMove.WordLeft ? 0 : head.View.Length);
            if (to == head) return false;
        }
        SetSelection(anchor, to);
        _rangeX = vertical && HasRange ? x : double.NaN;
        to.View.Control.BringIntoView(to.View.CaretRectAt(to.Offset).Inflate(new Thickness(0, 8)));
        return true;

        double LocalX(IEditableView view) => !vertical ? double.NaN : x - (view.Control.TranslatePoint(default, _root)?.X ?? 0);

        (IEditableView, int)? Neighbour(int index)
        {
            var forward = move is CaretMove.Down or CaretMove.Right or CaretMove.WordRight;
            var i = index + (forward ? 1 : -1);
            if (index < 0 || i < 0 || i >= _focusables.Count) return null;
            var view = _focusables[i];
            return (view, view.EntryOffset(forward ? vertical ? NavDirection.Down : NavDirection.Right : vertical ? NavDirection.Up : NavDirection.Left, LocalX(view)));
        }

        (IEditableView, int)? MoveFromCell(InlineEditor cell, IEditableView anchorView, CaretMove by)
        {
            var table = cell.Table!;
            var inTable = anchorView is InlineEditor a && ReferenceEquals(a.Table, table);
            var backward = by is CaretMove.Up or CaretMove.Left or CaretMove.WordLeft or CaretMove.LineStart;
            int row = cell.Row, column = cell.Column;
            if (by is CaretMove.LineStart or CaretMove.LineEnd) column = backward ? 0 : table.ColumnCount - 1;
            else if (inTable && !vertical) column = Math.Clamp(column + (backward ? -1 : 1), 0, table.ColumnCount - 1);
            else row += backward ? -1 : 1; // whole rows
            if (row < 0) return Neighbour(_focusables.IndexOf(_viewsByKey[table.Rows[0][0]]));
            if (row >= table.Rows.Count) return Neighbour(_focusables.IndexOf(_viewsByKey[table.Rows[^1][^1]]));
            var to = _viewsByKey[table.Rows[row][column]];
            return (to, backward ? 0 : to.Length);
        }
    }

    // ================================================================== mouse

    /// <summary>The position nearest to a point (relative to the document's root panel).</summary>
    private (IEditableView View, int Offset)? HitTest(Point point)
    {
        IEditableView? best = null;
        Point bestOrigin = default;
        var bestDistance = (Y: double.MaxValue, X: double.MaxValue);
        foreach (var view in _focusables)
        {
            if (view.Control.TranslatePoint(default, _root) is not { } origin) continue;
            var size = view.Control.Bounds.Size;
            var distance = (Y: Distance(point.Y, origin.Y, size.Height), X: Distance(point.X, origin.X, size.Width));
            if (distance.CompareTo(bestDistance) >= 0) continue;
            (best, bestOrigin, bestDistance) = (view, origin, distance);
        }
        if (best is null) return null;
        if (bestDistance.Y > 0 && ReferenceEquals(best, _focusables[0]) && point.Y < bestOrigin.Y) return (best, 0);
        if (bestDistance.Y > 0 && ReferenceEquals(best, _focusables[^1]) && point.Y > bestOrigin.Y) return (best, best.Length);
        var local = point - bestOrigin;
        return (best, best.OffsetAt(local.WithY(Math.Clamp(local.Y, 1, Math.Max(1, best.Control.Bounds.Height - 1)))));

        static double Distance(double v, double start, double length) => Math.Max(0, Math.Max(start - v, v - (start + length)));
    }

    private bool IsInRange((IEditableView View, int Offset) at) => _range is { } range && range.Covered().Any(c =>
        ReferenceEquals(c.Leaf.Key, _keysByView[at.View]) && (c.Leaf.Table is not null || c.Leaf.IsAtomic || at.Offset >= c.From && at.Offset <= c.To));

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        if (!IsMine(e)) return;
        // Scroll bars, buttons, and a code block's language box.
        if (((Visual)e.Source!).GetSelfAndVisualAncestors().TakeWhile(v => v != this).Any(v => v is ScrollBar or Button || v is TextBox && v.Classes.Contains("info"))) return;

        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsRightButtonPressed)
        {
            // A right click on the selection is about the selection; elsewhere it moves the caret.
            if (HitTest(e.GetPosition(_root)) is { } at && IsInRange(at)) e.Handled = true;
            else ClearRange();
            return;
        }
        if (!properties.IsLeftButtonPressed) return;

        if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && (_range is not null || _current is not null) && HitTest(e.GetPosition(_root)) is { } to)
        {
            var anchor = _range is not null ? _rangeAnchor : (_current!, _current!.AnchorOffset);
            SetSelection(anchor, to);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else ClearRange();

        if (e.Pointer.Type != PointerType.Touch && e.ClickCount == 1)
        {
            _dragPointer = e.Pointer;
            _dragStart = e.GetPosition(_scroll);
            _dragging = false;
        }
    }

    private void OnPreviewPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragPointer is null || e.Pointer != _dragPointer) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }
        e.Handled = true;
        _dragPoint = e.GetPosition(_scroll);
        // A shaky click doesn't select anything.
        _dragging |= Math.Abs(_dragPoint.X - _dragStart.X) >= 3 || Math.Abs(_dragPoint.Y - _dragStart.Y) >= 3;
        if (!_dragging) return;
        UpdateDrag();
        if (_dragPoint.Y < 0 || _dragPoint.Y > _scroll.Bounds.Height) _dragScroll.Start();
        else _dragScroll.Stop();
    }

    private void UpdateDrag()
    {
        if (_scroll.TranslatePoint(_dragPoint, _root) is not { } point || HitTest(point) is not { } head) return;
        if (_range is not null) SetSelection(_rangeAnchor, head);
        // The press that started this has put the caret where the selection starts.
        else if (_current is not null) SetSelection((_current, _current.AnchorOffset), head);
    }

    private void ScrollWhileDragging()
    {
        if (_dragPointer?.Captured is null)
        {
            EndDrag();
            return;
        }
        var beyond = _dragPoint.Y < 0 ? _dragPoint.Y : Math.Max(0, _dragPoint.Y - _scroll.Bounds.Height);
        _scroll.Offset = _scroll.Offset.WithY(Math.Clamp(_scroll.Offset.Y + beyond / 3, 0, _scroll.ScrollBarMaximum.Y));
        UpdateDrag();
    }

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e) => EndDrag();

    private void EndDrag()
    {
        if (_dragPointer?.Captured == this) _dragPointer.Capture(null);
        _dragPointer = null;
        _dragScroll.Stop();
    }

    // ================================================================== keyboard

    private void OnPreviewTextInput(object? sender, TextInputEventArgs e)
    {
        if (!IsMine(e)) return;
        // Pair up surrogate halves before any view sees them (each arrives on its own from WM_CHAR).
        var joined = _surrogates.Feed(e.Text ?? "");
        if (joined.Length == 0)
        {
            e.Handled = true;
            return;
        }
        e.Text = joined;
        if (_range is null) return;
        e.Handled = true;
        var text = new string(joined.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length > 0) ReplaceRange(text);
    }

    private void OnRangeKeyDown(KeyEventArgs e)
    {
        var cmd = (e.KeyModifiers & PlatformKeys.Command) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var word = (e.KeyModifiers & PlatformKeys.Word) != 0;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End when shift:
                MoveHead(_rangeAnchor, _rangeHead, e.Key switch
                {
                    Key.Left => word ? CaretMove.WordLeft : CaretMove.Left,
                    Key.Right => word ? CaretMove.WordRight : CaretMove.Right,
                    Key.Up => CaretMove.Up,
                    Key.Down => CaretMove.Down,
                    Key.Home => cmd ? CaretMove.DocumentStart : CaretMove.LineStart,
                    _ => cmd ? CaretMove.DocumentEnd : CaretMove.LineEnd,
                });
                break;
            case Key.Left or Key.Up or Key.Home:
                CollapseRange(toEnd: false);
                break;
            case Key.Right or Key.Down or Key.End:
                CollapseRange(toEnd: true);
                break;
            case Key.Escape:
                var (view, offset) = _rangeHead;
                ClearRange();
                view.FocusAt(offset);
                break;
            case Key.Back or Key.Delete:
                DeleteRange();
                break;
            case Key.Enter:
                EnterOverRange(lineBreak: shift);
                break;
            case Key.Tab when !cmd:
                break; // don't replace the selection
            case Key.A when cmd:
                SelectAll(_rangeHead.View);
                break;
            case Key.B when cmd:
                ToggleRangeBold();
                break;
            case Key.I when cmd:
                ToggleRangeItalic();
                break;
            case Key.X when cmd && shift:
                ToggleRangeStrikethrough();
                break;
            case Key.OemTilde when cmd:
                ToggleRangeCode();
                break;
            case Key.K when cmd:
                break; // a link can't span blocks
            case Key.C when cmd:
                _ = CopyRangeAsync();
                break;
            case Key.X when cmd:
                _ = CutRangeAsync();
                break;
            case Key.V when cmd:
            case Key.Insert when shift:
                _ = PasteOverRangeAsync();
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    // ================================================================== editing

    /// <summary>Runs a structural edit that says where the caret goes.</summary>
    private void Structural(Func<DocPosition> mutate, SourceEdit? hint = null) => Structural(() =>
    {
        var caret = RangeEdits.Settle(_doc, mutate());
        return (caret.Key, caret.Offset);
    }, hint);

    private void DeleteRange()
    {
        if (_range is { } range) Structural(() => RangeEdits.Delete(_doc, range), RangeEdits.DirectDelete(range));
    }

    private void ReplaceRange(string text)
    {
        if (_range is not { } range) return;
        Structural(() => RangeEdits.InsertText(_doc, RangeEdits.Delete(_doc, range), text),
            RangeEdits.DirectDelete(range) is { } cut ? cut with { Text = text } : null);
    }

    /// <summary>Enter replaces the selection by a new paragraph, list item, ...; in a table it only empties the cells.</summary>
    private void EnterOverRange(bool lineBreak)
    {
        if (_range is not { } range) return;
        if (range.First is { Code: not null } && range.FirstOffset > 0 || lineBreak && range.First.Block is ParagraphBlock && range.First.Text is not null)
        {
            ReplaceRange(RichText.HardBreak.ToString());
            return;
        }
        var undo = _document.UndoStack;
        undo.StartUndoGroup();
        try
        {
            DeleteRange();
            if (_current is InlineEditor { Table: null } editor) ((IInlineEditorHost)this).Enter(editor);
        }
        finally
        {
            undo.EndUndoGroup();
        }
    }

    private void ToggleRangeBold() => ToggleRangeStyle(s => s.Bold, (s, on) => s with { Bold = on });
    private void ToggleRangeItalic() => ToggleRangeStyle(s => s.Italic, (s, on) => s with { Italic = on });
    private void ToggleRangeStrikethrough() => ToggleRangeStyle(s => s.Strikethrough, (s, on) => s with { Strikethrough = on });
    private void ToggleRangeCode() => ToggleRangeStyle(s => s.Code, (s, on) => s with { Code = on });

    private void ToggleRangeStyle(Func<InlineStyle, bool> get, Func<InlineStyle, bool, InlineStyle> set)
    {
        if (_range is not { } range) return;
        Commit(EditKind.Format, () => RangeEdits.ToggleStyle(range, get, set), null);
        if (!ReferenceEquals(_range, range)) return; // re-rendered
        foreach (var view in _painted.OfType<InlineEditor>()) view.InvalidateLayout();
    }

    // ================================================================== clipboard

    private async Task CopyRangeAsync()
    {
        if (_range is not { } range || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var markdown = RangeEdits.ToMarkdown(RangeEdits.Copy(_doc, range));
        if (markdown.Length == 0) return;
        var item = new DataTransferItem();
        item.SetText(markdown);
        item.Set(BlocksFormat, markdown);
        var data = new DataTransfer();
        data.Add(item);
        await clipboard.SetDataAsync(data);
    }

    private async Task CutRangeAsync()
    {
        var copying = CopyRangeAsync();
        DeleteRange();
        await copying;
    }

    /// <summary>The blocks on the clipboard, if it holds a multi-block selection copied from here (or another instance).</summary>
    private static async Task<List<Block>?> BlocksOnClipboardAsync(IClipboard clipboard) =>
        await clipboard.TryGetValueAsync(BlocksFormat) is { Length: > 0 } markdown ? MarkdownParser.Parse(markdown).Blocks : null;

    private async Task PasteOverRangeAsync()
    {
        if (_range is not { } range || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var blocks = await BlocksOnClipboardAsync(clipboard);
        var text = (await clipboard.TryGetTextAsync() ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (!ReferenceEquals(_range, range) || blocks is null && text.Length == 0) return;
        blocks ??= InlineEditor.CopiedText(text) is { } rich
            ? [new ParagraphBlock(rich)]
            : [.. text.Split('\n').Select(line => new ParagraphBlock(new RichText(line)))];

        Structural(() =>
        {
            if (range.Cells is { } cells && blocks is [TableBlock table]) return RangeEdits.Fill(cells, table);
            var at = RangeEdits.Delete(_doc, range);
            return at.Key is CodeBlock or HtmlBlock ? RangeEdits.InsertText(_doc, at, text) : RangeEdits.Insert(_doc, at, blocks);
        });
    }

    async Task<bool> IInlineEditorHost.TryPasteBlocksAsync(InlineEditor editor, IClipboard clipboard)
    {
        if (await BlocksOnClipboardAsync(clipboard) is not { } blocks || !_keysByView.TryGetValue(editor, out var key)) return false;
        int start = editor.SelectionStart, end = editor.SelectionEnd;
        Structural(() =>
        {
            editor.Text.Delete(start, end - start);
            return RangeEdits.Insert(_doc, new DocPosition(key, start), blocks);
        });
        return true;
    }
}
