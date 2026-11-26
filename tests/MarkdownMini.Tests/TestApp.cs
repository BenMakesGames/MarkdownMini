using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(MarkdownMini.Tests.TestApp))]

namespace MarkdownMini.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        AppSettings.FilePath = Path.Combine(Path.GetTempPath(), "mdmini-tests", Guid.NewGuid().ToString("N"), "settings.json");
        return AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
