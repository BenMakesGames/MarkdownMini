using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace MarkdownMini.Views;

public sealed record DialogField(string Label, string Initial = "", string? Watermark = null, bool BrowseForImage = false);

/// <summary>Small modal dialogs: message boxes with custom buttons and simple forms.</summary>
public static class Dialogs
{
    /// <summary>Shows a message with the given buttons and returns the chosen button's label, or null if closed.</summary>
    public static async Task<string?> AskAsync(Window owner, string title, string message, params string[] buttons)
    {
        string? result = null;
        var dialog = CreateWindow(title);
        var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var label = buttons[i];
            var b = new Button { Content = label, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = i == 0 };
            if (i == 0) b.Classes.Add("accent");
            if (label == "Cancel") b.IsCancel = true;
            b.Click += (_, _) => { result = label; dialog.Close(); };
            buttonPanel.Children.Add(b);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                buttonPanel,
            },
        };
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>Shows a form of text fields; returns their values, or null if cancelled.</summary>
    public static async Task<string[]?> PromptAsync(Window owner, string title, string okLabel, params DialogField[] fields)
    {
        string[]? result = null;
        var dialog = CreateWindow(title);
        var boxes = new List<TextBox>();
        var form = new StackPanel { Spacing = 6 };
        foreach (var field in fields)
        {
            form.Children.Add(new TextBlock { Text = field.Label });
            var box = new TextBox { Text = field.Initial, Width = 380, PlaceholderText = field.Watermark };
            boxes.Add(box);
            if (field.BrowseForImage)
            {
                var browse = new Button { Content = "Browse…" };
                browse.Click += async (_, _) =>
                {
                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Choose image",
                        FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp"] }, FilePickerFileTypes.All],
                    });
                    if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) box.Text = path;
                };
                box.Width = 300;
                form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { box, browse } });
            }
            else form.Children.Add(box);
        }

        var ok = new Button { Content = okLabel, MinWidth = 80, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Classes.Add("accent");
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => { result = [.. boxes.Select(b => b.Text ?? "")]; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            Children =
            {
                form,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        dialog.Opened += (_, _) =>
        {
            if (boxes.Count > 0)
            {
                boxes[0].Focus();
                boxes[0].SelectAll();
            }
        };
        await dialog.ShowDialog(owner);
        return result;
    }

    private static Window CreateWindow(string title)
    {
        var w = new Window
        {
            Title = title,
            Icon = AppIcon.Value,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MinWidth = 320,
        };
        w.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) w.Close();
        };
        return w;
    }
}
