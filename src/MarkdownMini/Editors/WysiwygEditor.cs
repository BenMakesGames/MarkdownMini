using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using MarkdownMini.Markdown;
using MarkdownMini.Util;
using MarkdownMini.Views;

namespace MarkdownMini.Editors;

/// <summary>
/// Rich (WYSIWYG) Markdown editor. The document model is the source of truth; every block is rendered by a view
/// that edits the model in place. Structural edits (splitting paragraphs, list/quote/table operations) mutate the
/// model and rebuild the views.
/// </summary>
public sealed partial class WysiwygEditor : UserControl, IInlineEditorHost, IBlockViewHost
{
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _root = new();
    private readonly Border _page;
    private readonly List<IEditableView> _focusables = [];
    private readonly Dictionary<Block, Loc> _locs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, IEditableView> _viewsByKey = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IEditableView, object> _keysByView = new(ReferenceEqualityComparer.Instance);
    private TextDocument _document = new();
    private DocumentSync _sync = new("");
    private IEditableView? _current;
    private EditKind _lastEditKind = EditKind.Other;
    private DateTime _lastEditTime;
    private IEditableView? _lastEditView;
    private bool _applying;
    private bool _stale;
    private bool _refreshPosted;
    private int? _pendingCaret;

    public WysiwygEditor()
    {
        _page = new Border
        {
            Padding = new Thickness(40, 28, 40, 120),
            MaxWidth = 900,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            Child = _root,
        };
        _page.PointerPressed += OnPagePointerPressed;
        _scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _page,
        };
        Content = _scroll;
        Focusable = false;
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        InitializeSelection();
        ContextRequested += OnContextRequested;
        ActualThemeVariantChanged += (_, _) => Background = Palette.Brush(this, "MdEditorBackground");
        AttachedToVisualTree += (_, _) =>
        {
            AppSettings.Changed += OnSettingsChanged;
            Background = Palette.Brush(this, "MdEditorBackground");
            RefreshIfStale();
            RebuildIfFontChanged();
        };
        DetachedFromVisualTree += (_, _) => AppSettings.Changed -= OnSettingsChanged;
        Attach(_document);
    }

    private (string? Family, double Size) _builtFont;

    private void OnSettingsChanged(object? sender, EventArgs e) => RebuildIfFontChanged();

    /// <summary>Re-renders (the model is untouched) after the WYSIWYG font settings change, keeping the caret.</summary>
    private void RebuildIfFontChanged()
    {
        if (_builtFont == Palette.WysiwygFontKey) return;
        int? caret = _current is null && _range is null ? null : CaretSourceOffset;
        Rebuild();
        if (caret is { } offset) FocusSourceOffset(offset);
    }

    private MarkdownDocument _doc => _sync.Model;

    /// <summary>Directory used to resolve relative image paths and links.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>True once the user has edited the document through this editor since it was attached.</summary>
    public bool IsModified { get; private set; }

    public event EventHandler? ContentChanged;

    /// <summary>Raised when the user follows a link to a local Markdown file.</summary>
    public event EventHandler<string>? OpenFileRequested;

    internal MarkdownDocument Document => _doc;
    internal DocumentSync Sync => _sync;

    /// <summary>The Markdown source this editor renders and edits. Shared with the source editor.</summary>
    public TextDocument TextDocument => _document;

    /// <summary>Shows (and from now on edits) <paramref name="document"/>.</summary>
    public void Attach(TextDocument document)
    {
        _document.Changed -= OnDocumentChanged;
        _document = document;
        _document.Changed += OnDocumentChanged;
        _sync = new DocumentSync(_document.Text);
        _stale = false;
        _current = null;
        IsModified = false;
        Rebuild();
    }

    /// <summary>Convenience for tests and previews: edits a private document holding <paramref name="markdown"/>.</summary>
    public void Load(string markdown) => Attach(new TextDocument(markdown));

    public string GetMarkdown() => _document.Text;

    // ================================================================== source <-> view

    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_applying) return;
        // Edited elsewhere (source editor, undo/redo, reload): re-render, keeping the caret near the change.
        var wholeReplaced = e.Offset == 0 && e.InsertionLength == _document.TextLength;
        _pendingCaret = wholeReplaced ? _pendingCaret ?? (_current is null ? null : CaretSourceOffset) : e.Offset + e.InsertionLength;
        _stale = true;
        if (_refreshPosted || !this.IsAttachedToVisualTree()) return;
        _refreshPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshPosted = false;
            RefreshIfStale();
        }, DispatcherPriority.Background);
    }

    /// <summary>Re-parses and re-renders if the source changed behind our back.</summary>
    public void RefreshIfStale()
    {
        if (!_stale) return;
        _stale = false;
        var caret = _pendingCaret;
        _pendingCaret = null;
        _sync.Reset(_document.Text);
        Rebuild();
        if (caret is { } offset) FocusSourceOffset(offset);
    }

    /// <summary>The caret position, as an offset in the Markdown source.</summary>
    public int CaretSourceOffset
    {
        get
        {
            var (view, offset) = _range is null ? (_current, _current?.CaretOffset ?? 0) : _rangeHead;
            switch (view)
            {
                case InlineEditor ie:
                {
                    var t = ie.Text;
                    var c = Math.Clamp(offset, 0, t.Length);
                    if (c < t.Length && t.SourceStartAt(c) >= 0) return t.SourceStartAt(c);
                    for (var k = c - 1; k >= 0; k--)
                        if (t.SourceEndAt(k) >= 0) return t.SourceEndAt(k) + (c - 1 - k);
                    if (t.ContentStart >= 0) return t.ContentStart;
                    break;
                }
            }
            if (view is not null && Locate(view) is { Block.HasSource: true } at) return at.Block.SourceStart;
            return 0;
        }
    }

    /// <summary>Puts the caret at the rendered position nearest to a source offset.</summary>
    public void FocusSourceOffset(int offset)
    {
        IEditableView? best = null;
        var bestPos = 0;
        var bestDistance = int.MaxValue;
        foreach (var view in _focusables)
        {
            int start, end;
            var pos = 0;
            if (view is InlineEditor ie)
            {
                var t = ie.Text;
                start = t.ContentStart;
                end = t.ContentEnd;
                if (start < 0) continue;
                while (pos < t.Length && (t.SourceEndAt(pos) < 0 || t.SourceEndAt(pos) <= offset)) pos++;
                if (pos < t.Length && t.SourceStartAt(pos) < 0) pos = t.Length;
            }
            else if (Locate(view) is { Block.HasSource: true } at)
            {
                start = at.Block.SourceStart;
                end = at.Block.SourceEnd;
            }
            else continue;
            var distance = offset < start ? start - offset : offset > end ? offset - end : 0;
            if (distance < bestDistance)
            {
                best = view;
                bestPos = distance == 0 ? pos : offset < start ? 0 : int.MaxValue;
                bestDistance = distance;
            }
        }
        ClearRange();
        if (best is null) FocusEditor();
        else
        {
            best.FocusAt(bestPos);
            Dispatcher.UIThread.Post(() => { if (best.Control.IsAttachedToVisualTree()) best.FocusAt(bestPos); }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// Selects the displayed text that comes from a range of the Markdown source (within the first block that shows
    /// any of it), scrolled into view. If none of the range is displayed, puts the caret at its start instead.
    /// </summary>
    public void SelectSourceRange(int start, int end)
    {
        RefreshIfStale();
        string? source = null;
        foreach (var view in _focusables)
        {
            int from = -1, to = -1;
            switch (view)
            {
                case InlineEditor ie:
                {
                    var t = ie.Text;
                    for (var k = 0; k < t.Length; k++)
                    {
                        int s = t.SourceStartAt(k), e = t.SourceEndAt(k);
                        if (s < 0 || e < 0 || s >= end || e <= start) continue;
                        if (from < 0) from = k;
                        to = k + 1;
                    }
                    break;
                }
                case CodeView cv:
                {
                    if (cv.Block.SourceStart > end || cv.Block.SourceEnd < start) continue;
                    var contents = cv.TextBox.Text ?? "";
                    source ??= _document.Text;
                    var map = CodeSourceMap.Starts(source, cv.Block, contents);
                    for (var k = 0; k < map.Length; k++)
                    {
                        if (map[k] < start || map[k] >= end) continue;
                        if (from < 0) from = k;
                        to = k + 1;
                    }
                    break;
                }
                default:
                    if (Locate(view) is { Block.HasSource: true } at && at.Block.SourceStart <= start && start < Math.Max(at.Block.SourceEnd, at.Block.SourceStart + 1))
                        from = to = 0;
                    break;
            }
            if (from < 0) continue;
            SetSelection((view, from), (view, to));
            var target = view;
            void Reveal() => target.Control.BringIntoView(target.CaretRectAt(to).Union(target.CaretRectAt(from)).Inflate(new Thickness(0, 24)));
            Reveal();
            Dispatcher.UIThread.Post(() => { if (target.Control.IsAttachedToVisualTree()) Reveal(); }, DispatcherPriority.Loaded);
            return;
        }
        FocusSourceOffset(start);
    }

    // ================================================================== committing edits

    /// <summary>
    /// Applies a model mutation by editing the Markdown source (the source of truth) as locally as possible.
    /// </summary>
    private void Commit(EditKind kind, Action mutate, DirectTextEdit? direct, SourceEdit? hint = null)
    {
        var edits = _sync.Commit(mutate, direct, out var modelReplaced, hint);
        if (edits.Count > 0)
        {
            var undo = _document.UndoStack;
            var now = DateTime.UtcNow;
            var continued = kind is EditKind.Typing or EditKind.Deleting && kind == _lastEditKind
                && now - _lastEditTime < TimeSpan.FromSeconds(1.5) && ReferenceEquals(_current, _lastEditView);
            _applying = true;
            try
            {
                if (continued) undo.StartContinuedUndoGroup(null);
                else undo.StartUndoGroup();
                _document.BeginUpdate();
                foreach (var e in edits.OrderByDescending(e => e.Offset))
                    _document.Replace(e.Offset, e.Length, e.Text);
                _document.EndUpdate();
                undo.EndUndoGroup();
            }
            finally
            {
                _applying = false;
            }
            _lastEditKind = kind;
            _lastEditTime = now;
            _lastEditView = _current;
            if (_document.Text != _sync.Source)
            {
                // Should never happen; resynchronise rather than drift.
                _sync.Reset(_document.Text);
                modelReplaced = true;
            }
        }
        if (modelReplaced)
        {
            var caret = CaretSourceOffset;
            Rebuild();
            FocusSourceOffset(caret);
        }
        IsModified = true;
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void EditText(InlineEditor editor, EditKind kind, Action mutate, DirectTextEdit? direct) => Commit(kind, mutate, direct);

    public void EditBlock(EditKind kind, Action mutate) => Commit(kind, mutate, null);

    public void FocusEditor()
    {
        if (_rangeFocus is not null) RefocusRange();
        else if (_current is not null && _focusables.Contains(_current)) _current.FocusAt(_current.CaretOffset);
        else _focusables.FirstOrDefault()?.FocusAt(0);
    }

    // ================================================================== building views

    private void Rebuild(object? focusKey = null, int focusOffset = 0)
    {
        ForgetRange();
        _root.Children.Clear();
        _focusables.Clear();
        _locs.Clear();
        _viewsByKey.Clear();
        _keysByView.Clear();
        _current = null;
        _builtFont = Palette.WysiwygFontKey;

        if (_doc.Blocks.Count == 0) _doc.Blocks.Add(new ParagraphBlock());
        var rootLoc = new Loc(_doc.Blocks, null, null, null);
        BuildBlocks(_doc.Blocks, rootLoc, _root.Children, tight: false);

        if (_doc.Blocks is [ParagraphBlock { Text.IsEmpty: true } only] && _viewsByKey.TryGetValue(only.Text, out var v) && v is InlineEditor ie)
            ie.Placeholder = "Start writing…";

        if (focusKey is not null) FocusKey(focusKey, focusOffset);
    }

    private void FocusKey(object key, int offset)
    {
        if (!_viewsByKey.TryGetValue(key, out var view)) return;
        view.FocusAt(offset);
        Dispatcher.UIThread.Post(() =>
        {
            if (view.Control.IsAttachedToVisualTree()) view.FocusAt(offset);
        }, DispatcherPriority.Loaded);
    }

    private void Register(IEditableView view, object key)
    {
        _focusables.Add(view);
        _viewsByKey[key] = view;
        _keysByView[view] = key;
    }

    private void BuildBlocks(List<Block> blocks, Loc parentLoc, Avalonia.Controls.Controls into, bool tight)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            // Every block in `blocks` shares the same location record (container + parent chain).
            var loc = parentLoc;
            _locs[block] = loc;
            var control = BuildBlock(block, loc, tight, isFirst: i == 0);
            into.Add(control);
        }
    }

    private Control BuildBlock(Block block, Loc loc, bool tight, bool isFirst)
    {
        switch (block)
        {
            case ParagraphBlock { Text.IsSingleImage: true } imagePara:
            {
                var view = new ImageView(this, imagePara);
                Register(view, imagePara);
                return view;
            }
            case ParagraphBlock p:
            {
                var editor = new InlineEditor(this, p.Text, InlineEditorKind.Paragraph) { Block = p, Margin = new Thickness(0, 0, 0, tight ? 2 : 12) };
                Register(editor, p.Text);
                return editor;
            }
            case HeadingBlock h:
            {
                var level = Math.Clamp(h.Level, 1, 6);
                var editor = new InlineEditor(this, h.Text, InlineEditorKind.Heading, level) { Block = h, Placeholder = $"Heading {level}" };
                Register(editor, h.Text);
                var border = new Border
                {
                    Child = editor,
                    Margin = new Thickness(0, isFirst ? 0 : level <= 2 ? 22 : 16, 0, 10),
                    Padding = new Thickness(0, 0, 0, level <= 2 ? 6 : 0),
                    BorderThickness = new Thickness(0, 0, 0, level <= 2 ? 1 : 0),
                };
                void Apply() => border.BorderBrush = Palette.Brush(border, "MdQuoteBorder");
                border.AttachedToVisualTree += (_, _) => Apply();
                border.ActualThemeVariantChanged += (_, _) => Apply();
                return border;
            }
            case CodeBlock or HtmlBlock:
            {
                var view = new CodeView(this, block);
                Register(view, block);
                return view;
            }
            case RuleBlock rule:
            {
                var view = new RuleView(this, rule);
                Register(view, rule);
                return view;
            }
            case QuoteBlock quote:
            {
                if (quote.Children.Count == 0) quote.Children.Add(new ParagraphBlock());
                var panel = new StackPanel();
                BuildBlocks(quote.Children, new Loc(quote.Children, loc, quote, null), panel.Children, tight: false);
                var border = new Border
                {
                    BorderThickness = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(14, 2, 0, 0),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = panel,
                };
                void Apply()
                {
                    border.BorderBrush = Palette.Brush(border, "MdQuoteBorder");
                }
                border.AttachedToVisualTree += (_, _) => Apply();
                border.ActualThemeVariantChanged += (_, _) => Apply();
                return border;
            }
            case ListBlock list:
                return BuildList(list, loc);
            case TableBlock table:
                return BuildTable(table);
            default:
                return new Panel();
        }
    }

    private int ListDepth(Loc loc)
    {
        var depth = 0;
        for (var l = loc; l is not null; l = l.Parent)
            if (l.ParentBlock is ListBlock) depth++;
        return depth;
    }

    private Control BuildList(ListBlock list, Loc loc)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, loc.ParentBlock is ListBlock ? 0 : 12) };
        var depth = ListDepth(loc);
        for (var i = 0; i < list.Items.Count; i++)
        {
            var item = list.Items[i];
            if (item.Children.Count == 0) item.Children.Add(new ParagraphBlock());
            var marker = new TextBlock
            {
                Text = list.Ordered ? $"{list.Start + i}." : (depth % 3) switch { 0 => "•", 1 => "◦", _ => "▪" },
                FontFamily = Palette.BodyFont,
                FontSize = Palette.BodySize,
                LineHeight = Palette.BodySize * 1.5,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, 0, 8, 0),
                MinWidth = 18,
            };
            void Apply() => marker.Foreground = Palette.Muted(marker);
            marker.AttachedToVisualTree += (_, _) => Apply();
            marker.ActualThemeVariantChanged += (_, _) => Apply();

            var content = new StackPanel();
            BuildBlocks(item.Children, new Loc(item.Children, loc, list, item), content.Children, list.Tight);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(4, 0, 0, list.Tight ? 0 : 8) };
            grid.Children.Add(marker);
            Grid.SetColumn(content, 1);
            grid.Children.Add(content);
            panel.Children.Add(grid);
        }
        return panel;
    }

    private Control BuildTable(TableBlock table)
    {
        var cols = Math.Max(1, table.ColumnCount);
        var grid = new Grid();
        for (var c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var r = 0; r < table.Rows.Count; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            while (row.Count < cols) row.Add(new RichText());
            for (var c = 0; c < cols; c++)
            {
                var align = c < table.Aligns.Count ? table.Aligns[c] : TableAlign.None;
                var editor = new InlineEditor(this, row[c], InlineEditorKind.TableCell)
                {
                    Table = table,
                    Row = r,
                    Column = c,
                    IsHeaderCell = r == 0,
                    MaxLayoutWidth = 360,
                    MinWidth = 70,
                    Alignment = align switch { TableAlign.Center => TextAlignment.Center, TableAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
                };
                Register(editor, row[c]);
                var cell = new Border
                {
                    Padding = InlineEditor.CellPadding,
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    Child = editor,
                };
                var isHeader = r == 0;
                void Apply()
                {
                    cell.BorderBrush = Palette.Brush(cell, "MdTableBorder");
                    cell.Background = isHeader ? Palette.Brush(cell, "MdTableHeader") : Brushes.Transparent;
                }
                cell.AttachedToVisualTree += (_, _) => Apply();
                cell.ActualThemeVariantChanged += (_, _) => Apply();
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        var outer = new Border { BorderThickness = new Thickness(1, 1, 0, 0), Child = grid, HorizontalAlignment = HorizontalAlignment.Left };
        void ApplyOuter() => outer.BorderBrush = Palette.Brush(outer, "MdTableBorder");
        outer.AttachedToVisualTree += (_, _) => ApplyOuter();
        outer.ActualThemeVariantChanged += (_, _) => ApplyOuter();
        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = outer,
            Margin = new Thickness(0, 0, 0, 14),
        };
    }

    // ================================================================== undo

    public bool CanUndo => _document.UndoStack.CanUndo;
    public bool CanRedo => _document.UndoStack.CanRedo;

    public void Undo()
    {
        if (_document.UndoStack.CanUndo) _document.UndoStack.Undo();
        _lastEditKind = EditKind.Other;
        RefreshIfStale();
    }

    public void Redo()
    {
        if (_document.UndoStack.CanRedo) _document.UndoStack.Redo();
        _lastEditKind = EditKind.Other;
        RefreshIfStale();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsMine(e)) return;
        var cmd = (e.KeyModifiers & PlatformKeys.Command) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (cmd && e.Key == Key.Z && !shift) { Undo(); e.Handled = true; }
        else if (cmd && (e.Key == Key.Y || (e.Key == Key.Z && shift))) { Redo(); e.Handled = true; }
        else if (_range is not null) OnRangeKeyDown(e);
    }

    // ================================================================== helpers

    private void Structural(Func<(object Key, int Offset)?> mutate, SourceEdit? hint = null)
    {
        (object Key, int Offset)? focus = null;
        var before = _sync.Model;
        Commit(EditKind.Structure, () => focus = mutate(), null, hint);
        if (!ReferenceEquals(before, _sync.Model)) return; // model was re-parsed; Commit already re-rendered
        Rebuild(focus?.Key, focus?.Offset ?? 0);
    }

    private (Block Block, Loc Loc, int Index)? Locate(IEditableView view)
    {
        Block? block = view switch
        {
            InlineEditor { Table: { } t } => t,
            InlineEditor ie => ie.Block,
            AtomicBlockView a => a.Block,
            CodeView c => c.Block,
            _ => null,
        };
        if (block is null || !_locs.TryGetValue(block, out var loc)) return null;
        return (block, loc, loc.Container.IndexOf(block));
    }

    private static TextualBlock? LastTextDeep(Block b) => b switch
    {
        ParagraphBlock { Text.IsSingleImage: true } => null,
        TextualBlock t => t,
        QuoteBlock q when q.Children.Count > 0 => LastTextDeep(q.Children[^1]),
        ListBlock l when l.Items.Count > 0 && l.Items[^1].Children.Count > 0 => LastTextDeep(l.Items[^1].Children[^1]),
        _ => null,
    };

    private static object KeyOf(Block b) => b is TextualBlock { Text.IsSingleImage: false } t ? t.Text : b;

    private object? NeighbourKey(IEditableView view, int delta)
    {
        var i = _focusables.IndexOf(view) + delta;
        return i >= 0 && i < _focusables.Count ? _keysByView[_focusables[i]] : null;
    }

    // ================================================================== IInlineEditorHost / IBlockViewHost

    public void ViewFocused(IEditableView view)
    {
        if (_rangeFocus is not null && !ReferenceEquals(_rangeFocus, view)) ClearRange();
        if (!ReferenceEquals(_current, view)) _current?.ClearSelection();
        _current = view;
        _lastEditKind = EditKind.Other;
    }

    bool IInlineEditorHost.Enter(InlineEditor editor)
    {
        if (editor.Table is { } table)
        {
            MoveToCell(table, editor.Row + 1, editor.Column, addRows: true, editor);
            return true;
        }
        if (editor.Block is not { } block || !_locs.TryGetValue(block, out var loc)) return false;
        var idx = loc.Container.IndexOf(block);
        var caret = editor.CaretOffset;

        if (block is ParagraphBlock && caret == block.Text.Length)
        {
            var text = block.Text.Text;
            var fence = FenceRegex().Match(text);
            if (fence.Success)
            {
                var code = new CodeBlock { Info = fence.Groups[2].Value };
                Structural(() => { loc.Container[idx] = code; return (code, 0); });
                return true;
            }
            if (text is "---" or "***" or "___")
            {
                var para = new ParagraphBlock();
                Structural(() =>
                {
                    loc.Container[idx] = new RuleBlock();
                    loc.Container.Insert(idx + 1, para);
                    return (para.Text, 0);
                });
                return true;
            }
        }

        if (block is ParagraphBlock && ItemHead(block, loc) is { } head)
        {
            var (list, item) = head;
            if (block.Text.IsEmpty && item.Children.Count == 1)
            {
                Structural(() => { OutdentItem(list, item, loc); return (block.Text, 0); });
                return true;
            }
            Structural(() =>
            {
                var tail = block.Text.SplitOff(caret);
                var newItem = new ListItem();
                newItem.Children.Add(new ParagraphBlock(tail));
                list.Items.Insert(list.Items.IndexOf(item) + 1, newItem);
                return (tail, 0);
            });
            return true;
        }

        if (block is ParagraphBlock && block.Text.IsEmpty && loc.ParentBlock is QuoteBlock quote && idx == loc.Container.Count - 1 && loc.Container.Count > 1 && loc.Parent is { } quoteLoc)
        {
            Structural(() =>
            {
                quote.Children.RemoveAt(idx);
                quoteLoc.Container.Insert(quoteLoc.Container.IndexOf(quote) + 1, block);
                return (block.Text, 0);
            });
            return true;
        }

        if (block is HeadingBlock && caret == 0 && !block.Text.IsEmpty)
        {
            Structural(() => { loc.Container.Insert(idx, new ParagraphBlock()); return (block.Text, 0); });
            return true;
        }

        Structural(() =>
        {
            var tail = block.Text.SplitOff(caret);
            loc.Container.Insert(idx + 1, new ParagraphBlock(tail));
            return (tail, 0);
        });
        return true;
    }

    [GeneratedRegex(@"^(```|~~~)\s*([^`\s]*)$")]
    private static partial Regex FenceRegex();

    bool IInlineEditorHost.BackspaceAtStart(InlineEditor editor)
    {
        if (editor.Table is not null || editor.Block is not { } block || !_locs.TryGetValue(block, out var loc))
        {
            Navigate(editor, NavDirection.Left, double.NaN);
            return true;
        }
        if (JoinOntoPrevious(block, loc) is { } join)
        {
            Structural(join.Run);
            return true;
        }
        if (ItemHead(block, loc) is { } head)
        {
            Structural(() => { OutdentItem(head.List, head.Item, loc); return (block.Text, 0); });
            return true;
        }
        var idx = loc.Container.IndexOf(block);
        if (loc.ParentBlock is QuoteBlock quote && idx == 0 && loc.Parent is { } quoteLoc)
        {
            Structural(() =>
            {
                quote.Children.RemoveAt(0);
                var qi = quoteLoc.Container.IndexOf(quote);
                quoteLoc.Container.Insert(qi, block);
                if (quote.Children.Count == 0) quoteLoc.Container.Remove(quote);
                return (block.Text, 0);
            });
            return true;
        }
        if (block is HeadingBlock)
        {
            Structural(() => { loc.Container[idx] = new ParagraphBlock(block.Text); return (block.Text, 0); });
            return true;
        }
        if (idx > 0)
        {
            var prev = loc.Container[idx - 1];
            if (prev is RuleBlock or ParagraphBlock { Text.IsSingleImage: true })
            {
                Structural(() => { loc.Container.RemoveAt(idx - 1); return (block.Text, 0); });
                return true;
            }
            if (block.Text.IsEmpty && NeighbourKey(editor, -1) is { } prevKey)
            {
                Structural(() => { loc.Container.RemoveAt(idx); return (prevKey, int.MaxValue); });
                return true;
            }
        }
        Navigate(editor, NavDirection.Left, double.NaN);
        return true;
    }

    bool IInlineEditorHost.DeleteAtEnd(InlineEditor editor)
    {
        if (editor.Table is not null || editor.Block is not { } block || !_locs.TryGetValue(block, out var loc)) return true;

        // Where Backspace at the start of the next line would join it onto this one, Delete does the same.
        var at = _focusables.IndexOf(editor);
        if (at >= 0 && at + 1 < _focusables.Count && _focusables[at + 1] is InlineEditor { Table: null, Block: { } nextLine }
            && _locs.TryGetValue(nextLine, out var nextLoc) && JoinOntoPrevious(nextLine, nextLoc) is { } join && ReferenceEquals(join.Target, block))
        {
            Structural(join.Run);
            return true;
        }

        var idx = loc.Container.IndexOf(block);
        if (idx + 1 >= loc.Container.Count) return true;
        var next = loc.Container[idx + 1];
        var offset = block.Text.Length;
        if (next is RuleBlock or ParagraphBlock { Text.IsSingleImage: true })
            Structural(() => { loc.Container.RemoveAt(idx + 1); return (block.Text, offset); });
        else if (next is TextualBlock t)
            Structural(() =>
            {
                block.Text.Append(t.Text);
                loc.Container.RemoveAt(idx + 1);
                return (block.Text, offset);
            });
        else if (block.Text.IsEmpty)
            Structural(() => { loc.Container.RemoveAt(idx); return (KeyOf(next), 0); });
        return true;
    }

    bool IInlineEditorHost.Tab(InlineEditor editor, bool shift)
    {
        if (editor.Table is { } table)
        {
            var cols = table.ColumnCount;
            var linear = editor.Row * cols + editor.Column + (shift ? -1 : 1);
            if (linear < 0) return true;
            MoveToCell(table, linear / cols, linear % cols, addRows: !shift, editor);
            return true;
        }
        if (editor.Block is { } block && _locs.TryGetValue(block, out var loc) && ItemHead(block, loc) is { } head)
        {
            var (list, item) = head;
            var offset = editor.CaretOffset;
            if (shift) Structural(() => { OutdentItem(list, item, loc); return (block.Text, offset); });
            else if (list.Items.IndexOf(item) > 0) Structural(() => { IndentItem(list, item); return (block.Text, offset); });
        }
        return true;
    }

    private void MoveToCell(TableBlock table, int row, int col, bool addRows, InlineEditor from)
    {
        if (row >= table.Rows.Count)
        {
            if (!addRows)
            {
                Navigate(from, NavDirection.Down, double.NaN);
                return;
            }
            Structural(() =>
            {
                var newRow = Enumerable.Range(0, table.ColumnCount).Select(_ => new RichText()).ToList();
                table.Rows.Add(newRow);
                return (newRow[Math.Clamp(col, 0, newRow.Count - 1)], 0);
            });
            return;
        }
        if (row < 0) return;
        if (_viewsByKey.TryGetValue(table.Rows[row][col], out var view)) view.FocusAt(int.MaxValue);
    }

    public void Navigate(IEditableView from, NavDirection direction, double x)
    {
        var i = _focusables.IndexOf(from);
        if (i < 0) return;

        if (from is InlineEditor { Table: { } table } cell && direction is NavDirection.Up or NavDirection.Down)
        {
            var row = cell.Row + (direction == NavDirection.Up ? -1 : 1);
            if (row >= 0 && row < table.Rows.Count && _viewsByKey.TryGetValue(table.Rows[row][cell.Column], out var target))
            {
                FocusWithX(from, target, direction, x);
                return;
            }
            // Leave the table entirely.
            var first = _focusables.IndexOf(_viewsByKey[table.Rows[0][0]]);
            var last = _focusables.IndexOf(_viewsByKey[table.Rows[^1][^1]]);
            i = direction == NavDirection.Up ? first : last;
        }

        var j = direction is NavDirection.Up or NavDirection.Left ? i - 1 : i + 1;
        if (j >= 0 && j < _focusables.Count)
        {
            FocusWithX(from, _focusables[j], direction, x);
            return;
        }

        // Past either end of the document: make sure there is somewhere to type after a table, code block, etc.
        // Empty paragraphs are never written out, so this doesn't change the content (and doesn't dirty the file).
        if (j >= _focusables.Count && _doc.Blocks.LastOrDefault() is not ParagraphBlock { Text.IsSingleImage: false })
        {
            var p = new ParagraphBlock();
            _doc.Blocks.Add(p);
            Rebuild(p.Text, 0);
        }
        else if (j < 0 && _doc.Blocks.FirstOrDefault() is not TextualBlock { Text.IsSingleImage: false })
        {
            var p = new ParagraphBlock();
            _doc.Blocks.Insert(0, p);
            Rebuild(p.Text, 0);
        }
    }

    private void FocusWithX(IEditableView from, IEditableView to, NavDirection direction, double x)
    {
        if (!double.IsNaN(x) && from.Control.TranslatePoint(new Point(x, 0), _root) is { } rootPoint
            && to.Control.TranslatePoint(new Point(0, 0), _root) is { } origin)
            to.FocusFrom(direction, rootPoint.X - origin.X);
        else
            to.FocusFrom(direction, double.NaN);
    }

    void IInlineEditorHost.AfterSpaceTyped(InlineEditor editor)
    {
        if (editor.Kind != InlineEditorKind.Paragraph || editor.Block is not ParagraphBlock block || !_locs.TryGetValue(block, out var loc)) return;
        var caret = editor.CaretOffset;
        var prefix = block.Text.Text[..caret];
        if (block.Text.All(0, caret, s => s == InlineStyle.Plain) == false) return;
        var idx = loc.Container.IndexOf(block);
        var inItemHead = ItemHead(block, loc) is not null;

        var heading = Regex.Match(prefix, @"^(#{1,6}) $");
        if (heading.Success)
        {
            Structural(() =>
            {
                block.Text.Delete(0, caret);
                loc.Container[idx] = new HeadingBlock(heading.Groups[1].Length, block.Text);
                return (block.Text, 0);
            });
            return;
        }
        if (inItemHead) return;

        var bullet = Regex.Match(prefix, @"^([-*+]) $");
        var ordered = Regex.Match(prefix, @"^(\d{1,9})([.)]) $");
        if (bullet.Success || ordered.Success)
        {
            Structural(() =>
            {
                block.Text.Delete(0, caret);
                var item = new ListItem();
                item.Children.Add(block);
                var list = new ListBlock
                {
                    Ordered = ordered.Success,
                    Bullet = bullet.Success ? bullet.Groups[1].Value[0] : '-',
                    Delimiter = ordered.Success ? ordered.Groups[2].Value[0] : '.',
                    Start = ordered.Success ? int.Parse(ordered.Groups[1].Value) : 1,
                };
                list.Items.Add(item);
                loc.Container[idx] = list;
                MergeWithNext(loc.Container, idx - 1);
                return (block.Text, 0);
            });
            return;
        }
        if (prefix == "> ")
        {
            Structural(() =>
            {
                block.Text.Delete(0, caret);
                var q = new QuoteBlock();
                q.Children.Add(block);
                loc.Container[idx] = q;
                return (block.Text, 0);
            });
        }
    }

    void IInlineEditorHost.PasteLines(InlineEditor editor, IReadOnlyList<string> lines)
    {
        if (editor.Block is not { } block || !_locs.TryGetValue(block, out var loc)) return;
        var selStart = editor.SelectionStart;
        var selEnd = editor.SelectionEnd;
        var style = editor.TypingStyle();
        Structural(() =>
        {
            var text = block.Text;
            text.Delete(selStart, selEnd - selStart);
            text.Insert(selStart, lines[0], style);
            var tail = text.SplitOff(selStart + lines[0].Length);
            var paragraphs = lines.Skip(1).Select(l => new ParagraphBlock(new RichText(l, style))).ToList();
            var last = paragraphs[^1];
            var focusOffset = last.Text.Length;
            last.Text.Append(tail);
            loc.Container.InsertRange(loc.Container.IndexOf(block) + 1, paragraphs);
            return (last.Text, focusOffset);
        });
    }

    async void IInlineEditorHost.EditLink(InlineEditor editor) => await EditLinkAsync(editor);

    private async Task EditLinkAsync(InlineEditor editor)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var existing = editor.LinkAtCaret();
        var hasSelection = editor.HasSelection;
        int selStart = editor.SelectionStart, selEnd = editor.SelectionEnd;

        var fields = new List<DialogField>();
        if (!hasSelection && existing is null) fields.Add(new DialogField("Text", "", "Link text"));
        fields.Add(new DialogField("URL", existing?.Link.Url ?? "", "https://example.com or relative/path.md"));
        fields.Add(new DialogField("Title (optional)", existing?.Link.Title ?? ""));
        var result = await Dialogs.PromptAsync(owner, existing is null ? "Insert link" : "Edit link", "OK", [.. fields]);
        if (result is null)
        {
            editor.FocusAt(editor.CaretOffset);
            return;
        }
        var url = result[^2].Trim();
        var title = result[^1].Trim();
        var target = url.Length == 0 ? null : new LinkTarget(url, title.Length == 0 ? null : title);

        editor.Focus();
        if (hasSelection)
        {
            editor.SetLink(selStart, selEnd, target);
            editor.Select(selStart, selEnd);
        }
        else if (existing is { } ex)
            editor.SetLink(ex.Start, ex.End, target);
        else if (target is not null)
        {
            var text = result[0].Length > 0 ? result[0] : url;
            editor.InsertText(text, editor.TypingStyle() with { Link = target });
        }
    }

    public async void OpenLink(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith('#')) return;
        var top = TopLevel.GetTopLevel(this);
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var abs) && abs.Scheme.Length > 1 && abs.Scheme != "file")
            {
                if (top is not null) await top.Launcher.LaunchUriAsync(abs);
                return;
            }
            var path = ImageLoader.Resolve(url, BaseDirectory);
            if (path is null) return;
            if (!File.Exists(path) && File.Exists(path + ".md")) path += ".md";
            if (Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown" or ".mkd" && File.Exists(path))
                OpenFileRequested?.Invoke(this, path);
            else if (top is not null && File.Exists(path))
                await top.Launcher.LaunchFileInfoAsync(new FileInfo(path));
        }
        catch (Exception)
        {
            // Opening a link is best-effort.
        }
    }

    // ---------------------------------------------------------------- IBlockViewHost

    public void RemoveBlock(Block block, bool focusNext)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        // A table is represented by its cells: look before the first one / after the last one.
        var firstKey = block is TableBlock t0 ? t0.Rows[0][0] : KeyOf(block);
        var lastKey = block is TableBlock t1 ? t1.Rows[^1][^1] : KeyOf(block);
        if (!_viewsByKey.TryGetValue(firstKey, out var first) || !_viewsByKey.TryGetValue(lastKey, out var last)) return;
        var neighbour = focusNext
            ? NeighbourKey(last, 1) ?? NeighbourKey(first, -1)
            : NeighbourKey(first, -1) ?? NeighbourKey(last, 1);
        Structural(() =>
        {
            var idx = loc.Container.IndexOf(block);
            if (loc.Container.Count == 1 || neighbour is null)
            {
                var p = new ParagraphBlock();
                loc.Container[idx] = p;
                return (p.Text, 0);
            }
            loc.Container.RemoveAt(idx);
            return (neighbour, focusNext ? 0 : int.MaxValue);
        });
    }

    public void InsertParagraphAfter(Block block)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var p = new ParagraphBlock();
        Structural(() =>
        {
            loc.Container.Insert(loc.Container.IndexOf(block) + 1, p);
            return (p.Text, 0);
        });
    }

    private void InsertParagraphBefore(Block block)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var p = new ParagraphBlock();
        Structural(() =>
        {
            loc.Container.Insert(loc.Container.IndexOf(block), p);
            return (p.Text, 0);
        });
    }

    public void ReplaceWithParagraph(Block block)
    {
        if (!_locs.TryGetValue(block, out var loc)) return;
        var text = block switch
        {
            CodeBlock c => new RichText(c.Code.Replace('\n', RichText.HardBreak)),
            HtmlBlock h => new RichText(h.Html.Replace('\n', RichText.HardBreak)),
            _ => new RichText(),
        };
        var p = new ParagraphBlock(text);
        Structural(() =>
        {
            loc.Container[loc.Container.IndexOf(block)] = p;
            return (p.Text, 0);
        });
    }

    public async void EditImage(ParagraphBlock block)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || !block.Text.IsSingleImage) return;
        var info = block.Text.StyleAt(0).Image!;
        var result = await ImageDialogAsync(owner, info);
        if (result is null) return;
        if (result.Url.Length == 0)
        {
            RemoveBlock(block, focusNext: true);
            return;
        }
        Structural(() =>
        {
            block.Text.ReplaceStyle(0, block.Text.StyleAt(0) with { Image = result });
            return (block, 0);
        });
    }

    private async Task<ImageInfo?> ImageDialogAsync(Window owner, ImageInfo? existing)
    {
        var result = await Dialogs.PromptAsync(owner, existing is null ? "Insert image" : "Edit image", "OK",
            new DialogField("Image file or URL", existing?.Url ?? "", "picture.png or https://…", BrowseForImage: true),
            new DialogField("Alt text", existing?.Alt ?? "", "Describe the image"),
            new DialogField("Title (optional)", existing?.Title ?? ""));
        if (result is null) return null;
        var url = result[0].Trim();
        if (BaseDirectory is not null && Path.IsPathRooted(url) && File.Exists(url))
        {
            var rel = Path.GetRelativePath(BaseDirectory, url);
            if (!rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel)) url = rel;
            url = url.Replace('\\', '/').Replace(" ", "%20");
        }
        return new ImageInfo(url, result[1].Trim(), result[2].Trim() is { Length: > 0 } t ? t : null);
    }

    // ================================================================== clicking empty space

    private void OnPagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || _focusables.Count == 0) return;
        var y = e.GetPosition(_root).Y;
        var x = e.GetPosition(_root).X;
        foreach (var view in _focusables)
        {
            if (view.Control.TranslatePoint(new Point(0, 0), _root) is not { } origin) continue;
            if (y < origin.Y + view.Control.Bounds.Height)
            {
                if (view is InlineEditor && y >= origin.Y) view.FocusFrom(NavDirection.Down, x - origin.X);
                else view.FocusAt(0);
                e.Handled = true;
                return;
            }
        }
        var last = _focusables[^1];
        if (_doc.Blocks.LastOrDefault() is not ParagraphBlock { Text.IsSingleImage: false })
            Navigate(last, NavDirection.Down, double.NaN);
        else
            last.FocusAt(int.MaxValue);
        e.Handled = true;
    }
}
