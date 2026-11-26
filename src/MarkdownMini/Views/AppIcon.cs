using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace MarkdownMini.Views;

/// <summary>The app's icons, each loaded once from embedded assets.</summary>
internal static class AppIcon
{
    private static WindowIcon? _value;
    private static Bitmap? _small;

    public static WindowIcon Value =>
        _value ??= new WindowIcon(AssetLoader.Open(new Uri("avares://MarkdownMini/Assets/MarkdownMini.ico")));

    public static Bitmap Small =>
        _small ??= new Bitmap(AssetLoader.Open(new Uri("avares://MarkdownMini/Assets/MarkdownMini-16.png")));
}
