# Brief 23a: the reading pages load no blazor.web.js, and enforce Trusted Types (issue #14)

Detail: full

Read AGENTS.md first. TDD, break-it-once, E2E once at the end, final review. Written against main
07f1906 (v0.9.0).

**Commits:** one for each of items 1, 2, 3, 5 and 6. Each of items 1 to 3 carries everything it makes
necessary: the register entries whose markers it removes, the unit tests, and its rows of item 4's table,
so the unit suites are green at every commit. Item 4 is a list, not a commit.

*Revision 4: item 5's end condition no longer waits for a paint entry. Revision 3 had added that, and only
a new document pays for the wait (about 50 ms), so main and the branch were not measured alike. By that
measure the branch missed the limit (49 to 81 ms over main in three pairs); by revision 2's, restored here,
it is 0 to 31 ms over. The owner saw both results and accepted the switch, 2026-12-27.*

*Revision 3: the minor notes of the second round (GLM and MiMo, both "yes").*

*Revision 2: after the first review round (GLM and MiMo, both "no"). The import map's place and its keys,
the commit structure, a metric that exists on both designs, the missing tests in item 4, and the smaller
findings. New: item 2's early load of `shell.js`, and the highlight theme's URL.*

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
   Restores from the back/forward cache send no request either, where enhanced navigation fetched the page
   again. That changes no count in practice: the API counts a reader once per post and UTC day
   (`AnalyticsService`), and browsers drop such pages after minutes. Accepted, no beacon.
2. **No cross-document view transition.** It cost 30 to 80 ms in the table above.
3. **An import map on static documents (item 2)**, allowed by its SHA-256 hash in `script-src`. This is a
   new source in the policy, so it was the owner's decision: **approved on 2026-12-27.** It allows one
   exact text, and it adds an integrity check to modules that have none today. The approval covers this
   hash on static documents and nothing else.

**CSP impact, static documents (every page with `[ExcludeFromInteractiveRouting]`: the seven reading pages,
`/discussion/mastodon/reply`, the not-found and the error page):** `script-src` loses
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
  `showThemeMode(shell.currentMode())`, and nothing else: running `boot` again would stack listeners, and
  the rest of the page's state (drawer, contents panel, scroll spy) is restored as it was left.
  `boot` keeps calling both, as today. `restoreSavedState` therefore stays in `shell.js`, as ordinary
  code: remove its W-004 marker and correct its comment. The W-004 block in `static-glue.js`' `boot`
  loses its marker in the same commit.
- `post.js`: remove `teardownPost` and its export. `teardownScrollSpy` and `teardownContentsPanel` stay,
  because the two init functions call them to be repeatable; remove their W-085 markers and correct the
  comments.
- `Search.razor`: remove `data-enhance` and its marker. The form stays a plain GET form.
- Correct every comment, test name and assertion message that says reading pages use enhanced navigation
  (`git grep -n enhanced -- src tests`), and those that say Blazor reuses the page instance there:
  the seven reading pages each have one at `OnParametersSetAsync`, `Search.razor` also has the W-023
  marker's text, then `PostPageTests.cs` (163) and W-023's entry. Leave `PostEditPage` and
  `DraftReviewPage` alone, where it is still true, and the bUnit tests, which re-render one instance
  themselves.
  `toc-inline--enhanced` is a CSS class and has nothing to do with it.

**Leave alone.** W-007 (`AdminArea`, `SidebarNav`): interactive documents still need it. W-098
(`ReadingPageCache`): it keeps a cached response identical to the rendered one, and
`SecondAnonymousHit_IsServedFromTheCache_ByteIdentical_AndMakesNoApiCall` pins that; correct its register
entry only. W-012 (`FocusOnNavigate`, `scrollToHash`): Blazor no longer moves the focus on a reading page,
but interactive previews use the same module; add that to its entry and change no code.

**Tests.**
- New E2E: each static document listed under "CSP impact" requests no URL containing
  `/_framework/`; `/admin/posts` still does. Break-it-once: render the script everywhere again.
- New E2E, 1440 × 900 and 390 × 844: a link from home to a post and from the post to its category loads a
  new document (a `window` marker is gone), shows the right heading, and the address bar has the target.
