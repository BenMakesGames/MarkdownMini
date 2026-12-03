using System.Runtime.Versioning;
using System.Security;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MarkdownMini.Util;

namespace MarkdownMini.Views;

/// <summary>The Settings tab: a category list on the left, that category's settings on the right.</summary>
public sealed class SettingsView : UserControl
{
    private readonly ListBox _categories = new() { Margin = new Thickness(12, 0), Background = Brushes.Transparent };
    private readonly ContentControl _page = new();
    private readonly List<(string Name, Control Page)> _pages = [];

    public SettingsView()
    {
        _pages.Add(("Appearance", new AppearancePage()));
        if (OperatingSystem.IsWindows()) _pages.Add(("Windows", new WindowsPage()));

        _categories.ItemsSource = _pages.Select(p => p.Name).ToList();
        _categories.SelectionChanged += (_, _) => ShowPage(_categories.SelectedIndex);

        var left = new DockPanel
        {
            Width = 200,
            Children =
            {
                Docked(new TextBlock { Text = "Settings", FontSize = 26, FontWeight = FontWeight.SemiBold, Margin = new Thickness(24, 28, 24, 16) }, Dock.Top),
                _categories,
            },
        };
        var divider = new Border { Width = 1, Background = Brushes.Gray, Opacity = 0.25 };
        var right = new ScrollViewer { Content = _page };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        grid.Children.Add(left);
        grid.Children.Add(divider);
        grid.Children.Add(right);
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(right, 2);
        Content = grid;

        _categories.SelectedIndex = 0;
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) return;
        var page = _pages[index].Page;
        if (OperatingSystem.IsWindows() && page is WindowsPage windows) windows.Refresh();
        _page.Content = new StackPanel
        {
            Margin = new Thickness(40, 28),
            MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { Detach(page) },
        };
    }

    private static Control Detach(Control page)
    {
        if (page.Parent is Panel old) old.Children.Remove(page);
        return page;
    }

    private static Control Docked(Control c, Dock dock)
    {
        DockPanel.SetDock(c, dock);
        return c;
    }

    internal static TextBlock Note(string text) => new() { Text = text, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };

    internal static TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 6) };

    /// <summary>A toggle whose label sits to its right, in place of the default On/Off text.</summary>
    internal static ToggleSwitch LabeledToggle(string label) => new() { OnContent = label, OffContent = label };
}

/// <summary>Theme and fonts, shared by every MarkdownMini window.</summary>
internal sealed class AppearancePage : StackPanel
{
    private readonly RadioButton _light = new() { Content = "Light", GroupName = "appearance" };
    private readonly RadioButton _dark = new() { Content = "Dark", GroupName = "appearance" };
    private readonly RadioButton _system = new() { Content = "Match operating system", GroupName = "appearance" };
    private bool _updating;

    public AppearancePage()
    {
        Spacing = 8;
        Children.Add(SettingsView.Heading("Theme"));
        Children.Add(_light);
        Children.Add(_dark);
        Children.Add(_system);
        Children.Add(new Border { Height = 12 });
        Children.Add(SettingsView.Heading("WYSIWYG Font"));
        Children.Add(WysiwygFont);
        Children.Add(new Border { Height = 12 });
        Children.Add(SettingsView.Heading("Source Font"));
        Children.Add(SourceFont);

        _light.IsCheckedChanged += (_, _) => Choose(_light, AppearanceMode.Light);
        _dark.IsCheckedChanged += (_, _) => Choose(_dark, AppearanceMode.Dark);
        _system.IsCheckedChanged += (_, _) => Choose(_system, AppearanceMode.System);

        Refresh();
        AttachedToVisualTree += (_, _) => AppSettings.Changed += OnSettingsChanged;
        DetachedFromVisualTree += (_, _) => AppSettings.Changed -= OnSettingsChanged;
    }

    internal FontSetting WysiwygFont { get; } = new(source: false);
    internal FontSetting SourceFont { get; } = new(source: true);

    private void OnSettingsChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        WysiwygFont.Refresh();
        SourceFont.Refresh();
        _updating = true;
        _light.IsChecked = AppSettings.Current.Appearance == AppearanceMode.Light;
        _dark.IsChecked = AppSettings.Current.Appearance == AppearanceMode.Dark;
        _system.IsChecked = AppSettings.Current.Appearance == AppearanceMode.System;
        _updating = false;
    }

    private void Choose(RadioButton button, AppearanceMode mode)
    {
        if (_updating || button.IsChecked != true || AppSettings.Current.Appearance == mode) return;
        AppSettings.Update(s => s.Appearance = mode);
    }
}

