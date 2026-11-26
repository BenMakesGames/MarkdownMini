namespace MarkdownMini.Markdown;

/// <summary>A text replacement in one run of rich text, which can often be applied to the source in place.</summary>
public sealed record DirectTextEdit(RichText Text, int Start, int End, string Inserted, bool TableCell = false);

/// <summary>
/// Keeps an editable <see cref="MarkdownDocument"/> model in step with its Markdown source, which is the source of
/// truth. Model edits are turned into the smallest source edits that verifiably produce the intended model:
/// <list type="number">
/// <item>an in-place text edit (typing/deleting inside existing text),</item>
/// <item>rewriting just the changed block(s), list item(s) or table row(s),</item>
/// <item>rewriting the changed top-level block(s),</item>
/// <item>rewriting the whole document (last resort).</item>
/// </list>
/// </summary>
public sealed partial class DocumentSync
{
    public DocumentSync(string source) => Reset(source);

    public string Source { get; private set; } = "";

    /// <summary>How many commits had to fall back to rewriting the whole document (diagnostics and tests).</summary>
    public int FullRewrites { get; private set; }

    /// <summary>Describes the most recent whole-document fallback (diagnostics and tests).</summary>
    public string? LastFallbackReport { get; private set; }
    public MarkdownDocument Model { get; private set; } = new();

    /// <summary>Re-parses after the source changed for some other reason (source editor, undo, reload).</summary>
    public void Reset(string source)
    {
        Source = source;
        Model = MarkdownParser.Parse(source);
    }

    /// <summary>Link reference definitions affect the whole document, which limits local verification.</summary>
    private bool HasDefinitions => DefinitionPattern().IsMatch(Source);

