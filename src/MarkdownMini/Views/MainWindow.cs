using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly SearchPanel _search = new() { IsVisible = false };
    private readonly Button _searchToggle = new() { Focusable = false };
    private TabItem? _settingsTab;
    private TabItem? _aboutTab;
    private bool _closingConfirmed;
    private WindowState _restoreState = WindowState.Normal;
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
                        Item("_New", MenuIcons.New, NewDocument, Key.N),
                        Item("_Open…", MenuIcons.Open, () => _ = OpenAsync(), Key.O),
                        new Separator(),
                        Item("_Save", MenuIcons.Save, () => _ = SaveAsync(CurrentDocument, saveAs: false), Key.S),
                        Item("Save _As…", MenuIcons.SaveAs, () => _ = SaveAsync(CurrentDocument, saveAs: true), Key.S, KeyModifiers.Shift),
                        Item("_Close", MenuIcons.Close, () => _ = CloseTabAsync(_tabs.SelectedItem as TabItem), Key.W),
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
        aboutButton.Classes.Add("round");
        ToolTip.SetTip(aboutButton, "About MarkdownMini");
        aboutButton.Click += (_, _) => OpenAbout();
        var settingsButton = new Button { Content = MenuIcons.Settings.Create(), Margin = new Thickness(4, 0, 0, 0), Focusable = false };
        settingsButton.Classes.Add("round");
        ToolTip.SetTip(settingsButton, $"Settings ({PlatformKeys.CommandLabel}+,)");
        settingsButton.Click += (_, _) => OpenSettings();
        var toggle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 4),
            Children = { _sourceToggle, _wysiwygToggle, aboutButton, settingsButton },
        };

        var top = new DockPanel();
        DockPanel.SetDock(toggle, Dock.Right);
        top.Children.Add(toggle);
        top.Children.Add(menu);
        DockPanel.SetDock(top, Dock.Top);

        // The find panel docks at the right, with a slim strip holding the button that shows and hides it.
        _searchToggle.Classes.Add("panelToggle");
        _searchToggle.Click += (_, _) => { if (_search.IsVisible) HideFind(); else ShowFind(); };
        _search.CloseRequested += (_, _) => HideFind();
        var strip = new Border { Width = 26, Child = _searchToggle };
        DockPanel.SetDock(_search, Dock.Right);
        DockPanel.SetDock(strip, Dock.Right);
        UpdateSearchToggle();

        var content = new DockPanel { Children = { _search, strip, new Panel { Children = { _emptyHint, _tabs } } } };
        Content = new DockPanel { Children = { top, content } };

        _tabs.SelectionChanged += (_, _) =>
        {
            UpdateChrome();
            if (CurrentDocument is { } doc) Dispatcher.UIThread.Post(doc.FocusEditor, DispatcherPriority.Loaded);
        };

        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.E), Command = new RelayCommand(() => ToggleMode()) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.F), Command = new RelayCommand(ShowFind) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F3), Command = new RelayCommand(() => FindNext(forward: true)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F3, KeyModifiers.Shift), Command = new RelayCommand(() => FindNext(forward: false)) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.OemComma), Command = new RelayCommand(OpenSettings) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.Q), Command = new RelayCommand(Close) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.Tab), Command = new RelayCommand(() => CycleTab(1)) });
        KeyBindings.Add(new KeyBinding { Gesture = PlatformKeys.Gesture(Key.Tab, KeyModifiers.Shift), Command = new RelayCommand(() => CycleTab(-1)) });

        AddHandler(DragDrop.DropEvent, OnDrop);
        DragDrop.SetAllowDrop(this, true);
        UpdateChrome();
    }

    private MenuItem Item(string header, MenuIcon.Glyph icon, Action action, Key key, KeyModifiers extra = KeyModifiers.None)
    {
        var gesture = PlatformKeys.Gesture(key, extra);
        var command = new RelayCommand(action);
        KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
        return new MenuItem { Header = header, Icon = icon.Create(), Command = command, InputGesture = gesture };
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
        tab.ContextRequested += (_, e) => OnDocumentTabContextRequested(tab, doc, e);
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

    /// <summary>Un-minimizes the window (to how it was) and brings it in front of other apps.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = _restoreState;
        Activate();
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { } handle) SingleInstance.SetForeground(handle.Handle);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() != WindowState.Minimized)
            _restoreState = change.GetNewValue<WindowState>();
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

    /// <summary>
    /// The right-click menu on a document's tab. Settings and About tabs have none. The request bubbles up from the
    /// tab's content too, so only one from the header opens it.
    /// </summary>
    private void OnDocumentTabContextRequested(TabItem tab, DocumentView doc, ContextRequestedEventArgs e)
    {
        if (e.Source is not Visual source || source.GetSelfAndVisualAncestors().Contains(doc)) return;
        e.Handled = true;
        var path = doc.FilePath;
        var copy = new MenuItem { Header = "Copy Path", Icon = MenuIcons.CopyPath.Create(), IsEnabled = path is not null };
        copy.Click += (_, _) => { if (path is not null) _ = Clipboard?.SetTextAsync(path); };
        var reveal = new MenuItem { Header = FileReveal.Label, Icon = MenuIcons.RevealFile.Create(), IsEnabled = path is not null };
        reveal.Click += (_, _) => { if (path is not null) FileReveal.Reveal(path); };
        new ContextMenu { ItemsSource = new object[] { copy, reveal } }.Open(tab);
    }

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
        _search.Target = current;
        _sourceToggle.IsEnabled = _wysiwygToggle.IsEnabled = current is not null;
        _sourceToggle.IsChecked = current?.Mode == EditorMode.Source;
        _wysiwygToggle.IsChecked = current?.Mode == EditorMode.Wysiwyg;
        _emptyHint.IsVisible = _tabs.Items.Count == 0;
        _tabs.IsVisible = _tabs.Items.Count > 0;

        var name = current is not null ? current.DisplayName + (current.IsDirty ? " •" : "")
            : ((_tabs.SelectedItem as TabItem)?.Header as TabHeader)?.Title;
        Title = name is null ? "MarkdownMini" : $"{name} — MarkdownMini";
    }

    // ------------------------------------------------------------------ find

    internal SearchPanel SearchPanel => _search;

    /// <summary>Shows the find panel and puts the keyboard focus in its query box.</summary>
    internal void ShowFind()
    {
        _search.IsVisible = true;
        UpdateSearchToggle();
        _search.FocusQuery();
        Dispatcher.UIThread.Post(_search.FocusQuery, DispatcherPriority.Loaded);
    }

    internal void HideFind()
    {
        var hadFocus = _search.IsKeyboardFocusWithin;
        _search.IsVisible = false;
        UpdateSearchToggle();
        if (hadFocus || FocusManager?.GetFocusedElement() is null) CurrentDocument?.FocusEditor();
    }

    private void FindNext(bool forward)
    {
        if (!_search.IsVisible || string.IsNullOrEmpty(_search.QueryBox.Text)) ShowFind();
        else if (forward) _search.Next();
        else _search.Previous();
    }

    private void UpdateSearchToggle()
    {
        var open = _search.IsVisible;
        _searchToggle.Content = (open ? MenuIcons.ChevronRight : MenuIcons.ChevronLeft).Create();
        ToolTip.SetTip(_searchToggle, open ? "Hide the find panel" : $"Find ({PlatformKeys.CommandLabel}+F)");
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
