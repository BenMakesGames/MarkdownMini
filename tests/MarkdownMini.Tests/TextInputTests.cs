using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MarkdownMini.Editors;

namespace MarkdownMini.Tests;

/// <summary>Text from input methods (IMEs, the Windows emoji panel) and characters outside the BMP.</summary>
public class TextInputTests
{
    private static (Window Window, WysiwygEditor Editor) MakeEditor(string markdown)
    {
        var editor = new WysiwygEditor();
        editor.Load(markdown);
        var window = new Window { Width = 800, Height = 600, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        editor.FocusEditor();
        Dispatcher.UIThread.RunJobs();
        return (window, editor);
    }

    private static void Input(Window w, string text)
    {
        w.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window w, Key key)
    {
        w.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        w.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextInputMethodClient? RequestClient(Window w)
    {
        var focused = Assert.IsAssignableFrom<Interactive>(w.FocusManager!.GetFocusedElement());
        var args = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        focused.RaiseEvent(args);
        return args.Client;
    }

    [Fact]
    public void SurrogateJoinerPairsHalvesAndDropsStrays()
    {
        var joiner = new SurrogateJoiner();
        Assert.Equal("", joiner.Feed("\uD83D"));
        Assert.Equal("😀", joiner.Feed("\uDE00"));
        Assert.Equal("😀x", joiner.Feed("😀x"));
        Assert.Equal("a", joiner.Feed("a\uDE00"));      // stray low surrogate
        Assert.Equal("", joiner.Feed("\uD83D"));
        Assert.Equal("x", joiner.Feed("x"));            // the held high surrogate never got its pair
        Assert.Equal("ab", joiner.Feed("a\uD83Db\uD83D"));
        Assert.Equal("😀", joiner.Feed("\uDE00"));
    }

    [AvaloniaFact]
    public void InlineEditorIsAnInputMethodClient()
    {
        var (w, _) = MakeEditor("Hello\n");
        Press(w, Key.End);
        var focused = w.FocusManager!.GetFocusedElement();
        var client = RequestClient(w);

        Assert.NotNull(client);
        Assert.Same(focused, client.TextViewVisual);
        Assert.Equal("Hello", client.SurroundingText);
        Assert.Equal(new TextSelection(5, 5), client.Selection);
        Assert.True(client.CursorRectangle.Height > 0);
        Assert.True(client.CursorRectangle.X > 0);
    }

    [AvaloniaFact]
    public void InputClientReportsCaretMoves()
    {
        var (w, _) = MakeEditor("Hello\n");
        var client = RequestClient(w)!;
        var moves = 0;
        client.CursorRectangleChanged += (_, _) => moves++;
        var before = client.CursorRectangle;

        Press(w, Key.End);

        Assert.True(moves > 0);
        Assert.True(client.CursorRectangle.X > before.X);
    }

    [AvaloniaFact]
    public void CompositionIsShownButNotInTheTextUntilCommitted()
    {
        var (w, editor) = MakeEditor("Hi there\n");
        Press(w, Key.Right);
        Press(w, Key.Right);
        var client = RequestClient(w)!;
        Assert.True(client.SupportsPreedit);
        var before = client.CursorRectangle;

        // The Windows emoji panel composes every emoji picked until it closes.
        client.SetPreeditText("😀", null);
        client.SetPreeditText("😀😀", null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Hi there\n", editor.GetMarkdown());
        Assert.Equal("Hi there", client.SurroundingText);
        Assert.True(client.CursorRectangle.X > before.X); // the caret is after the composition

        client.SetPreeditText(null, null);
        Input(w, "😀😀");
        Assert.Equal("Hi😀😀 there\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void SourceViewShowsCompositionButKeepsItOutOfTheDocument()
    {
        var source = new SourceEditor { Text = "# Hi there\n" };
        var w = new Window { Width = 800, Height = 600, Content = source };
        w.Show();
        source.TextArea.Focus();
        source.CaretOffset = 4;
        Dispatcher.UIThread.RunJobs();

        var client = RequestClient(w)!;
        Assert.True(client.SupportsPreedit);
        Assert.Same(source.TextArea, client.TextViewVisual);
        Assert.Equal("# Hi there", client.SurroundingText);

        var plain = RenderedWidth(source);
        client.SetPreeditText("😀😀", null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(RenderedWidth(source) > plain); // drawn on screen...
        Assert.Equal("# Hi there\n", source.Text);  // ...but not in the document

        client.SetPreeditText(null, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(plain, RenderedWidth(source));
        Input(w, "😀😀");
        Assert.Equal("# Hi😀😀 there\n", source.Text);
    }

    /// <summary>The width of the first line as the source view draws it.</summary>
    private static double RenderedWidth(SourceEditor source)
    {
        var line = source.TextArea.TextView.GetOrConstructVisualLine(source.Document.GetLineByNumber(1));
        return line.TextLines.Sum(l => l.WidthIncludingTrailingWhitespace);
    }

    [AvaloniaFact]
    public void ClickingAfterACompositionMapsToTheText()
    {
        var (w, editor) = MakeEditor("ab\n");
        Press(w, Key.Right);
        var client = RequestClient(w)!;
        var endBefore = ((InlineEditor)client.TextViewVisual).CaretRectAt(2);
        client.SetPreeditText("xyz", 1);
        Dispatcher.UIThread.RunJobs();
        var view = (InlineEditor)client.TextViewVisual;
        Assert.True(view.CaretRectAt(2).X > endBefore.X); // "b" moved right of the composition
        Assert.Equal(2, view.OffsetAt(view.CaretRectAt(2).Center + new Vector(1, 0)));
        Assert.Equal("ab\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void InputMethodCanSetTheSelection()
    {
        var (w, editor) = MakeEditor("Hello\n");
        var client = RequestClient(w)!;
        client.Selection = new TextSelection(1, 4);
        Input(w, "a");
        Assert.Equal("Hao\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void EmojiTypedAsSurrogateHalvesIsOneCharacterAndOneUndoStep()
    {
        var (w, editor) = MakeEditor("");
        Input(w, "\uD83D");
        Assert.Equal("", editor.GetMarkdown().Trim());
        Input(w, "\uDE00");
        Assert.Equal("😀\n", editor.GetMarkdown());

        editor.Undo();
        Assert.Equal("", editor.GetMarkdown().Trim());
    }

    [AvaloniaFact]
    public void EmojiFromAnInputMethodIsInsertedWhole()
    {
        var (w, editor) = MakeEditor("Hi\n");
        Press(w, Key.End);
        Input(w, "👍🏽"); // the emoji panel commits a whole sequence at once
        Assert.Equal("Hi👍🏽\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void BackspaceRemovesAWholeEmojiSequence()
    {
        var (w, editor) = MakeEditor("a👍🏽b🇯🇵🇫🇷x👨‍👩‍👧\n");
        Press(w, Key.End);
        Press(w, Key.Back);
        Assert.Equal("a👍🏽b🇯🇵🇫🇷x\n", editor.GetMarkdown());
        Press(w, Key.Left);
        Press(w, Key.Back);
        Assert.Equal("a👍🏽b🇯🇵x\n", editor.GetMarkdown());
        Press(w, Key.Left);
        Press(w, Key.Left);
        Press(w, Key.Back);
        Assert.Equal("ab🇯🇵x\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void ArrowsStepOverAccentedLettersButBackspaceTakesTheAccentAlone()
    {
        var (w, editor) = MakeEditor("éx\n");
        Press(w, Key.End);
        Press(w, Key.Left);
        Press(w, Key.Back);
        Assert.Equal("ex\n", editor.GetMarkdown());

        editor.Undo();
        Press(w, Key.End);
        Press(w, Key.Left);
        Press(w, Key.Left);
        Press(w, Key.Delete);
        Assert.Equal("x\n", editor.GetMarkdown());
    }

    [AvaloniaFact]
    public void SurrogateHalvesAreJoinedInCodeBlocks()
    {
        var (w, editor) = MakeEditor("```\ncode\n```\n");
        Assert.IsType<TextBox>(w.FocusManager!.GetFocusedElement());
        Press(w, Key.End);
        Input(w, "\uD83D");
        Input(w, "\uDE00");
        Assert.Equal("```\ncode😀\n```\n", editor.GetMarkdown());
    }
}
