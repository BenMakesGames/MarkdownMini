namespace MarkdownMini.Markdown;

/// <summary>
/// Where each character of a code or HTML block's contents sits in the Markdown source. The parser keeps no
/// per-character positions for these blocks, but each line of the contents is the tail of its source line (after
/// the fence, the container's <c>&gt; </c> or list indentation, and the code indentation), so lines can be matched up.
/// </summary>
internal static class CodeSourceMap
{
    /// <summary>
    /// The source offset of each character of <paramref name="contents"/> (the block's <see cref="CodeBlock.Code"/>
    /// or <see cref="HtmlBlock.Html"/>), or -1 where it can't be placed (e.g. a tab the parser expanded).
    /// </summary>
    public static int[] Starts(string source, Block block, string contents)
    {
        var map = new int[contents.Length];
        Array.Fill(map, -1);
        if (!block.HasSource || block.SourceStart > source.Length) return map;

        // The source line holding the first line of contents: the one after the opening fence, if there is one.
        var lineStart = block.SourceStart == 0 ? 0 : source.LastIndexOf('\n', block.SourceStart - 1) + 1;
        if (block is CodeBlock { Fenced: true })
        {
            var next = source.IndexOf('\n', block.SourceStart);
            if (next < 0) return map;
            lineStart = next + 1;
        }

        var k = 0;
        while (k <= contents.Length && lineStart <= source.Length)
        {
            var codeEnd = contents.IndexOf('\n', k);
            if (codeEnd < 0) codeEnd = contents.Length;
            var lineEnd = source.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = source.Length;
            var contentEnd = lineEnd > lineStart && source[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;

            var length = codeEnd - k;
            if (contentEnd - lineStart >= length && string.CompareOrdinal(source, contentEnd - length, contents, k, length) == 0)
                for (var i = 0; i < length; i++) map[k + i] = contentEnd - length + i;
            if (codeEnd < contents.Length) map[codeEnd] = contentEnd; // the line break

            if (codeEnd >= contents.Length) break;
            k = codeEnd + 1;
            lineStart = lineEnd + 1;
        }
        return map;
    }
}
