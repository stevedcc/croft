# Brief 21c: the editor asks for alt text (issue #176)

Detail: light

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named, E2E twice
at the end. Don't push and don't open a PR. Every suite goes through `dev/with-suite-lock.sh`.

Running at the same time: 21a (images: API, `MarkdownRenderer`, `BannerOrFallback`, `PostBody`, `Croft.Shared` contracts) and 21b
(`Croft.Web.csproj`). Don't edit those files.

## What is wrong now
`PostEditPage.InsertImageAsync` inserts `![{file.Name}]({url})`, so a live post has `alt="architecture.png"`: a screen
reader reads out a file name. `InsertFromLibraryAsync` inserts an empty alt when the asset has none, which marks the image as decorative
without the author deciding that.

## Decisions
- Both paths insert the asset's stored alt text if it has any; otherwise the placeholder **`describe this image`**, and the
  placeholder is **selected in the textarea** with focus, so typing replaces it.
- A warning, never a block: saving, scheduling and publishing work as before.
- Placeholder, constant and check live in one place, a small class with no UI, which parses the Markdown with
  `CroftMarkdown`'s pipeline (not a regex): an image in a code block is not an image.

## Item 1: insertion
Alt text goes into Markdown escaped, so `a [b] \ c` renders as exactly that alt text. Selecting the text extends the `insertAtCursor`
helper; existing callers behave as before.
Rows: upload without alt text; library asset with and without alt text; alt text with `]`, `\` and a line break; insert in the middle of
existing text (the selection is on the placeholder, not at the end); an existing `insertAtCursor` caller (Bold) unchanged.
E2E: upload an image, type a description without clicking, save, open the public page: the `img` has that alt text.
Break-it-once: insert the file name again; the E2E test must fail.

## Item 2: the warning
In the editor, next to the Markdown field, whenever the content has images whose alt text is:
- the placeholder, or a bare image file name (one token ending in `.png`, `.jpg`, `.jpeg`, `.gif` or `.webp`, any case): "needs a description";
- empty: "has no description. Leave it empty only if it is decorative."

One line per kind with the count and the line numbers, for example `2 images need a description (lines 12, 40)`. Plain text beside an icon, not colour alone, in a
polite live region (`role="status"`) that is not re-announced on every keystroke: update with the preview's debounce, not per key.
No warning, no empty box. It uses existing theme tokens and meets 4.5:1 in light and dark.
Rows: good alt text (none); each kind; both kinds; image in a code block and in inline code (none); reference-style image; an image inside
a link; "See diagram.png for details" as alt text (none: it is a sentence); a 200,000-character post stays responsive
(the parse is off the keystroke path); editing an existing post with a file-name alt shows it on load.
Break-it-once: use a per-key update; the test that pins the debounce must fail.

## Item 3: evidence
The three suites; E2E twice; a screenshot of the warning in light and dark.

## Out of scope
Changing existing posts; writing alt text back to the media library; generated alt text; banners (their alt is on the asset).