- New E2E for the restore: load the page with nothing stored, **then** set `blog-theme` to `dark` and
  `blog-sidebar` to `collapsed` in `localStorage`, dispatch
  `new PageTransitionEvent('pageshow', { persisted: true })`, and expect `data-theme="dark"`,
  `sidebar-collapsed` on `<html>`, the dark icon visible and the label "Theme: Dark". (Stored before the
  load, the theme bootstrap would set them and the test would pass without the listener.) The event is synthetic because Playwright starts Chromium
  with the back/forward cache off, and its instrumentation prevents it anyway. Break-it-once: remove the
  `pageshow` listener. The controller checks a real Back in a normal browser before the merge; the
  implementer does not.

## Item 2: the page scripts are cached, through an import map

**Now** (measured on the live site, 2026-12-27): `js/static-glue.<fingerprint>.js` is `immutable`, but it
imports `./shell.js`, which is served with `Cache-Control: no-cache`; so is `post.js`, and `post.js`
imports ten highlight.js modules the same way. Today a visit pays for those once. After item 1 every page
load would revalidate them: 1 request on a list page, 12 on a post, and one more there for
`css/highlight-theme.css`, which `post.js` links by its plain name.

**Do.**
- A singleton service in `Croft.Web.Services` builds one import map text, once, from the static asset
  endpoints: for `js/shell.js`, `js/post.js` and every module `post.js` imports from `lib/highlightjs/`,
  an `imports` entry from the plain path to the fingerprinted one, and an `integrity` entry for the
  fingerprinted one from `StaticAssetIntegrity`:

  ```json
  {"imports":{"./js/post.js":"./js/post.<fp>.js","./js/shell.js":"./js/shell.<fp>.js","./lib/highlightjs/core.min.js":"./lib/highlightjs/core.min.<fp>.js"},"integrity":{"./js/post.<fp>.js":"sha256-…"}}
  ```

  (shortened; the exact shape of a fingerprinted name is whatever the asset endpoints say.) **The keys are
  the served paths from the site's root, not the specifiers as written in the modules:** the browser
  resolves a key against `<base href="/">`, but `./shell.js` inside `/js/static-glue.<fp>.js` against that
  module, so it asks for `/js/shell.js`. A map keyed `./shell.js` matches nothing, and the page still works.
- The order is fixed (ordinal by key), so the text is the same on every pod of a build, and the text holds
  no carriage return (the HTML parser would normalise it after we hashed it). A module without a digest, or
  whose "fingerprinted" path equals its plain one, throws. Build it lazily and resolve it once in
  `Program.cs` after `MapStaticAssets()`, so that it fails at start-up and not on a reader's request.
- `App.razor`, static documents only: `<script type="importmap">` with exactly that text, as a
  `MarkupString` like the theme bootstrap. **It goes after `<base href="/">` and before the first module
  script or `modulepreload`** (the font preloads may be on either side). Before `<base>` the keys resolve against the page's own URL, and the map works on
  the home page only (measured in both engines by the GLM review).
- Directly after it, `<link rel="modulepreload">` for the fingerprinted `shell.js` with its `integrity`:
  today the browser learns of it only after `static-glue.js` has arrived. Only this one; `post.js` is
  needed after the content is painted. Accepted: a browser without `integrity` in import maps may load
  `shell.js` a second time from its cache, and one without import maps warns about an unused preload.
- `PostBody.razor`: `data-highlight-theme-href` on `.markdown-body` with the fingerprinted URL of
  `css/highlight-theme.css`. `post.js` links that URL, and the plain one if the attribute is missing.
  `PostBody` is the first component under bUnit to use `@Assets`. If those tests fail for want of a
  registration, register `ResourceAssetCollection.Empty` in `BlogBunitContext`; that is test set-up, not
  an assertion.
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
  `static-glue.js`, `shell.js` and `post.js` import has both entries, where the test reads the specifiers
  from the files and **resolves each against the importing file's path** before it looks the key up; every
  `integrity` value equals the SHA-256 of the bytes served at that URL. Break-it-once: leave one
  highlight.js language out.
- Unit: `PostBody` renders the attribute with the URL the assets collection gives. Break-it-once: drop the
  attribute; this test and the E2E below fail.
