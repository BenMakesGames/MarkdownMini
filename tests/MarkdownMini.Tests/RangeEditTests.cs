using System.Text;
using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

/// <summary>Deleting, copying and replacing a selection that spans several blocks.</summary>
public class RangeEditTests
{
    // Mark the ends of the selection in the test's Markdown.
    private const char From = '‹';
    private const char To = '›';

    private static (DocumentSync Sync, DocRange Range) Select(string marked)
    {
        var sync = new DocumentSync(marked.Replace(From.ToString(), "").Replace(To.ToString(), ""));
        var leaves = Leaf.All(sync.Model.Blocks);
        var markedLeaves = Leaf.All(MarkdownParser.Parse(marked).Blocks);
        Assert.Equal(leaves.Count, markedLeaves.Count);

        static string TextOf(Leaf l) => l.Text?.Text ?? l.Code ?? "";
        DocPosition Find(char marker)
        {
            var i = markedLeaves.FindIndex(l => TextOf(l).Contains(marker));
            return new DocPosition(leaves[i].Key, TextOf(markedLeaves[i]).IndexOf(marker));
        }
        var range = DocRange.Resolve(sync.Model, Find(From), Find(To));
        Assert.NotNull(range);
        return (sync, range);
    }

    private static string Edit(DocumentSync sync, Func<DocPosition> edit, SourceEdit? hint = null)
    {
        sync.Commit(() => edit(), null, out var replaced, hint);
        Assert.False(replaced, "the model had to be replaced by a re-parse");
        Assert.True(ModelCompare.Equal(sync.Model, MarkdownParser.Parse(sync.Source)), $"model and source diverged:\n{sync.Source}");
        Assert.True(sync.FullRewrites == 0, sync.LastFallbackReport);
        return sync.Source;
    }

    private static string Delete(string marked)
    {
        var (sync, range) = Select(marked);
        return Edit(sync, () => RangeEdits.Delete(sync.Model, range), RangeEdits.DirectDelete(range));
    }

    private static string Replace(string marked, string text)
    {
        var (sync, range) = Select(marked);
        return Edit(sync, () => RangeEdits.InsertText(sync.Model, RangeEdits.Delete(sync.Model, range), text));
    }

    private static string Copy(string marked)
    {
        var (sync, range) = Select(marked);
        return RangeEdits.ToMarkdown(RangeEdits.Copy(sync.Model, range));
    }

    [Theory]
    // Text joins, and takes the first block's type.
    [InlineData("on‹e\n\ntwo\n\nthr›ee\n", "onee\n")]
    [InlineData("# He‹ad\n\npa›ra\n", "# Hera\n")]
    [InlineData("pa‹ra\n\n# He›ad\n", "paad\n")]
    [InlineData("> qu‹ote\n\npa›ra\n\nafter\n", "> qura\n\nafter\n")]
    [InlineData("pa‹ra\n\n> qu›ote\n>\n> second\n", "paote\n\n> second\n")]
    // ...unless nothing is left of the first block.
    [InlineData("# ‹Head\n\npa›ra\n", "ra\n")]
    [InlineData("‹para\n\n# He›ad\n", "# ad\n")]
    [InlineData("before\n\n‹para\n\n- it›em\n- two\n", "before\n\n- em\n- two\n")]
    // Both wholly selected: the first one stays, empty.
    [InlineData("a\n\n# ‹Head\n\npara›\n\nb\n", "a\n\n#\n\nb\n")]
    // The whole document.
    [InlineData("# ‹Head\n\n- a\n- b›\n", "")]
    // Ending at the very start of a block leaves that block alone.
    [InlineData("on‹e\n\ntwo\n\n›three\n", "on\n\nthree\n")]
    [InlineData("‹one\n\n› two\n\nthree\n", "two\n\nthree\n")]
    // Only the break between two blocks is selected: join them.
    [InlineData("one‹\n\n›two\n", "onetwo\n")]
    public void DeletingText(string marked, string expected) => Assert.Equal(expected, Delete(marked));

