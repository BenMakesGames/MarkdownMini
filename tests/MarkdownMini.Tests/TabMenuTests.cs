using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Views;
using Xunit;

namespace MarkdownMini.Tests;

/// <summary>The right-click menu on a tab's header.</summary>
public class TabMenuTests
{
    private static MainWindow MakeWindow()
    {
        var w = new MainWindow { Width = 900, Height = 600 };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    private static void Settle(Window w)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void RightClick(Window w, Visual target)
    {
        var at = target.TranslatePoint(new Rect(target.Bounds.Size).Center, w)!.Value;
        w.MouseDown(at, MouseButton.Right);
        w.MouseUp(at, MouseButton.Right);
        Settle(w);
    }

    private static void LeftClick(Window w, Visual target)
    {
        var at = target.TranslatePoint(new Rect(target.Bounds.Size).Center, w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Settle(w);
    }

    private static TabHeader Header(Window w, string title) =>
        w.GetVisualDescendants().OfType<TabHeader>().Single(h => h.Title == title);

    private static List<MenuItem> MenuItems(Window w) =>
        w.GetVisualDescendants().OfType<ContextMenu>().SelectMany(m => m.GetVisualDescendants().OfType<MenuItem>()).ToList();

    [AvaloniaFact]
    public void UnsavedDocument_HasTheItemsDisabled()
    {
        var w = MakeWindow();
        w.NewDocument();
        Settle(w);
        RightClick(w, Header(w, "Untitled"));
        var items = MenuItems(w);
        Assert.Equal(["Copy Path", Util.FileReveal.Label], items.Select(i => i.Header as string));
        Assert.All(items, i => Assert.False(i.IsEnabled));
    }

    [AvaloniaFact]
    public void CopyPath_PutsTheFilesPathOnTheClipboard()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mdmini-tab-{Guid.NewGuid():N}.md");
        File.WriteAllText(path, "# hi\n");
        try
        {
            var w = MakeWindow();
            w.OpenPath(path);
            Settle(w);
            RightClick(w, Header(w, Path.GetFileName(path)));
            var items = MenuItems(w);
            Assert.All(items, i => Assert.True(i.IsEnabled));
            LeftClick(w, items.Single(i => i.Header as string == "Copy Path"));
            var text = w.Clipboard!.TryGetTextAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(path, text.GetAwaiter().GetResult());
            w.Close();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void SettingsAndAboutTabs_HaveNoMenu()
    {
        var w = MakeWindow();
        w.OpenAbout();
        Settle(w);
        RightClick(w, Header(w, "About"));
        Assert.Empty(w.GetVisualDescendants().OfType<ContextMenu>());
        w.KeyPress(Key.OemComma, RawInputModifiers.Control, PhysicalKey.Comma, ",");
        Settle(w);
        RightClick(w, Header(w, "Settings"));
        Assert.Empty(w.GetVisualDescendants().OfType<ContextMenu>());
    }

    [AvaloniaFact]
    public void RightClickInTheDocument_DoesNotOpenTheTabMenu()
    {
        var w = MakeWindow();
        w.NewDocument();
        w.KeyPress(Key.E, RawInputModifiers.Control, PhysicalKey.E, "e"); // source view: its own menu, if any, isn't ours
        Settle(w);
        var editor = w.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().First();
        RightClick(w, editor);
        Assert.DoesNotContain(MenuItems(w), i => i.Header as string == "Copy Path");
    }
}
