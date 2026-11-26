# MarkdownMini

Markdown editor: .NET 11, C#, Avalonia 12. `README.md` is for casual visitors; technical notes go here.

## The Markdown text is the source of truth

The WYSIWYG view is rendered from the text, and every edit made there becomes an edit to that text. Both modes share one `TextDocument`, one undo history, and one caret position (by source offset). The dirty flag follows the undo history's saved-state marker.

**Edits are surgical.** Everything the user didn't touch keeps its exact formatting: wrapped lines, `_` vs `*`, bullet characters, setext headings, reference links and their definitions, table padding, LF/CRLF, BOM.

The path of a WYSIWYG edit:

1. `WysiwygEditor` (or `RangeEdits`, for a selection across blocks) mutates the model.
2. `DocumentSync.Commit` gets candidate source edits from `SourceRewriter`, narrowest first: in-place text, then the changed paragraph / list item / table row, then the top-level block, then the whole document.
3. Each candidate is re-parsed and compared with the intended model (`ModelCompare`). The first exact match wins, else the first that differs only in list tightness.

Rules:

- A whole-document rewrite is always counted in `FullRewrites`, and tests hold that at zero. If one shows up, fix the model edit or the rewriter (`LastFallbackReport` describes it).
- An edit must leave the model in a state Markdown can express: for example, merge two adjacent lists of the same kind. The exceptions are blank paragraphs (`IsVirtual`), which exist only in the model until something is typed in them, and list tightness.
- A typed `*`, `_` or `[` is escaped only when it would otherwise become formatting.

Newly written Markdown uses ATX headings, `-` bullets, `**bold**`, `*italic*`, and fenced code; emphasis that `*`/`_` can't express falls back to inline `<em>`/`<strong>`, which the parser reads back as formatting.

## Product decisions

- **Dialect**: CommonMark plus pipe tables, and nothing else (no task lists, strikethrough, footnotes, …). Tables are in only because the WYSIWYG editor needs a way to represent them.
- **Lists**: `Backspace` at the start of an item joins it onto the line above (the first item of a top-level list outdents instead). `Delete` at the end of a line mirrors that, pulling up the next line wherever `Backspace` there would join it. Enter on an empty item leaves the list.
- **Selections across blocks**: the rules are in the remarks on `RangeEdits` and `DocRange`. Copying one puts Markdown on the clipboard. Text from other apps is pasted literally.
- **Pasting into tables and code**: a table pasted into one cell overwrites from there, growing the table; over several selected cells, it is cropped or repeated to fit. Other blocks become one line of text in a cell, and literal Markdown in a code block.
- **`Ctrl+A`** in a table cell or code block selects just that first, then the document.
- **External changes**: a clean file reloads silently. A dirty one prompts *Reload* / *Ignore*; *Ignore* lasts until the file is clean again.
- **Multiple instances** are independent processes; settings are shared, and changes apply live in all of them.

Known limitations: images inside a line of text show as a ▣ placeholder (only an image on its own line is rendered); there's no IME composition window.

## Tests

- `dotnet test` runs everything, including randomized edit and keystroke tests that compare the model with a fresh parse after every step.
- To look at the UI, set `MDMINI_SCREENSHOTS=<dir>` and run the tests named `Screenshots` (headless; saves light and dark PNGs).
- Three `SyncTests` (`DeletingInsideQuoteKeepsMarkers`, `HeadingLevelChangeRewritesOnlyThatHeading`, `StructuralEditRewritesOnlyTheAffectedItem`) fail when `SyncTests.cs` has CRLF line endings on disk, as in working copies older than `.gitattributes`. They pass on an LF checkout.
