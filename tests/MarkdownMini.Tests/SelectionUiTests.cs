using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Editors;
using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

/// <summary>Selections that span several blocks in the WYSIWYG editor.</summary>
public class SelectionUiTests
{
    private const RawInputModifiers Shift = RawInputModifiers.Shift;
    private static readonly RawInputModifiers Cmd = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static (Window Window, WysiwygEditor Editor) MakeEditor(string markdown)
    {
        var editor = new WysiwygEditor();
        editor.Load(markdown);
        var window = new Window { Width = 800, Height = 600, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        editor.FocusEditor();
        Dispatcher.UIThread.RunJobs();
        return (window, editor);
    }

    private static void Type(Window w, string text)
    {
        foreach (var c in text)
        {
            w.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            w.KeyPress(key, mods, PhysicalKey.None, null);
            w.KeyRelease(key, mods, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Undo(WysiwygEditor editor)
    {
        editor.Undo();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window w, Point at, MouseButton button = MouseButton.Left, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.MouseMove(at, mods);
        w.MouseDown(at, button, mods);
        w.MouseUp(at, button, mods);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A point just right of the caret position at an offset, in window coordinates.</summary>
    private static Point At(Window w, WysiwygEditor editor, int view, int offset)
    {
        Dispatcher.UIThread.RunJobs();
        var v = editor.GetVisualDescendants().OfType<IEditableView>().ElementAt(view);
        var rect = v.CaretRectAt(offset);
        return v.Control.TranslatePoint(new Point(rect.X + 1, rect.Center.Y), w)!.Value;
    }

    private static void Drag(Window w, Point from, Point to, bool release = true)
    {
        w.MouseMove(from);
        w.MouseDown(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        for (var i = 1; i <= 5; i++)
        {
            w.MouseMove(from + (to - from) * (i / 5.0), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
        }
        if (release) w.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static string Clipboard(Window w)
    {
        var text = w.Clipboard!.TryGetTextAsync();
        Dispatcher.UIThread.RunJobs();
        return (text.GetAwaiter().GetResult() ?? "").Replace("\r", "");
    }

    private static string? Selected(WysiwygEditor editor) => editor.Range is { } range
        ? string.Join("|", range.Covered().Select(c => (c.Leaf.Text?.Text ?? c.Leaf.Code ?? "")[c.From..c.To]))
        : null;

    private const string Three = "one\n\ntwo\n\nthree\n";

    [AvaloniaFact]
    public void DraggingSelectsAcrossBlocks_AndTypingReplaces()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Assert.Equal("ne|two|th", Selected(editor));
        Type(w, "X");
        Assert.Equal("oXree\n", editor.GetMarkdown());
        Type(w, "Y");
        Assert.Equal("oXYree\n", editor.GetMarkdown());
        Undo(editor);
        Undo(editor);
        Assert.Equal(Three, editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DraggingBackToWhereItStarted_IsAnOrdinarySelection()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2), release: false);
        Assert.True(editor.HasRange);
        var end = At(w, editor, 0, 3);
        w.MouseMove(end, RawInputModifiers.LeftMouseButton);
        w.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.HasRange);
        Type(w, "X");
        Assert.Equal("oX\n\ntwo\n\nthree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DraggingUpwards()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 2, 2), At(w, editor, 0, 1));
        Assert.Equal("ne|two|th", Selected(editor));
        Press(w, Key.Delete);
        Assert.Equal("oree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ClickClearsTheSelection()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Click(w, At(w, editor, 1, 1));
        Assert.False(editor.HasRange);
        Type(w, "X");
        Assert.Equal("one\n\ntXwo\n\nthree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftClickExtends()
    {
        var (w, editor) = MakeEditor(Three);
        Press(w, Key.Right);
        Click(w, At(w, editor, 2, 2), mods: Shift);
        Assert.Equal("ne|two|th", Selected(editor));
        Click(w, At(w, editor, 1, 1), mods: Shift);
        Assert.Equal("ne|t", Selected(editor));
    }

    [AvaloniaFact]
    public void ShiftArrowsCrossBlocks()
    {
        var (w, editor) = MakeEditor(Three);
        Press(w, Key.Right, times: 2);
        Press(w, Key.Right, Shift);
        Assert.False(editor.HasRange);
        Press(w, Key.Right, Shift);
        Assert.Equal("e|", Selected(editor));
        Press(w, Key.Right, Shift, 2);
        Assert.Equal("e|tw", Selected(editor));
        Press(w, Key.Down, Shift);
        Assert.StartsWith("e|two|t", Selected(editor));
        Press(w, Key.End, Shift);
        Assert.Equal("e|two|three", Selected(editor));
        Press(w, Key.Up, Shift, 2);
        Assert.False(editor.HasRange);
        Press(w, Key.End, Cmd | Shift);
        Assert.Equal("e|two|three", Selected(editor));
        Press(w, Key.Home, Cmd | Shift);
        Assert.False(editor.HasRange);
        Press(w, Key.Back);
        Assert.Equal("e\n\ntwo\n\nthree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftLeftGoesIntoTheBlockBefore()
    {
        var (w, editor) = MakeEditor(Three);
        Press(w, Key.Down);
        Press(w, Key.Home);
        Press(w, Key.Left, Shift, 2);
        Assert.Equal("e|", Selected(editor));
        Press(w, Key.Back);
        Assert.Equal("on\n\ntwo\n\nthree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ArrowsCollapseTheSelection()
    {
        var (w, editor) = MakeEditor(Three);
        Press(w, Key.Right, Shift, 5);
        Assert.Equal("one|t", Selected(editor));
        Press(w, Key.Right);
        Assert.False(editor.HasRange);
        Type(w, "X");
        Assert.Equal("one\n\ntXwo\n\nthree\n", editor.GetMarkdown());
        Press(w, Key.Left, Shift, 4);
        Assert.Equal("e|tX", Selected(editor));
        Press(w, Key.Left);
        Type(w, "Y");
        Assert.Equal("onYe\n\ntXwo\n\nthree\n", editor.GetMarkdown());
        Press(w, Key.Right, Shift, 3);
        Press(w, Key.Escape);
        Type(w, "Z");
        Assert.Equal("onYe\n\ntZXwo\n\nthree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void SelectAll_DeletesEverything()
    {
        const string markdown = "# Title\n\n- a\n- b\n\n```\ncode\n```\n\n| a | b |\n| - | - |\n| c | d |\n";
        var (w, editor) = MakeEditor(markdown);
        Press(w, Key.A, Cmd);
        Assert.True(editor.Range!.IsWholeDocument);
        Press(w, Key.Delete);
        Assert.Equal("", editor.GetMarkdown());
        Type(w, "hi");
        Assert.Equal("hi", editor.GetMarkdown().Trim());
        Undo(editor);
        Undo(editor);
        Assert.Equal(markdown, editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void SelectAll_TypeOver_KeepsLinkDefinitions()
    {
        var (w, editor) = MakeEditor("a [link][r]\n\n[r]: http://example.com\n\nlast\n");
        Press(w, Key.A, Cmd);
        Press(w, Key.Delete);
        Type(w, "hi");
        Assert.Contains("[r]: http://example.com", editor.GetMarkdown());
        Assert.Equal(0, editor.Sync.FullRewrites);
    }

    [AvaloniaFact]
    public void Screenshots()
    {
        var outDir = Environment.GetEnvironmentVariable("MDMINI_SCREENSHOTS");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        var markdown = "# Title of the document\n\nA paragraph with **bold** text that is long enough to be wrapped, because it goes on and on until it doesn't fit on one line any more.\n\n- one\n- two\n  - nested\n\n> quote\n\n"
            + Table + "\n---\n\n```cs\nvar one = 1;\n\nvar two = 2;\n```\n\nlast paragraph\n";
        foreach (var dark in new[] { false, true })
        {
            Application.Current!.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            void Save(string name, Func<Window, WysiwygEditor, (Point From, Point To)> drag)
            {
                var (w, editor) = MakeEditor(markdown);
                w.Height = 900;
                Dispatcher.UIThread.RunJobs();
                var (from, to) = drag(w, editor);
                Drag(w, from, to);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                w.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"selection-{name}-{(dark ? "dark" : "light")}.png"));
                w.Close();
            }
            Save("rows", (w, e) => (At(w, e, 0, 6), At(w, e, 10, 0)));
            Save("all", (w, e) => (At(w, e, 1, 20), At(w, e, 17, 4)));
            Save("code", (w, e) => (At(w, e, 1, 20), At(w, e, 16, 18)));
            Save("cells", (w, e) => (At(w, e, 7, 0), At(w, e, 11, 0)));

            // Right-click menus, with a submenu open where one is named.
            void SaveMenu(string name, int view, string? submenu)
            {
                var (w, editor) = MakeEditor(markdown);
                w.Height = 1000;
                Dispatcher.UIThread.RunJobs();
                Click(w, At(w, editor, view, 1), MouseButton.Right);
                if (submenu is not null)
                {
                    var item = w.GetVisualDescendants().OfType<MenuItem>().Single(i => i.Header as string == submenu);
                    Click(w, item.TranslatePoint(new Rect(item.Bounds.Size).Center, w)!.Value);
                }
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                w.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"menu-{name}-{(dark ? "dark" : "light")}.png"));
                w.Close();
            }
            SaveMenu("text", 1, "Insert");
            SaveMenu("table", 10, "Table");
            SaveMenu("list", 2, "Paragraph style");
        }
        Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
    }

    [AvaloniaFact]
    public void SelectAll_FirstSelectsTheCellOrCode()
    {
        var (w, editor) = MakeEditor("| a | bcd |\n| - | - |\n| c | d |\n\n```\ncode\n```\n");
        Press(w, Key.A, Cmd);
        Assert.False(editor.HasRange);
        Press(w, Key.A, Cmd);
        Assert.True(editor.Range!.IsWholeDocument);
        Press(w, Key.Right); // into the code
        Press(w, Key.A, Cmd);
        Assert.False(editor.HasRange);
        Press(w, Key.A, Cmd);
        Assert.True(editor.Range!.IsWholeDocument);
    }

    [AvaloniaFact]
    public void CopyPutsMarkdownOnTheClipboard_AndPasteKeepsStructure()
    {
        const string markdown = "# Title\n\n- **a**\n- b\n\nend\n";
        var (w, editor) = MakeEditor(markdown);
        Press(w, Key.Right, times: 2);
        Press(w, Key.Right, Shift, 7);
        Press(w, Key.C, Cmd);
        Assert.True(editor.HasRange);
        Assert.Equal("# tle\n\n- **a**\n- b", Clipboard(w));
        Press(w, Key.Right);
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.V, Cmd);
        Assert.Equal("# Title\n\n- **a**\n- b\n\nend\n\n# tle\n\n- **a**\n- b\n", editor.GetMarkdown());
        Undo(editor);
        Assert.Equal(markdown, editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void CutAndPasteMovesBlocks()
    {
        var (w, editor) = MakeEditor(Three);
        Press(w, Key.Right, Shift, 7);
        Assert.Equal("one|two", Selected(editor));
        Press(w, Key.X, Cmd);
        Assert.DoesNotContain("one", editor.GetMarkdown());
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.V, Cmd);
        Assert.Equal("threeone\n\ntwo", editor.GetMarkdown().Trim());
    }

    [AvaloniaFact]
    public void PastingPlainTextOverTheSelection()
    {
        var (w, editor) = MakeEditor(Three);
        _ = w.Clipboard!.SetTextAsync("x *y*\r\nz");
        Dispatcher.UIThread.RunJobs();
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Press(w, Key.V, Cmd);
        Assert.Equal("ox \\*y\\*\n\nzree\n", editor.GetMarkdown());
        Undo(editor);
        Assert.Equal(Three, editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BoldTogglesOverTheSelection_AndKeepsIt()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Press(w, Key.B, Cmd);
        Assert.Equal("o**ne**\n\n**two**\n\n**th**ree\n", editor.GetMarkdown());
        Assert.Equal("ne|two|th", Selected(editor));
        Press(w, Key.B, Cmd);
        Assert.Equal(Three, editor.GetMarkdown());
        Press(w, Key.Back);
        Assert.Equal("oree\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EnterReplacesTheSelectionByABreak_InOneUndoStep()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Press(w, Key.Enter);
        Assert.Equal("o\n\nree\n", editor.GetMarkdown());
        Undo(editor);
        Assert.Equal(Three, editor.GetMarkdown());
    }

    private const string WithCode = "para\n\n```\none\ntwo\n```\n\nafter\n";

    [AvaloniaFact]
    public void DraggingIntoCode_SelectsPartOfIt()
    {
        var (w, editor) = MakeEditor(WithCode);
        Drag(w, At(w, editor, 0, 2), At(w, editor, 1, 5));
        Assert.Equal("ra|one\nt", Selected(editor));
        Press(w, Key.Delete);
        Assert.Equal("pa\n\n```\nwo\n```\n\nafter\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DraggingOutOfCode()
    {
        var (w, editor) = MakeEditor(WithCode);
        Drag(w, At(w, editor, 1, 5), At(w, editor, 2, 2));
        Assert.Equal("wo|af", Selected(editor));
        Type(w, "X");
        Assert.Equal("para\n\n```\none\ntX\n```\n\nter\n", editor.GetMarkdown());
        Type(w, "Y");
        Assert.Equal("para\n\n```\none\ntXY\n```\n\nter\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DraggingWithinCode()
    {
        var (w, editor) = MakeEditor(WithCode);
        Drag(w, At(w, editor, 1, 1), At(w, editor, 1, 5));
        Assert.False(editor.HasRange);
        Type(w, "X");
        Assert.Equal("para\n\n```\noXwo\n```\n\nafter\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftArrowsGoThroughCodeAndRules()
    {
        var (w, editor) = MakeEditor("a\n\n```\none\n```\n\n---\n\nb\n");
        Press(w, Key.Right, Shift, 6);
        Assert.Equal("a|one|", Selected(editor));
        Press(w, Key.Right, Shift, 2);
        Assert.Equal("a|one||b", Selected(editor));
        Press(w, Key.Delete);
        Assert.Equal("", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftDownFromInsideCode()
    {
        var (w, editor) = MakeEditor("```\none\ntwo\n```\n\nafter\n");
        Press(w, Key.Right);
        Press(w, Key.Down, Shift);
        Assert.False(editor.HasRange);
        Press(w, Key.Down, Shift);
        Assert.StartsWith("ne\ntwo|", Selected(editor));
        Press(w, Key.Up, Shift);
        Assert.False(editor.HasRange);
    }

    private const string Table = "| a | b | c |\n| - | - | - |\n| d | e | f |\n| g | h | i |\n";

    [AvaloniaFact]
    public void DraggingOverCells_SelectsARectangle()
    {
        var (w, editor) = MakeEditor(Table);
        Drag(w, At(w, editor, 1, 0), At(w, editor, 5, 0));
        Assert.Equal("b|c|e|f", Selected(editor));
        Press(w, Key.C, Cmd);
        Assert.Equal("| b   | c   |\n| --- | --- |\n| e   | f   |", Clipboard(w));
        Press(w, Key.Delete);
        Assert.Equal("| a |  |  |\n| - | - | - |\n| d |  |  |\n| g | h | i |\n", editor.GetMarkdown());

        // ...and pasting it overwrites cells, from the caret's.
        Press(w, Key.V, Cmd);
        Assert.Equal(Table, editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftArrowsSelectCells_ThenRows()
    {
        var (w, editor) = MakeEditor(Table + "\nafter\n");
        Press(w, Key.Right, Shift, 2); // the cell's text, then the next cell
        Assert.Equal("a|b", Selected(editor));
        Press(w, Key.Down, Shift);
        Assert.Equal("a|b|d|e", Selected(editor));
        Press(w, Key.End, Shift);
        Assert.Equal("a|b|c|d|e|f", Selected(editor));
        Press(w, Key.Down, Shift, 2);
        Assert.StartsWith("a|b|c|d|e|f|g|h|i|", Selected(editor));
        Press(w, Key.Up, Shift);
        Assert.Equal("a|b|c|d|e|f|g|h|i", Selected(editor));
    }

    [AvaloniaFact]
    public void DraggingFromTextIntoATable_SelectsRows()
    {
        var (w, editor) = MakeEditor("para\n\n" + Table);
        Drag(w, At(w, editor, 0, 2), At(w, editor, 5, 0));
        Assert.Equal("ra|a|b|c|d|e|f", Selected(editor));
        Press(w, Key.Up, Shift);
        Assert.Equal("ra|a|b|c", Selected(editor));
        Press(w, Key.Down, Shift);
        Press(w, Key.Delete);
        Assert.Equal("pa\n\n|  |  |  |\n| - | - | - |\n|  |  |  |\n| g | h | i |\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void PastingBlocksIntoACell_FlattensThem()
    {
        var (w, editor) = MakeEditor("one\n\n- two\n\n| a | b |\n| - | - |\n| c | d |\n");
        Press(w, Key.Right, Shift, 7);
        Assert.Equal("one|two", Selected(editor));
        Press(w, Key.C, Cmd);
        Click(w, At(w, editor, 2, 1));
        Press(w, Key.V, Cmd);
        Assert.Contains("| aone two | b |", editor.GetMarkdown());
        Assert.Equal(0, editor.Sync.FullRewrites);
    }

    [AvaloniaFact]
    public void RightClickOnTheSelectionKeepsIt()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 2, 2));
        Click(w, At(w, editor, 1, 1), MouseButton.Right);
        Assert.Equal("ne|two|th", Selected(editor));
    }

    [AvaloniaFact]
    public void RightClickElsewhereClearsIt()
    {
        var (w, editor) = MakeEditor(Three);
        Drag(w, At(w, editor, 0, 1), At(w, editor, 1, 2));
        Assert.True(editor.HasRange);
        Click(w, At(w, editor, 2, 2), MouseButton.Right);
        Assert.False(editor.HasRange);
    }

    /// <summary>Right-clicks at a point and clicks an item of the menu that opens.</summary>
    private static void ChooseFromMenu(Window w, Point at, string header)
    {
        Click(w, at, MouseButton.Right);
        var item = w.GetVisualDescendants().OfType<MenuItem>().Single(i => i.Header as string == header);
        Click(w, item.TranslatePoint(new Rect(item.Bounds.Size).Center, w)!.Value);
        Assert.Empty(w.GetVisualDescendants().OfType<ContextMenu>());
    }

    [AvaloniaFact]
    public void RightClickOnASelectionInOneBlock_FormatsIt()
    {
        var (w, editor) = MakeEditor("one two three\n");
        Drag(w, At(w, editor, 0, 4), At(w, editor, 0, 7));
        ChooseFromMenu(w, At(w, editor, 0, 5), "Bold");
        Assert.Equal("one **two** three\n", editor.GetMarkdown());
        ChooseFromMenu(w, At(w, editor, 0, 5), "Bold"); // it's still selected
        Assert.Equal("one two three\n", editor.GetMarkdown());
        Type(w, "X"); // and has the focus
        Assert.Equal("one X three\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void RightClickOnASelectionInATableCell_FormatsIt()
    {
        var (w, editor) = MakeEditor("| a | b |\n| --- | --- |\n| one two | c |\n");
        Drag(w, At(w, editor, 2, 4), At(w, editor, 2, 7));
        ChooseFromMenu(w, At(w, editor, 2, 5), "Bold");
        Assert.Contains("| one **two** | c |", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DismissingTheMenuKeepsTheSelection()
    {
        var (w, editor) = MakeEditor("one two three\n");
        Drag(w, At(w, editor, 0, 4), At(w, editor, 0, 7));
        Click(w, At(w, editor, 0, 5), MouseButton.Right);
        Press(w, Key.Escape);
        Assert.Empty(w.GetVisualDescendants().OfType<ContextMenu>());
        Type(w, "X");
        Assert.Equal("one X three\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void RightClickOnASelectionInACodeBlockKeepsIt()
    {
        var (w, editor) = MakeEditor("```\none two\nthree\n```\n");
        Drag(w, At(w, editor, 0, 4), At(w, editor, 0, 7));
        ChooseFromMenu(w, At(w, editor, 0, 5), "Copy");
        Assert.Equal("two", Clipboard(w));
        Type(w, "X");
        Assert.Equal("```\none X\nthree\n```\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void PasteFromTheMenuReplacesTheSelection()
    {
        var (w, editor) = MakeEditor("one two three\n");
        Drag(w, At(w, editor, 0, 0), At(w, editor, 0, 3));
        Press(w, Key.C, Cmd);
        Drag(w, At(w, editor, 0, 4), At(w, editor, 0, 7));
        ChooseFromMenu(w, At(w, editor, 0, 5), "Paste");
        Assert.Equal("one one three\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BoldFromTheMenuWithoutASelection_AppliesToWhatIsTypedNext()
    {
        var (w, editor) = MakeEditor("one \n\ntwo\n");
        ChooseFromMenu(w, At(w, editor, 1, 3), "Bold");
        Type(w, "X");
        Assert.Equal("one \n\ntwo**X**\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void RightClickOnAWrappedLinePutsTheCaretThere()
    {
        var (w, editor) = MakeEditor(string.Join(" ", Enumerable.Repeat("word", 100)) + "\n");
        Click(w, At(w, editor, 0, 300), MouseButton.Right);
        Press(w, Key.Escape);
        var view = editor.GetVisualDescendants().OfType<IEditableView>().First();
        Assert.Equal(300, view.CaretOffset);
    }

    [AvaloniaFact]
    public async Task DraggingBelowTheWindowScrolls()
    {
        var (w, editor) = MakeEditor(string.Join("\n\n", Enumerable.Range(1, 100).Select(i => $"line {i}")) + "\n");
        var scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().First();
        var to = new Point(200, 700);
        Drag(w, At(w, editor, 0, 2), to, release: false);
        var until = DateTime.UtcNow.AddSeconds(5);
        while (scroll.Offset.Y < 200 && DateTime.UtcNow < until)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }
        w.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(scroll.Offset.Y >= 200, $"scrolled to {scroll.Offset.Y}");
        Assert.True(editor.Range!.LastIndex > 20);
    }

    [AvaloniaFact]
    public void RandomSelectionsAndKeysKeepModelAndSourceInSync()
    {
        const string sample = "# Title\n\nIntro *text* here\n\n* star\n* second\n  1. nested\n  2. more\n\n> quote\n>\n> - item\n\n"
            + "| a | b |\n| - | - |\n| c | d |\n\n---\n\n```cs\none\ntwo\n```\n\nlast [link](x)\n";
        var rng = new Random(3);
        Key[] moves = [Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End];
        Key[] edits = [Key.Back, Key.Delete, Key.Enter, Key.V, Key.X, Key.C, Key.B, Key.I];
        for (var run = 0; run < 25; run++)
        {
            var (w, editor) = MakeEditor(sample);
            var log = new List<string>();
            for (var step = 0; step < 30; step++)
            {
                var key = moves[rng.Next(moves.Length)];
                var mods = rng.Next(3) == 0 ? RawInputModifiers.None : Shift;
                if (rng.Next(6) == 0) mods |= Cmd;
                var n = rng.Next(1, 5);
                log.Add($"{mods} {key} x{n}");
                Press(w, key, mods, n);
                var before = editor.GetMarkdown();
                switch (rng.Next(6))
                {
                    case 0:
                        log.Add("type");
                        Type(w, "x");
                        break;
                    case 1 or 2:
                        var edit = edits[rng.Next(edits.Length)];
                        log.Add(edit.ToString());
                        Press(w, edit, edit is Key.Back or Key.Delete or Key.Enter ? RawInputModifiers.None : Cmd);
                        break;
                    case 3 when rng.Next(4) == 0:
                        log.Add("undo");
                        Press(w, Key.Z, Cmd);
                        break;
                }
                var context = $"run {run}: {string.Join(", ", log)}\n--- before:\n{before}\n--- after:\n{editor.GetMarkdown()}";
                Assert.True(ModelCompare.Equal(editor.Document, MarkdownParser.Parse(editor.GetMarkdown())), context);
                Assert.True(editor.Sync.FullRewrites == 0, $"{context}\n{editor.Sync.LastFallbackReport}");
            }
            w.Close();
        }
    }
}
