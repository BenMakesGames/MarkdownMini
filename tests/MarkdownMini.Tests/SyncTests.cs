using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

public class SyncTests
{
    private const string Doc = """
        Intro paragraph with _underscores_ and a [ref link][r]
        that is hard-wrapped.

        * star bullet
        * second

        > quote line one
        > quote line two

        Setext
        ======

        [r]: http://example.com

        Outro.

        """;

    private static ParagraphBlock Para(DocumentSync s, int index) => (ParagraphBlock)ModelCompare.Real(s.Model.Blocks)[index];

    private static void Type(DocumentSync sync, RichText text, int at, string s, InlineStyle? style = null)
    {
        var st = style ?? (at > 0 ? text.StyleAt(at - 1) : InlineStyle.Plain);
        sync.Commit(() => text.Insert(at, s, st), new DirectTextEdit(text, at, at, s), out _);
    }

    private static void Delete(DocumentSync sync, RichText text, int start, int end) =>
        sync.Commit(() => text.Delete(start, end - start), new DirectTextEdit(text, start, end, ""), out _);

    [Fact]
    public void TypingInsideAParagraphOnlyTouchesThoseCharacters()
    {
        var sync = new DocumentSync(Doc);
        var outro = Para(sync, 4).Text;
        Type(sync, outro, 5, " Bye");
        Assert.Equal(Doc.Replace("Outro.", "Outro Bye."), sync.Source);
    }

    [Fact]
    public void StrikingAWordRewritesOnlyThatParagraph()
    {
        var sync = new DocumentSync(Doc);
        var outro = Para(sync, 4).Text;
        sync.Commit(() => outro.ApplyStyle(0, 5, s => s with { Strikethrough = true }), null, out _);
        Assert.Equal(Doc.Replace("Outro.", "~~Outro~~."), sync.Source);
        Assert.Equal(0, sync.FullRewrites);
    }

    [Fact]
    public void TypingInsideStrikethroughStaysInside()
    {
        var sync = new DocumentSync(Doc.Replace("Outro.", "~~Outro~~."));
        var outro = Para(sync, 4).Text;
        Type(sync, outro, 5, "s");
        Assert.Contains("~~Outros~~.", sync.Source);
    }

    [Fact]
    public void TypingASecondTildeDoesNotStrike()
    {
        var sync = new DocumentSync(Doc);
        var outro = Para(sync, 4).Text;
        Type(sync, outro, 0, "~");
        Assert.Contains("~Outro.", sync.Source);
        Type(sync, outro, 0, "~");
        Assert.Equal("~~Outro.", outro.Text);
        Assert.All(outro.Runs(), r => Assert.False(r.Style.Strikethrough));
        Assert.True(ModelCompare.Equal(sync.Model, MarkdownParser.Parse(sync.Source)));
    }

    [Fact]
    public void TypingInAWrappedParagraphKeepsItsFormatting()
    {
        var sync = new DocumentSync(Doc);
        var intro = Para(sync, 0).Text;
        var idx = intro.Text.IndexOf("hard", StringComparison.Ordinal);
        Type(sync, intro, idx, "very ");
        Assert.Equal(Doc.Replace("that is hard", "that is very hard"), sync.Source);
        // Typing right after the italic word continues it, inside the delimiters.
        var after = intro.Text.IndexOf("underscores", StringComparison.Ordinal) + "underscores".Length;
        Type(sync, intro, after, "!");
        Assert.Contains("_underscores!_", sync.Source);
    }

    [Fact]
    public void TypingMarkdownCharactersEscapesThemOnlyWhenNeeded()
    {
        var sync = new DocumentSync("Hello\n");
        var t = Para(sync, 0).Text;
        foreach (var c in " 2 * 3 = snake_case *not em*") Type(sync, t, t.Length, c.ToString(), InlineStyle.Plain);
        Assert.Equal("Hello 2 * 3 = snake_case *not em*", t.Text);
        var reparsed = MarkdownParser.Parse(sync.Source);
        Assert.Equal(t.Text, ((ParagraphBlock)reparsed.Blocks[0]).Text.Text);
        Assert.Contains("2 * 3 = snake_case", sync.Source);
    }

    [Fact]
    public void DeletingInsideQuoteKeepsMarkers()
    {
        var sync = new DocumentSync(Doc);
        var quote = (QuoteBlock)ModelCompare.Real(sync.Model.Blocks)[2];
        var t = ((ParagraphBlock)quote.Children[0]).Text;
        var i = t.Text.IndexOf("one", StringComparison.Ordinal);
        Delete(sync, t, i, i + 3);
        Assert.Equal(Doc.Replace("> quote line one\n", "> quote line \n"), sync.Source);
        // The following space is the soft line break: deleting it joins the lines and removes the "> " marker.
        Delete(sync, t, i - 1, i + 1);
        Assert.Equal(Doc.Replace("> quote line one\n> quote line two", "> quote linequote line two"), sync.Source);
    }

    [Fact]
    public void StructuralEditRewritesOnlyTheAffectedItem()
    {
        var sync = new DocumentSync(Doc);
        var list = (ListBlock)ModelCompare.Real(sync.Model.Blocks)[1];
        sync.Commit(() =>
        {
            var item = new ListItem();
            item.Children.Add(new ParagraphBlock(new RichText("third")));
            list.Items.Add(item);
        }, null, out _);
        Assert.Equal(Doc.Replace("* second\n", "* second\n* third\n"), sync.Source);
    }

