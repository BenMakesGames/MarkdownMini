using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MarkdownMini.Documents;
using MarkdownMini.Util;

namespace MarkdownMini.Views;

/// <summary>An application window: File menu, the Source/WYSIWYG toggle and a tab per open document.</summary>
public sealed class MainWindow : Window
{
    private static readonly FilePickerFileType MarkdownFiles = new("Markdown") { Patterns = ["*.md", "*.markdown", "*.mdown", "*.mkd", "*.txt"] };

    private readonly TabControl _tabs = new() { Padding = new Thickness(0) };
    private readonly ToggleButton _sourceToggle = new() { Content = "Source" };
    private readonly ToggleButton _wysiwygToggle = new() { Content = "WYSIWYG" };
    private readonly StackPanel _emptyHint = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 16,
        Children =
        {
            new Image { Source = AppIcon.Small, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center },
            new TextBlock
            {
                Text = $"No open documents.\n\n{PlatformKeys.CommandLabel}+N  New      {PlatformKeys.CommandLabel}+O  Open",
                TextAlignment = TextAlignment.Center,
                Opacity = 0.6,
            },
        },
    };
    private TabItem? _settingsTab;
    private TabItem? _aboutTab;
    private bool _closingConfirmed;
    private int _untitledCounter;

    public MainWindow()
    {
        Title = "MarkdownMini";
        Icon = AppIcon.Value;
        Width = 1100;
        Height = 760;
        MinWidth = 480;
        MinHeight = 320;

        var menu = new Menu
        {
            ItemsSource = new object[]
            {
                new MenuItem
                {
                    Header = "_File",
                    ItemsSource = new object[]
                    {
                        Item("_New", NewDocument, Key.N),
                        Item("_Open…", () => _ = OpenAsync(), Key.O),
                        new Separator(),
                        Item("_Save", () => _ = SaveAsync(CurrentDocument, saveAs: false), Key.S),
                        Item("Save _As…", () => _ = SaveAsync(CurrentDocument, saveAs: true), Key.S, KeyModifiers.Shift),
                        Item("_Close", () => _ = CloseTabAsync(_tabs.SelectedItem as TabItem), Key.W),
                        new Separator(),
                        Item("Se_ttings", OpenSettings, Key.OemComma),
                        new Separator(),
                        Item("_Quit", Close, Key.Q),
                    },
                },
            },
        };

        _sourceToggle.Classes.Add("mode");
        _sourceToggle.Classes.Add("first");
        _wysiwygToggle.Classes.Add("mode");
        _wysiwygToggle.Classes.Add("last");
        ToolTip.SetTip(_sourceToggle, $"Edit raw Markdown ({PlatformKeys.CommandLabel}+E to toggle)");
        ToolTip.SetTip(_wysiwygToggle, $"Edit the rendered document ({PlatformKeys.CommandLabel}+E to toggle)");
        _sourceToggle.Click += (_, _) => SetMode(EditorMode.Source);
        _wysiwygToggle.Click += (_, _) => SetMode(EditorMode.Wysiwyg);
        var aboutButton = new Button { Content = "?", Margin = new Thickness(8, 0, 0, 0), Focusable = false };
        aboutButton.Classes.Add("about");
        ToolTip.SetTip(aboutButton, "About MarkdownMini");
        aboutButton.Click += (_, _) => OpenAbout();
        var toggle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 4),
            Children = { _sourceToggle, _wysiwygToggle, aboutButton },
        };

        var top = new DockPanel();
        DockPanel.SetDock(toggle, Dock.Right);
        top.Children.Add(toggle);
        top.Children.Add(menu);
        DockPanel.SetDock(top, Dock.Top);

        var content = new Panel { Children = { _emptyHint, _tabs } };
        Content = new DockPanel { Children = { top, content } };

        _tabs.SelectionChanged += (_, _) =>
        {
            UpdateChrome();
            if (CurrentDocument is { } doc) Dispatcher.UIThread.Post(doc.FocusEditor, DispatcherPriority.Loaded);
        };

        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.E), Command = new RelayCommand(() => ToggleMode()) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.Tab), Command = new RelayCommand(() => CycleTab(1)) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.Tab, KeyModifiers.Shift), Command = new RelayCommand(() => CycleTab(-1)) });

        AddHandler(DragDrop.DropEvent, OnDrop);
        DragDrop.SetAllowDrop(this, true);
        UpdateChrome();
    }

    private MenuItem Item(string header, Action action, Key key, KeyModifiers extra = KeyModifiers.None)
    {
        var gesture = PlatformKeys.Gesture(key, extra);
        var command = new RelayCommand(action);
        KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
        return new MenuItem { Header = header, Command = command, InputGesture = gesture };
    }

    public int TabCount => _tabs.Items.Count;

    private DocumentView? CurrentDocument => (_tabs.SelectedItem as TabItem)?.Content as DocumentView;

    private IEnumerable<(TabItem Tab, DocumentView Doc)> Documents =>
        _tabs.Items.OfType<TabItem>().Where(t => t.Content is DocumentView).Select(t => (t, (DocumentView)t.Content!));

    // ------------------------------------------------------------------ tabs

    private TabItem AddTab(Control content, TabHeader header)
    {
        var tab = new TabItem { Header = header, Content = content };
        _tabs.Items.Add(tab);
        _tabs.SelectedItem = tab;
        UpdateChrome();
        return tab;
    }

    private DocumentView CreateDocumentTab()
    {
        _untitledCounter++;
        var doc = new DocumentView(_untitledCounter == 1 ? "Untitled" : $"Untitled {_untitledCounter}");
        TabItem? tab = null;
        var header = new TabHeader(() => _ = CloseTabAsync(tab));
        tab = AddTab(doc, header);
        doc.StateChanged += (_, _) => UpdateChrome();
        doc.ActivationRequested += (_, _) => _tabs.SelectedItem = tab;
        doc.OpenFileRequested += (_, path) => OpenPath(path);
        return doc;
    }

    public void NewDocument()
    {
        var doc = CreateDocumentTab();
        Dispatcher.UIThread.Post(doc.FocusEditor, DispatcherPriority.Loaded);
    }

    public void OpenPath(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }

        var existing = Documents.FirstOrDefault(d => string.Equals(d.Doc.FilePath, full, PathComparison));
        if (existing.Tab is not null)
        {
            _tabs.SelectedItem = existing.Tab;
            return;
        }

        try
        {
            // Reuse a pristine untitled tab (e.g. the one created at startup).
            var reuse = Documents.FirstOrDefault(d => d.Doc.FilePath is null && !d.Doc.IsDirty && d.Doc.GetText().Length == 0 && _tabs.Items.Count == 1);
            var doc = reuse.Doc ?? CreateDocumentTab();
            doc.Open(full);
            if (reuse.Tab is not null) _tabs.SelectedItem = reuse.Tab;
            UpdateChrome();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _ = Dialogs.AskAsync(this, "Could not open file", $"{full}\n\n{e.Message}", "OK");
        }
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Markdown file",
            AllowMultiple = true,
            FileTypeFilter = [MarkdownFiles, FilePickerFileTypes.All],
            SuggestedStartLocation = CurrentDocument?.FilePath is { } p ? await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(p)!) : null,
        });
        foreach (var file in files)
            if (file.TryGetLocalPath() is { } path) OpenPath(path);
    }

    private void OpenSettings() => OpenSingletonTab(ref _settingsTab, "Settings", () => new SettingsView());

    internal void OpenAbout() => OpenSingletonTab(ref _aboutTab, "About", () => new AboutView());

    /// <summary>Selects the tab if it's open, otherwise creates it.</summary>
    private void OpenSingletonTab(ref TabItem? slot, string title, Func<Control> create)
    {
        if (slot is not null && _tabs.Items.Contains(slot))
        {
            _tabs.SelectedItem = slot;
            return;
        }
        TabItem? tab = null;
        var header = new TabHeader(() => _ = CloseTabAsync(tab));
        header.Update(title, false, null);
        tab = AddTab(create(), header);
        slot = tab;
    }

    private void CycleTab(int delta)
    {
        var count = _tabs.Items.Count;
        if (count < 2) return;
        _tabs.SelectedIndex = ((_tabs.SelectedIndex + delta) % count + count) % count;
    }

    /// <summary>Saves the document; returns false if the user cancelled or saving failed.</summary>
    private async Task<bool> SaveAsync(DocumentView? doc, bool saveAs)
    {
        if (doc is null) return false;
        var path = doc.FilePath;
        if (saveAs || path is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Markdown file",
                SuggestedFileName = doc.FilePath is null ? doc.DisplayName + ".md" : Path.GetFileName(doc.FilePath),
                DefaultExtension = "md",
                FileTypeChoices = [MarkdownFiles, FilePickerFileTypes.All],
                ShowOverwritePrompt = true,
                SuggestedStartLocation = doc.FilePath is { } p ? await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(p)!) : null,
            });
            path = file?.TryGetLocalPath();
            if (path is null) return false;
        }
        try
        {
            doc.SaveTo(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Dialogs.AskAsync(this, "Could not save file", $"{path}\n\n{e.Message}", "OK");
            return false;
        }
    }

    /// <summary>Offers to save a dirty document. Returns false if the user cancelled.</summary>
    private async Task<bool> ConfirmDiscardAsync(TabItem tab, DocumentView doc)
    {
        if (!doc.IsDirty) return true;
        _tabs.SelectedItem = tab;
        var choice = await Dialogs.AskAsync(this, "Unsaved changes",
            $"Do you want to save the changes you made to “{doc.DisplayName}”?", "Save", "Don't Save", "Cancel");
        return choice switch
        {
            "Save" => await SaveAsync(doc, saveAs: false),
            "Don't Save" => true,
            _ => false,
        };
    }

    private async Task CloseTabAsync(TabItem? tab)
    {
        if (tab is null) return;
        if (tab.Content is DocumentView doc)
        {
            if (!await ConfirmDiscardAsync(tab, doc)) return;
            doc.Dispose();
        }
        if (tab == _settingsTab) _settingsTab = null;
        if (tab == _aboutTab) _aboutTab = null;
        _tabs.Items.Remove(tab);
        UpdateChrome();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closingConfirmed || !Documents.Any(d => d.Doc.IsDirty)) return;
        e.Cancel = true;
        Dispatcher.UIThread.Post(async () =>
        {
            foreach (var (tab, doc) in Documents.ToList())
                if (!await ConfirmDiscardAsync(tab, doc)) return;
            _closingConfirmed = true;
            Close();
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        foreach (var (_, doc) in Documents) doc.Dispose();
    }

    // ------------------------------------------------------------------ mode toggle

    private void ToggleMode()
    {
        if (CurrentDocument is { } doc) SetMode(doc.Mode == EditorMode.Source ? EditorMode.Wysiwyg : EditorMode.Source);
    }

    private void SetMode(EditorMode mode)
    {
        CurrentDocument?.SetMode(mode);
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        foreach (var (tab, doc) in Documents)
            (tab.Header as TabHeader)?.Update(doc.DisplayName, doc.IsDirty, doc.FilePath);

        var current = CurrentDocument;
        _sourceToggle.IsEnabled = _wysiwygToggle.IsEnabled = current is not null;
        _sourceToggle.IsChecked = current?.Mode == EditorMode.Source;
        _wysiwygToggle.IsChecked = current?.Mode == EditorMode.Wysiwyg;
        _emptyHint.IsVisible = _tabs.Items.Count == 0;
        _tabs.IsVisible = _tabs.Items.Count > 0;

        var name = current is not null ? current.DisplayName + (current.IsDirty ? " •" : "")
            : ((_tabs.SelectedItem as TabItem)?.Header as TabHeader)?.Title;
        Title = name is null ? "MarkdownMini" : $"{name} — MarkdownMini";
    }

    // ------------------------------------------------------------------ drag & drop

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not { } files) return;
        foreach (var file in files)
            if (file.TryGetLocalPath() is { } path && File.Exists(path)) OpenPath(path);
        e.Handled = true;
    }
}
