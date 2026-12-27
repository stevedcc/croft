# Brief 23a: the reading pages load no blazor.web.js, and enforce Trusted Types (issue #14)

Detail: full

Read AGENTS.md first. One commit per item, TDD, break-it-once, E2E once at the end, final review.
Written against main 07f1906 (v0.9.0).

## Why

- Every reading page loads `blazor.web.js` (57 KB compressed; PageSpeed: 50 KB of it unused) for two
  things: enhanced navigation between reading pages, and the search form (`data-enhance`).
- It is the only thing on those pages that violates Trusted Types (W-091), so
  `require-trusted-types-for 'script'` is reported there and not enforced.

A throwaway spike (2026-10-19, Chromium, Firefox, WebKit) removed it and enforced Trusted Types: no
violations in any engine. Its click-to-first-contentful-paint medians (headless Chromium, 40 ms round
trip added, n = 8; enhanced navigation measured about 63 ms):

| Variant without blazor.web.js | home → post, 1280 / 390 | post → category, 1280 / 390 |
|---|---|---|
| as it was | 221 / 162 ms | 201 / 189 ms |
| scripts and fonts cached as immutable | 169 / 101 ms | 132 / 105 ms |
| the same, and no view transition | **89 / 72 ms** | **76 / 68 ms** |

So this brief takes the last row: cache the scripts, no view transition. The numbers are the spike's,
on .NET 10 and before the output cache; item 5 measures again.

## Decisions

1. **No Speculation Rules (no prefetch, no prerender).** `PageViewCountingMiddleware` skips prefetched
   requests, and a prefetched page that is then opened sends no second request: readers would go
   uncounted. The gain was about 20 to 50 ms.
2. **No cross-document view transition.** It cost 30 to 80 ms in the table above.
3. **An import map on static documents (item 2)**, allowed by its SHA-256 hash in `script-src`. This is a
   new source in the policy, so it is **the owner's decision: open until the owner confirms it.** It
   allows one exact text, and it adds an integrity check to modules that have none today. If the owner
   says no, item 2 is dropped and item 5's limit decides whether the brief goes ahead.

**CSP impact, static documents (reading, not-found and error pages):** `script-src` loses
`<origin>/_framework/` and gains one hash; `require-trusted-types-for 'script'` and
`trusted-types 'none'` move from the report-only header to the enforced one; the report-only header
goes. Interactive documents, the login redirect and the sign-out page: byte-identical to today.

## Item 1: static documents load no blazor.web.js

**Now.** `App.razor` renders the script on every document. `static-glue.js` starts the page's scripts
again on `enhancedload` (W-087), restores theme and sidebar state (W-004) and tears the previous post
down (W-085). `Search.razor` marks its form `data-enhance` (W-006).

**Do.**
- `App.razor`: render `_framework/blazor.web.js` only when `PageRenderMode is not null`.
- `static-glue.js`: remove the `enhancedload` listener and the `teardownPost` call. `boot` runs once per
  document. `data-interactive="on"` stays the end-to-end tests' ready signal.
- **Back and forward.** The browser may now restore a whole document from its back/forward cache, with
  the theme and sidebar state it had when it was left. Example: open A, go to B, switch to dark, press
  Back: A would be light. So: on `pageshow` with `event.persisted`, call `shell.restoreSavedState()` and
  `showThemeMode(shell.currentMode())`. `restoreSavedState` therefore stays in `shell.js`, as ordinary
  code: remove its W-004 marker and correct its comment.
- `post.js`: remove `teardownPost` and its export. `teardownScrollSpy` and `teardownContentsPanel` stay,
  because the two init functions call them to be repeatable; remove their W-085 markers and correct the
  comments.
- `Search.razor`: remove `data-enhance` and its marker. The form stays a plain GET form.
- Correct every comment that says reading pages use enhanced navigation (`git grep -n enhanced -- src`).
  `toc-inline--enhanced` is a CSS class and has nothing to do with it.

**Leave alone.** W-007 (`AdminArea`, `SidebarNav`): interactive documents still need it. W-098
(`ReadingPageCache`): it keeps a cached response identical to the rendered one, and
`SecondAnonymousHit_IsServedFromTheCache_ByteIdentical_AndMakesNoApiCall` pins that; correct its register
entry only. W-012 (`FocusOnNavigate`, `scrollToHash`): Blazor no longer moves the focus on a reading page,
but interactive previews use the same module; add that to its entry and change no code.

