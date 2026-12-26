# Brief 21c: the editor asks for alt text (issue #176)

Detail: light

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named, E2E twice
at the end. Don't push and don't open a PR. Every suite goes through `dev/with-suite-lock.sh`.

Running at the same time: 22a (images: API, `MarkdownRenderer`, `BannerOrFallback`, `PostBody`, `Croft.Shared` contracts) and 21b
(`Croft.Web.csproj`). Don't edit those files. 22a adds optional trailing members to `MediaAssetDto`. Your E2E instances are 10..12.

## What is wrong now
`PostEditPage.InsertImageAsync` inserts `![{file.Name}]({url})`, so a live post has `alt="architecture.png"`: a screen
reader reads out a file name. `InsertFromLibraryAsync` inserts an empty alt when the asset has none, which marks the image as decorative
without the author deciding that.

## Decisions
- Both paths insert the asset's stored alt text if it has any; otherwise the placeholder **`describe this image`**, and the
  placeholder is **selected in the textarea** with focus, so typing replaces it. Stored alt text that is only whitespace counts as none.
- **After the library dialog closes, the textarea keeps the focus.** MudBlazor's focus trap gives focus back to the button that opened
  the dialog when it is torn down, after the insert. How to order that is yours; if it needs a compensation, it gets a register entry.
- After an upload, take focus only if it is still on the file input or the page body: uploads can take a while, and the author may be typing elsewhere.
- A warning, never a block: saving, scheduling and publishing work as before.
- Placeholder, constant and check live in one place, a small class with no UI, which parses the Markdown with
  the pipeline `MarkdownRenderer` uses, that is `CroftMarkdown` plus `DisableHtml()` (not a regex): an image in a code block is not an image.

## Item 1: insertion
Alt text goes into Markdown with **every ASCII punctuation character backslash-escaped** and each run of line breaks (`\r\n` or `\n`, blank lines too) collapsed to one
space (`line1`, blank line, `line2` gives `line1 line2`); otherwise the rendered `alt` equals the stored text. The placeholder has no punctuation. Selecting the text extends the `insertAtCursor`
helper; existing callers behave as before.
Rows: upload without alt text; library asset with and without alt text; rendered `alt` through the real renderer for
`a ] b`, `a \* b`, ``the `x` flag``, `a*b*c`, `a _b_ c`, `a <b> c`, `Tom &amp; Jerry`, `x ~~y~~ z`, `an ![nested](u) image` and a text with a blank line; insert in the middle of
existing text (E2E: `selectionStart` and `selectionEnd` are the placeholder's); an existing `insertAtCursor` caller (Bold) unchanged.
E2E: upload an image, type a description without clicking, save, open the public page: the `img` has that alt text.
E2E: the same from the library, with an asset that has no alt text; type only once the picker is gone from the DOM.

**Two existing tests assert the old behaviour, and their expectations change with the rule (say so in the commit message):**
`MediaProxyTests.InlineImage_RendersOnPublicPost` (lines 105 and 122: `test-image.png` becomes the placeholder; it also proves the warning never
blocks publishing) and `LargeDataTests.Editor_InsertFromLibrary_PicksAnImage_AndInsertsItsMarkdown` (line 250: `![]` becomes `![describe this image]`). Run that
LargeData test too. No other assertion may change.
Break-it-once: insert the file name again; the E2E test must fail.

## Item 2: the warning
In the editor, next to the Markdown field, whenever the content has images whose alt text is:
- the placeholder (trimmed, exact), or a bare image file name (one token ending in `.png`, `.jpg`, `.jpeg`, `.gif` or `.webp`, any case): "needs a description";
- empty or whitespace: "has no description. Leave it empty only if it is decorative."

One line per kind with the count and the line numbers, "need a description" first. Exact texts: `1 image needs a description (line 12).`, `2 images need a description (lines 12, 40).`,
`1 image has no description (line 7). Leave it empty only if it is decorative.`, `2 images have no description (lines 7, 9). Leave them empty only if they are decorative.` The count is of images; a line
holding two is listed once. Plain text beside an icon, not colour alone, in a
polite live region (`role="status"`) that is **always in the DOM** (a region that arrives with its text is not announced) and takes no space when empty, the flex
`gap` included: rendered but out of flow, never `display: none` or `visibility: hidden`, which would take it out of the accessibility tree. It updates with the preview's debounce, not per key. The live text holds the counts only; the line numbers sit outside the
live region, so typing above an image does not announce again. Colours: `--text` on `--primary-container`, as the over-limit line has. The axe run covers the editor with the warning showing.
Rows: good alt text (none; region present, empty, its computed `display` not `none`, and the editor's layout unchanged); an image on the line after `<figure>`, no blank line between (found; without `DisableHtml()` it is not); each kind; both kinds; image in a code block and in inline code (none); reference-style image; an image inside
a link; "See diagram.png for details" as alt text (none: it is a sentence); a 200,000-character post stays responsive
(the parse is off the keystroke path); editing an existing post with a file-name alt shows it on load.
Break-it-once: use a per-key update; the test that pins the debounce must fail.

## Item 3: evidence
The three suites; E2E twice; a screenshot of the warning in light and dark.

## Out of scope
Changing existing posts; writing alt text back to the media library; generated alt text; banners (their alt is on the asset); the media grid's "Copy Markdown" (follow-up).
