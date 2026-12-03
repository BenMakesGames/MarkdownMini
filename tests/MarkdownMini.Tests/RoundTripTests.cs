using System.Text.RegularExpressions;
using MarkdownMini.Markdown;

namespace MarkdownMini.Tests;

public class RoundTripTests
{
    private static string Html(string md) =>
        Regex.Replace(Markdig.Markdown.ToHtml(md, MarkdownParser.Pipeline), @"\s+", " ").Trim();

    private static string RoundTrip(string md) => MarkdownWriter.Write(MarkdownParser.Parse(md));

    public static TheoryData<string> Samples =>
    [
        "# Title\n\nSome *italic* and **bold** and ***both*** text.",
        "Setext heading\n==============\n\nPara",
        "A [link](http://example.com \"T\") and ![img](a b.png) and <https://auto.link> and <me@x.com>.",
        "- one\n- two\n  - nested\n  - nested 2\n- three",
        "1. first\n2. second\n\n   continued para\n3. third",
        "3) three\n4) four",
        "> quote\n> > nested quote\n>\n> - list in quote",
        "```csharp\nvar x = 1;\n```\n\n    indented code\n\nafter",
        "| a | b |\n|:--|--:|\n| 1 | 2 |\n| x \\| y | `c` |",
        "Text with `code`, ``co`de``, and a hard  \nbreak\\\nand another.",
        "<div>\nraw html\n</div>\n\nInline <span>html</span> here.",
        "***\n\n---\n\n___",
        "Escapes: \\* \\_ \\# \\[x\\] \\` \\\\ snake_case_word 2 * 3 &amp; &copy;",
        "[ref link][r] and [another]\n\n[r]: http://r.com\n[another]: /path",
        "**bold with `code` inside** and *italic [link](u) inside*",
        "- [x] not a task list, standard markdown only\n- item",
        "1986\\. A great year.\n\n\\- not a list\n\n\\# not heading\n\n\\> not quote",
        "a  \nb",
        "* star list\n* items\n\n- dash list",
        "Some ~~struck~~ text, ~~**bold** inside~~ and ~~*nested*~~; about ~5 of them, a~b.",
        "| ~~a~~ | b |\n|---|---|\n| 1 | ~~[link](u)~~ |",
        "Tags: <del>del</del> and <em>em</em>.",
    ];

    [Theory]
    [MemberData(nameof(Samples))]
    public void RoundTripPreservesRenderedHtml(string md)
    {
        var written = RoundTrip(md);
        Assert.Equal(Html(md), Html(written));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void WriterIsIdempotent(string md)
    {
        var once = RoundTrip(md);
        Assert.Equal(once, RoundTrip(once));
    }

    [Theory]
    [InlineData("# not a heading")]
    [InlineData("1. not a list")]
    [InlineData("- not a list")]
    [InlineData("> not a quote")]
    [InlineData("*not emphasis*")]
    [InlineData("__not bold__")]
    [InlineData("snake_case and _under_")]
    [InlineData("<b>not html</b>")]
    [InlineData("[not](a link)")]
    [InlineData("```")]
    [InlineData("---")]
    [InlineData("===")]
    [InlineData("&amp; stays literal")]
    [InlineData("back\\slash `tick`")]
    [InlineData("    leading spaces")]
    [InlineData("| pipe | at | start |")]
    [InlineData("~~not struck~~")]
    [InlineData("a ~~ b ~~ c")]
    [InlineData("~~~")]
    [InlineData("~ leading tilde")]
    public void PlainTextSurvivesSerialization(string plain)
    {
        var doc = new MarkdownDocument();
        doc.Blocks.Add(new ParagraphBlock(new RichText(plain)));
        var md = MarkdownWriter.Write(doc);
        var back = MarkdownParser.Parse(md);
        var p = Assert.IsType<ParagraphBlock>(Assert.Single(back.Blocks));
        Assert.Equal(plain.TrimStart(), p.Text.Text);
        Assert.All(p.Text.Runs(), r => Assert.Equal(InlineStyle.Plain, r.Style));
    }

    [Fact]
    public void OverlappingStylesSerializeAsNestedEmphasis()
    {
        var text = new RichText();
        text.Append("a ", InlineStyle.Plain);
        text.Append("bold ", new InlineStyle(Bold: true));
        text.Append("both", new InlineStyle(Bold: true, Italic: true));
        text.Append(" italic", new InlineStyle(Italic: true));
        text.Append(" end", InlineStyle.Plain);
        var doc = new MarkdownDocument();
        doc.Blocks.Add(new ParagraphBlock(text));
        var md = MarkdownWriter.Write(doc);
        var back = Assert.IsType<ParagraphBlock>(Assert.Single(MarkdownParser.Parse(md).Blocks));
        Assert.Equal(text.Text, back.Text.Text);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ') continue; // whitespace at boundaries may move outside the delimiters
            Assert.Equal(text.StyleAt(i), back.Text.StyleAt(i));
        }
    }