**Tests.**
- New E2E: each of the seven reading pages, the not-found and the error page requests no URL containing
  `/_framework/`; `/admin/posts` still does. Break-it-once: render the script everywhere again.
- New E2E, 1440 × 900 and 390 × 844: a link from home to a post and from the post to its category loads a
  new document (a `window` marker is gone), shows the right heading, and the address bar has the target.
- New E2E for the restore: set `blog-theme` to `dark` in `localStorage`, dispatch
  `new PageTransitionEvent('pageshow', { persisted: true })`, and expect `data-theme="dark"`, the dark
  icon visible and the label "Theme: Dark". The event is synthetic because Playwright starts Chromium
  with the back/forward cache off. Break-it-once: remove the `pageshow` listener. Also do it by hand once
  in a normal browser and write the result in the report.

## Item 2: the page scripts are cached, through an import map

**Now** (measured on the live site, 2026-12-27): `js/static-glue.<fingerprint>.js` is `immutable`, but it
imports `./shell.js`, which is served with `Cache-Control: no-cache`; so is `post.js`, and `post.js`
imports ten highlight.js modules the same way. Today a visit pays for those once. After item 1 every page
load would revalidate them: 1 request on a list page, 12 on a post.

**Do.**
- A singleton service in `Croft.Web.Services` builds one import map text, once, from the static asset
  endpoints: for `js/shell.js`, `js/post.js` and every module `post.js` imports from `lib/highlightjs/`,
  an `imports` entry from the plain path to the fingerprinted one, and an `integrity` entry for the
  fingerprinted one from `StaticAssetIntegrity`. Keys and values start with `./`; `<base href="/">`
  resolves them. The order is fixed (ordinal by key), so the text is the same on every pod of a build.
  A module without a fingerprint or a digest throws at start-up, as `StaticAssetIntegrity.Of` does.
- `App.razor`, static documents only: `<script type="importmap">` with exactly that text, directly after
  the theme bootstrap and before anything that loads a module.
- `ScriptSourcesCspContributor`: the hash of that text joins `script-src` for `CspDocumentKind.Static`.
- Do not use Blazor's `<ImportMap />`: it maps every asset of the app, the admin's included, and its text
  is not ours to hash.

**Checked before writing this brief** (Chromium 156 and Firefox 157, a page with this kind of policy and
Trusted Types enforced): the hash allows the import map; `import "./shell.js"` inside a module and
`import()` both resolve through it; a module that does not match its `integrity` entry is refused; with a
wrong hash the import map is ignored and the plain names load, so the page still works. WebKit was not
runnable on that machine: check it in this item. Browsers without `integrity` in import maps (Chrome
before 127, Firefox before 138, Safari before 18) ignore that key.

**Tests.**
- Unit: the rendered `importmap` text hashes to the value in the page's `script-src`; every module that
  `static-glue.js`, `shell.js` and `post.js` import (read from the files) has both entries; every
  `integrity` value equals the SHA-256 of the bytes served at that URL. Break-it-once: leave one
  highlight.js language out.
- Unit: an interactive document renders no import map, and its policy has no new hash.
- E2E: a post with a code block requests `shell`, `post` and the highlight.js modules only by
  fingerprinted URL, the code is highlighted, and there are no console errors. Break-it-once: change one
  character of the text after hashing; the plain URLs are requested and the test fails.

## Item 3: Trusted Types are enforced on static documents

**Do.** `TrustedTypesCspContributor` adds the two directives to `policy`, not `reportOnlyPolicy`, still for
static documents only. No `default` policy, no named policy. Remove the W-091 file marker.
`ScriptSourcesCspContributor`: `/_framework/` moves from the static to the interactive directories.

**Tests.**
- `TrustedTypesTests`: the enforced header carries both directives, there is no report-only header, and a
  walk over home, post with code, category, tag, search, static page and not-found, with theme switch,
  contents panel and phone menu, raises zero violations. Break-it-once: one `innerHTML` write in `post.js`.
- New: `document.body.innerHTML = '<b>x</b>'` run in a reading page throws a `TypeError`: it is enforced,
  not only announced.
- The same walk in Firefox and WebKit through `CspPublicPagesTests` (`--browser firefox`, `webkit`).