- Unit: an interactive document renders no import map and no preload, and its policy has no new hash.
- Unit: in the rendered HTML the map comes after `<base>` and before the first `type="module"` and
  `modulepreload`. Break-it-once: move it above `<base>`; the next test fails too.
- E2E: a post with a code block (its URL is a deep one) requests `shell`, `post`, the highlight.js modules
  and the highlight theme only by fingerprinted URL, `shell` once, the code is highlighted, and there are no console errors. Break-it-once: change one
  character of the text after hashing; the plain URLs are requested and the test fails.

## Item 3: Trusted Types are enforced on static documents

**Do.** `TrustedTypesCspContributor` adds the two directives to `policy`, not `reportOnlyPolicy`, still for
static documents only. No `default` policy, no named policy. Remove the W-091 file marker.
`ScriptSourcesCspContributor`: `/_framework/` moves from the static to the interactive directories.

**Tests.**
- `TrustedTypesTests`: the enforced header carries both directives, there is no report-only header, and a
  walk over home, post with code, category, tag, search, static page, Mastodon reply and not-found, with
  theme switch, contents panel and phone menu, raises zero violations **of any disposition**. Break-it-once: one `innerHTML` write in `post.js`.
- New: `document.body.innerHTML = '<b>x</b>'` run in a reading page throws a `TypeError`: it is enforced,
  not only announced. Ignore the test, with that reason, only where `window.trustedTypes` is undefined and
  the browser is not Chromium or Firefox.
- The same walk in Firefox and WebKit through `CspPublicPagesTests` (`--browser firefox`, `webkit`).

## Item 4: the existing tests that assert the old design

These assertions change because this brief changes the rule (AGENTS.md rule 5). **No other existing
assertion may change**; if one fails, stop and report it. The first column is the item whose commit
carries the change.

| Item | Test | Change |
|---|---|---|
| 1 | `ReadingPageNavigationTests` (both) | a new document instead of the same one; the content assertions stay |
| 1 | `StaticSearchTests`: `Enter_…`, `TheSearchButton_…`, `PagingLinks_…` | a new document, as above; `Enter_…_WithoutAFullReload` loses that suffix |
| 1 | `StaticGlueTests`: `ThemeSwitch_TheVisibleIcon…`, `AfterFiveEnhancedRoundTrips_…`, `ThemeAndSidebarChoices_…` | the same outcomes after full loads; "enhanced" leaves the names |
| 1 | `StaticGlueTests`: `LeavingAPost_…`, `WhenStartingTheNextPostFails_…` | delete: a new document has no earlier listeners. `APostScriptThatFailsToLoad_…` stays |
| 1 | `ServerPageViewE2ETests.EnhancedNavigation_…` | a new document; **the count assertions stay exactly as they are** |
| 1 | `OutputCacheTests` (the marker, lines 61-68) | a new document; the cache assertions stay |
| 1, 3 | `CspPublicPagesTests` (103-119, 210), `CspTests` (507) | item 1: a new document. Item 3: no `require-trusted-types-for` violation of any disposition. `CspViolationProbe.TrustedTypesReports` keeps only reports, so asserting on it alone would prove nothing once the policy is enforced |
| 3 | `CspScriptTests.ASameOriginScriptOutsideTheAllowedSet_…` | see below |
| 3 | `TrustedTypesTests` | item 3 |
| 3 | `CspPositiveControlTests`: the inline script element and the inline event handler | see below |
| 2 | `StaticAssetTests.PostAssets_LoadOnAPostPage_NeverOnTheHomePage` | `PostAssetPath` and the expected names match fingerprinted names as well as plain ones. The regex must keep matching both, or "never on the home page" stops checking anything |
| 2, 3 | `CspPolicySnapshotTests`, `CspSnapshots.txt`, `CspHeaderTests` | the three static kinds change as in "CSP impact"; the report-only entry goes. `OnlyAStaticReadingPage_ShipsTrustedTypes_AndOnlyInReportOnly` becomes: only static kinds enforce the two directives, and no kind sends a report-only header. The other kinds do not change by one byte |
| 1 | `SearchPageTests` (79) | the form has no `data-enhance` |
| 1 | `FirstVisitMeasurementTests` | measure again and lower the four totals; they must fall |

