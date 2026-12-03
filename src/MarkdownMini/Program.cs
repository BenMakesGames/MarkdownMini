using Avalonia;
using MarkdownMini.Util;

namespace MarkdownMini;

internal static class Program
{
    // One process per user session: a later launch hands its files to the running one (new tabs there) and exits.
    [STAThread]
    public static void Main(string[] args)
    {
        var instance = new SingleInstance(SingleInstance.DefaultName);
        // Resolve here: relative paths are relative to this process's working directory, not the primary's.
        var role = instance.Claim(args.Select(FullPath).ToArray(), patience: TimeSpan.FromSeconds(10));
        if (role == SingleInstance.Role.HandedOff) return;
        if (role == SingleInstance.Role.Primary) instance.Listen(App.OpenForwarded);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static string FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path; // MainWindow.OpenPath ignores it, as it would have here
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