    [Theory]
    [InlineData("- on‹e\n- two\n- thr›ee\n- four\n", "- onee\n- four\n")]
    [InlineData("- a‹\n- b›b\n  - more\n- c\n", "- ab\n  - more\n- c\n")]
    [InlineData("- on‹e\n- two\n  - nes›ted\n  - more\n- last\n", "- onted\n  - more\n- last\n")]
    [InlineData("- o‹ne\n- two\n  - ›nested\n", "- o\n  - nested\n")]
    [InlineData("- ‹a\n  - b›b\n  - c\n", "- b\n  - c\n")]
    [InlineData("- ‹one\n- tw›o\n", "- o\n")]
    [InlineData("- on‹e\n\npara\n\n- tw›o\n- three\n", "- ono\n- three\n")]
    [InlineData("- one\n\n‹para\n\n- tw›o\n", "- one\n- o\n")]
    [InlineData("pa‹ra\n\n- one\n- t›wo\n  - nested\n- three\n", "pawo\n\n- nested\n- three\n")]
    [InlineData("> qu‹ote\n\n- two\n  - n›ested\n  - more\n", "> quested\n\n- more\n")]
    public void DeletingInLists(string marked, string expected) => Assert.Equal(expected, Delete(marked));

    private const string Table = "| a | b |\n| - | - |\n| c | d |\n| e | f |\n";

    [Theory]
    // Cells in one table are emptied; the table keeps its shape.
    [InlineData("| a | b |\n| - | - |\n| c‹ | d |\n| e | f› |\n", "| a | b |\n| - | - |\n|  |  |\n|  |  |\n")]
    [InlineData("| a | b‹ |\n| - | - |\n| c | d› |\n| e | f |\n", "| a |  |\n| - | - |\n| c |  |\n| e | f |\n")]
    // ...even when the ends are the other two corners of the rectangle.
    [InlineData("| a | b |\n| - | - |\n| c | d‹ |\n| e› | f |\n", "| a | b |\n| - | - |\n|  |  |\n|  |  |\n")]
    // A selection into a table takes whole rows and never joins text across a cell's edge.
    [InlineData("pa‹ra\n\n| a | b |\n| - | - |\n| c› | d |\n| e | f |\n", "pa\n\n|  |  |\n| - | - |\n|  |  |\n| e | f |\n")]
    [InlineData("| a | b |\n| - | - |\n| c | d |\n| e | f‹ |\n\npa›ra\n", "| a | b |\n| - | - |\n| c | d |\n|  |  |\n\nra\n")]
    // A wholly selected table is removed.
    [InlineData("pa‹ra\n\n| a | b |\n| - | - |\n| c | d› |\n\nafter\n", "pa\n\nafter\n")]
    [InlineData("| a | b‹ |\n| - | - |\n| c | d |\n\npa›ra\n", "ra\n")]
    [InlineData("pa‹ra\n\n| a | b |\n| - | - |\n| c | d |\n\naf›ter\n", "pater\n")]
    public void DeletingInTables(string marked, string expected) => Assert.Equal(expected, Delete(marked));

    [Theory]
    // Code stays code: it isn't joined onto a paragraph or the other way around.
    [InlineData("pa‹ra\n\n```\none\ntw›o\nthree\n```\n", "pa\n\n```\no\nthree\n```\n")]
    [InlineData("pa‹ra\n\n```\none›\ntwo\n```\n", "pa\n\n```\ntwo\n```\n")]
    [InlineData("```\none\nt‹wo\n```\n\npa›ra\n", "```\none\nt\n```\n\nra\n")]
    [InlineData("```\n‹one\n```\n\npa›ra\n", "ra\n")]
    [InlineData("```\non‹e\n```\n\npara›\n\nafter\n", "```\non\n```\n\nafter\n")]
    [InlineData("pa‹ra\n\n```\none›\n```\n\nafter\n", "pa\n\nafter\n")]
    [InlineData("on‹e\n\n---\n\n![x](y.png)\n\ntw›o\n", "ono\n")]
    public void DeletingAroundCodeAndAtoms(string marked, string expected) => Assert.Equal(expected, Delete(marked));

    [Theory]
    [InlineData("on‹e\n\ntwo\n\nthr›ee\n", "onXee\n")]
    [InlineData("# ‹Head\n\npara›\n\nb\n", "# X\n\nb\n")]
    [InlineData("‹# Head\n\n- a\n- b›\n", "X\n")]
    [InlineData("| a | b |\n| - | - |\n| c‹ | d› |\n", "| a | b |\n| - | - |\n| X |  |\n")]
    [InlineData("```\none\n‹two\n```\n\npa›ra\n", "```\none\nX\n```\n\nra\n")]
    public void TypingReplacesTheSelection(string marked, string expected)
    {
        if (marked.StartsWith(From)) marked = marked.Replace("‹# ", "# ‹");
        Assert.Equal(expected, Replace(marked, "X"));
    }

    [Fact]
    public void DeletingKeepsTheSourceFormattingOfWhatIsLeft() =>
        Assert.Equal("Intro with _emphasis_ and\na wra wrapped\n__too__.\n",
            Delete("Intro with _emphasis_ and\na wra‹pped line.\n\nMiddle.\n\nLast› wrapped\n__too__.\n"));