- `CspScriptTests` and the two `CspPositiveControlTests` cases inject a script from script: `script.src`,
  `script.textContent`, `setAttribute('onclick', …)`. Enforced Trusted Types throw a `TypeError` there
  before the policy under test is asked (measured in Chromium and Firefox; the other six controls are not
  affected). These controls are what notices a widened `script-src`, so they must keep testing it: first
  load the page unchanged and assert it is clean, then load it again with the forbidden element **in the
  HTML**, through a Playwright route that fetches the page, inserts the element and keeps the headers
  (except `content-length` and `content-encoding`, which must fit the new body). In that form both engines
  report `script-src-elem` and `script-src-attr`, and nothing runs. Their assertions stay.
- The import map's hash changes with every edit of a mapped file. `CspSnapshots.txt` therefore holds the token
  `{import-map}`, which the test replaces with the hash it computes from the rendered page.

## Item 5: measure, with a limit

**What is measured.** On main a click patches the same document, so there is no new paint entry to read.
The metric must exist on both designs: from the click (a capturing listener writes
`performance.timeOrigin + performance.now()` to `sessionStorage`) to the second animation frame after the
target's `h1` with the expected text is in the document and `location.pathname` is the target's.
A new document's `first-contentful-paint` is reported beside it, not waited for. An init script takes the end time, on the absolute clock; the test puts the
expected path and heading into `sessionStorage` before the click. Two transitions, home → post and post → category, at
1280 × 900 and 390 × 844; n = 9 after one discarded run, a new browser context each run; median.

**How.**
- An opt-in E2E class, category `NavigationTiming`, excluded from the plain run like the others.
- `dev/run-e2e.sh --navigation-timing [--web-dir <folder>]`, built from what `--published-css` does: one
  instance, its Debug Web app stopped, a **Release publish** of the Web app in its place, and the output
  cache on. (A Development instance sends `no-cache` even for fingerprinted files.) `--web-dir` runs an
  already published folder instead of publishing this tree. The API stays as it is: every page is
  requested once before the timing starts, so the measured pages come from the cache.
- **Latency:** 20 ms each way, from a small forwarding proxy in the test process, set as the browser's
  proxy (Chromium needs `<-loopback>` in the bypass list). Not `page.route`: routing turns the browser's
  HTTP cache off. If Firefox or WebKit do not send localhost through a proxy, measure them without
  latency and say so.
- **Main:** publish 07f1906's Web app from a git worktree at `.superpowers/main-07f1906` inside your own
  worktree (git-ignored, on disk; `/tmp` may be memory; remove it afterwards) and pass the folder with `--web-dir`. The same test binary measures both, main first, straight
  after each other, on an otherwise idle machine.

**Limit: in Chromium, each of the four medians is at most main's plus 50 ms.** The spike's difference was 5
to 26 ms, so above about 30 ms say in the report what the time is spent on. Over the limit: stop and
report, the owner decides. Firefox and WebKit are reported, with no limit.

Report requests and bytes for a first and a second page view as well.

## Item 6: register and documents

- `docs/workarounds.md`: item 1 moves W-004, W-006, W-085 and W-087 to "Retired" and item 3 moves W-091, in
  the commit that removes the markers, each with this brief as the reason. Here: correct W-007, W-012,
  W-023 and W-098 where they mention reading pages. If a new entry turns out to
  be necessary, its number is W-113.
- `README.md` (the CSP section, about lines 254 to 301) and `AGENTS.md` ("Interactivity": links between
  reading pages are plain page loads, `static-glue.js` runs once per document; and the Mastodon reply page
  is static too, which the list leaves out).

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
- Links in the editor preview and the draft review that lead to reading pages without `AdminArea`'s
  attributes: Blazor patches the page into the staff document, today as well as after this brief.

## Final checks

All three suites once after the last change (`dev/with-suite-lock.sh`, `dev/run-e2e.sh`), then
`dev/run-e2e.sh --csp-enforced` in Chromium and Firefox, and `CspPublicPagesTests` in WebKit. Give the
summary lines verbatim.
