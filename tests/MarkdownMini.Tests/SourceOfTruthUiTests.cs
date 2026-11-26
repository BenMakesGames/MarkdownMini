using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MarkdownMini.Documents;
using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

/// <summary>The Markdown text is the source of truth: WYSIWYG edits are applied to it surgically.</summary>
public class SourceOfTruthUiTests
{
    private const string Sample = """
        Intro with _underscore emphasis_ and a [ref link][r]
        that is hard-wrapped.

        * star bullet
        * second

        Setext Heading
        ==============

        [r]: http://example.com

        Last paragraph.

        """;

    private static (Window Window, DocumentView Doc) Open(string text)
    {
        var doc = new DocumentView("Untitled");
        var window = new Window { Width = 900, Height = 700, Content = doc };
        window.Show();
        doc.SetMode(EditorMode.Source);
        doc.SourceEditor.Document.Text = text;
        doc.SourceEditor.Document.UndoStack.ClearAll();
        doc.SourceEditor.Document.UndoStack.MarkAsOriginalFile();
        Pump();
        return (window, doc);
    }

    private static void Pump()
    {
        for (var i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs();
    }

    private static void Type(Window w, string text)
    {
        foreach (var c in text)
        {
            w.KeyTextInput(c.ToString());
            Pump();
        }
    }

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        w.KeyRelease(key, mods, PhysicalKey.None, null);
        Pump();
    }

    [AvaloniaFact]
    public void CaretCarriesAcrossModesAndEditsLandInPlace()
    {
        var (w, doc) = Open(Sample);
        doc.SourceEditor.CaretOffset = Sample.IndexOf("hard-wrapped", StringComparison.Ordinal);
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        Type(w, "very ");
        Assert.Equal(Sample.Replace("that is hard-wrapped", "that is very hard-wrapped"), doc.GetText());

        doc.SetMode(EditorMode.Source);
        Pump();
        Assert.Equal(Sample.IndexOf("hard-wrapped", StringComparison.Ordinal) + "very ".Length, doc.SourceEditor.CaretOffset);
    }

    [AvaloniaFact]
    public void OneUndoHistoryAcrossModesAndDirtyFollowsIt()
    {
        var (w, doc) = Open(Sample);
        doc.SourceEditor.CaretOffset = Sample.IndexOf("Last", StringComparison.Ordinal);
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        Type(w, "The ");
        Assert.True(doc.IsDirty);
        Assert.StartsWith("The Last", doc.GetText()[Sample.IndexOf("Last", StringComparison.Ordinal)..]);

        // Undo from the source editor reverts the WYSIWYG typing, and the document is clean again.
        doc.SetMode(EditorMode.Source);
        Pump();
        doc.SourceEditor.Document.UndoStack.Undo();
        Pump();
        Assert.Equal(Sample, doc.GetText());
        Assert.False(doc.IsDirty);

        // Redo, then undo again from WYSIWYG with Ctrl+Z.
        doc.SourceEditor.Document.UndoStack.Redo();
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        Press(w, Key.Z, RawInputModifiers.Control);
        Assert.Equal(Sample, doc.GetText());
        Assert.False(doc.IsDirty);
    }

    [AvaloniaFact]
    public void SourceEditsShowUpInWysiwyg()
    {
        var (_, doc) = Open(Sample);
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        doc.SourceEditor.Document.Insert(0, "# New title\n\n");
        Pump();
        Assert.IsType<HeadingBlock>(doc.WysiwygEditor.Document.Blocks[0]);
    }

    [AvaloniaTheory]
    [InlineData(5)]
    [InlineData(11)]
    [InlineData(123)]
    public void RandomKeystrokesKeepModelAndSourceInSync(int seed)
    {
        var (w, doc) = Open(Sample + "\n| a | b |\n| - | - |\n| 1 | 2 |\n\n> quote\n> more\n\n1. one\n2. two\n   - nested\n");
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        var editor = doc.WysiwygEditor;
        var initial = doc.GetText();
        var rng = new Random(seed);
        Key[] keys = [Key.Enter, Key.Back, Key.Delete, Key.Tab, Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End];
        const string chars = "ab *_#-1.>`[]";
        for (var step = 0; step < 600; step++)
        {
            var textBefore = doc.GetText();
            var roll = rng.Next(10);
            if (roll < 5) Type(w, chars[rng.Next(chars.Length)].ToString());
            else if (roll < 9) Press(w, keys[rng.Next(keys.Length)], rng.Next(8) == 0 ? RawInputModifiers.Shift : RawInputModifiers.None);
            else Press(w, Key.B, RawInputModifiers.Control);

            var reparsed = MarkdownParser.Parse(doc.GetText());
            Assert.True(ModelCompare.Equal(editor.Document, reparsed), $"step {step}: WYSIWYG model diverged from source:\n{doc.GetText()}");
            // The link definition isn't part of any block the editor shows, so no edit may remove it.
            Assert.True(doc.GetText().Contains("[r]: http://example.com"), $"step {step} (roll {roll}) removed the link definition.\n{editor.Sync.LastFallbackReport}");
        }
        Assert.NotEqual(initial, doc.GetText());
        Assert.True(editor.Sync.FullRewrites == 0, $"{editor.Sync.FullRewrites} whole-document rewrites; last:\n{editor.Sync.LastFallbackReport}");
        // Untouched parts of the source survive verbatim (the link definition is never rewritten).
        Assert.Contains("[r]: http://example.com", doc.GetText());
    }

    [AvaloniaFact]
    public void EnterInsideCodeBlockInsertsNewLine()
    {
        const string text = "```\nabc\ndef\n```\n";
        var (w, doc) = Open(text);
        doc.SourceEditor.CaretOffset = text.IndexOf("abc", StringComparison.Ordinal) + 3;
        doc.SetMode(EditorMode.Wysiwyg);
        Pump();
        var box = Assert.IsType<TextBox>(w.FocusManager!.GetFocusedElement());
        box.CaretIndex = 3;
        Press(w, Key.Enter);
        Type(w, "x");
        Assert.Equal("```\nabc\nx\ndef\n```\n", doc.GetText());
    }
}
