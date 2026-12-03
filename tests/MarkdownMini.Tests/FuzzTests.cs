using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

public class FuzzTests
{
    private static readonly string[] Words = ["alpha", "beta", "x", "go", "2024", "end.", "(paren)", "quote\"", "a-b", "über", "q?", "~5", "a~~b"];

    [Fact]
    public void RandomlyStyledTextRoundTrips()
    {
        var rng = new Random(1234);
        var links = new[] { new LinkTarget("http://a.com", null), new LinkTarget("b.md", "Title") };
        var failures = new List<string>();
        for (var iteration = 0; iteration < 3000; iteration++)
        {
            var text = new RichText();
            var wordCount = rng.Next(1, 8);
            for (var w = 0; w < wordCount; w++)
            {
                if (w > 0 && rng.Next(4) != 0) text.Append(" ", InlineStyle.Plain);
                var style = new InlineStyle(Bold: rng.Next(3) == 0, Italic: rng.Next(3) == 0, Code: rng.Next(8) == 0,
                    Strikethrough: rng.Next(4) == 0, Link: rng.Next(6) == 0 ? links[rng.Next(links.Length)] : null);
                text.Append(Words[rng.Next(Words.Length)], style);
            }
            // Spaces between equally styled words take that style, as an editor would produce.
            for (var k = 1; k < text.Length - 1; k++)
                if (text[k] == ' ' && text.StyleAt(k - 1) == text.StyleAt(k + 1) && !text.StyleAt(k - 1).Code)
                    text.ReplaceStyle(k, text.StyleAt(k - 1));

            var doc = new MarkdownDocument();
            doc.Blocks.Add(new ParagraphBlock(text));
            var md = MarkdownWriter.Write(doc);
            var back = MarkdownParser.Parse(md);
            if (back.Blocks is not [ParagraphBlock p] || p.Text.Text != text.Text)
            {
                failures.Add($"text mismatch: {md.TrimEnd()}");
                continue;
            }
            for (var k = 0; k < text.Length; k++)
            {
                if (text[k] == ' ') continue;
                if (text.StyleAt(k) != p.Text.StyleAt(k))
                {
                    failures.Add($"style mismatch at {k} ('{text[k]}'): {md.TrimEnd()}  want {text.StyleAt(k)} got {p.Text.StyleAt(k)}");
                    break;
                }
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count} failures, e.g.:\n" + string.Join("\n", failures.Take(12)));
    }
}
