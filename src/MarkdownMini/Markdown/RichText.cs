using System.Text;

namespace MarkdownMini.Markdown;

/// <summary>Target of a hyperlink.</summary>
public sealed record LinkTarget(string Url, string? Title);

/// <summary>An inline image. Represented in <see cref="RichText"/> as a single <see cref="RichText.ObjectChar"/>.</summary>
public sealed record ImageInfo(string Url, string Alt, string? Title);

/// <summary>Formatting applied to a single character of a <see cref="RichText"/>.</summary>
public sealed record InlineStyle(
    bool Bold = false,
    bool Italic = false,
    bool Code = false,
    LinkTarget? Link = null,
    ImageInfo? Image = null,
    bool Html = false,
    bool Strikethrough = false)
{
    public static readonly InlineStyle Plain = new();

    /// <summary>The style that newly typed text should inherit from this one (images and raw HTML are atomic and never inherited).</summary>
    public InlineStyle ForTyping() => Image is null && !Html ? this : this with { Image = null, Html = false };
}

/// <summary>
/// A mutable run of text in which every character carries an <see cref="InlineStyle"/>.
/// Hard line breaks are stored as '\n'; images are stored as <see cref="ObjectChar"/>.
/// </summary>
public sealed class RichText
{
    public const char ObjectChar = '￼';
    public const char HardBreak = '\n';

    private readonly StringBuilder _text = new();
    private readonly List<InlineStyle> _styles = [];

    // Where each character came from in the Markdown source: [start, end) of its source form
    // (e.g. "\*" for an escaped asterisk), or -1 when unknown (typed but not yet re-parsed).
    private readonly List<int> _sourceStart = [];
    private readonly List<int> _sourceEnd = [];

    /// <summary>Source range holding this text's content (e.g. a paragraph's span, a table cell between its pipes); -1 if unknown.</summary>
    public int ContentStart { get; set; } = -1;
    public int ContentEnd { get; set; } = -1;

    public RichText() { }

    public RichText(string text, InlineStyle? style = null) => Append(text, style ?? InlineStyle.Plain);

    public int Length => _text.Length;
    public string Text => _text.ToString();
    public char this[int index] => _text[index];
    public InlineStyle StyleAt(int index) => _styles[index];
    public bool IsEmpty => _text.Length == 0;

    /// <summary>True when the text has no non-whitespace content (and so would vanish from Markdown).</summary>
    public bool IsBlank
    {
        get
        {
            for (var i = 0; i < _text.Length; i++)
                if (!char.IsWhiteSpace(_text[i]) || _styles[i].Code) return false;
            return true;
        }
    }

    public int SourceStartAt(int index) => _sourceStart[index];
    public int SourceEndAt(int index) => _sourceEnd[index];

    public void SetSource(int index, int start, int end)
    {
        _sourceStart[index] = start;
        _sourceEnd[index] = end;
    }

    /// <summary>
    /// Copies source positions from <paramref name="other"/> (the same text as re-parsed), aligning the two
    /// around whitespace the parser dropped or collapsed. Unmatched characters get -1.
    /// </summary>
    public void AdoptSourceFrom(RichText other)
    {
        ContentStart = other.ContentStart;
        ContentEnd = other.ContentEnd;
        int i = 0, j = 0;
        while (i < Length)
        {
            if (j < other.Length && _text[i] == other._text[j])
            {
                SetSource(i++, other._sourceStart[j], other._sourceEnd[j]);
                j++;
            }
            else if (IsLooseWhitespace(i)) SetSource(i++, -1, -1);
            else if (j < other.Length && other.IsLooseWhitespace(j)) j++;
            else SetSource(i++, -1, -1);
        }
    }

    private bool IsLooseWhitespace(int i) => _text[i] is ' ' or '\t' or '\n' && !_styles[i].Code;

    /// <summary>Moves all known source positions by <paramref name="delta"/> (text before them was edited).</summary>
    public void ShiftSource(int delta)
    {
        if (ContentStart >= 0) ContentStart += delta;
        if (ContentEnd >= 0) ContentEnd += delta;
        for (var i = 0; i < _sourceStart.Count; i++)
        {
            if (_sourceStart[i] >= 0) _sourceStart[i] += delta;
            if (_sourceEnd[i] >= 0) _sourceEnd[i] += delta;
        }
    }

