using System.Text;

namespace MarkdownMini.Editors;

/// <summary>
/// Joins text input that arrives one UTF-16 unit at a time. On Windows, Avalonia raises a separate
/// <c>TextInput</c> for each <c>WM_CHAR</c>, so a character outside the BMP (most emoji) typed as keystrokes
/// comes as a high surrogate followed by a low one. Inserting each half would put an invalid string
/// through an edit of its own.
/// </summary>
internal sealed class SurrogateJoiner
{
    private char? _pendingHigh;

    /// <summary>
    /// The text that is ready to insert: <paramref name="text"/>, after any high surrogate held from the last call,
    /// without a trailing high surrogate (held for the next call) and without unpaired surrogates.
    /// </summary>
    public string Feed(string text)
    {
        if (_pendingHigh is { } high)
        {
            _pendingHigh = null;
            text = high + text;
        }
        if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
        {
            _pendingHigh = text[^1];
            text = text[..^1];
        }
        return WithoutLoneSurrogates(text);
    }

    private static string WithoutLoneSurrogates(string text)
    {
        var clean = true;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(text[i])) { clean = false; break; }
        }
        if (clean) return text;

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                sb.Append(text[i]).Append(text[++i]);
            }
            else if (!char.IsSurrogate(text[i]))
            {
                sb.Append(text[i]);
            }
        }
        return sb.ToString();
    }
}