## Item 4: the existing tests that assert the old design

These assertions change because this brief changes the rule (AGENTS.md rule 5). **No other existing
assertion may change**; if one fails, stop and report it.

| Test | Change |
|---|---|
| `ReadingPageNavigationTests` (both) | a new document instead of the same one; the content assertions stay |
| `StaticSearchTests`: `Enter_…`, `TheSearchButton_…`, `PagingLinks_…` | the same; `Enter_…_WithoutAFullReload` loses that suffix |
| `StaticGlueTests`: `ThemeSwitch_TheVisibleIcon…`, `AfterFiveEnhancedRoundTrips_…`, `ThemeAndSidebarChoices_…` | the same outcomes after full loads; "enhanced" leaves the names |
| `StaticGlueTests`: `LeavingAPost_…`, `WhenStartingTheNextPostFails_…` | delete: a new document has no earlier listeners. `APostScriptThatFailsToLoad_…` stays |
| `ServerPageViewE2ETests.EnhancedNavigation_…` | a new document; **the count assertions stay exactly as they are** |
| `OutputCacheTests` (the marker, lines 61-68) | a new document; the cache assertions stay |
| `CspPublicPagesTests` (103-119, 210), `CspTests` (507) | a new document; no Trusted Types report from any source |
| `CspScriptTests.ASameOriginScriptOutsideTheAllowedSet_…` | see below |
| `TrustedTypesTests` | item 3 |
| `CspPolicySnapshotTests`, `CspSnapshots.txt`, `CspHeaderTests` | the three static kinds change as in "CSP impact"; the report-only entry goes. The other kinds do not change by one byte |
| `SearchPageTests` (79) | the form has no `data-enhance` |
| `FirstVisitMeasurementTests` | measure again and lower the four totals; they must fall |

- `CspScriptTests`: the test injects a script by setting `script.src`. Enforced Trusted Types block that
  before the policy under test is asked. Put the `<script src>` into the HTML instead, with a Playwright
  route that fetches the page, adds the element and keeps the response headers. Its assertions stay.
- The import map's hash changes with every script edit. `CspSnapshots.txt` therefore holds the token
  `{import-map}`, which the test replaces with the hash it computes from the rendered page.

## Item 5: measure, with a limit

- An opt-in E2E measurement (its own category, excluded from the plain run like the others): click to
  first contentful paint, home → post and post → category, at 1280 × 900 and 390 × 844, 40 ms added round
  trip, n = 9 after one discarded run, median.
- It runs against a **Release publish** of both apps with the output cache on: a Development instance sends
  `no-cache` even for fingerprinted files and would measure something else.
- Run it on main's commit first and then on this branch, on the same machine, straight after each other.
- **Limit: in Chromium, each of the four medians is at most main's plus 50 ms.** The spike's difference
  was 5 to 26 ms. If a median is over the limit, stop and report: the owner decides. Firefox and WebKit
  are measured and reported, with no limit.
- Report requests and bytes for a first and a second page view as well.

## Item 6: register and documents

- `docs/workarounds.md`: W-004, W-006, W-085, W-087 and W-091 move to "Retired", each with this brief as
  the reason. Correct W-007, W-012 and W-098 where they mention reading pages. If a new entry turns out to
  be necessary, its number is W-113.
- `README.md` (the CSP section, about lines 254 to 301) and `AGENTS.md` ("Interactivity": links between
  reading pages are plain page loads, `static-glue.js` runs once per document).

## Rollout

No database or API change. A page opened before the update keeps its own copy of `blazor.web.js` and its
own policy, and goes on patching pages in until it is reloaded; the old `static-glue.js` it runs still
handles that. Rolling back is safe.

## Out of scope

- Speculation Rules, view transitions, HTTP/3.
- `blazor.web.js`, the import map or Trusted Types on interactive documents (admin, editor).
- The theme switch icon. It is drawn as "System" until `static-glue.js` runs, as on every full load
  today. Report whether it is visible to the eye now that every click is a full load; do not change it.
- Removing W-098's code.

## Final checks

All three suites once after the last change (`dev/with-suite-lock.sh`, `dev/run-e2e.sh`), then
`dev/run-e2e.sh --csp-enforced` in Chromium and Firefox, and `CspPublicPagesTests` in WebKit. Give the
summary lines verbatim.