    [System.Text.RegularExpressions.GeneratedRegex(@"^ {0,3}\[[^\]]+\]:", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex DefinitionPattern();

    /// <summary>
    /// Mutates the model and computes the matching source edits, which are applied to <see cref="Source"/> and
    /// returned (empty when the change has no Markdown representation, e.g. adding a blank paragraph).
    /// If even a full rewrite doesn't reproduce the model exactly, the model is replaced by the parse
    /// (<paramref name="modelReplaced"/>) so the two never diverge.
    /// </summary>
    /// <param name="hint">An edit to try first; it is used only if it produces exactly the intended model.</param>
    public IReadOnlyList<SourceEdit> Commit(Action mutate, DirectTextEdit? direct, out bool modelReplaced, SourceEdit? hint = null)
    {
        modelReplaced = false;
        var beforeText = direct?.Text.Clone();
        var topLevelBefore = ModelCompare.Real(Model.Blocks).Count;
        // Typing is the hot path and never needs the old model: avoid cloning the whole document for it.
        var before = direct is null ? Model.Clone() : null;
        mutate();
        var sameShape = ModelCompare.Real(Model.Blocks).Count == topLevelBefore;

        // Candidates go from most to least precise. The first that reproduces the model exactly wins; failing that,
        // the first that differs only in list tightness, which Markdown can't always express (an empty first nested
        // item needs a blank line before it). The model keeps its tightness and a later edit tightens the source.
        Candidate? exceptTightness = null;
        bool AcceptExact(IReadOnlyList<SourceEdit> edits, bool sameShape)
        {
            var c = Check(edits, sameShape);
            if (c.Fit == Fit.Exact) c.Apply();
            else if (c.Fit == Fit.ExceptTightness) exceptTightness ??= c;
            return c.Fit == Fit.Exact;
        }

        if (direct is not null && beforeText is not null)
        {
            foreach (var candidate in SourceRewriter.TextEditCandidates(Source, beforeText, direct.Start, direct.End,
                         direct.Inserted, direct.Text, direct.TableCell))
            {
                if (AcceptExact([candidate], sameShape)) return [candidate];
            }
        }

        if (hint is { } suggested && AcceptExact([suggested], sameShape)) return [suggested];

        // The source hasn't changed yet, so parsing it reproduces the model as it was before the mutation.
        before ??= MarkdownParser.Parse(Source);
        var diff = SourceRewriter.TryDiff(Source, before, Model);
        if (diff is { Count: 0 })
        {
            // Nothing to write, but blocks may have been replaced by equal new objects that lack source positions.
            var reparsed = MarkdownParser.Parse(Source);
            if (ModelCompare.Equal(Model, reparsed)) ModelCompare.Adopt(Model, reparsed);
            return diff;
        }
        if (diff is not null && AcceptExact(diff, sameShape)) return diff;

        // The precise edit didn't read back as intended (Markdown context rules can bite, e.g. an empty list
        // item can't interrupt a paragraph): rewrite the changed top-level blocks whole instead.
        var shallow = SourceRewriter.TryDiff(Source, before, Model, recurse: false);
        if (shallow is { Count: > 0 } && AcceptExact(shallow, sameShape: false)) return shallow;

        if (exceptTightness is not null)
        {
            exceptTightness.Apply();
            return exceptTightness.Edits;
        }

        diff ??= [];
        var whole = SourceRewriter.WholeDocument(Source, Model);
        FullRewrites++;
        LastFallbackReport = (diff.Count == 0 ? "no local edit possible; old blocks: " + string.Join(", ", ModelCompare.Real(before.Blocks).Select(b => $"{b.GetType().Name}@{b.SourceStart}-{b.SourceEnd}")) + "\n" : "")
            + $"source before:\n{Source}\n--- local edits tried:\n" +
            string.Join("\n", diff.Select(e => $"@{e.Offset}+{e.Length}: [{Source.Substring(e.Offset, e.Length)}] -> [{e.Text}]")) +
            $"\n--- which produce:\n{SourceRewriter.Apply(Source, diff)}\n--- whole rewrite:\n{whole[0].Text}";
        if (Check(whole, sameShape: false) is { Fit: not Fit.None } fits)
        {
            fits.Apply();
            return whole;
        }

        Source = SourceRewriter.Apply(Source, whole);
        Model = MarkdownParser.Parse(Source);
        modelReplaced = true;
        return whole;
    }

    private enum Fit { None, ExceptTightness, Exact }

    /// <summary>Source edits, how faithfully they reproduce the model, and how to apply them.</summary>
    private sealed record Candidate(IReadOnlyList<SourceEdit> Edits, Fit Fit, Action Apply);

    private Candidate Check(IReadOnlyList<SourceEdit> edits, bool sameShape)
    {
        if (sameShape && edits.Count == 1 && CheckLocally(edits[0]) is { } local) return local;
        var candidate = SourceRewriter.Apply(Source, edits);
        var parsed = MarkdownParser.Parse(candidate);
        var fit = !ModelCompare.Equal(Model, parsed) ? Fit.None
            : ModelCompare.SameTightness(Model.Blocks, parsed.Blocks) ? Fit.Exact : Fit.ExceptTightness;
        return new(edits, fit, () =>
        {
            Source = candidate;
            ModelCompare.Adopt(Model, parsed);
        });
    }

    /// <summary>
    /// Verifies an edit that lies inside one top-level block by re-parsing just that block. Sound because
    /// CommonMark parses blank-line-separated top-level blocks independently, except for link reference
    /// definitions (global) and constructs that run past blank lines (unclosed fences, some HTML), which make
    /// the local parse disagree. Returns null when local verification isn't applicable (use a full parse).
    /// </summary>
    private Candidate? CheckLocally(SourceEdit edit)
    {
        var blocks = ModelCompare.Real(Model.Blocks);
        var index = -1;
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (!b.HasSource || b is CodeBlock { Fenced: false }) continue;
            var end = b.SourceEnd;
            while (end < Source.Length && Source[end] is ' ' or '\t') end++;
            if (b.SourceStart <= edit.Offset && edit.Offset + edit.Length <= end)
            {
                index = i;
                break;
            }
        }
        if (index < 0) return null;
        var block = blocks[index];
        var start = block.SourceStart;
        var oldEnd = Math.Max(block.SourceEnd, edit.Offset + edit.Length);
        if (!BlankLineBefore(Source, start) || !BlankLineAfter(Source, oldEnd)) return null;

        var delta = edit.Text.Length - edit.Length;
        var candidate = SourceRewriter.Apply(Source, [edit]);
        var region = candidate[start..(oldEnd + delta)];
        if ((region.Contains('[') || region.Contains(']')) && HasDefinitions) return null;

        var parsed = MarkdownParser.Parse(region);
        if (parsed.Blocks is not [var only] || !ModelCompare.BlockEqual(block, only)) return new([edit], Fit.None, () => { });

        return new([edit], ModelCompare.SameTightness(block, only) ? Fit.Exact : Fit.ExceptTightness, () =>
        {
            ModelCompare.Shift(only, start);
            Source = candidate;
            ModelCompare.AdoptBlock(block, only);
            foreach (var b in blocks.Skip(index + 1)) ModelCompare.Shift(b, delta);
        });
    }

    private static bool BlankLineBefore(string src, int pos)
    {
        var lineStart = pos > 0 ? src.LastIndexOf('\n', pos - 1) + 1 : 0;
        if (src.AsSpan(lineStart, pos - lineStart).Trim().Length > 0) return false; // must start its line
        if (lineStart == 0) return true;
        var prevStart = lineStart >= 2 ? src.LastIndexOf('\n', lineStart - 2) + 1 : 0;
        return src.AsSpan(prevStart, lineStart - 1 - prevStart).Trim().Length == 0;
    }

    private static bool BlankLineAfter(string src, int pos)
    {
        var lineEnd = src.IndexOf('\n', pos);
        if (lineEnd < 0) return src.AsSpan(pos).Trim().Length == 0;
        if (src.AsSpan(pos, lineEnd - pos).Trim().Length > 0) return false;
        var nextEnd = src.IndexOf('\n', lineEnd + 1);
        if (nextEnd < 0) nextEnd = src.Length;
        return src.AsSpan(lineEnd + 1, nextEnd - lineEnd - 1).Trim().Length == 0;
    }

}
