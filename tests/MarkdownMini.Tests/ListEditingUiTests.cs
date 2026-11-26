using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MarkdownMini.Editors;

namespace MarkdownMini.Tests;

/// <summary>Enter / Backspace inside lists in the WYSIWYG editor.</summary>
public class ListEditingUiTests
{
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

    [AvaloniaFact]
    public void EnterThenBackspace_BetweenOrderedItems_RemovesTheNewItem()
    {
        var (w, editor) = MakeEditor("1. one\n2. two\n");
        Press(w, Key.End);
        Press(w, Key.Enter);
        // Only changed items are rewritten, so later numbers aren't updated (they render 1, 2, 3 regardless).
        Assert.Equal("1. one\n2.\n2. two\n", editor.GetMarkdown());
        Press(w, Key.Back);
        Assert.Equal("1. one\n2. two\n", editor.GetMarkdown());

        Type(w, "!");
        Assert.Equal("1. one!\n2. two\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BackspaceAtStartOfItem_MergesIntoPreviousItem()
    {
        var (w, editor) = MakeEditor("1. one\n2. two\n3. three\n");
        Press(w, Key.Down);
        Press(w, Key.Home);
        Press(w, Key.Back);
        Assert.Equal("1. onetwo\n3. three\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EnterThenBackspace_BetweenNestedItems_KeepsNestedListWhole()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n  - c\n- d\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Enter);
        Press(w, Key.Back);
        Assert.Equal("- a\n  - b\n  - c\n- d\n", editor.GetMarkdown());
        Type(w, "!");
        Assert.Equal("- a\n  - b!\n  - c\n- d\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BackspaceAtStartOfNestedItem_MergesIntoPreviousNestedItem()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n  - c\n- d\n");
        Press(w, Key.Down, times: 2);
        Press(w, Key.Home);
        Press(w, Key.Back);
        Assert.Equal("- a\n  - bc\n- d\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BackspaceAtStartOfFirstNestedItem_WithItsOwnNestedList_JoinsTheFollowingItems()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n    - x\n  - c\n");
        Press(w, Key.Down);
        Press(w, Key.Home);
        Press(w, Key.Back);
        Assert.Equal("- ab\n  - x\n  - c\n", editor.GetMarkdown());
        Assert.Equal(0, editor.Sync.FullRewrites);
    }

    [AvaloniaFact]
    public void BackspaceOnParagraphBetweenTwoLists_JoinsTheLists()
    {
        var (w, editor) = MakeEditor("- a\n\npara\n\n- b\n");
        Press(w, Key.Down);
        Press(w, Key.Home);
        Press(w, Key.Back);
        Assert.Equal("- apara\n- b\n", editor.GetMarkdown());
        Assert.Equal(0, editor.Sync.FullRewrites);
    }

    [AvaloniaFact]
    public void DeleteAtEndOfLastItem_PullsUpFollowingParagraph()
    {
        var (w, editor) = MakeEditor("- one\n- two\n\npara\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Delete);
        Assert.Equal("- one\n- twopara\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EmptyFirstNestedItem_BackspaceRemovesIt_LeavesParentListIntact()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n  - c\n- d\n- e\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Back); // delete "b"
        // CommonMark forces a blank line before an empty first nested item; the editor must keep the list tight.
        Assert.True(editor.Document.Blocks.OfType<MarkdownMini.Markdown.ListBlock>().Single().Tight);
        Press(w, Key.Back);
        Assert.Equal("- a\n  - c\n- d\n- e\n", editor.GetMarkdown());
        Type(w, "!");
        Assert.Equal("- a!\n  - c\n- d\n- e\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EmptyOnlyNestedItem_BackspaceRemovesNestedList()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n- d\n- e\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Back);
        Press(w, Key.Back);
        Assert.Equal("- a\n- d\n- e\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EnterOnEmptyItem_LeavesList_AndContinuesNumbering()
    {
        var (w, editor) = MakeEditor("1. one\n2. two\n");
        Press(w, Key.End);
        Press(w, Key.Enter);
        Press(w, Key.Enter); // empty item -> leave the list
        Type(w, "para");
        Assert.Equal("1. one\n\npara\n\n2) two\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ShiftTabOnEmptyNestedItemWithFollowers_DoesNotLoosenParentList()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n  - c\n- d\n- e\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Back);
        Press(w, Key.Tab, RawInputModifiers.Shift);
        Type(w, "x");
        Assert.Equal("- a\n- x\n  - c\n- d\n- e\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DeleteAtEndOfItem_PullsUpNextItem()
    {
        var (w, editor) = MakeEditor("- one\n- two\n- three\n");
        Press(w, Key.End);
        Press(w, Key.Delete);
        Assert.Equal("- onetwo\n- three\n", editor.GetMarkdown());
        Type(w, "!");
        Assert.Equal("- one!two\n- three\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DeleteAtEndOfBlankItem_PullsUpNextItem()
    {
        var (w, editor) = MakeEditor("- one\n- two\n");
        Press(w, Key.End);
        Press(w, Key.Enter); // blank item between the two
        Press(w, Key.Delete);
        Assert.Equal("- one\n- two\n", editor.GetMarkdown());
        Type(w, "!");
        Assert.Equal("- one\n- !two\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DeleteAtEndOfItem_PullsUpFirstNestedItem()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n  - c\n- d\n");
        Press(w, Key.End);
        Press(w, Key.Delete);
        Assert.Equal("- ab\n  - c\n- d\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void DeleteAtEndOfLastNestedItem_PullsUpNextParentItem()
    {
        var (w, editor) = MakeEditor("- a\n  - b\n- c\n  - d\n");
        Press(w, Key.Down);
        Press(w, Key.End);
        Press(w, Key.Delete);
        Assert.Equal("- a\n  - bc\n  - d\n", editor.GetMarkdown());
    }
}
