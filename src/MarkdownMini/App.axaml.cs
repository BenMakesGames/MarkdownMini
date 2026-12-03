using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MarkdownMini.Views;

namespace MarkdownMini;

public partial class App : Application
{
    private static readonly Lock StartupGate = new();
    // Files other launches sent before the window existed; null once it does.
    private static List<string[]>? _earlyForwards = [];
    private static MainWindow? _window;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        AppSettings.Current.Apply();
        AppSettings.StartWatching();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            foreach (var path in desktop.Args ?? [])
                window.OpenPath(path);
            lock (StartupGate)
            {
                foreach (var paths in _earlyForwards ?? [])
                    foreach (var path in paths) window.OpenPath(path);
                _earlyForwards = null;
                _window = window;
            }
            window.Closed += (_, _) => _window = null;
            if (window.TabCount == 0) window.NewDocument();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Opens files sent by another launch (on the listener thread; see <see cref="Util.SingleInstance"/>). Returns false
    /// if the window is gone or doesn't answer, so the sender tries again.
    /// </summary>
    internal static bool OpenForwarded(string[] paths)
    {
        lock (StartupGate)
        {
            if (_earlyForwards is not null)
            {
                _earlyForwards.Add(paths);
                return true;
            }
        }
        var task = Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_window is not { } window) return false;
            foreach (var path in paths) window.OpenPath(path);
            window.BringToFront();
            return true;
        }).GetTask();
        return task.Wait(TimeSpan.FromSeconds(4)) && task.Result;
    }
}