    [Fact]
    public void DeletingEverythingKeepsLinkDefinitions() =>
        Assert.Contains("[r]: http://example.com", Delete("‹a [link][r]\n\n[r]: http://example.com\n\nlast›\n"));

    [Theory]
    [InlineData("o‹ne\n\n## Two\n\nthr›ee\n", "ne\n\n## Two\n\nthr")]
    [InlineData("- a\n- b‹b\n- c›c\n", "- b\n- c")]
    [InlineData("- a\n  - ‹b\n- c›\n", "- b\n- c")]
    [InlineData("1. a\n2. ‹b\n3. c›\n", "2. b\n3. c")]
    [InlineData("pa‹ra\n\n> quo›te\n", "ra\n\n> quo")]
    [InlineData("pa‹ra\n\n```cs\none\ntw›o\n```\n", "ra\n\n```cs\none\ntw\n```")]
    [InlineData("**bo‹ld**\n\nx ›y\n", "**ld**\n\nx")]
    // Nothing of the last block (or of the first) is selected.
    [InlineData("o‹ne\n\n›two\n", "ne")]
    [InlineData("one‹\n\ntwo›\n", "two")]
    public void Copying(string marked, string expected) => Assert.Equal(expected, Copy(marked));

    [Theory]
    // Cells become a table of their own; whole rows bring the header along.
    [InlineData("| a | b |\n| - | - |\n| c‹ | d |\n| e | f› |\n", "| c   | d   |\n| --- | --- |\n| e   | f   |")]
    [InlineData("| a | b |\n| - | - |\n| c | d |\n| e‹ | f |\n\npa›ra\n", "| a   | b   |\n| --- | --- |\n| e   | f   |\n\npa")]
    [InlineData("pa‹ra\n\n| a | b |\n| - | - |\n| c› | d |\n| e | f |\n", "ra\n\n| a   | b   |\n| --- | --- |\n| c   | d   |")]
    public void CopyingTables(string marked, string expected) => Assert.Equal(expected, Copy(marked));

    /// <summary>Inserts Markdown at the position marked ‹ and returns the result.</summary>
    private static string Insert(string marked, string markdown)
    {
        var sync = new DocumentSync(marked.Replace(From.ToString(), ""));
        var leaves = Leaf.All(sync.Model.Blocks);
        var markedLeaves = Leaf.All(MarkdownParser.Parse(marked).Blocks);
        var i = markedLeaves.FindIndex(l => (l.Text?.Text ?? l.Code ?? "").Contains(From));
        var at = new DocPosition(leaves[i].Key, (markedLeaves[i].Text?.Text ?? markedLeaves[i].Code)!.IndexOf(From));
        return Edit(sync, () => RangeEdits.Insert(sync.Model, at, MarkdownParser.Parse(markdown).Blocks));
    }

    [Theory]
    [InlineData("on‹e\n", "plain **bold**", "onplain **bold**e\n")]
    [InlineData("on‹e\n", "x\n\ny", "onx\n\nye\n")]
    [InlineData("on‹e\n", "# H\n\ny", "on\n\n# H\n\nye\n")]
    [InlineData("on‹e\n", "x\n\n---", "onx\n\n---\n\ne\n")]
    [InlineData("- a‹\n- b\n", "- x\n- y", "- a\n- x\n- y\n- b\n")]
    [InlineData("- a‹b\n", "- x", "- a\n- x\n- b\n")]
    [InlineData("para‹\n\n- b\n", "- x\n- y", "para\n\n- x\n- y\n- b\n")]
    [InlineData("```\na‹b\n```\n", "# x\n\ny", "```\na# x\n\nyb\n```\n")]
    // Tables aren't nested: cells are overwritten, and the table grows to fit.
    [InlineData("| a | b |\n| - | - |\n| c‹ | d |\n", "| 1 | 2 |\n| - | - |\n| 3 | 4 |", "| a | b |\n| - | - |\n| 1 | 2 |\n| 3 | 4 |\n")]
    [InlineData("| a | b‹ |\n| - | - |\n", "| 1 | 2 |\n| - | - |", "| a   | 1   | 2   |\n| --- | --- | --- |\n")]
    // Other blocks become one line of text in a cell.
    [InlineData("| a | b |\n| - | - |\n| c‹ | d |\n", "x\n\n- y\n- z", "| a | b |\n| - | - |\n| cx y z | d |\n")]
    public void Inserting(string marked, string markdown, string expected) => Assert.Equal(expected, Insert(marked, markdown));