    public int LeadingWhitespace()
    {
        var i = 0;
        while (i < Length && _text[i] is ' ' or '\t' or '\n' && !_styles[i].Code) i++;
        return i;
    }

    /// <summary>The style that text typed at <paramref name="index"/> should get.</summary>
    public InlineStyle TypingStyleAt(int index)
    {
        if (IsEmpty) return InlineStyle.Plain;
        if (index == 0) return _styles[0].ForTyping() with { Link = null, Code = false };
        var before = _styles[index - 1].ForTyping();
        if (_text[index - 1] == HardBreak) before = before with { Code = false };
        var after = index < Length ? _styles[index] : null;
        // Don't extend links or code spans by typing at their trailing edge.
        if (before.Link is not null && after?.Link != before.Link) before = before with { Link = null };
        if (before.Code && after?.Code != true) before = before with { Code = false };
        return before;
    }

    /// <summary>True when the text consists of exactly one image and nothing else.</summary>
    public bool IsSingleImage => _text.Length == 1 && _styles[0].Image is not null;

    public void Append(string text, InlineStyle style) => Insert(_text.Length, text, style);

    public void Append(RichText other)
    {
        for (var i = 0; i < other.Length; i++)
        {
            _text.Append(other._text[i]);
            _styles.Add(other._styles[i]);
            _sourceStart.Add(other._sourceStart[i]);
            _sourceEnd.Add(other._sourceEnd[i]);
        }
    }

    public void Insert(int index, string text, InlineStyle style)
    {
        _text.Insert(index, text);
        _styles.InsertRange(index, Enumerable.Repeat(style, text.Length));
        _sourceStart.InsertRange(index, Enumerable.Repeat(-1, text.Length));
        _sourceEnd.InsertRange(index, Enumerable.Repeat(-1, text.Length));
    }

    public void Insert(int index, RichText other)
    {
        _text.Insert(index, other.Text);
        _styles.InsertRange(index, other._styles);
        // Pasted text has no position in this document's source yet.
        _sourceStart.InsertRange(index, Enumerable.Repeat(-1, other.Length));
        _sourceEnd.InsertRange(index, Enumerable.Repeat(-1, other.Length));
    }

    public void Delete(int start, int length)
    {
        if (length <= 0) return;
        _text.Remove(start, length);
        _styles.RemoveRange(start, length);
        _sourceStart.RemoveRange(start, length);
        _sourceEnd.RemoveRange(start, length);
    }

    public RichText Slice(int start, int length)
    {
        var r = new RichText();
        r._text.Append(_text.ToString(start, length));
        r._styles.AddRange(_styles.GetRange(start, length));
        r._sourceStart.AddRange(_sourceStart.GetRange(start, length));
        r._sourceEnd.AddRange(_sourceEnd.GetRange(start, length));
        return r;
    }

    /// <summary>Removes and returns everything from <paramref name="start"/> to the end.</summary>
    public RichText SplitOff(int start)
    {
        var tail = Slice(start, Length - start);
        Delete(start, Length - start);
        return tail;
    }

    public RichText Clone()
    {
        var r = Slice(0, Length);
        r.ContentStart = ContentStart;
        r.ContentEnd = ContentEnd;
        return r;
    }

    public void ApplyStyle(int start, int length, Func<InlineStyle, InlineStyle> change)
    {
        for (var i = start; i < start + length; i++)
            _styles[i] = change(_styles[i]);
    }

    public void ReplaceStyle(int index, InlineStyle style) => _styles[index] = style;

    public bool All(int start, int length, Func<InlineStyle, bool> predicate)
    {
        if (length <= 0) return false;
        for (var i = start; i < start + length; i++)
            if (!predicate(_styles[i])) return false;
        return true;
    }

    /// <summary>Enumerates maximal runs of identical style.</summary>
    public IEnumerable<(int Start, int Length, InlineStyle Style)> Runs()
    {
        var i = 0;
        while (i < _text.Length)
        {
            var s = _styles[i];
            var j = i + 1;
            while (j < _text.Length && _styles[j] == s) j++;
            yield return (i, j - i, s);
            i = j;
        }
    }

    /// <summary>Plain-text rendering used for display: images become their alt text placeholder char.</summary>
    public override string ToString() => Text;

    public string ToPlainText()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < Length; i++)
            sb.Append(_styles[i].Image is { } img ? img.Alt : _text[i]);
        return sb.ToString();
    }
}
