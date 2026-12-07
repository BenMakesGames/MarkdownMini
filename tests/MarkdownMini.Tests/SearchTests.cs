using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Documents;
using MarkdownMini.Editors;
using MarkdownMini.Markdown;
using MarkdownMini.Views;
using Xunit;

namespace MarkdownMini.Tests;

/// <summary>The find panel and the search behind it.</summary>
public class SearchTests
{
    private static List<string> Find(string markdown, string query, bool ignoreMarkup = true, bool ignoreCase = true) =>
        [.. DocumentSearch.Build(markdown, ignoreMarkup).Find(query, ignoreCase).Select(m => markdown[m.SourceStart..m.SourceEnd])];

    // ------------------------------------------------------------------ the search itself

    [Fact]
    public void IgnoringMarkup_MatchesAcrossFormatting()
    {
        const string md = "Written by Ben ~~Hendel-Doying~~ and **Ben** *Hendel*-Doying.\n";
        Assert.Equal(["Ben ~~Hendel-Doying", "Ben** *Hendel*-Doying"], Find(md, "Ben Hendel-Doying"));
        Assert.Empty(Find(md, "Ben Hendel-Doying", ignoreMarkup: false));
    }

    [Fact]
    public void IgnoringMarkup_SkipsDelimitersEscapesAndLinkTargets()
    {
        const string md = "# Title\n\nSee [the docs](https://example.com/docs) and 2 \\* 3.\n";
        Assert.Empty(Find(md, "#"));
        Assert.Empty(Find(md, "example.com"));
        Assert.Equal(["the docs"], Find(md, "the docs"));
        Assert.Equal(["2 \\* 3"], Find(md, "2 * 3"));
        Assert.Single(Find(md, "example.com", ignoreMarkup: false));
        Assert.Single(Find(md, "# Title", ignoreMarkup: false));
    }

    [Fact]
    public void IgnoringMarkup_ALineBreakInAParagraphIsASpace()
    {
        const string md = "> first line ends with Ben\n> Hendel on the next\n";
        Assert.Equal(["Ben\n> Hendel"], Find(md, "ben hendel"));
    }

    [Fact]
    public void IgnoringMarkup_MatchesDoNotSpanBlocks()
    {
        Assert.Empty(Find("one\n\ntwo\n", "one two"));
        Assert.Empty(Find("| a | b |\n|---|---|\n| c | d |\n", "a b"));
        Assert.Equal(["d"], Find("| a | b |\n|---|---|\n| c | d |\n", "d"));
    }

    [Fact]
    public void IgnoringMarkup_FindsTextInCodeBlocksInsideContainers()
    {
        const string md = "- item\n\n  ```js\n  let total = 1;\n  total += 2;\n  ```\n";
        var matches = DocumentSearch.Build(md, ignoreMarkup: true).Find("total", ignoreCase: false);
        Assert.Equal([4, 5], matches.Select(m => m.Line));
        Assert.All(matches, m => Assert.Equal("total", md[m.SourceStart..m.SourceEnd]));
    }

    [Fact]
    public void IgnoringMarkup_FindsImageAltText()
    {
        Assert.Equal(["![a red fox](fox.png)"], Find("Look: ![a red fox](fox.png)\n", "red fox"));
    }

    [Fact]
    public void CaseSensitivity()
    {
        const string md = "Apple apple APPLE\n";
        Assert.Equal(3, Find(md, "apple").Count);
        Assert.Single(Find(md, "apple", ignoreCase: false));
        Assert.Single(Find(md, "APPLE", ignoreMarkup: false, ignoreCase: false));
    }

    [Fact]
    public void Matches_CarryLineNumbersAndContext()
    {
        const string md = "intro\n\nsome **needle** here\n";
        var m = Assert.Single(DocumentSearch.Build(md, true).Find("needle", true));
        Assert.Equal(3, m.Line);
        Assert.Equal("some needle here", m.Context);
        Assert.Equal("needle", m.Context.Substring(m.ContextStart, m.ContextLength));

        var raw = Assert.Single(DocumentSearch.Build(md, false).Find("needle", true));
        Assert.Equal("some **needle** here", raw.Context);
        Assert.Equal("needle", raw.Context.Substring(raw.ContextStart, raw.ContextLength));
    }

    [Fact]
    public void Context_IsTrimmedAroundTheMatch()
    {
        var md = string.Join(" ", Enumerable.Range(0, 200).Select(i => $"w{i}")) + "\n";
        var m = Assert.Single(DocumentSearch.Build(md, true).Find("w100 ", true));
        Assert.StartsWith("…", m.Context);
        Assert.EndsWith("…", m.Context);
        Assert.Equal("w100 ", m.Context.Substring(m.ContextStart, m.ContextLength));
    }