    [Fact]
    public void PastingATableOverCellsCropsOrRepeatsIt()
    {
        var (sync, range) = Select("| a | b‹ |\n| - | - |\n| c | d |\n| e | f› |\n");
        var pasted = (TableBlock)MarkdownParser.Parse("| 1 | 2 |\n| - | - |\n| 3 | 4 |").Blocks[0];
        Assert.Equal("| a | 1 |\n| - | - |\n| c | 3 |\n| e | 1 |\n", Edit(sync, () => RangeEdits.Fill(range.Cells!, pasted)));
    }

    [Fact]
    public void FormattingRewritesOnlyTheBlocksThatChange()
    {
        var (sync, range) = Select("on‹e\n\nSetext\n======\n\n* star\n* list\n\n~~~\ncode\n~~~\n\ntw›o _x_\n");
        void Toggle() => RangeEdits.ToggleStyle(range, s => s.Bold, (s, on) => s with { Bold = on });
        Edit(sync, () => { Toggle(); return default; });
        Assert.Equal("on**e**\n\n# **Setext**\n\n* **star**\n* **list**\n\n~~~\ncode\n~~~\n\n**tw**o *x*\n", sync.Source);
        Edit(sync, () => { Toggle(); return default; });
        Assert.Equal("one\n\n# Setext\n\n* star\n* list\n\n~~~\ncode\n~~~\n\ntwo *x*\n", sync.Source);
    }

    // ------------------------------------------------------------------ randomized

    private const string Sample = """
        # Title

        Intro with _emphasis_, **bold** and `code`
        that is wrapped.

        * star
        * second
          1. nested
          2. more

             paragraph in item
          3. last
        * third

        > quote one
        >
        > - quoted item
        > - another
        >
        > quote two

        | a | b | c |
        | - | - | - |
        | 1 | 2 | 3 |
        | 4 | 5 | 6 |

        Setext
        ------

        ```cs
        line one
        line two
        ```

        ![image](x.png)

        1) one
        2) two
           > quoted in item
        3) three

        | x |
        | - |
        | y |

        ---

        Last paragraph with a [link](http://example.com).

        """;

    /// <summary>Everything visible, without whitespace.</summary>
    private static string VisibleText(IEnumerable<(Leaf Leaf, int From, int To)> parts)
    {
        var sb = new StringBuilder();
        foreach (var (leaf, from, to) in parts)
        {
            var text = leaf.Text?.Text ?? leaf.Code ?? (leaf.IsAtomic ? leaf.Block is RuleBlock ? "─" : RichText.ObjectChar.ToString() : "");
            if (leaf.IsAtomic) sb.Append(text);
            else sb.Append(text[from..to].Where(c => !char.IsWhiteSpace(c)).ToArray());
        }
        return sb.ToString();
    }

    private static string VisibleText(MarkdownDocument doc) => VisibleText(Leaf.All(doc.Blocks).Select(l => (l, 0, l.Length)));

    private static DocPosition RandomPosition(Random rng, List<Leaf> leaves)
    {
        var leaf = leaves[rng.Next(leaves.Count)];
        // Edges are where most of the special cases are.
        return new DocPosition(leaf.Key, rng.Next(3) switch { 0 => 0, 1 => leaf.Length, _ => rng.Next(leaf.Length + 1) });
    }

    [Fact]
    public void RandomDeletionsRemoveExactlyTheSelectedText()
    {
        var rng = new Random(7);
        var rewrites = new List<string>();
        var sample = Sample.Replace("\r", "");
        for (var run = 0; run < 1500; run++)
        {
            var sync = new DocumentSync(sample);
            for (var step = 0; step < 3; step++)
            {
                var leaves = Leaf.All(sync.Model.Blocks);
                if (leaves.Count < 2) break;
                if (DocRange.Resolve(sync.Model, RandomPosition(rng, leaves), RandomPosition(rng, leaves)) is not { } range) continue;

                var covered = range.Covered().ToDictionary(c => c.Leaf.Key, c => (c.From, c.To), ReferenceEqualityComparer.Instance);
                var expected = VisibleText(leaves.SelectMany(l => covered.TryGetValue(l.Key, out var c)
                    ? l.IsAtomic ? Array.Empty<(Leaf, int, int)>() : [(l, 0, c.From), (l, c.To, l.Length)]
                    : [(l, 0, l.Length)]));
                var before = sync.Source;
                var ends = $"{range.First.Block.GetType().Name}@{range.FirstIndex}:{range.FirstOffset} - {range.Last.Block.GetType().Name}@{range.LastIndex}:{range.LastOffset}";
                DocPosition caret = default;
                sync.Commit(() => caret = RangeEdits.Delete(sync.Model, range), null, out var replaced, RangeEdits.DirectDelete(range));

                var context = $"run {run}, step {step}, {ends}\n--- before:\n{before}\n--- after:\n{sync.Source}";
                Assert.True(ModelCompare.Equal(sync.Model, MarkdownParser.Parse(sync.Source)), "diverged: " + context);
                Assert.True(expected == VisibleText(sync.Model), $"wrong text: {context}\n--- expected:\n{expected}\n--- got:\n{VisibleText(sync.Model)}");
                if (!replaced)
                    Assert.True(Leaf.All(sync.Model.Blocks).Any(l => ReferenceEquals(l.Key, RangeEdits.Settle(sync.Model, caret).Key)), "caret is nowhere: " + context);
                if (sync.FullRewrites > 0)
                {
                    rewrites.Add($"{context}\n{sync.LastFallbackReport}");
                    break;
                }
            }
        }
        Assert.True(rewrites.Count == 0, $"{rewrites.Count} whole-document rewrites, e.g.:\n{rewrites.FirstOrDefault()}");
    }

