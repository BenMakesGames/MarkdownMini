using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MarkdownMini.Views;

namespace MarkdownMini;

public partial class App : Application
{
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
            if (window.TabCount == 0) window.NewDocument();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