    [Theory]
    [InlineData("~~gone~~", "gone", true)]
    [InlineData("<del>gone</del>", "gone", true)]
    [InlineData("<s>gone</s>", "gone", true)]
    [InlineData("~one~", "~one~", false)]
    public void StrikethroughParses(string md, string text, bool struck)
    {
        var p = Assert.IsType<ParagraphBlock>(Assert.Single(MarkdownParser.Parse(md).Blocks));
        Assert.Equal(text, p.Text.Text);
        Assert.All(p.Text.Runs(), r => Assert.Equal(struck, r.Style.Strikethrough));
    }

    [Fact]
    public void StrikethroughIsWrittenWithTildes()
    {
        var text = new RichText();
        text.Append("keep ", InlineStyle.Plain);
        text.Append("drop", new InlineStyle(Strikethrough: true));
        text.Append(" and ", InlineStyle.Plain);
        text.Append("both", new InlineStyle(Bold: true, Strikethrough: true));
        text.Append(" ~5", InlineStyle.Plain);
        var doc = new MarkdownDocument();
        doc.Blocks.Add(new ParagraphBlock(text));
        Assert.Equal("keep ~~drop~~ and ~~**both**~~ ~5\n", MarkdownWriter.Write(doc));
    }

    [Fact]
    public void LiteralTildeNextToStrikethroughIsEscaped()
    {
        var text = new RichText();
        text.Append("~", InlineStyle.Plain);
        text.Append("x", new InlineStyle(Strikethrough: true));
        text.Append("~", InlineStyle.Plain);
        var doc = new MarkdownDocument();
        doc.Blocks.Add(new ParagraphBlock(text));
        var md = MarkdownWriter.Write(doc);
        var p = Assert.IsType<ParagraphBlock>(Assert.Single(MarkdownParser.Parse(md).Blocks));
        Assert.Equal("~x~", p.Text.Text);
        Assert.Equal([false, true, false], Enumerable.Range(0, 3).Select(i => p.Text.StyleAt(i).Strikethrough));
    }

    [Fact]
    public void TrailingWhitespaceInsideBoldIsMovedOutside()
    {
        var text = new RichText();
        text.Append("bold ", new InlineStyle(Bold: true));
        text.Append("plain", InlineStyle.Plain);
        var doc = new MarkdownDocument();
        doc.Blocks.Add(new ParagraphBlock(text));
        Assert.Equal("**bold** plain\n", MarkdownWriter.Write(doc));
    }

    [Fact]
    public void AdjacentListsStaySeparate()
    {
        var doc = new MarkdownDocument();
        for (var n = 0; n < 2; n++)
        {
            var list = new ListBlock();
            var item = new ListItem();
            item.Children.Add(new ParagraphBlock(new RichText($"item {n}")));
            list.Items.Add(item);
            doc.Blocks.Add(list);
        }
        var back = MarkdownParser.Parse(MarkdownWriter.Write(doc));
        Assert.Equal(2, back.Blocks.Count);
    }
}
