using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace MarkdownMini.Views;

/// <summary>Tab header: title, dirty dot and a close button.</summary>
public sealed class TabHeader : StackPanel
{
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _dirty = new() { Text = "●", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Margin = new Thickness(6, 0, 0, 0) };

    public TabHeader(Action close)
    {
        Orientation = Orientation.Horizontal;
        var closeButton = new Button
        {
            Content = "✕",
            FontSize = 10,
            Padding = new Thickness(5, 2),
            Margin = new Thickness(8, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        ToolTip.SetTip(closeButton, "Close");
        closeButton.Click += (_, e) =>
        {
            e.Handled = true;
            close();
        };
        Children.Add(_title);
        Children.Add(_dirty);
        Children.Add(closeButton);
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Middle)
            {
                e.Handled = true;
                close();
            }
        };
    }

    public string? Title => _title.Text;

    public void Update(string title, bool dirty, string? tooltip)
    {
        _title.Text = title;
        _dirty.IsVisible = dirty;
        ToolTip.SetTip(this, tooltip);
    }
}
