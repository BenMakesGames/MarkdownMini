using Avalonia;
using Avalonia.Input.TextInput;

namespace MarkdownMini.Editors;

/// <summary>
/// Connects an <see cref="InlineEditor"/> to the platform's input methods: IMEs, the Windows emoji panel (Win+.),
/// dictation and touch keyboards. Without a client Avalonia detaches the window's input context while the editor
/// has focus (on Windows, <c>ImmAssociateContext(hwnd, NULL)</c>), and text from those sources goes nowhere.
/// </summary>
/// <remarks>
/// Committed text arrives as an ordinary <c>TextInput</c> event, so it becomes a normal edit. Text being composed
/// is drawn inline by the editor (preedit) and isn't in the model until then. Preedit is required, not a nicety:
/// on Windows, Avalonia hides the IME's own composition window, and the emoji panel composes every emoji picked
/// until it closes, so without preedit nothing would show until then.
/// </remarks>
internal sealed class InlineEditorInputClient(InlineEditor editor) : TextInputMethodClient
{
    private bool _settingSelection;

    public override Visual TextViewVisual => editor;

    public override bool SupportsPreedit => true;

    public override bool SupportsSurroundingText => true;

    public override string SurroundingText => editor.Text.Text;

    public override Rect CursorRectangle => editor.Bounds.Width > 0 ? editor.CaretRect() : default;

    public override void SetPreeditText(string? preeditText) => editor.SetPreedit(preeditText, null);

    public override void SetPreeditText(string? preeditText, int? cursorPos) => editor.SetPreedit(preeditText, cursorPos);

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

    /// <summary>Called by the editor when only the caret's place on screen changed (the composition did).</summary>
    public void CursorMoved() => RaiseCursorRectangleChanged();

    /// <summary>Asks for the on-screen keyboard (on a touch device).</summary>
    public void RequestInputPane() => RaiseInputPaneActivationRequested();
}
