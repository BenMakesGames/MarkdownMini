using Avalonia;
using Avalonia.Input.TextInput;

namespace MarkdownMini.Editors;

/// <summary>
/// Connects an <see cref="InlineEditor"/> to the platform's input methods: IMEs, the Windows emoji panel (Win+.),
/// dictation and touch keyboards. Without a client Avalonia detaches the window's input context while the editor
/// has focus (on Windows, <c>ImmAssociateContext(hwnd, NULL)</c>), and text from those sources goes nowhere.
/// </summary>
/// <remarks>
/// Committed text still arrives as an ordinary <c>TextInput</c> event, so it becomes a normal edit. Text being
/// composed isn't drawn inline (<see cref="SupportsPreedit"/> is false); the IME shows it in its own window,
/// placed at <see cref="CursorRectangle"/>.
/// </remarks>
internal sealed class InlineEditorInputClient(InlineEditor editor) : TextInputMethodClient
{
    private bool _settingSelection;

    public override Visual TextViewVisual => editor;

    public override bool SupportsPreedit => false;

    public override bool SupportsSurroundingText => true;

    public override string SurroundingText => editor.Text.Text;

    public override Rect CursorRectangle => editor.Bounds.Width > 0 ? editor.CaretRectAt(editor.CaretOffset) : default;

    /// <summary>
    /// The selection within <see cref="SurroundingText"/>. While a selection spans several blocks it is reported as
    /// collapsed: Avalonia deletes a reported selection with a synthetic Delete key when composition starts, and the
    /// committed text replaces the cross-block selection anyway (see <c>WysiwygEditor.OnPreviewTextInput</c>).
    /// </summary>
    public override TextSelection Selection
    {
        get => editor.InCrossBlockSelection
            ? new TextSelection(editor.CaretOffset, editor.CaretOffset)
            : new TextSelection(editor.AnchorOffset, editor.CaretOffset);
        set
        {
            if (editor.InCrossBlockSelection) return;
            _settingSelection = true;
            try { editor.Select(value.Start, value.End); }
            finally { _settingSelection = false; }
        }
    }

    /// <summary>Called by the editor when its caret, selection, text or position on screen may have changed.</summary>
    public void Changed()
    {
        RaiseCursorRectangleChanged();
        RaiseSurroundingTextChanged();
        if (!_settingSelection) RaiseSelectionChanged(); // don't echo the input method's own change back to it
    }

    /// <summary>Asks for the on-screen keyboard (on a touch device).</summary>
    public void RequestInputPane() => RaiseInputPaneActivationRequested();
}
