# Brief 21b: minify app.css and the scoped CSS bundle (issue #175)

Detail: light

Read AGENTS.md first and follow it. One commit per item. Don't push and don't open a PR. Every
suite goes through `dev/with-suite-lock.sh`.

Running at the same time: 22a (images; it edits `.razor.css` files, C# and docs) and 21c (editor). You own
`src/Croft.Web/Croft.Web.csproj`, its `packages.lock.json`, and any new build file, which must live **under `src/Croft.Web/`**: the Dockerfile copies
only that folder, `Croft.Shared` and three root files. You may also edit the test project files (a new opt-in category), AGENTS.md
"Opt-in tests" and `dev/` scripts as item 2 needs. Your E2E instances are 7..9.

## What is wrong now
The published stylesheets are not minified. Lighthouse 13.9.0 (2026-12-25), compressed: `Croft.Web.styles.css`
24.3 KB with 11.8 KB avoidable, `app.css` 6.0 KB with 3.7 KB avoidable. Both block rendering on every reading page.
Estimated gain about 150 ms of mobile LCP. A small win: **worth doing only if it fits the build
cleanly.** Stopping with evidence after item 1 is a good outcome, not a failure.

## Item 1: choose the tool (evidence, no product change)
Constraints:
- An established, maintained tool from NuGet or the .NET SDK. No Node step, no download at build time outside NuGet
  restore, no minifier written by us (no regex over CSS).
- Works in `dotnet publish` in the existing Dockerfiles: built on amd64 for linux-arm64 and amd64.
- Keeps the CSS we use. List the modern features in our stylesheets first (grep: `:has()`, `@container`, `clamp()`/`min()`/`max()`/`calc()`
  nesting, `color-mix()`, custom properties, nesting, `@layer`, `:is()`/`:where()`, the fallback pair
  `height: 100vh; height: 100dvh`, `-webkit-line-clamp`, the scoped `[b-...]` selectors) and check each one in the output.
- Licence compatible with the repo; `THIRD-PARTY-NOTICES.md` updated if it ships anything.

Test the candidates in a throwaway project and record version, last release date, output size and any
rule it changed or dropped. If none meets all constraints: stop, and report the table.

## Item 2: wire it in
- Minification happens **before** fingerprinting and compression, in the static web assets pipeline: the name's hash, the ETag,
  the `.br` and `.gz` files and any integrity value must all belong to the minified bytes.
- Applies to `app.css` and the scoped bundle in Release publish. Debug builds may stay readable; if so,
  say how the suites then cover the minified files. Source files are never modified. Third-party CSS (MudBlazor) is left alone.
- Deterministic (two clean builds give the same bytes), and skipped in design-time builds. A stylesheet the tool rejects **fails the build**.
- Update the comments that say the build never processes `app.css` (`wwwroot/app.css`, `FontFilesTests.cs`).
- Incremental: a second build with no change does not rewrite outputs; editing a `.razor.css` does.
- CSP impact must be none. A workaround needs a register entry (AGENTS.md "Workarounds").

Acceptance rows (automated, against a real `dotnet publish -c Release` output; put a slow one in an opt-in category
as `ReadyToRun` is):
| Row | Expected |
|---|---|
| Both files | smaller than the unminified ones (for the bundle: the SDK's concatenated file under `obj/.../scopedcss/bundle/`), no comments, not one declaration lost |
| Fingerprint | differs from the same build with the step off; the fingerprinted URL's `ETag` is the quoted base64 SHA-256 of its identity body; `.br` and `.gz` both decompress to that body |
| Untouched | the ETags of `MudBlazor.min.css` and `highlight-theme.css` are the same with the step on and off |
| Image | in the `Container` category: the two stylesheets inside the built Web image are the minified ones |
| Incremental | on a copy of the tree: a second publish does not rewrite the two files or their `.br`/`.gz`; an added declaration in a `.razor.css` changes the bundle |
| "Not one declaration lost" | parse source and output with a real CSS parser (or Chromium's CSSOM through Playwright) and compare the normalised rules in order; the case most likely to go wrong is `@container` and `:has()` rules |
| Published app | the **published Release output** is run (not `start-local.sh`, which runs Debug), on one of your instances' ports, from its publish folder, with `ASPNETCORE_ENVIRONMENT=Development` (the mock IdP is plain http, which Production refuses: don't change that check) and the environment `start-local.sh` passes, and stopped by the test or script that started it: home, a post and a staff page load with every stylesheet 200 and no console or CSP error |

Break-it-once: turn the step off, and the size row must fail.

## Item 3: evidence
Transfer sizes (brotli) before and after for both files. Screenshots of home and a post, before and after, both from published output (a Debug comparison proves nothing), at 412 x 823 and
1350 x 940 in light and dark: pixel-identical, or explain the difference. The three suites; E2E twice in a row; the
`Container` and `ReadyToRun` categories, run separately (the publish changed).

## Out of scope
Removing unused rules or splitting the bundle; JavaScript minification; inlining critical CSS (the CSP forbids it).
