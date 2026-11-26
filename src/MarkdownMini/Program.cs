using Avalonia;

namespace MarkdownMini;

internal static class Program
{
    // Each process is an independent instance with its own window and tab list; no single-instance lock.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
