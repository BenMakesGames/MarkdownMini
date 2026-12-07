using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using MarkdownMini.Editors;

namespace MarkdownMini.Documents;

public enum EditorMode { Source, Wysiwyg }

/// <summary>
/// One open Markdown document (one tab): owns both editors, the file on disk, dirty state and the external-change watcher.
/// </summary>
/// <remarks>
/// The Markdown text (the source editor's <see cref="AvaloniaEdit.Document.TextDocument"/>) is the single source of
/// truth. The WYSIWYG editor renders it and applies its edits to it, so both modes share one undo history, and the
/// file is clean whenever the undo history is back at the saved state.
/// </remarks>
public sealed class DocumentView : UserControl, IDisposable
{
    private readonly SourceEditor _source = new();
    private readonly WysiwygEditor _wysiwyg = new();
    private readonly DispatcherTimer _diskCheckTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private FileSystemWatcher? _watcher;
    private string? _diskText;
    private string _newline = Environment.NewLine == "\r\n" ? "\r\n" : "\n";
    private bool _hasBom;
    private bool _suppressDirty;
    private bool _ignoreExternalChanges;
    private bool _promptOpen;
    private bool _isDirty;

    public DocumentView(string untitledName, EditorMode mode = EditorMode.Wysiwyg)
    {
        UntitledName = untitledName;
        Mode = mode;
        _wysiwyg.Attach(_source.Document);
        _source.Document.TextChanged += (_, _) =>
        {
            UpdateDirty();
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
        // TextChanged fires before the undo group closes, so also watch the "saved state" marker itself.
        _source.Document.UndoStack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AvaloniaEdit.Document.UndoStack.IsOriginalFile)) UpdateDirty();
        };
        _wysiwyg.OpenFileRequested += (_, path) => OpenFileRequested?.Invoke(this, path);
        _diskCheckTimer.Tick += (_, _) =>
        {
            _diskCheckTimer.Stop();
            _ = CheckDiskAsync();
        };
        Content = Mode == EditorMode.Source ? _source : _wysiwyg;
        LoadText("");
    }

    public string UntitledName { get; }
    public string? FilePath { get; private set; }
    public string DisplayName => FilePath is null ? UntitledName : Path.GetFileName(FilePath);
    public EditorMode Mode { get; private set; }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (_isDirty == value) return;
            _isDirty = value;
            // "Ignore" on an external change lasts only until the dirty flag is cleared.
            if (!value) _ignoreExternalChanges = false;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Name, path or dirty flag changed.</summary>
    public event EventHandler? StateChanged;
    public event EventHandler<string>? OpenFileRequested;

    /// <summary>The Markdown text changed, whichever editor (or undo, or a reload) changed it.</summary>
    public event EventHandler? TextChanged;

    /// <summary>Asks the window to bring this tab to the front (e.g. before showing a prompt about it).</summary>
    public event EventHandler? ActivationRequested;

    internal SourceEditor SourceEditor => _source;
    internal WysiwygEditor WysiwygEditor => _wysiwyg;

    /// <summary>The current Markdown text (always up to date, whichever editor is active).</summary>
    public string GetText() => _source.Document.Text;

    private void UpdateDirty()
    {
        if (!_suppressDirty) IsDirty = !_source.Document.UndoStack.IsOriginalFile;
    }

    /// <summary>Switches editors, keeping the caret at the same place in the Markdown.</summary>
    public void SetMode(EditorMode mode)
    {
        if (mode == Mode) return;
        if (mode == EditorMode.Wysiwyg)
        {
            var offset = _source.CaretOffset;
            Mode = mode;
            Content = _wysiwyg;
            _wysiwyg.RefreshIfStale();
            Dispatcher.UIThread.Post(() => _wysiwyg.FocusSourceOffset(offset), DispatcherPriority.Loaded);
        }
        else
        {
            var offset = Math.Clamp(_wysiwyg.CaretSourceOffset, 0, _source.Document.TextLength);
            Mode = mode;
            Content = _source;
            _source.CaretOffset = offset;
            Dispatcher.UIThread.Post(() =>
            {
                FocusEditor();
                _source.TextArea.Caret.BringCaretToView();
            }, DispatcherPriority.Loaded);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The caret position, as an offset in the Markdown source.</summary>
    public int CaretSourceOffset => Mode == EditorMode.Source ? _source.CaretOffset : Math.Clamp(_wysiwyg.CaretSourceOffset, 0, _source.Document.TextLength);

    /// <summary>Selects a range of the Markdown source (in WYSIWYG mode, as much of it as is displayed) and focuses the editor.</summary>
    public void SelectSourceRange(int start, int end)
    {
        var length = _source.Document.TextLength;
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, start, length);
        if (Mode == EditorMode.Source)
        {
            _source.TextArea.Focus();
            _source.Select(start, end - start);
            _source.TextArea.Caret.BringCaretToView();
            var line = _source.Document.GetLineByOffset(start).LineNumber;
            _source.ScrollTo(line, start - _source.Document.GetLineByNumber(line).Offset);
        }
        else _wysiwyg.SelectSourceRange(start, end);
    }

    public void FocusEditor()
    {
        if (Mode == EditorMode.Source) _source.TextArea.Focus();
        else _wysiwyg.FocusEditor();
    }

    private void LoadText(string text)
    {
        _suppressDirty = true;
        try
        {
            _source.Document.Text = text;
            _source.Document.UndoStack.ClearAll();
            _source.Document.UndoStack.MarkAsOriginalFile();
            _wysiwyg.Attach(_source.Document);
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    // ------------------------------------------------------------------ file I/O

    public static (string Text, string Raw, string Newline, bool Bom) ReadFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var raw = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var newline = raw.Contains("\r\n") ? "\r\n" : "\n";
        return (raw.Replace("\r\n", "\n"), raw, newline, bom);
    }

    public void Open(string path)
    {
        var (text, raw, newline, bom) = ReadFile(path);
        FilePath = Path.GetFullPath(path);
        _newline = newline;
        _hasBom = bom;
        _diskText = raw;
        _wysiwyg.BaseDirectory = Path.GetDirectoryName(FilePath);
        LoadText(text);
        IsDirty = false;
        StartWatching();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SaveTo(string path)
    {
        var text = GetText();
        var raw = _newline == "\n" ? text : text.Replace("\n", _newline);
        var fullPath = Path.GetFullPath(path);

        // Record what we are about to write first so our own write isn't mistaken for an external change.
        _diskText = raw;
        File.WriteAllText(fullPath, raw, new UTF8Encoding(_hasBom));

        var pathChanged = FilePath != fullPath;
        FilePath = fullPath;
        _wysiwyg.BaseDirectory = Path.GetDirectoryName(FilePath);
        _source.Document.UndoStack.MarkAsOriginalFile();
        IsDirty = false;
        if (pathChanged) StartWatching();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Reload(string text, string raw)
    {
        _diskText = raw;
        _newline = raw.Contains("\r\n") ? "\r\n" : "\n";
        _suppressDirty = true;
        try
        {
            // An ordinary (undoable) edit: the WYSIWYG view re-renders from it like any other change.
            _source.SetTextPreservingUndo(text);
            _source.Document.UndoStack.MarkAsOriginalFile();
        }
        finally
        {
            _suppressDirty = false;
        }
        IsDirty = false;
        _ignoreExternalChanges = false;
    }

    // ------------------------------------------------------------------ external changes

    private void StartWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (FilePath is null) return;
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(FilePath)!, Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _watcher = null;
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        // Debounce: editors often write a file in several steps.
        _diskCheckTimer.Stop();
        _diskCheckTimer.Start();
    });

    /// <summary>Compares the file on disk with what we last loaded/saved and reacts to a difference.</summary>
    internal async Task CheckDiskAsync()
    {
        if (FilePath is null || _promptOpen || !File.Exists(FilePath)) return;
        (string Text, string Raw, string Newline, bool Bom) disk;
        try
        {
            disk = ReadFile(FilePath);
        }
        catch (IOException)
        {
            // Still being written; try again shortly.
            _diskCheckTimer.Start();
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        if (disk.Raw == _diskText) return;

        if (!IsDirty)
        {
            Reload(disk.Text, disk.Raw);
            return;
        }
        if (_ignoreExternalChanges) return;

        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        _promptOpen = true;
        try
        {
            ActivationRequested?.Invoke(this, EventArgs.Empty);
            var choice = await Views.Dialogs.AskAsync(owner, "File changed on disk",
                $"“{DisplayName}” was changed by another program, and you have unsaved changes here.\n\nReload it from disk (discarding your changes), or ignore the change on disk?",
                "Reload", "Ignore");
            if (choice == "Reload")
            {
                var fresh = ReadFile(FilePath);
                Reload(fresh.Text, fresh.Raw);
            }
            else
                _ignoreExternalChanges = true;
        }
        finally
        {
            _promptOpen = false;
        }
    }

    public void Dispose()
    {
        _diskCheckTimer.Stop();
        _watcher?.Dispose();
        _watcher = null;
    }
}
