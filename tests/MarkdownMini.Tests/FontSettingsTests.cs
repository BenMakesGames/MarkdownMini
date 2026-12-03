using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MarkdownMini.Documents;
using MarkdownMini.Editors;
using MarkdownMini.Views;

namespace MarkdownMini.Tests;

public class FontSettingsTests
{
    /// <summary>Settings are process-wide: put the fonts back so other tests lay out as usual.</summary>
    private sealed class DefaultFontsAfter : IDisposable
    {
        public void Dispose() => AppSettings.Update(s =>
        {
            s.WysiwygFont = null;
            s.WysiwygFontSize = AppSettings.DefaultWysiwygFontSize;
            s.SourceFont = null;
            s.SourceFontSize = AppSettings.DefaultSourceFontSize;
        });
    }

    private static double ParagraphHeight(WysiwygEditor editor) =>
        editor.GetVisualDescendants().OfType<InlineEditor>().First().Bounds.Height;

    [AvaloniaFact]
    public void WysiwygSize_ReRendersLive_KeepingCaretAndText()
    {
        using var _ = new DefaultFontsAfter();
        const string markdown = "First paragraph\n\nsecond *para*graph\n";
        var doc = new DocumentView("Untitled");
        doc.SourceEditor.Document.Text = markdown;
        doc.SourceEditor.Document.UndoStack.MarkAsOriginalFile();
        var window = new Window { Content = doc, Width = 800, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        doc.WysiwygEditor.FocusSourceOffset(20);
        Dispatcher.UIThread.RunJobs();
        var before = ParagraphHeight(doc.WysiwygEditor);
        var caret = doc.WysiwygEditor.CaretSourceOffset;

        AppSettings.Update(s => s.WysiwygFontSize = 30);
        Dispatcher.UIThread.RunJobs();

        Assert.True(ParagraphHeight(doc.WysiwygEditor) > before * 1.8);
        Assert.Equal(caret, doc.WysiwygEditor.CaretSourceOffset);
        Assert.Equal(markdown, doc.GetText());
        Assert.False(doc.IsDirty);
        Assert.Equal(0, doc.WysiwygEditor.Sync.FullRewrites);
        window.Close();
    }

    [AvaloniaFact]
    public void WysiwygFont_ChangedWhileHidden_AppliesWhenShownAgain()
    {
        using var _ = new DefaultFontsAfter();
        var editor = new WysiwygEditor();
        editor.Load("text\n");
        var window = new Window { Content = editor, Width = 800, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var before = ParagraphHeight(editor);

        window.Content = null; // as when the Settings tab is in front
        AppSettings.Update(s => s.WysiwygFontSize = 24);
        window.Content = editor;
        Dispatcher.UIThread.RunJobs();

        Assert.True(ParagraphHeight(editor) > before * 1.4);
        window.Close();
    }

    [AvaloniaFact]
    public void SourceEditor_FollowsSourceFontSettings()
    {
        using var _ = new DefaultFontsAfter();
        var doc = new DocumentView("Untitled", EditorMode.Source);
        var window = new Window { Content = doc };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(AppSettings.DefaultSourceFontSize, doc.SourceEditor.FontSize);

        AppSettings.Update(s =>
        {
            s.SourceFont = "Courier New";
            s.SourceFontSize = 18;
        });
        Assert.Equal(18, doc.SourceEditor.FontSize);
        Assert.Equal("Courier New", doc.SourceEditor.FontFamily.FamilyNames[0]);

        // The WYSIWYG font is separate.
        Assert.Equal(AppSettings.DefaultWysiwygFontSize, Palette.BodySize);
        window.Close();
    }

    [AvaloniaFact]
    public void AppearancePage_FontControls_SaveSettings()
    {
        using var _ = new DefaultFontsAfter();
        var view = new SettingsView();
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var page = view.GetLogicalDescendants().OfType<AppearancePage>().Single();

        Assert.Equal("Default (Inter)", page.WysiwygFont.FamilyBox.SelectedItem);
        Assert.Equal("Default (monospace)", page.SourceFont.FamilyBox.SelectedItem);
        Assert.Equal((decimal)AppSettings.DefaultWysiwygFontSize, page.WysiwygFont.SizeBox.Value);
        Assert.Equal((decimal)AppSettings.DefaultSourceFontSize, page.SourceFont.SizeBox.Value);

        page.WysiwygFont.SizeBox.Value = 19;
        page.SourceFont.SizeBox.Value = 12;
        var family = page.SourceFont.FamilyBox.Items.Cast<string>().ElementAt(1);
        page.SourceFont.FamilyBox.SelectedItem = family;

        Assert.Equal(19, AppSettings.Current.WysiwygFontSize);
        Assert.Equal(12, AppSettings.Current.SourceFontSize);
        Assert.Equal(family, AppSettings.Current.SourceFont);
        Assert.Null(AppSettings.Current.WysiwygFont);

        using var json = JsonDocument.Parse(File.ReadAllText(AppSettings.FilePath));
        Assert.Equal(19, json.RootElement.GetProperty("WysiwygFontSize").GetDouble());
        Assert.Equal(family, json.RootElement.GetProperty("SourceFont").GetString());

        // Back to the default font.
        page.SourceFont.FamilyBox.SelectedIndex = 0;
        Assert.Null(AppSettings.Current.SourceFont);
        window.Close();
    }

    [AvaloniaFact]
    public void AppearancePage_ShowsFontsChangedElsewhere()
    {
        using var _ = new DefaultFontsAfter();
        var view = new SettingsView();
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var page = view.GetLogicalDescendants().OfType<AppearancePage>().Single();

        AppSettings.Update(s =>
        {
            s.WysiwygFont = "Not An Installed Font";
            s.WysiwygFontSize = 22;
        });

        Assert.Equal("Not An Installed Font", page.WysiwygFont.FamilyBox.SelectedItem);
        Assert.Equal(22m, page.WysiwygFont.SizeBox.Value);
        window.Close();
    }

    [Fact]
    public void FontSizes_AreClampedAndRounded()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{ "WysiwygFontSize": 300, "SourceFontSize": 12.3 }""")!;
        Assert.Equal(AppSettings.MaxFontSize, settings.WysiwygFontSize);
        Assert.Equal(12.5, settings.SourceFontSize);
        Assert.Null(settings.WysiwygFont);
        Assert.Equal(AppSettings.DefaultWysiwygFontSize, new AppSettings().WysiwygFontSize);
    }
}