/// <summary>Font family and size for one editor, with a sample line drawn in that font.</summary>
internal sealed class FontSetting : StackPanel
{
    private const string Sample = "The quick brown fox jumps over the lazy dog. 0123456789";
    private readonly bool _source;
    private readonly List<string> _families;
    private readonly ComboBox _family = new() { Width = 280, MaxDropDownHeight = 360 };
    private readonly NumericUpDown _size = new()
    {
        Width = 130,
        Minimum = (decimal)AppSettings.MinFontSize,
        Maximum = (decimal)AppSettings.MaxFontSize,
        Increment = 1,
        FormatString = "0.#",
        ClipValueToMinMax = true,
    };
    private readonly TextBlock _sample = new() { Text = Sample, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private bool _updating;

    public FontSetting(bool source)
    {
        _source = source;
        Spacing = 6;
        _families = [DefaultLabel, .. SystemFamilies()];
        _family.ItemsSource = _families;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(_family);
        row.Children.Add(_size);
        Children.Add(row);
        Children.Add(_sample);

        _family.SelectionChanged += (_, _) =>
        {
            if (_updating || _family.SelectedItem is not string name) return;
            string? family = name == DefaultLabel ? null : name;
            if (family == CurrentFamily) return;
            AppSettings.Update(s =>
            {
                if (_source) s.SourceFont = family;
                else s.WysiwygFont = family;
            });
        };
        _size.ValueChanged += (_, e) =>
        {
            if (_updating || e.NewValue is not { } value || (double)value == CurrentSize) return;
            AppSettings.Update(s =>
            {
                if (_source) s.SourceFontSize = (double)value;
                else s.WysiwygFontSize = (double)value;
            });
        };
        Refresh();
    }

    private string DefaultLabel => _source ? "Default (monospace)" : "Default (Inter)";
    private string? CurrentFamily => _source ? AppSettings.Current.SourceFont : AppSettings.Current.WysiwygFont;
    private double CurrentSize => _source ? AppSettings.Current.SourceFontSize : AppSettings.Current.WysiwygFontSize;

    internal ComboBox FamilyBox => _family;
    internal NumericUpDown SizeBox => _size;

    private static IEnumerable<string> SystemFamilies() =>
        FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => !n.StartsWith('@')).Distinct().Order(StringComparer.CurrentCultureIgnoreCase);

    public void Refresh()
    {
        _updating = true;
        var family = CurrentFamily;
        // A font set by another instance, or since uninstalled, is still shown as chosen.
        if (family is not null && !_families.Contains(family))
        {
            _families.Insert(1, family);
            _family.ItemsSource = null;
            _family.ItemsSource = _families;
        }
        _family.SelectedItem = family ?? DefaultLabel;
        _size.Value = (decimal)CurrentSize;
        _sample.FontFamily = _source ? Editors.Palette.SourceFont : Editors.Palette.BodyFont;
        _sample.FontSize = CurrentSize;
        _updating = false;
    }
}

/// <summary>Explorer integration. The toggles mirror the registry, so they are re-read rather than saved in settings.json.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPage : StackPanel
{
    private readonly WindowsShellIntegration _shell;
    private readonly ToggleSwitch _associate = SettingsView.LabeledToggle("Open .md files with MarkdownMini");
    private readonly ToggleSwitch _newMenu = SettingsView.LabeledToggle("Add \"New › Markdown\" to Explorer's right-click menu");
    private readonly TextBlock _status = SettingsView.Note("");

    public WindowsPage(WindowsShellIntegration? shell = null)
    {
        _shell = shell ?? WindowsShellIntegration.Default;
        Spacing = 6;
        Children.Add(SettingsView.Heading("File Association"));
        Children.Add(_associate);
        Children.Add(SettingsView.Note($"Double-clicking a .md file opens it in this copy of MarkdownMini:\n{_shell.ExePath}"));
        Children.Add(new Border { Height = 12 });
        Children.Add(_newMenu);
        Children.Add(SettingsView.Note("Right-click in a folder, then New, to create an empty Markdown file."));
        Children.Add(new Border { Height = 12 });
        Children.Add(_status);

        // Click, not IsCheckedChanged: it only fires when the user flips the switch, and after the switch has settled,
        // so Refresh can set IsChecked back (if Windows didn't take the change) without leaving it half-drawn.
        _associate.Click += (_, _) => Apply(() => SetAssociated(_associate.IsChecked == true));
        _newMenu.Click += (_, _) => Apply(() => _shell.SetNewMenu(_newMenu.IsChecked == true));
    }

    internal ToggleSwitch AssociateToggle => _associate;
    internal ToggleSwitch NewMenuToggle => _newMenu;

    public void Refresh(string? status = null)
    {
        _associate.IsChecked = _shell.IsAssociated;
        _newMenu.IsChecked = _shell.IsNewMenuEnabled;
        _status.Text = status ?? "";
        _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
    }

    private void SetAssociated(bool on)
    {
        _shell.SetAssociated(on);
        if (on && _shell.UserChoiceBlocksAssociation)
        {
            // Windows only lets the user change their chosen app, via its own chooser.
            if (TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle is { } hwnd)
                WindowsShellIntegration.ShowOpenWithChooser(hwnd);
        }
    }

    private void Apply(Action change)
    {
        string? status = null;
        try
        {
            change();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            status = $"Couldn't update Windows: {e.Message}";
        }
        if (status is null && _associate.IsChecked == true && !_shell.IsAssociated && _shell.UserChoiceBlocksAssociation)
            status = "Windows is still set to open .md files with another app. Pick MarkdownMini in Windows' chooser to switch.";
        Refresh(status);
    }
}
