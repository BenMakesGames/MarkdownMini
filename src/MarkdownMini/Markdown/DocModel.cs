namespace MarkdownMini.Markdown;

public enum TableAlign { None, Left, Center, Right }

public abstract class Block
{
    /// <summary>Offset of the block in the Markdown source, or -1 if it has none (newly created, not yet written).</summary>
    public int SourceStart { get; set; } = -1;

    /// <summary>Exclusive end offset in the Markdown source (trailing newlines excluded), or -1.</summary>
    public int SourceEnd { get; set; } = -1;

    public bool HasSource => SourceStart >= 0 && SourceEnd >= SourceStart;

    public abstract Block Clone();

    protected T CopySourceTo<T>(T clone) where T : Block
    {
        clone.SourceStart = SourceStart;
        clone.SourceEnd = SourceEnd;
        return clone;
    }
}

/// <summary>A block whose only content is a single run of rich text (paragraphs and headings).</summary>
public abstract class TextualBlock : Block
{
    public RichText Text { get; set; } = new();

    /// <summary>
    /// A paragraph with no visible text has no Markdown representation: it exists only in the editor
    /// (e.g. after pressing Enter) until something is typed into it.
    /// </summary>
    public bool IsVirtual => this is ParagraphBlock && Text.IsBlank;
}

public sealed class ParagraphBlock : TextualBlock
{
    public ParagraphBlock() { }
    public ParagraphBlock(RichText text) => Text = text;
    public override Block Clone() => CopySourceTo(new ParagraphBlock(Text.Clone()));
}

public sealed class HeadingBlock : TextualBlock
{
    public HeadingBlock() { }
    public HeadingBlock(int level, RichText text) { Level = level; Text = text; }
    public int Level { get; set; } = 1;
    public override Block Clone() => CopySourceTo(new HeadingBlock(Level, Text.Clone()));
}

public sealed class CodeBlock : Block
{
    public string Info { get; set; } = "";
    public string Code { get; set; } = "";

    /// <summary>False for indented code blocks.</summary>
    public bool Fenced { get; set; } = true;

    public override Block Clone() => CopySourceTo(new CodeBlock { Info = Info, Code = Code, Fenced = Fenced });
}

public sealed class HtmlBlock : Block
{
    public string Html { get; set; } = "";
    public override Block Clone() => CopySourceTo(new HtmlBlock { Html = Html });
}

public sealed class RuleBlock : Block
{
    public override Block Clone() => CopySourceTo(new RuleBlock());
}

public sealed class QuoteBlock : Block
{
    public List<Block> Children { get; } = [];
    public override Block Clone()
    {
        var q = new QuoteBlock();
        q.Children.AddRange(Children.Select(c => c.Clone()));
        return CopySourceTo(q);
    }
}

public sealed class ListItem
{
    public List<Block> Children { get; } = [];
    public int SourceStart { get; set; } = -1;
    public int SourceEnd { get; set; } = -1;

    public ListItem Clone()
    {
        var i = new ListItem { SourceStart = SourceStart, SourceEnd = SourceEnd };
        i.Children.AddRange(Children.Select(c => c.Clone()));
        return i;
    }
}

public sealed class ListBlock : Block
{
    public bool Ordered { get; set; }
    public int Start { get; set; } = 1;
    public char Bullet { get; set; } = '-';
    public char Delimiter { get; set; } = '.';
    public bool Tight { get; set; } = true;
    public List<ListItem> Items { get; } = [];

    public ListBlock CloneEmpty() => new() { Ordered = Ordered, Start = Start, Bullet = Bullet, Delimiter = Delimiter, Tight = Tight };

    public override Block Clone()
    {
        var l = CloneEmpty();
        l.Items.AddRange(Items.Select(i => i.Clone()));
        return CopySourceTo(l);
    }
}

public sealed class TableBlock : Block
{
    /// <summary>Row 0 is the header row. Every row has exactly <see cref="Aligns"/>.Count cells.</summary>
    public List<List<RichText>> Rows { get; } = [];
    public List<TableAlign> Aligns { get; } = [];

    public int ColumnCount => Aligns.Count;

    /// <summary>Source range of each row's line (from its first pipe to the end of the line), or -1.</summary>
    public List<(int Start, int End)> RowSources { get; } = [];

    /// <summary>End of the |---|---| delimiter line, or -1.</summary>
    public int DelimiterEnd { get; set; } = -1;

    public static TableBlock Create(int columns, int bodyRows)
    {
        var t = new TableBlock();
        for (var c = 0; c < columns; c++) t.Aligns.Add(TableAlign.None);
        for (var r = 0; r <= bodyRows; r++)
            t.Rows.Add([.. Enumerable.Range(0, columns).Select(c => r == 0 ? new RichText($"Column {c + 1}") : new RichText())]);
        return t;
    }

    public override Block Clone()
    {
        var t = new TableBlock { DelimiterEnd = DelimiterEnd };
        t.Aligns.AddRange(Aligns);
        t.RowSources.AddRange(RowSources);
        foreach (var row in Rows) t.Rows.Add([.. row.Select(c => c.Clone())]);
        return CopySourceTo(t);
    }
}

public sealed class MarkdownDocument
{
    public List<Block> Blocks { get; } = [];

    public MarkdownDocument Clone()
    {
        var d = new MarkdownDocument();
        d.Blocks.AddRange(Blocks.Select(b => b.Clone()));
        return d;
    }
}
