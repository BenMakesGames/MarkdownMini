using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MarkdownMini.Documents;
using MarkdownMini.Editors;
using MarkdownMini.Markdown;

namespace MarkdownMini.Views;

/// <summary>
/// The find panel at the right of the window: a query box, options, and the list of matches in the current
/// document, kept up to date as the query or the document changes.
/// </summary>
/// <remarks>
/// Searching runs off the UI thread. Each change restarts a short debounce timer; when it fires, any search still
/// running is cancelled and a new one starts. The prepared document (<see cref="DocumentSearch"/>, which for an
/// "ignore markup" search means a parse) is kept until the text or that option changes, so typing in the query box
/// only re-scans. Results from a search that was overtaken are dropped.
/// </remarks>
internal sealed class SearchPanel : UserControl
{
    internal static readonly TimeSpan QueryDelay = TimeSpan.FromMilliseconds(150);
    internal static readonly TimeSpan EditDelay = TimeSpan.FromMilliseconds(300);

    private readonly TextBox _query = new() { PlaceholderText = "Find in document" };
    private readonly CheckBox _ignoreMarkup = new() { Content = "Ignore markup", IsChecked = true };
    private readonly CheckBox _ignoreCase = new() { Content = "Case-insensitive", IsChecked = true };
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 4) };
    private readonly ListBox _results = new() { SelectionMode = SelectionMode.Single };
    private readonly DispatcherTimer _debounce = new();

    private DocumentView? _target;
    private CancellationTokenSource? _cancel;
    private List<SearchMatch> _matches = [];

    // The prepared document, valid while the text hasn't changed since (_textVersion) and the option is the same.
    private DocumentSearch? _index;
    private DocumentView? _indexTarget;
    private int _indexVersion;
    private int _textVersion;
    private bool _searchWhenShown;

    public SearchPanel()
    {
        Width = 320;
        _debounce.Tick += (_, _) => SearchNow();
        _query.TextChanged += (_, _) => Schedule(QueryDelay);
        _ignoreMarkup.IsCheckedChanged += (_, _) => Schedule(TimeSpan.Zero);
        _ignoreCase.IsCheckedChanged += (_, _) => Schedule(TimeSpan.Zero);
        ToolTip.SetTip(_ignoreMarkup, "Match the text as it reads, not the Markdown behind it: “Ben Hendel-Doying” finds “Ben ~~Hendel-Doying~~”");

        _query.AddHandler(KeyDownEvent, OnQueryKeyDown, RoutingStrategies.Tunnel);
        _results.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
        _results.Tapped += (_, _) => { if (_results.SelectedIndex >= 0) Go(_results.SelectedIndex); };
        _results.ItemTemplate = new FuncDataTemplate<SearchMatch>((m, _) => m is null ? null : Row(m));
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        };

        var title = new TextBlock { Text = "Find", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        var options = new StackPanel { Spacing = 0, Margin = new Thickness(0, 6, 0, 0), Children = { _ignoreMarkup, _ignoreCase } };
        var header = new StackPanel { Margin = new Thickness(12, 10, 12, 0), Children = { title, _query, options, _status } };
        DockPanel.SetDock(header, Dock.Top);
        _border = new Border
        {
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new DockPanel { Children = { header, _results } },
        };
        Content = _border;

        ActualThemeVariantChanged += (_, _) => ApplyTheme();
        AttachedToVisualTree += (_, _) => ApplyTheme();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible && _searchWhenShown) Schedule(TimeSpan.Zero);
        };
    }

    private readonly Border _border;

    /// <summary>Escape was pressed in the panel.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The latest search, while it runs (for tests).</summary>
    internal Task? Pending { get; private set; }

    /// <summary>A search is waiting for the debounce or still running (for tests).</summary>
    internal bool IsBusy => _debounce.IsEnabled || Pending is { IsCompleted: false };

    internal IReadOnlyList<SearchMatch> Matches => _matches;
    internal TextBox QueryBox => _query;
    internal CheckBox IgnoreMarkupBox => _ignoreMarkup;
    internal CheckBox IgnoreCaseBox => _ignoreCase;
    internal ListBox ResultsList => _results;
    internal string Status => _status.Text ?? "";

    /// <summary>The document being searched (null when the current tab isn't a document).</summary>
    public DocumentView? Target
    {
        get => _target;
        set
        {
            if (ReferenceEquals(value, _target)) return;
            if (_target is not null) _target.TextChanged -= OnTextChanged;
            _target = value;
            if (_target is not null) _target.TextChanged += OnTextChanged;
            _textVersion++;
            Schedule(TimeSpan.Zero);
        }
    }

    /// <summary>Puts the keyboard focus in the query box, with its text selected so typing replaces it.</summary>
    public void FocusQuery()
    {
        _query.Focus();
        _query.SelectAll();
    }

    private void OnTextChanged(object? sender, EventArgs e)
    {
        _textVersion++;
        Schedule(EditDelay);
    }

    private void Schedule(TimeSpan delay)
    {
        _debounce.Stop();
        if (!IsVisible)
        {
            // Nobody is looking: search once the panel is shown again.
            _cancel?.Cancel();
            _searchWhenShown = true;
            return;
        }
        if (delay == TimeSpan.Zero)
        {
            SearchNow();
            return;
        }
        _debounce.Interval = delay;
        _debounce.Start();
    }

    /// <summary>Starts a search now, abandoning any that is pending or running.</summary>
    internal void SearchNow()
    {
        _debounce.Stop();
        _searchWhenShown = false;
        _cancel?.Cancel();
        _cancel = null;

        var target = _target;
        var query = _query.Text ?? "";
        if (target is null || query.Length == 0)
        {
            Pending = null;
            Show([], "");
            return;
        }

        var cancel = (_cancel = new CancellationTokenSource()).Token;
        var ignoreMarkup = _ignoreMarkup.IsChecked == true;
        var ignoreCase = _ignoreCase.IsChecked == true;
        var version = _textVersion;
        var index = _index is { } i && i.IgnoreMarkup == ignoreMarkup && ReferenceEquals(_indexTarget, target) && _indexVersion == version ? i : null;
        var text = index is null ? target.GetText() : null; // read on the UI thread; the rest runs on the pool

        var work = Task.Run(() =>
        {
            var prepared = index ?? DocumentSearch.Build(text!, ignoreMarkup, cancel);
            return (Index: prepared, Matches: prepared.Find(query, ignoreCase, cancel));
        }, cancel);
        Pending = FinishAsync(work, target, version, cancel);
    }

    private async Task FinishAsync(Task<(DocumentSearch Index, List<SearchMatch> Matches)> work, DocumentView target, int version, CancellationToken cancel)
    {
        (DocumentSearch Index, List<SearchMatch> Matches) result;
        try
        {
            result = await work;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancel.IsCancellationRequested || !ReferenceEquals(target, _target)) return;
        if (version == _textVersion)
        {
            _index = result.Index;
            _indexTarget = target;
            _indexVersion = version;
        }
        var count = result.Matches.Count;
        Show(result.Matches, count switch
        {
            0 => "No matches",
            1 => "1 match",
            >= DocumentSearch.MaxMatches => $"{DocumentSearch.MaxMatches}+ matches",
            _ => $"{count} matches",
        });
    }

    private void Show(List<SearchMatch> matches, string status)
    {
        _matches = matches;
        _results.ItemsSource = matches;
        _status.Text = status;
        _status.IsVisible = status.Length > 0;
    }

    // ------------------------------------------------------------------ going to matches

    /// <summary>Selects the next match after the caret (or after the current one) in the editor.</summary>
    public void Next() => Step(forward: true);

    /// <summary>Selects the match before the caret (or before the current one) in the editor.</summary>
    public void Previous() => Step(forward: false);

    private void Step(bool forward)
    {
        if (_target is null || _matches.Count == 0) return;
        var caret = _target.CaretSourceOffset;
        var n = _matches.Count;
        int index;
        if (_wentTo is var (last, lastCaret, lastVersion) && lastCaret == caret && lastVersion == _textVersion
            && last < n && _results.SelectedIndex == last)
            index = ((last + (forward ? 1 : -1)) % n + n) % n; // still where the last step left off
        else if (forward)
            index = Math.Max(0, _matches.FindIndex(m => m.SourceStart >= caret));
        else
        {
            index = _matches.FindLastIndex(m => m.SourceEnd < caret);
            if (index < 0) index = n - 1;
        }
        Go(index);
    }

    /// <summary>The match last gone to, where that left the caret, and the text version then.</summary>
    private (int Index, int Caret, int Version)? _wentTo;

    private void Go(int index)
    {
        if (_target is null || index < 0 || index >= _matches.Count) return;
        var match = _matches[index];
        _results.SelectedIndex = index;
        _results.ScrollIntoView(index);
        _target.SelectSourceRange(match.SourceStart, match.SourceEnd);
        _wentTo = (index, _target.CaretSourceOffset, _textVersion);
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
            {
                e.Handled = true;
                var forward = !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                // A search may still be pending for what was just typed.
                if (_debounce.IsEnabled) SearchNow();
                if (Pending is { IsCompleted: false } pending)
                    pending.ContinueWith(_ => Dispatcher.UIThread.Post(() => Step(forward)), TaskScheduler.Default);
                else Step(forward);
                break;
            }
            case Key.Down when _matches.Count > 0:
                e.Handled = true;
                if (_results.SelectedIndex < 0) _results.SelectedIndex = 0;
                (_results.ContainerFromIndex(_results.SelectedIndex) as Control ?? _results).Focus();
                break;
        }
    }

    private void OnResultsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _results.SelectedIndex >= 0)
        {
            e.Handled = true;
            Go(_results.SelectedIndex);
        }
        else if (e.Key == Key.Up && _results.SelectedIndex <= 0)
        {
            e.Handled = true;
            FocusQuery();
        }
    }

    // ------------------------------------------------------------------ looks

    private void ApplyTheme()
    {
        _border.BorderBrush = Palette.Brush(this, "MdTableBorder");
        _status.Foreground = Palette.Muted(this);
        _results.ItemsSource = null;
        _results.ItemsSource = _matches;
    }

    private Control Row(SearchMatch m)
    {
        var line = new TextBlock
        {
            Text = m.Line.ToString(),
            FontSize = 11,
            Foreground = Palette.Muted(this),
            MinWidth = 28,
            Margin = new Thickness(0, 1, 8, 0),
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        ToolTip.SetTip(line, $"Line {m.Line}");
        var text = new TextBlock
        {
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Inlines =
            [
                new Run(m.Context[..m.ContextStart]),
                new Run(m.Context.Substring(m.ContextStart, m.ContextLength))
                {
                    FontWeight = FontWeight.Bold,
                    Background = Palette.Brush(this, "MdFindHighlight"),
                },
                new Run(m.Context[(m.ContextStart + m.ContextLength)..]),
            ],
        };
        DockPanel.SetDock(line, Dock.Left);
        return new DockPanel { Children = { line, text } };
    }
}
