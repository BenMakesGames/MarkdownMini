#pragma warning disable CS0618 // Bitmap.Save(string) is fine for test screenshots
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Documents;
using MarkdownMini.Editors;
using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

public class UiTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine(dir, "MarkdownMini.slnx"))) dir = Path.GetDirectoryName(dir);
            return dir ?? throw new InvalidOperationException("repo root not found");
        }
    }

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

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        w.KeyRelease(key, mods, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void TypingMarkdownShortcutsBuildsStructure()
    {
        var (w, editor) = MakeEditor("");
        Type(w, "# Title");
        Press(w, Key.Enter);
        Type(w, "Some ");
        Press(w, Key.B, RawInputModifiers.Control);
        Type(w, "bold");
        Press(w, Key.B, RawInputModifiers.Control);
        Type(w, " text");
        Press(w, Key.Enter);
        Type(w, "- one");
        Press(w, Key.Enter);
        Type(w, "two");
        Press(w, Key.Enter);
        Type(w, "nested");
        Press(w, Key.Tab);
        Press(w, Key.Enter);
        Press(w, Key.Enter); // empty nested item -> outdent
        Press(w, Key.Enter); // empty top-level item -> leave list
        Type(w, "> quoted");

        Assert.Equal("# Title\n\nSome **bold** text\n\n- one\n- two\n  - nested\n\n> quoted\n", editor.GetMarkdown());
        Assert.True(editor.IsModified);
    }

    [AvaloniaFact]
    public void BackspaceMergesAndUndoRestores()
    {
        var (w, editor) = MakeEditor("first\n\nsecond\n");
        Press(w, Key.Down);
        Press(w, Key.Home);
        Press(w, Key.Back);
        Assert.Equal("firstsecond\n", editor.GetMarkdown());
        Press(w, Key.Z, RawInputModifiers.Control);
        Assert.Equal("first\n\nsecond\n", editor.GetMarkdown());
        Press(w, Key.Y, RawInputModifiers.Control);
        Assert.Equal("firstsecond\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void TableTabAddsRowsAndEditsCells()
    {
        var (w, editor) = MakeEditor("| a | b |\n| - | - |\n| 1 | 2 |\n");
        Press(w, Key.End);
        Type(w, "x");
        Press(w, Key.Tab);
        Press(w, Key.Tab);
        Press(w, Key.Tab);
        Press(w, Key.Tab); // past the last cell -> new row
        Type(w, "new");
        // The source is edited in place: no re-padding, and the new row is appended as its own line.
        Assert.Equal("| ax | b |\n| - | - |\n| 1 | 2 |\n| new |  |\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void NavigatingPastTheEndDoesNotModifyTheDocument()
    {
        var (w, editor) = MakeEditor("# Heading\n\n```\ncode\n```\n");
        Press(w, Key.Up);
        Press(w, Key.Down);
        Press(w, Key.Down);
        Press(w, Key.Down);
        Assert.False(editor.IsModified);
        Type(w, "after");
        Assert.Equal("# Heading\n\n```\ncode\n```\n\nafter\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void RemovingATableDeletesIt()
    {
        var (_, editor) = MakeEditor("before\n\n| a |\n| - |\n| 1 |\n\nafter\n");
        editor.RemoveBlock(editor.Document.Blocks.OfType<TableBlock>().Single(), focusNext: true);
        Assert.Equal("before\n\nafter\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void SwitchingModesWithoutEditsKeepsSourceVerbatim()
    {
        var doc = new DocumentView("Untitled");
        var window = new Window { Content = doc, Width = 800, Height = 600 };
        window.Show();
        const string original = "Para one\nwrapped * text.\n\n* star bullets\n";
        doc.SetMode(EditorMode.Source);
        doc.SourceEditor.Document.Text = original;
        doc.SetMode(EditorMode.Wysiwyg);
        doc.SetMode(EditorMode.Source);
        Assert.Equal(original, doc.GetText());
    }

    [AvaloniaFact]
    public async Task ExternalChangeReloadsCleanFile()
    {
        var dir = Directory.CreateTempSubdirectory("mdmini");
        var path = Path.Combine(dir.FullName, "a.md");
        await File.WriteAllTextAsync(path, "one\n");
        var doc = new DocumentView("Untitled");
        var window = new Window { Content = doc };
        window.Show();
        doc.Open(path);
        await File.WriteAllTextAsync(path, "two\n");
        await doc.CheckDiskAsync();
        Assert.Equal("two\n", doc.GetText());
        Assert.False(doc.IsDirty);

        // Our own save must not be treated as an external change.
        doc.SetMode(EditorMode.Source);
        doc.SourceEditor.Document.Insert(0, "zero ");
        Assert.True(doc.IsDirty);
        doc.SaveTo(path);
        Assert.False(doc.IsDirty);
        await doc.CheckDiskAsync();
        Assert.Equal("zero two\n", doc.GetText());
    }

    [AvaloniaFact]
    public void AboutTab_ShowsBuildVersion_AndOpensOnce()
    {
        // year . day of year . minute of day, from the csproj's build-time stamp.
        Assert.Matches(@"^\d{4}\.\d{1,3}\.\d{1,4}$", Views.AboutView.Version);

        var window = new Views.MainWindow();
        window.Show();
        window.OpenAbout();
        window.OpenAbout();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, window.TabCount);
        Assert.Equal("About — MarkdownMini", window.Title);
        window.Close();
    }

    [AvaloniaFact]
    public void Screenshots()
    {
        var outDir = Environment.GetEnvironmentVariable("MDMINI_SCREENSHOTS");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);

        var sample = Path.Combine(RepoRoot, "samples", "Welcome.md");
        foreach (var (variant, name) in new[] { (ThemeVariant.Light, "light"), (ThemeVariant.Dark, "dark") })
        {
            Application.Current!.RequestedThemeVariant = variant;
            var window = new Views.MainWindow { Width = 1000, Height = 1400 };
            window.OpenPath(sample);
            window.Show();
            for (var i = 0; i < 20; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(20);
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"wysiwyg-{name}.png"));
            window.ShowFind();
            window.SearchPanel.QueryBox.Text = "markdown";
            window.SearchPanel.SearchNow();
            for (var i = 0; i < 100 && window.SearchPanel.IsBusy; i++)
            {
                var frame = new DispatcherFrame();
                _ = Task.Delay(20).ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false));
                Dispatcher.UIThread.PushFrame(frame);
            }
            window.SearchPanel.Next();
            window.SearchPanel.Next();
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"find-{name}.png"));
            window.HideFind();
            var file = window.GetVisualDescendants().OfType<MenuItem>().First(i => i.Header as string == "_File");
            file.Open();
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"file-menu-{name}.png"));
            file.Close();
            var tabHeader = window.GetVisualDescendants().OfType<Views.TabHeader>().First();
            var at = tabHeader.TranslatePoint(new Rect(tabHeader.Bounds.Size).Center, window)!.Value;
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"tab-menu-{name}.png"));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyPress(Key.E, RawInputModifiers.Control, PhysicalKey.E, "e");
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"source-{name}.png"));
            window.KeyPress(Key.OemComma, RawInputModifiers.Control, PhysicalKey.Comma, ",");
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"settings-{name}.png"));
            window.OpenAbout();
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"about-{name}.png"));
            window.Close();
        }
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }
}