    [Fact]
    public void RandomCopiesHoldExactlyTheSelectedText()
    {
        var rng = new Random(11);
        var sample = Sample.Replace("\r", "");
        for (var run = 0; run < 1500; run++)
        {
            var doc = MarkdownParser.Parse(sample);
            var leaves = Leaf.All(doc.Blocks);
            if (DocRange.Resolve(doc, RandomPosition(rng, leaves), RandomPosition(rng, leaves)) is not { } range) continue;
            var expected = VisibleText(range.Covered());
            var copy = RangeEdits.Copy(doc, range);
            var got = VisibleText(Leaf.All(copy).Select(l => (l, 0, l.Length)));
            // Rows bring their header along.
            if (range.Cells is null && range.First is { Table: not null, Row: > 0 }) expected = VisibleText(leaves.Where(l => ReferenceEquals(l.Table, range.First.Table) && l.Row == 0).Select(l => (l, 0, l.Length))) + expected;
            Assert.Equal(expected, got);

            // ...and so does the Markdown on the clipboard.
            var copied = new MarkdownDocument();
            copied.Blocks.AddRange(copy);
            Assert.True(ModelCompare.Equal(copied, MarkdownParser.Parse(RangeEdits.ToMarkdown(copy))), RangeEdits.ToMarkdown(copy));
        }
    }

    [Fact]
    public void RandomReplacementsKeepModelAndSourceInSync()
    {
        var rng = new Random(23);
        var rewrites = new List<string>();
        var sample = Sample.Replace("\r", "");
        for (var run = 0; run < 1000; run++)
        {
            var sync = new DocumentSync(sample);
            List<Block>? clipboard = null;
            for (var step = 0; step < 5; step++)
            {
                var leaves = Leaf.All(sync.Model.Blocks);
                if (leaves.Count < 2) break;
                if (DocRange.Resolve(sync.Model, RandomPosition(rng, leaves), RandomPosition(rng, leaves)) is not { } range) continue;
                var before = sync.Source;
                var op = rng.Next(4);
                if (op == 0)
                {
                    clipboard = RangeEdits.Copy(sync.Model, range);
                    continue;
                }
                sync.Commit(() =>
                {
                    switch (op)
                    {
                        case 1:
                            RangeEdits.ToggleStyle(range, s => s.Bold, (s, on) => s with { Bold = on });
                            break;
                        case 2:
                            RangeEdits.InsertText(sync.Model, RangeEdits.Delete(sync.Model, range), "x");
                            break;
                        case 3 when clipboard is not null:
                            var paste = new MarkdownDocument();
                            paste.Blocks.AddRange(clipboard.Select(b => b.Clone()));
                            RangeEdits.Insert(sync.Model, RangeEdits.Delete(sync.Model, range), paste.Blocks);
                            break;
                    }
                }, null, out _);
                Assert.True(ModelCompare.Equal(sync.Model, MarkdownParser.Parse(sync.Source)), $"run {run}, step {step}, op {op}: diverged:\n{before}\n--- after:\n{sync.Source}");
                if (sync.FullRewrites > 0)
                {
                    rewrites.Add($"run {run}, step {step}, op {op}\n{sync.LastFallbackReport}");
                    break;
                }
            }
        }
        Assert.True(rewrites.Count == 0, $"{rewrites.Count} whole-document rewrites, e.g.:\n{rewrites.FirstOrDefault()}");
    }
}