    [Fact]
    public void HeadingLevelChangeRewritesOnlyThatHeading()
    {
        var sync = new DocumentSync(Doc);
        var heading = (HeadingBlock)ModelCompare.Real(sync.Model.Blocks)[3];
        sync.Commit(() => heading.Level = 2, null, out _);
        Assert.Equal(Doc.Replace("Setext\n======", "## Setext"), sync.Source);
    }

    [Fact]
    public void BlankParagraphHasNoSourceUntilTypedInto()
    {
        var sync = new DocumentSync("A\n\nC\n");
        var p = new ParagraphBlock();
        var edits = sync.Commit(() => sync.Model.Blocks.Insert(1, p), null, out _);
        Assert.Empty(edits);
        Type(sync, p.Text, 0, "B", InlineStyle.Plain);
        Assert.Equal("A\n\nB\n\nC\n", sync.Source);
    }

    [Fact]
    public void BoldToggleRewritesJustTheParagraph()
    {
        var sync = new DocumentSync(Doc);
        var outro = Para(sync, 4).Text;
        sync.Commit(() => outro.ApplyStyle(0, 5, s => s with { Bold = true }), null, out _);
        Assert.Equal(Doc.Replace("Outro.", "**Outro**."), sync.Source);
    }

    [Theory]
    [InlineData(42, true)]
    [InlineData(7, true)]
    [InlineData(2024, true)]
    [InlineData(99, false)]
    [InlineData(31337, false)]
    [InlineData(5, false)]
    public void RandomEditsKeepModelAndSourceInSync(int seed, bool withDefinition)
    {
        var rng = new Random(seed);
        // Without link definitions, edits are mostly verified locally (re-parsing one block): the full re-parse
        // below checks that local verification never accepts an edit the whole document would read differently.
        var sync = new DocumentSync(withDefinition ? Doc : Doc.Replace("[r]: http://example.com\n\n", ""));
        var wholeRewrites = new List<string>();
        const string alphabet = "abc *_`[]#>-1.\\&|~";
        for (var step = 0; step < 500; step++)
        {
            var texts = AllTexts(sync.Model).ToList();
            if (texts.Count == 0) break;
            var (t, cell) = texts[rng.Next(texts.Count)];
            if (rng.Next(3) == 0 && t.Length > 0)
            {
                var a = rng.Next(t.Length);
                var b = Math.Min(t.Length, a + 1 + rng.Next(3));
                var src = sync.Source;
                var edits = sync.Commit(() => t.Delete(a, b - a), new DirectTextEdit(t, a, b, ""), out _);
                if (edits is [{ Offset: 0 } e] && e.Length == src.Length) wholeRewrites.Add($"step {step}: delete");
            }
            else
            {
                var at = rng.Next(t.Length + 1);
                var s = alphabet[rng.Next(alphabet.Length)].ToString();
                var style = new InlineStyle(Bold: rng.Next(5) == 0, Italic: rng.Next(5) == 0, Strikethrough: rng.Next(6) == 0);
                var src = sync.Source;
                var edits = sync.Commit(() => t.Insert(at, s, style), new DirectTextEdit(t, at, at, s, cell), out _);
                if (edits is [{ Offset: 0 } e] && e.Length == src.Length) wholeRewrites.Add($"step {step}: insert '{s}'\n{src}");
            }
            Assert.True(ModelCompare.Equal(sync.Model, MarkdownParser.Parse(sync.Source)), $"step {step}: model and source diverged:\n{sync.Source}");
        }
        Assert.True(wholeRewrites.Count == 0, $"{wholeRewrites.Count} whole-document rewrites, first:\n{wholeRewrites.FirstOrDefault()}");
    }

    private static IEnumerable<(RichText, bool)> AllTexts(MarkdownDocument doc)
    {
        IEnumerable<(RichText, bool)> Walk(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case TextualBlock t: yield return (t.Text, false); break;
                    case QuoteBlock q: foreach (var x in Walk(q.Children)) yield return x; break;
                    case ListBlock l: foreach (var x in l.Items.SelectMany(i => Walk(i.Children))) yield return x; break;
                    case TableBlock tb: foreach (var c in tb.Rows.SelectMany(r => r)) yield return (c, true); break;
                }
            }
        }
        return Walk(doc.Blocks);
    }
}

public class SyncPerformanceTests
{
    [Fact]
    public void TypingInALargeDocumentStaysFast()
    {
        var section = """
            ## Section

            Some paragraph text with **bold**, *italic*, `code` and a [link](http://example.com) that goes on for a
            while so that the document is reasonably large and realistic.

            - item one
            - item two
              - nested item

            | a | b |
            | - | - |
            | 1 | 2 |

            """;
        var source = string.Concat(Enumerable.Repeat(section, 400)); // ~150 KB
        var sync = new DocumentSync(source);
        var target = ((ParagraphBlock)sync.Model.Blocks[201]).Text;
        sync.Commit(() => target.Insert(0, "x", InlineStyle.Plain), new DirectTextEdit(target, 0, 0, "x"), out _); // warm-up
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            var at = target.Length;
            sync.Commit(() => target.Insert(at, "y", InlineStyle.Plain), new DirectTextEdit(target, at, at, "y"), out _);
        }
        var perKey = sw.Elapsed.TotalMilliseconds / 20;
        Assert.True(perKey < 250, $"{perKey:F1} ms per keystroke on {source.Length / 1024} KB");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "mdmini-perf.txt"), $"{perKey:F1} ms per keystroke on {source.Length / 1024} KB");
    }
}
