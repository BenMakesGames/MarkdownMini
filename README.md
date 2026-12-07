# MarkdownMini

A small desktop app for reading and writing Markdown. Edit the raw text or the rendered document, and switch between the two whenever you like.

> [🧚 **Hey, listen!** You can support my development of open-source software on Patreon](https://www.patreon.com/BenMakesGames)

## Features

- **Edit what you see**: work directly in headings, lists, tables, quotes, images, and code blocks. Right-click for more options, such as adding table rows and columns.
- **Or edit the source**: raw Markdown, lightly styled so it's easy to read.
- **One document, one history**: switch modes (`Ctrl+E`) without losing your place, or your undo history.
- **Find** (`Ctrl+F`): matches are listed as you type, and searching looks at the text as you read it, so "Ben Hendel-Doying" finds "Ben ~~Hendel-Doying~~".
- **Tabs**: open several files at once. Links to other Markdown files open in a new tab.
- **Plays well with other programs**: files changed elsewhere reload automatically, and you're asked first if you have unsaved changes.
- **Light and dark themes**.
- **Windows integration** (optional): open `.md` files with a double-click, and create them from Explorer's *New* menu.

![](screenshot.png)

## Running it

MarkdownMini is built with C# and [Avalonia](https://avaloniaui.net/). You'll need the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/MarkdownMini
```

On Windows, `scripts/publish.ps1` builds a single `.exe`, in `publish/singlefile`, which runs without .NET installed.

## Credits

Menu icons are from Microsoft's [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons), used under the MIT License.
