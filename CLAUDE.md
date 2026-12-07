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
- A typed `*`, `_`, `~` or `[` is escaped only when it would otherwise become formatting.

Newly written Markdown uses ATX headings, `-` bullets, `**bold**`, `*italic*`, `~~strikethrough~~`, and fenced code; emphasis that the delimiters can't express falls back to inline `<em>`/`<strong>`/`<del>`, which the parser reads back as formatting. A lone `~` is written as is; one that would join a `~~` run is escaped.

## Product decisions

- **Dialect**: CommonMark plus pipe tables and `~~strikethrough~~`, and nothing else (no task lists, footnotes, …). Tables are in because the WYSIWYG editor needs a way to represent them; strikethrough because people expect it. Markdig reads only double tildes as strikethrough (`~one~` stays literal), and `<del>`/`<s>`/`<strike>` read back as strikethrough too.
- **Lists**: `Backspace` at the start of an item joins it onto the line above (the first item of a top-level list outdents instead). `Delete` at the end of a line mirrors that, pulling up the next line wherever `Backspace` there would join it. Enter on an empty item leaves the list.
- **Selections across blocks**: the rules are in the remarks on `RangeEdits` and `DocRange`. Copying one puts Markdown on the clipboard. Text from other apps is pasted literally.
- **Pasting into tables and code**: a table pasted into one cell overwrites from there, growing the table; over several selected cells, it is cropped or repeated to fit. Other blocks become one line of text in a cell, and literal Markdown in a code block.
- **`Ctrl+A`** in a table cell or code block selects just that first, then the document.
- **External changes**: a clean file reloads silently. A dirty one prompts *Reload* / *Ignore*; *Ignore* lasts until the file is clean again.
- **Tab right-click menu**: document tabs only (not Settings / About): *Copy Path* and *Open in Explorer* (*Reveal in Finder* on macOS, *Open Containing Folder* on Linux), both disabled until the file is saved.
- **Find**: a panel at the window's right (`Ctrl+F`, or the chevron at the right edge, which also hides it; `Esc` hides it too) lists the matches in the current tab's document as you type. *Ignore markup* (on by default) searches the displayed text, mapped back to source offsets per character, so formatting, escapes and link targets neither match nor break a match; matches don't span blocks or table cells. *Case-insensitive* is on by default. `Enter` / `F3` go to the next match after the caret (selecting it in either editor), `Shift+` the previous. No Edit menu: it would only hold Find.
- **One process, one window**: a later launch sends its files to the running instance (`SingleInstance`), which opens each in a tab (or focuses its existing tab) and comes to the front; a launch with no files just brings the window forward. If the running instance can't be reached (e.g. it's elevated), the launch runs on its own; settings changes still apply live in every instance.

Known limitation: images inside a line of text show as a ▣ placeholder (only an image on its own line is rendered).

## Text input

Every view that takes typed text must be an Avalonia input method client, or IMEs, the Windows emoji panel (Win+.) and touch keyboards can't reach it: without one, Avalonia detaches the window's input context. `InlineEditor` provides `InlineEditorInputClient`; code blocks are `TextBox`es and the source view is AvaloniaEdit, which have their own. Committed IME text arrives as an ordinary `TextInput` event.

A client must also support preedit (text being composed), or that text is invisible: on Windows, Avalonia hides the IME's own composition window, and the emoji panel composes every emoji picked until the panel closes. `InlineEditor` draws the composition underlined at the caret without putting it in the model. AvaloniaEdit's client ignores preedit, so `SourceEditor` swaps in `SourceInputClient`, which wraps it and shows the composition through a zero-length `PreeditGenerator` element (code blocks' `TextBox`es handle preedit themselves).

On Windows each `WM_CHAR` is its own `TextInput`, so an emoji typed as keystrokes arrives as two surrogate halves; `WysiwygEditor` joins them (`SurrogateJoiner`) before any view sees them. Arrow keys and Delete step over whole grapheme clusters; Backspace removes a whole emoji sequence but other clusters one code point at a time, as browsers do.

## Find

`DocumentSearch` (pure, thread-safe) prepares a document once (for *Ignore markup*, a parse into segments with per-character source ranges; code blocks via `CodeSourceMap`) and is reused while only the query changes. `SearchPanel` debounces (query 150 ms, edits 300 ms), cancels any running search before starting the next on the thread pool, and drops results that were overtaken. Headless tests: `DispatcherTimer`s only fire while a dispatcher frame is pumping, not in `RunJobs` (see `SearchTests.Pump`).

## Menu icons

Menu icons are [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (MIT; credited in `README.md`), copied as path data into `Views/MenuIcon.cs` from the `@fluentui/svg-icons` npm package, version 1.1.347. Use the `_16_regular` SVG, or `_20_regular` when there's no 16 px version (`MenuIcon.Glyph` scales it to fit). Take the `d` of each `<path>` verbatim. `MenuIcon` draws in the menu item's foreground colour, so icons follow the theme and dim when disabled. Radio and check items show their check next to the icon.

## Commits and pull requests

This is a public repository: commit messages and pull request descriptions never include a `Claude-Session:` trailer or any other link to a Claude session. `Co-Authored-By` is fine.

## Tests

- `dotnet test` runs everything, including randomized edit and keystroke tests that compare the model with a fresh parse after every step.
- To look at the UI, set `MDMINI_SCREENSHOTS=<dir>` and run the tests named `Screenshots` (headless; saves light and dark PNGs, including the File and right-click menus).
- Three `SyncTests` (`DeletingInsideQuoteKeepsMarkers`, `HeadingLevelChangeRewritesOnlyThatHeading`, `StructuralEditRewritesOnlyTheAffectedItem`) fail when `SyncTests.cs` has CRLF line endings on disk, as in working copies older than `.gitattributes`. They pass on an LF checkout.
