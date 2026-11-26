using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Util;
using MarkdownMini.Views;
using Microsoft.Win32;

namespace MarkdownMini.Tests;

/// <summary>Runs the registry logic against a throwaway HKCU key, never the real file associations.</summary>
[SupportedOSPlatform("windows")]
public sealed class ShellIntegrationTests : IDisposable
{
    private const string Exe = @"C:\Apps\MarkdownMini\MarkdownMini.exe";
    private readonly string _root = $@"Software\MarkdownMiniTests\{Guid.NewGuid():N}";
    private readonly WindowsShellIntegration _shell;

    public ShellIntegrationTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        _shell = new(Registry.CurrentUser, $@"{_root}\cu\Classes", Registry.CurrentUser, $@"{_root}\lm\Classes", $@"{_root}\cu\FileExts", Exe);
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
    }

    private void Set(string path, string? name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{_root}\{path}");
        key.SetValue(name, value);
    }

    private string? Get(string path, string? name = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_root}\{path}");
        return key?.GetValue(name) as string;
    }

    private bool Exists(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_root}\{path}");
        return key is not null;
    }

    [Fact]
    public void Associate_then_unassociate_restores_previous_default()
    {
        Set(@"cu\Classes\.md", null, "Typora.md");
        Set(@"cu\Classes\Typora.md", null, "Typora file");
        Assert.False(_shell.IsAssociated);

        _shell.SetAssociated(true);
        Assert.True(_shell.IsAssociated);
        Assert.Equal($"\"{Exe}\" \"%1\"", Get($@"cu\Classes\{WindowsShellIntegration.ProgId}\shell\open\command"));

        _shell.SetAssociated(false);
        Assert.False(_shell.IsAssociated);
        Assert.Equal("Typora.md", Get(@"cu\Classes\.md"));
        Assert.Null(Get(@"cu\Classes\.md", "MarkdownMini_backup"));
        Assert.False(Exists($@"cu\Classes\{WindowsShellIntegration.ProgId}"));
    }

    [Fact]
    public void Users_protected_choice_wins_until_they_pick_us()
    {
        Set(@"cu\Classes\Typora.md", null, "Typora file");
        Set(@"cu\FileExts\.md\UserChoice", "ProgId", "Typora.md");
        _shell.SetAssociated(true);
        Assert.False(_shell.IsAssociated);
        Assert.True(_shell.UserChoiceBlocksAssociation);

        Set(@"cu\FileExts\.md\UserChoice", "ProgId", WindowsShellIntegration.ProgId); // what Windows' chooser writes
        Assert.True(_shell.IsAssociated);

        _shell.SetAssociated(false);
        Assert.False(Exists(@"cu\FileExts\.md\UserChoice")); // no dangling choice pointing at a deleted ProgId
    }

    [Fact]
    public void Choice_of_an_uninstalled_app_is_ignored_like_Explorer_does()
    {
        Set(@"cu\FileExts\.md\UserChoice", "ProgId", "Typora.md"); // Typora.md no longer registered
        _shell.SetAssociated(true);
        Assert.True(_shell.IsAssociated);
        Assert.False(_shell.UserChoiceBlocksAssociation);
    }

    [Fact]
    public void Association_from_another_exe_location_reads_as_off()
    {
        _shell.SetAssociated(true);
        var moved = new WindowsShellIntegration(Registry.CurrentUser, $@"{_root}\cu\Classes", Registry.CurrentUser, $@"{_root}\lm\Classes", $@"{_root}\cu\FileExts", @"D:\Other\MarkdownMini.exe");
        Assert.False(moved.IsAssociated);
    }

    [Fact]
    public void New_menu_uses_existing_file_type()
    {
        Set(@"lm\Classes\.md", null, "Markdown");
        Set(@"lm\Classes\Markdown", null, "Markdown file");

        _shell.SetNewMenu(true);
        Assert.True(_shell.IsNewMenuEnabled);
        Assert.Equal("", Get(@"cu\Classes\.md\ShellNew", "NullFile"));
        Assert.False(_shell.IsAssociated); // didn't hijack the association

        _shell.SetNewMenu(false);
        Assert.False(_shell.IsNewMenuEnabled);
        Assert.False(Exists(@"cu\Classes\.md\ShellNew"));
    }

    [Fact]
    public void New_menu_supplies_a_file_type_when_none_exists()
    {
        _shell.SetNewMenu(true);
        Assert.True(_shell.IsNewMenuEnabled);
        Assert.Equal("Markdown Document", Get($@"cu\Classes\{WindowsShellIntegration.ProgId}"));
    }

    [AvaloniaFact]
    public void Settings_page_toggles_drive_the_registry()
    {
        var page = new WindowsPage(_shell);
        var window = new Window { Width = 800, Height = 600, Content = page };
        window.Show();
        page.Refresh();
        Assert.False(page.AssociateToggle.IsChecked);

        Click(window, page.AssociateToggle);
        Assert.True(page.AssociateToggle.IsChecked);
        Assert.True(_shell.IsAssociated);
        Click(window, page.NewMenuToggle);
        Assert.True(_shell.IsNewMenuEnabled);

        Click(window, page.AssociateToggle);
        Assert.False(page.AssociateToggle.IsChecked);
        Assert.False(_shell.IsAssociated);
        window.Close();
    }

    // A real click on the switch's track: setting IsChecked in code would skip the Click event the page listens to.
    private static void Click(Window window, ToggleSwitch toggle)
    {
        Dispatcher.UIThread.RunJobs();
        var track = toggle.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "OuterBorder");
        var centre = track.TranslatePoint(new Point(track.Bounds.Width / 2, track.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Settings_lists_categories()
    {
        var view = new SettingsView();
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = view.GetLogicalDescendants().OfType<ListBox>().Single();
        var names = list.ItemsSource!.Cast<string>().ToList();
        Assert.Equal(OperatingSystem.IsWindows() ? ["Appearance", "Windows"] : ["Appearance"], names);
        window.Close();
    }
}
