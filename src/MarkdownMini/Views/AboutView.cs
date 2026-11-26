using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MarkdownMini.Views;

/// <summary>The About tab: name, version, author, and where to find more.</summary>
public sealed class AboutView : UserControl
{
    public static readonly Uri SourceCodeUri = new("https://github.com/BenMakesGames/MarkdownMini");
    public static readonly Uri GamesUri = new("https://benmakesgames.com/");
    public static readonly Uri PatreonUri = new("https://www.patreon.com/c/BenMakesGames");

    /// <summary>The informational version minus the SDK's "+commit" suffix, which is noise to a reader.</summary>
    public static string Version { get; } = ReadVersion();

    public AboutView()
    {
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 24),
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = $"MarkdownMini {Version}", FontSize = 24, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = "by Ben Hendel-Doying", Opacity = 0.7, Margin = new Thickness(0, 0, 0, 16) },
                    // HyperlinkButton hands the URI to the platform launcher (the default browser).
                    new HyperlinkButton { Content = "View source code on GitHub", NavigateUri = SourceCodeUri },
                    new HyperlinkButton { Content = "Check out the games I make", NavigateUri = GamesUri },
                    new HyperlinkButton { Content = "Support me on Patreon", NavigateUri = PatreonUri },
                },
            },
        };
    }

    private static string ReadVersion()
    {
        var assembly = typeof(AboutView).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (informational is not null)
        {
            var plus = informational.IndexOf('+');
            return plus < 0 ? informational : informational[..plus];
        }
        return assembly.GetName().Version?.ToString(3) ?? "(unknown version)";
    }
}