    [Fact]
    public void Results_AreCapped()
    {
        var md = string.Concat(Enumerable.Repeat("x ", DocumentSearch.MaxMatches * 2));
        Assert.Equal(DocumentSearch.MaxMatches, DocumentSearch.Build(md, false).Find("x", true).Count);
    }

    [Fact]
    public void Cancellation_Stops()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DocumentSearch.Build("text", true, cancel.Token));
        var index = DocumentSearch.Build("text", true);
        Assert.ThrowsAny<OperationCanceledException>(() => index.Find("t", true, cancel.Token));
    }

    [Fact]
    public void CodeSourceMap_PlacesEachLineOfIndentedAndQuotedCode()
    {
        const string md = "> ```\n> a\n>   b\n> ```\n\n    four\n";
        var doc = MarkdownParser.Parse(md);
        var fenced = (CodeBlock)((QuoteBlock)doc.Blocks[0]).Children[0];
        var map = CodeSourceMap.Starts(md, fenced, fenced.Code);
        Assert.Equal(md.IndexOf('a'), map[0]);
        Assert.Equal(md.IndexOf('b'), map[fenced.Code.IndexOf('b')]);
        var indented = (CodeBlock)doc.Blocks[1];
        Assert.Equal(md.IndexOf("four"), CodeSourceMap.Starts(md, indented, indented.Code)[0]);
    }

    // ------------------------------------------------------------------ the panel

    private static MainWindow MakeWindow(string markdown, EditorMode mode = EditorMode.Wysiwyg)
    {
        var w = new MainWindow { Width = 1000, Height = 700 };
        w.Show();
        w.NewDocument();
        Settle();
        var doc = Doc(w);
        doc.SetMode(mode);
        doc.SourceEditor.SetTextPreservingUndo(markdown);
        Settle();
        return w;
    }

    private static DocumentView Doc(MainWindow w) => w.GetVisualDescendants().OfType<DocumentView>().Single();

    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Lets the debounce timer fire and the background search finish.</summary>
    private static void WaitForSearch(SearchPanel panel)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            Pump(TimeSpan.FromMilliseconds(30));
            Settle();
        } while (panel.IsBusy && DateTime.UtcNow < deadline);
        Settle();
    }

    /// <summary>Runs the dispatcher (timers included, which <c>RunJobs</c> doesn't fire) for a while.</summary>
    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        _ = Task.Delay(time).ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false));
        Dispatcher.UIThread.PushFrame(frame);
    }

    private static void Type(Window w, string text)
    {
        foreach (var c in text)
        {
            w.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        w.KeyRelease(key, mods, PhysicalKey.None, null);
        Settle();
    }

    [AvaloniaFact]
    public void CtrlF_OpensThePanel_WithBothOptionsOn_AndResultsFollowTyping()
    {
        var w = MakeWindow("Ben ~~Hendel-Doying~~ wrote this.\n\nBen again.\n");
        var panel = w.SearchPanel;
        Assert.False(panel.IsVisible);

        Press(w, Key.F, RawInputModifiers.Control);
        Assert.True(panel.IsVisible);
        Assert.True(panel.QueryBox.IsFocused);
        Assert.True(panel.IgnoreMarkupBox.IsChecked);
        Assert.True(panel.IgnoreCaseBox.IsChecked);

        Type(w, "ben");
        WaitForSearch(panel);
        Assert.Equal(2, panel.Matches.Count);
        Assert.Equal("2 matches", panel.Status);

        Type(w, " hendel-doying");
        WaitForSearch(panel);
        Assert.Single(panel.Matches);
        Assert.Equal("1 match", panel.Status);

        panel.IgnoreMarkupBox.IsChecked = false;
        WaitForSearch(panel);
        Assert.Empty(panel.Matches);
        Assert.Equal("No matches", panel.Status);

        panel.IgnoreMarkupBox.IsChecked = true;
        panel.IgnoreCaseBox.IsChecked = false;
        WaitForSearch(panel);
        Assert.Empty(panel.Matches);
    }

    [AvaloniaFact]
    public void Results_FollowEditsToTheDocument()
    {
        var w = MakeWindow("alpha\n");
        var panel = w.SearchPanel;
        w.ShowFind();
        panel.QueryBox.Text = "beta";
        WaitForSearch(panel);
        Assert.Empty(panel.Matches);

        Doc(w).SourceEditor.Document.Insert(0, "beta beta\n\n");
        WaitForSearch(panel);
        Assert.Equal(2, panel.Matches.Count);
    }

    [AvaloniaFact]
    public void Enter_SelectsTheMatchInTheWysiwygEditor_AndF3MovesOn()
    {
        var w = MakeWindow("Intro.\n\nSay **hello** there.\n\nAnd hello again.\n");
        var panel = w.SearchPanel;
        Press(w, Key.F, RawInputModifiers.Control);
        Type(w, "hello");
        WaitForSearch(panel);

        Press(w, Key.Enter);
        var editor = Doc(w).WysiwygEditor;
        var focused = Assert.IsType<InlineEditor>(w.FocusManager!.GetFocusedElement());
        Assert.Equal("Say hello there.", focused.Text.Text);
        Assert.Equal((4, 9), (Math.Min(focused.AnchorOffset, focused.CaretOffset), Math.Max(focused.AnchorOffset, focused.CaretOffset)));
        Assert.Equal(0, panel.ResultsList.SelectedIndex);

        Press(w, Key.F3);
        focused = Assert.IsType<InlineEditor>(w.FocusManager!.GetFocusedElement());
        Assert.Equal("And hello again.", focused.Text.Text);
        Assert.Equal(1, panel.ResultsList.SelectedIndex);

        Press(w, Key.F3); // wraps around
        Assert.Equal(0, panel.ResultsList.SelectedIndex);
        Press(w, Key.F3, RawInputModifiers.Shift);
        Assert.Equal(1, panel.ResultsList.SelectedIndex);
        Assert.Equal(0, editor.Sync.FullRewrites);
    }

    [AvaloniaFact]
    public void Enter_SelectsTheMatchInTheSourceEditor()
    {
        const string md = "Intro.\n\nSay **hello** there.\n";
        var w = MakeWindow(md, EditorMode.Source);
        var panel = w.SearchPanel;
        Press(w, Key.F, RawInputModifiers.Control);
        Type(w, "hello");
        WaitForSearch(panel);
        Press(w, Key.Enter);

        var source = Doc(w).SourceEditor;
        Assert.True(source.TextArea.IsFocused);
        Assert.Equal("hello", source.SelectedText);
        Assert.Equal(md.IndexOf("hello"), source.SelectionStart);
    }

    [AvaloniaFact]
    public void TheChevron_ShowsAndHidesThePanel_AndEscapeHidesIt()
    {
        var w = MakeWindow("text\n");
        var panel = w.SearchPanel;
        var toggle = w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("panelToggle"));

        toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle();
        Assert.True(panel.IsVisible);

        toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle();
        Assert.False(panel.IsVisible);

        Press(w, Key.F, RawInputModifiers.Control);
        Assert.True(panel.IsVisible);
        Press(w, Key.Escape);
        Assert.False(panel.IsVisible);
    }

    [AvaloniaFact]
    public void Results_FollowTheFileOnDisk_WhenOpenedAndReloaded()
    {
        var dir = Directory.CreateTempSubdirectory("mdmini");
        var path = Path.Combine(dir.FullName, "a.md");
        File.WriteAllText(path, "one dog\n");
        var w = MakeWindow("");
        var panel = w.SearchPanel;
        w.ShowFind();
        panel.QueryBox.Text = "dog";
        WaitForSearch(panel);
        Assert.Empty(panel.Matches);

        // Opening a file into the (pristine) tab replaces its text.
        w.OpenPath(path);
        WaitForSearch(panel);
        Assert.Single(panel.Matches);

        // Another program changes the file: the clean document reloads, and the results follow.
        File.WriteAllText(path, "dog\n\ndog **dog**\n");
        var check = Doc(w).CheckDiskAsync();
        Assert.True(check.IsCompleted);
        Assert.Equal("dog\n\ndog **dog**\n", Doc(w).GetText());
        WaitForSearch(panel);
        Assert.Equal(3, panel.Matches.Count);
        Assert.Equal([1, 3, 3], panel.Matches.Select(m => m.Line));
    }

    [AvaloniaFact]
    public void SwitchingTabs_SearchesTheNewDocument()
    {
        var w = MakeWindow("cat\n");
        var panel = w.SearchPanel;
        w.ShowFind();
        panel.QueryBox.Text = "dog";
        WaitForSearch(panel);
        Assert.Empty(panel.Matches);

        w.NewDocument();
        Settle();
        w.GetVisualDescendants().OfType<DocumentView>().Last().SourceEditor.SetTextPreservingUndo("dog dog dog\n");
        WaitForSearch(panel);
        Assert.Equal(3, panel.Matches.Count);
    }
}
