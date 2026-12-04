# Brief 20a: page views are counted on the server when a post page is served (issue #130)

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named. **Commit
locally only.** Don't push, don't open a PR, don't dispatch anything: the controller does that from
your report. Every suite goes through `dev/with-suite-lock.sh`.

**Cadence** (AGENTS.md "Test cadence"):
- Run the API and Web suites once per item, after the item's last change.
- Run `dev/run-e2e.sh` (all three passes, default instances unless the controller gives you
  others) after Item 2 and after Item 3, the two items that change what the browser sees.
- Item 3 removes the beacon and moves every test that depended on it **in one commit**, so each
  commit leaves the suites green.

**No migration.** **No behaviour change in `src/Croft.Api`**: the endpoint, the dedupe, the hash,
the columns and the retention stay as they are (see "Rolling deploy"). The only `src/Croft.Api`
edits allowed are the three stale comments and descriptions named in Item 4. One new **test** goes
into `tests/Croft.Api.Tests` (Item 2).

**CSP impact: none.** The policy is unchanged. Every document loads one script fewer
(`js/analytics.js`), and `connect-src 'self'` stays (`CspMiddleware.cs:317`) because enhanced
navigation still fetches pages. Nothing in this brief may loosen the CSP. If you find you need to,
stop and report: that needs an owner decision.

## What is wrong now

`PageViews` has had no new rows since 2026-11-14 (issue #130). The pipeline works when a browser
sends the beacon (checked by hand on 2026-11-21). The cause was confirmed on 2026-12-04: EasyPrivacy
(on by default in uBlock Origin, AdGuard and Brave Shields) has the generic rule
`/analytics/pageview` (line 328 of `https://easylist.to/easylist/easyprivacy.txt`, confirmed again
by both reviewers). That rule matches the beacon, so readers with a content blocker send nothing.
Croft's readers come from Mastodon, Bluesky and #infosec, and most of them run a blocker.

How a view is counted today:

1. `Post.razor:45` renders `data-post-id="@_post.Id"` on `.post-layout`.
2. `wwwroot/js/static-glue.js:43` calls `recordPostView()` (`:70-78`) on every boot (the first load
   or an enhanced navigation). It reads `data-post-id` and calls
   `window.blogAnalytics?.recordPageView`.
3. `wwwroot/js/analytics.js` (loaded on **every** document, `App.razor:77`) posts
   `{postId, referrer: document.referrer}` with `navigator.sendBeacon` as `text/plain`. That is the
   reason for W-044 (`docs/workarounds.md:397`).
4. The Web endpoint `POST /api/analytics/pageview` (`Program.cs:595-676`):
   - drops staff (Admin or Editor) at `:603-610`;
   - reads at most 4 KiB (`MaxBeaconBytes`, `ReadAtMostAsync` at `:1071`) and parses the raw body
     (W-044);
   - forwards to the API's `POST /api/analytics/pageview` with
     `ApiImageProxy.ForwardVisitor` (`ApiImageProxy.cs:70-83`). That sets `X-Visitor-IP` from
     `Connection.RemoteIpAddress` and `X-Analytics-Key` from `Analytics:IngestKey`, and passes on
     the browser's `User-Agent`;
   - answers 204 whatever happens, and **swallows every failure without a log line** (`:669-673`).
5. The client address: `UseForwardedHeaders` (`Program.cs:494-497`, options at `:93-114`) trusts
   `X-Forwarded-For` only from `ForwardedHeaders:KnownNetworks`, one hop. The k8s base sets
   `10.42.0.0/16` (`k8s/configmap.yaml:73`), Traefik's pod network. The documented chain is a
   layer-4 balancer speaking PROXY protocol to Traefik, which writes `X-Forwarded-For`
   (`k8s/README.md:296-318`). After that middleware, `Connection.RemoteIpAddress` is the reader.
6. The API: `AnalyticsController.RecordPageView` (`AnalyticsController.cs:15-23`) honours
   `X-Visitor-IP` only beside the ingest key (`:25-37`). Then
   `AnalyticsService.RecordPageViewAsync` (`AnalyticsService.cs:33-73`) does the rest:
   - only a published post whose publish time has passed counts (`:39-43`);
   - the UA is cut to 512 characters and the referrer to 2048 (`:47-48`);
   - the 18e midnight grace applies (`:51-61`);
   - the row is keyed (post, `HashIp(ip, day)`, day), with a day-salted HMAC under
     `Analytics:HashKey` (`:152-158`), and a repeat is dropped by `ON CONFLICT DO NOTHING` (W-031);
   - the count is incremented in `PostViewCounts` (W-093);
   - the outcome goes to `croft.page_views.recorded` as `recorded` or `duplicate`
     (`ApiMetrics.cs:15-16,83,87`).

   **There is no bot filtering anywhere.** The UA is stored, never checked.
7. The output cache (`Caching/ReadingPageCache.cs`, `ReadingPageCachePolicy.cs`, `ReadingPages.cs`)
   keeps anonymous `GET`/`HEAD` 200s of `/post/{slug}` and the other reading pages, for
   `Croft:Web:OutputCache:Duration` (default 1 minute). It sits at `Program.cs:558`. **A cache hit
   never runs `Post.razor`**, so the count must be taken outside the cache.
8. `HeadRequestMiddleware` (W-101, `Program.cs:527-529`) sets `Request.Method = GET` for the rest of
   the pipeline and **puts `HEAD` back in its `finally`** (`HeadRequestMiddleware.cs:22,31`).
9. The warm-up (`WebWarmupPlan.cs:26`) GETs a post over loopback with a plain `HttpClient`, which
   sends **no `User-Agent`**. `k8s/README.md:396` and `WebWarmupPlanTests.cs:76` say warm-up
   requests are never counted "(only the browser's beacon counts)".

## The design (owner decisions 2026-12-04: count on the server, no JavaScript; never rename to get past blockers; DNT and `Sec-GPC` are not honoured)

**Where.** A new middleware, `Croft.Web.Analytics.PageViewCountingMiddleware`, registered with
`app.UseMiddleware<PageViewCountingMiddleware>()` **directly before the W-101 block**
(`Program.cs:527`). That places it:
- after the exception handler (`:511-525`), so an exception from `next` propagates into the handler
  and nothing is counted. The middleware never catches it;
- outside `HeadRequestMiddleware`, so it sees the real method before and after `next`;
- outside the output cache, so cache hits pass through it.

It calls `await next(context)` and decides **afterwards**. By then routing, authentication and the
page (or the cache) have run, and `context.User` and the status code are final.

**How it knows the post, also on a cache hit.** `Post.razor` sets the response header
`Croft-Post-Id: <post id, "D" format>` through `[CascadingParameter] HttpContext?`. The precedent for
a reading page writing to `HttpContext.Response` is `MastodonReply.razor:43,77`, which sets a status
code. The constraints:
- **When.** Set it in `OnParametersSetAsync`, after the null/`PostKind.Page` check
  (`Post.razor:82-95`), so a 404 never carries it.
- **Why that is early enough.** The output cache snapshots the headers at the **first body write**
  (`OutputCacheStream` start callback → `FinalizeCacheHeaders`). Non-streaming static SSR awaits the
  page's tasks before it writes (`RazorComponentEndpointInvoker`).
- **Comment.** Put one in `Post.razor`: adding `[StreamRendering]`, or a flush before this point,
  would break counting of cache hits (Item 2 test 2 would catch it).

The output cache stores and replays the header:
- `OutputCacheEntry.CopyHeadersFrom` keeps every header except `Request-Id`, `Content-Length` and
  `Age` (`OutputCacheEntryFormatter.IgnoredHeaders`; aspnetcore `release/11.0`, same as `main` at
  4ab0162);
- `OutputCacheMiddleware.TryServeCachedResponseAsync` replays them with `CopyHeadersTo` and then
  sets `Age`. So `Age` marks a hit, and a hit carries `Croft-Post-Id`.

Further rules:
- **Left visible.** The header stays on the response. The post id is public (the API returns it on
  `GET /api/posts/{slug}`).
- **One constant.** The name lives in `PageViewHeader.Name`, used by the page and the middleware.
- **W-098 doesn't apply.** W-098 shows the cache's serializer rewrites *known* header values. A
  GUID is not one of them, and Item 2 test 2 pins that.
- **No slug lookup.** Don't use the route slug instead: that would need an API contract change.

**Counted** only when every check passes. The checks run in this order, and the first one that
fails decides the `skipped` reason, so an admin on a bot UA is `staff`:

| # | Check | Rule | On failure |
|---|---|---|---|
| 1 | Method | `context.Request.Method` read **on entry** is `GET` | not counted, no metric |
| 2 | Status | `context.Response.StatusCode == 200` after `next` | not counted, no metric |
| 3 | Post | the `Croft-Post-Id` response header parses as a `Guid` | not counted, no metric |
| 4 | Staff | the user is not in role Admin or Editor (today's baseline, `Program.cs:603-610`). A signed-in user with no role counts, as today | `skipped{reason=staff}` |
| 5 | Prefetch | no request header from this list contains its token: `Sec-Purpose` ∋ `prefetch` (covers `prefetch;prerender`), `Purpose` ∋ `prefetch`, `X-Purpose` ∋ `preview`, `X-Moz` ∋ `prefetch` or `prerender`. All are `OrdinalIgnoreCase` "contains" matches, never equality | `skipped{reason=prefetch}` |
| 6 | Agent | `ReaderAgent.IsReader(userAgent, options.ExcludedAgentTokens)` (below) | `skipped{reason=user_agent}` |

- **304s are not counted.** Reading pages send no `ETag` or `Last-Modified`, so browsers never
  revalidate them, and a 304 replays only `HeadersToIncludeIn304`. Confirm with `curl -sI` against
  a post on the E2E stack and paste the headers into the Item 2 commit. If either validator is
  there, stop and report.
- **Enhanced navigation counts.** Blazor's fetch between reading pages (`Accept: text/html;
  blazor-enhanced-nav=on`) is a real view, and the beacon counted it too.
- **Prerender undercounts.** A prerendered page that the reader later opens is not counted. Croft
  emits no Speculation Rules (no `speculationrules` in `src/`). Say so in a comment, and note that
  the brief that adopts Speculation Rules must revisit it. Record in the Item 2 commit which
  `Sec-Purpose` value Chrome sends for `<link rel=prefetch>`, with your source. Croft emits none,
  so this is a record, not a gate.
- **DNT and `Sec-GPC` are not honoured** (owner decision 2026-12-04). The privacy text says so
  (Item 4).
- **Client address.**
  - If `Connection.RemoteIpAddress` is null, the hit carries no visitor address and the API falls
    back to its socket peer, the Web pod, as today. Say so in the doc comment.
  - The middleware's doc comment also notes that per-reader counting depends on the documented
    layer-4/PROXY chain. A layer-7 balancer that appends its own address would collapse the counts
    to one per post per day.

**Referrer.** It comes from the request's `Referer` header (null when absent), with one tightening:
a referrer on the **site's own origin** (scheme, host and port equal to `Blog:BaseUrl`'s) is cut to
scheme, host and path, with no query and no fragment. Enhanced navigation now sends the previous
Croft page as the referrer, and that may be `/search?q=…`. A search term is not something per-post
counting needs. Cross-origin referrers arrive as an origin only, under the site's
`Referrer-Policy: strict-origin-when-cross-origin` (`SecurityHeadersMiddleware.cs:42`) and the
referring site's own policy. They are kept as sent.

**`ReaderAgent.IsReader(string? userAgent, IReadOnlyList<string> extraTokens)`**, an allow-list of
browser-shaped agents minus a short deny list. A pure allow-list can't work: Googlebot Smartphone,
Applebot and the composite iMessage string copy a real Chrome or Safari string and append their own
token.

The tokens come from a `PageViewOptions` record bound once at startup from the section
`Croft:Web:PageViews`, holding `ExcludedAgentTokens` (string array, default empty). Entries are
trimmed, blank ones are dropped, and an operator's tokens add to the built-in ones and never replace
them. The middleware passes `options.ExcludedAgentTokens`.

A UA counts when:
1. it starts with `Mozilla/5.0 (` (`Ordinal`), **and**
2. it contains `AppleWebKit/` or `Gecko/` (`Ordinal`; Chrome, Edge and Safari have the first,
   Firefox the second), **and**
3. it contains none of these (`OrdinalIgnoreCase`): `bot`, `crawl`, `spider`, `compatible;`,
   `headless`, `lighthouse`, `preview`, or any operator token.

A null, empty or whitespace UA is not a reader, which covers the warm-up.

Known limits, for the doc comment:
- **Browsers dropped:** phones whose model name contains "bot" (Cubot, Fossibot), IE11
  (`like Gecko` with no slash), Pale Moon (`Goanna/`), Opera Mini's `Opera/9.80 … Presto/`, and text
  browsers (Lynx, w3m).
- **Fetchers counted:** any that sends a stock browser string with no token, which the user agent
  alone cannot exclude. That includes new headless Chrome with a stock UA, Playwright with
  `channel: "chromium"`, scanners that impersonate browsers, and on-device link previews (Signal,
  current iMessage builds) that may use the platform's plain browser string.

Test data. Use these verbatim and cite the source in a comment beside each.

Counted:
- Firefox: `Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0`
- Chrome: `Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36`
- Edge: the Chrome string + ` Edg/131.0.0.0`
- Android Chrome: `Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36`
- Samsung Internet: `Mozilla/5.0 (Linux; Android 14; SM-S928B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/27.0 Chrome/125.0.0.0 Mobile Safari/537.36`
- iPhone Safari: `Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1`
- Firefox on iOS: `Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) FxiOS/133.0 Mobile/15E148 Safari/605.1.15`

Not counted (the numbers are the rules each one fails):
- Mastodon's link-preview fetcher (`FetchLinkCardService`: `"#{Mastodon::Version.user_agent} Bot"`,
  with `user_agent` = `Mastodon/<v> (http.rb/<v>; +https://<domain>/)`; both reviewers confirmed it
  on `main`): `Mastodon/4.3.2 (http.rb/5.2.0; +https://mastodon.social/) Bot` (1)
- Bluesky Cardy B (bluesky-social/social-app#6521, "keep stable a long time"):
  `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Bluesky Cardyb/1.1; +mailto:support@bsky.app) Chrome/W.X.Y.Z Safari/537.36`
  (1, 3)
- Slack (`api.slack.com/robots`): `Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)` (1)
- Discord: `Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)` (2, 3)
- X: `Twitterbot/1.0` (1)
- Facebook: `facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)` (1)
- Telegram: `TelegramBot (like TwitterBot)` (1)
- WhatsApp: `WhatsApp/2.23.20.0` (1)
- LinkedIn: `LinkedInBot/1.0 (compatible; Mozilla/5.0; Apache-HttpClient +http://www.linkedin.com)` (1)
- Googlebot desktop: `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Googlebot/2.1; +http://www.google.com/bot.html) Chrome/131.0.6778.204 Safari/537.36` (1, 3)
- Googlebot Smartphone: `Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.204 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)`
  (3, through both `compatible;` and `bot`)
- bingbot: `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm) Chrome/131.0.0.0 Safari/537.36` (1, 3)
- BingPreview: `Mozilla/5.0 (Windows NT 6.1; WOW64) AppleWebKit/534+ (KHTML, like Gecko) BingPreview/1.0b` (3, `preview`)
- Applebot: `Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_5) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/13.1.1 Safari/605.1.15 (Applebot/0.1; +http://www.apple.com/go/applebot)` (3, `bot` only)
- The composite iMessage-preview string, as widely reported: `Mozilla/5.0 (Macintosh; Intel Mac OS X 10_11_1) AppleWebKit/601.2.4 (KHTML, like Gecko) Version/9.0.1 Safari/601.2.4 facebookexternalhit/1.1 Facebot Twitterbot/1.0` (3, `bot` only)
- Headless Chromium: `Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36` (3)
- PageSpeed: the Android Chrome string + ` Chrome-Lighthouse` (3)
- Tools: `curl/8.11.1`, `python-requests/2.32.3`, `k6/0.55.0 (https://k6.io/)` (1)
- No agent: `null`, `""`, `"   "`

**Before you rely on the strings**, check these against a current source (the project's docs or
code): Discord, Twitterbot, Telegram, WhatsApp, LinkedIn, Applebot, Googlebot (both), and
iMessage/Signal (what they send today, if anything). Mastodon, Slack and Cardy B were checked in
review. Write in the Item 1 commit which you checked and where.
- A current string that still fails the rules the expected way: update the row and go on.
- A current fetcher that the rules would **count** (for example, iMessage now sends a plain Safari
  string): don't add a token for it. It falls under the token-less limit above, so record it in the
  doc comment and the commit.
- A current real **browser** string that the rules would drop: stop and report.

**Off the request path.** On a counted request the middleware hands a
`PageViewHit(Guid PostId, string? VisitorIp, string? UserAgent, string? Referrer)` to the singleton
`PageViewQueue.TryEnqueue`. Every field is captured from the `HttpContext` at that moment: the IP
from `Connection.RemoteIpAddress`, the referrer as above, the UA as sent.
- **The channel.** `PageViewQueue` wraps `Channel.CreateBounded<PageViewHit>(new
  BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait })`
  and writes **only** with `TryWrite`. Never use `WriteAsync`: the response must not wait.
- **Drops.** `TryEnqueue` itself records `forwarded{outcome=dropped}` when `TryWrite` returns
  false, with no log line per drop.
- **Capacity.** `public const int Capacity = 1024`, with an `internal` constructor that takes a
  capacity for tests, and a comment: a burst of 1024 views while the API is slow, at one forward at
  a time.
- **Raw addresses.** They sit in memory only, for as long as a forward is pending, and are never
  logged. Say so in the doc comment.

`PageViewForwarder : BackgroundService` (logger `ILogger<PageViewForwarder>`) reads with
`ReadAllAsync(stoppingToken)` and sends each hit, one at a time, through the `"BlogApi"` named
client.
- **The request.** `POST /api/analytics/pageview` with `JsonContent.Create(new
  PageViewRequest(hit.PostId, hit.Referrer))`, and the `User-Agent` set with
  `TryAddWithoutValidation` as today.
- **The visitor headers.** Split `ApiImageProxy.ForwardVisitor` into an overload that takes
  `string? visitorIp`. The `HttpContext` overload calls it, and the forwarder uses it, so the header
  logic exists once.
- **Failure.** A non-2xx answer, or any exception except an `OperationCanceledException` with
  `stoppingToken` cancelled (a client timeout counts as a failure), records
  `forwarded{outcome=failed}`, and the loop goes on.
- **Logging, without a clock.** The **first** failure after a success, or after startup, logs one
  Warning, `[LoggerMessage]` `PageViewForwardFailed` (EventId named, carrying the post id plus the
  status code or `ex.GetType().Name`; never the IP, the UA, the referrer, headers or
  `ex.ToString()`). Later failures log nothing until a forward succeeds again. That success logs one
  Information `PageViewForwardRecovered` with the number of failures in between. So an API outage
  is two lines, not one per view.
- **Success** records `forwarded{outcome=sent}`.
- **Shutdown.** Hits still queued are lost (at most 1024 per pod stop; pod stops are deploys and
  node moves). Say so in the doc comment. There is no drain.

The forwarder uses no clock: the API stamps the view with its own `TimeProvider`. If anything you
add needs the time, inject `TimeProvider` (owner rule: tests never use the real clock; issue #133).
At one forward at a time, throughput is roughly the API's latency inverted (about 100 per second per
pod on the Pi nodes). Beyond that views drop and are counted. Accepted.

**Metrics** (`Telemetry/WebMetrics.cs`, same shape as the others, attribute values pinned):
- `croft.web.page_views.forwarded` (`{view}`), `outcome` = `sent` | `failed` | `dropped`;
- `croft.web.page_views.skipped` (`{view}`), `reason` = `staff` | `prefetch` | `user_agent`.

`skipped` is recorded only for requests that passed checks 1-3. The API's
`croft.page_views.recorded` is unchanged.

**Rolling deploy.** The API is untouched. The new Web posts to the same API endpoint with the same
`PageViewRequest`, so a new Web pod works with an old API pod and the reverse, with no
expand/contract step.
- **Lost views.** A page served by an old Web pod still boots `analytics.js`, which beacons once per
  boot or enhanced navigation. When that beacon lands on a new pod, which no longer has the
  endpoint, the view is lost.
- **Stale tabs.** A tab still holding an old page sends such a beacon only when it boots again (an
  enhanced navigation inside it). The new pod counts that navigation itself, so nothing is double
  counted. A stale client is safe: `static-glue.js` calls `window.blogAnalytics?.recordPageView`
  inside `boot()`'s try/catch.
- **Dead beacons.** Item 3 measures what a new pod answers to `POST /api/analytics/pageview` (the
  NotFound catch-all: a 400 or a 404 is expected).
  - **4xx and nothing logged at Warning or above:** no tombstone.
  - **Otherwise:** map `app.MapPost("/api/analytics/pageview", () =>
    Results.StatusCode(StatusCodes.Status410Gone))` with a comment ("old pages' beacons during a
    rollout; remove one release after 20a"), and keep its `SiteFilesService` reserved-path entry.
    Add the pending removal to the Item 4 doc changes.

  Either way, record the measurement in the Item 3 commit.

## Item 1: `ReaderAgent`, test first

`src/Croft.Web/Analytics/ReaderAgent.cs` and `PageViewOptions` (binding as in the design).

Tests in `tests/Croft.Web.Tests/Analytics/ReaderAgentTests.cs`, no container:
- one `[Theory]` row per string above, with the expected result;
- operator tokens: `"Cubot"` drops a Firefox-shaped UA that contains it, matching is
  case-insensitive (`"cubot"` drops `Cubot`), and the built-in tokens still apply when the operator
  list is empty or set;
- binding: `Croft:Web:PageViews:ExcludedAgentTokens:0 = "  Cubot "` and `:1 = "  "` bind to exactly
  `["Cubot"]`. Bind through the same code `Program.cs` uses, never a copy.

Break-it-once: drop the `bot` token. The Applebot and iMessage rows must fail. Googlebot Smartphone
still passes, through `compatible;`. Revert.

## Item 2: the count, outside the cache

The middleware, `PageViewHeader`, `PageViewQueue`, `PageViewForwarder`, the referrer rule, the
`Post.razor` header and comment, the registrations in `Program.cs` and the metrics, all as
designed above. The beacon stays for now. Both mechanisms reach the API, which dedupes them, so the
existing E2E suite must stay green after this item.

**API test first** (`tests/Croft.Api.Tests/PostsControllerTests.cs`):
`Get_BySlug_HidesDraftsFromAnonymousCallers`. Anonymous `GET /api/posts/{slug}` of a draft answers
404. Only the by-id case is pinned today (`Get_WithThePostId_StillHidesDraftsFromAnonymousCallers`,
`:612`). If it fails, stop and report: that is a separate bug.

**Web tests** in `tests/Croft.Web.Tests/Analytics/ServerPageViewTests.cs`. Set-up:
- **Factory.** The shape of `ForwardedHeadersOnceTests.CreateFactory` (its `RecordingHandler` is
  private, so reuse the shape only): `RemoteIpStartupFilter` peer `10.42.1.5`, `KnownNetworks`
  `10.42.0.0/16`, so `X-Forwarded-For` picks the client per request.
- **API stub.** `StubBlogApiHandler` seeded with a published post and a second "sentinel" post.
- **Capture.** A capturing `DelegatingHandler`. It **answers the page-view POST itself** (204, or
  what the test says) and records it (path, headers, body) in a `Channel`, so the stub's unlocked
  `Requests` list is touched only by the request path. It counts the `GET /api/posts/{slug}` reads
  under a lock.
- **Cache.** The output cache stays at its default (on, 1 minute) unless a test says otherwise.
- **Reader UA.** Every request that should count, and every non-agent negative, sends the Firefox
  string from Item 1, so it fails for the reason the row names and no other.
- **Logs.** Item 2 needs a capturing logger provider. The existing ones are private nested classes
  (`BackchannelLogoutEndpointTests`, `ApiOutageTests`, `CspReportTests`, `KeyRingEncryptionTests`,
  `WarmupContractTests`). Move `BackchannelLogoutEndpointTests.CapturingLoggerProvider` into
  `tests/Croft.Web.Tests/CapturingLoggerProvider.cs` as `internal`, and point
  `BackchannelLogoutEndpointTests` at it. That is a refactor with no assertion changes. Leave the
  others alone.
- **Staff cookies.** `AuthCookie.SignInAsync`, with the token entry's expiry a fixed
  `new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero)`, not `UtcNow`.

**Waiting.** Waits are on the channel, with `WaitAsync(TimeSpan.FromSeconds(10))`. A test that
expects **no** forward uses the sentinel:
1. send the request under test and read its body to the end;
2. GET the sentinel post as a counted reader from another client;
3. wait for the sentinel's forward;
4. assert that it is the **only** forward.

This works because the queue has one reader and is first in, first out, and under TestServer the
body ends only after the pipeline (and so the enqueue) has finished. Say so in a comment. No
sleeps, no "wait and see nothing".

The tests:
1. `AnAnonymousGetOfAPost_ForwardsOneView_WithItsIdReferrerVisitorKeyAndAgent`. One forward to
   `/api/analytics/pageview`, with:
   - body `postId` = the post's id and `referrer` = `https://mastodon.example/@a/1` (the request's
     `Referer`);
   - `X-Visitor-IP` = the `X-Forwarded-For` client and `X-Analytics-Key` = the ingest key;
   - `User-Agent` = the Firefox string.

   Also, two more forwards:
   - no `Referer` gives a `null` referrer;
   - `Referer: https://blog.test/search?q=secret#x` (the factory's `Blog:BaseUrl` origin) is
     forwarded as `https://blog.test/search`.
2. `ACachedPost_StillCountsForTheNextReader`. Client A, then client B, both GET the post.
   - The stub saw **one** `GET /api/posts/{slug}`.
   - B's response has an `Age` header (it was a hit).
   - Two forwards arrive, with A's and B's addresses and the same post id.
3. `TheSameReaderTwice_IsForwardedTwice_TheApiDedupes`. Two forwards with the same address. The
   once-per-reader-per-day rule is the API's, already pinned by
   `AnalyticsControllerTests.RecordPageView_SameIpSameDay_CountsOnce_NextDayTwice` and the 18e
   midnight tests. Name them in the comment and don't duplicate them. Item 3's E2E reload test
   checks both apps together.
4. `[Theory] NotCounted` (sentinel pattern), one row each:
   - `HEAD` of the post;
   - an unknown slug (404). This is also the draft case: the API answers an anonymous reader 404 for
     a draft (the new API test), and `RecordPageView_DraftPost_IsNotCounted` backs it. Say so in the
     row's comment; there is no separate draft row, it would be the same request;
   - a page at `/{slug}`, and the home page;
   - each prefetch header form: `Sec-Purpose: prefetch`, `Sec-Purpose: prefetch;prerender`,
     `Purpose: prefetch`, `X-Purpose: preview`, `X-Moz: prefetch`, `X-Moz: prerender`;
   - five not-counted UAs from Item 1: Mastodon, Cardy B, Googlebot Smartphone, curl, none;
   - an Admin cookie and an Editor cookie.

   Also assert `croft.web.page_views.skipped` for one staff, one prefetch and one agent row, plus
   one row that fails two checks (an Admin with the Googlebot UA), which must be recorded as
   `staff`. Use the `WebMetricsTests` listener, and put the class in its `CroftMetricsGroup`
   collection.
5. `AnEnhancedNavigationFetch_Counts`. A GET with `Accept: text/html; blazor-enhanced-nav=on` is
   forwarded.
6. `TheResponseDoesNotWaitForTheApi`. The capturing handler holds the page-view POST on a
   `TaskCompletionSource`. The post's GET completes with 200 while it is held (await the GET with a
   10 s `WaitAsync`, then release).
7. `ForwardFailures_LogOneWarningUntilASuccess`. The handler answers 500 twice, then 204, then 500,
   for four views.
   - The captured `PageViewForwardFailed` events (matched by event name) are exactly two: the first
     and the fourth. Assert on that event, not on the total number of Warnings: the resilience
     pipeline logs its own.
   - One `PageViewForwardRecovered` carries a failure count of 2.
   - The Warnings contain the post id and none of the visitor address, the UA or the referrer.
   - `forwarded{outcome=failed}` is 3 and `forwarded{outcome=sent}` is 1.
   - A thrown `HttpRequestException` instead of a 500 gives the same result.
8. `AFullQueue_DropsAndCounts`. A unit test on `PageViewQueue` with capacity 2 and no reader: the
   third `TryEnqueue` returns false and `forwarded{outcome=dropped}` is 1.

Break-it-once (run the class each time, record the results in the commit, revert each):
- **The header.** Remove the header line in `Post.razor`. Tests 1 and 2 must fail.
- **The position.** Move the `UseMiddleware<PageViewCountingMiddleware>()` line to just after
  `UseReadingPageCache` (inside the cache). Test 2 must fail (B is not forwarded) while test 1
  passes.
- **HEAD.** Move the registration to just after the W-101 block, where the method is already GET.
  The `HEAD` row must fail.
- **Prefetch.** Delete the prefetch check. The six prefetch rows must fail.
- **Referrer.** Delete the same-origin cut. Test 1's search-referrer assertion must fail.

## Item 3: remove the beacon, retire W-044, move every test that depended on it

One commit: the removal and every test that depended on the beacon, so the suites stay green.

**Code:**
- Delete `wwwroot/js/analytics.js`.
- `App.razor:77`: remove the script tag.
- `static-glue.js`: remove `recordPostView` (`:70-78`) and its call (`:43`).
- `Post.razor:45`: remove `data-post-id` (nothing else reads it).
- `Program.cs`: remove `MaxBeaconBytes`, the endpoint (`:597-676`), `ReadAtMostAsync` (`:1071`, used
  only there) and the CSP comment at `:274-276`. Keep the sentence about no contributor only if it
  still says something true.
- The rollout measurement and the 410 tombstone decision from "Rolling deploy".
- `SiteFilesService.cs:36`: remove `/api/analytics/pageview`, unless the tombstone is mapped. The
  `/api/` prefix stays reserved (`ReservedPrefixes`), and `SiteFilesServiceTests.cs:186`
  (`/api/anything`) must still pass.

**`docs/workarounds.md`:**
- Remove the `### W-044` entry and its markers.
- Add a line under "Retired" (plain line, ID never reused): the page-view beacon was removed in
  brief 20a (issue #130), views are counted on the server, and nothing parses a `text/plain` body
  any more.
- Add one sentence to W-101's "Our code": `PageViewCountingMiddleware` sits outside
  `HeadRequestMiddleware` so it sees the real method.

`WorkaroundRegisterTests` must pass.

**E2E support** (in `tests/Croft.Web.E2E`):
- **`ReaderAgents.Firefox`.** A `public const string` holding the Firefox string from Item 1, in
  `tests/Croft.Web.E2E/ReaderAgents.cs`.
- **`WebTest` contexts.** `WebTest` overrides `ContextOptions()` to set `UserAgent =
  ReaderAgents.Firefox`, so `Page` (anonymous or signed in) is a reader the way a real browser is.
  Playwright's headless Chromium sends `HeadlessChrome` otherwise, which is (rightly) not counted.
  Add `protected Task<IBrowserContext> NewReaderContextAsync()` (the same options, for
  `Browser.NewContextAsync()` sites). If `WebTest` already sets context options, merge into them.
  A comment says why.
- **`Poll.UntilAsync`.** `HaTests` derives from `PageTest`, not `WebTest` (`HaTests.cs:34`). So move
  `HaTests.PollUntilAsync` (`:468-480`) into a new `internal static class Poll` in
  `tests/Croft.Web.E2E/Poll.cs` as `UntilAsync`, and make `HaTests` call it. Don't keep a copy. New
  callers use a 1 s interval and a 15 s timeout.
- **`AssertTotalViewsEventuallyAsync(Guid postId, int expected)`**, in `WebTest`. It polls with
  `Poll.UntilAsync`: each round does `GotoAsync` to `/admin/posts/{id}/analytics` as the signed-in
  admin and reads `.analytics__total`. It finally asserts `Total views: {expected}`.
- **Negative cases use the sentinel.** After the visit under test, the same reader context opens a
  second, freshly created post. The test waits until that post shows 1, then asserts the first
  post's count. The queue is first in, first out, so the earlier visit has been decided by then.
  The sentinel navigation starts only after the visit under test has finished loading. Say so in a
  comment.

**Every beacon-dependent test site.** Rule 5: the beacon's own assertions (a POST seen, answered
204, its body) go with the beacon. Every outcome assertion (view counts, rendering, CSP, navigation)
is kept with its expected value. Name each line below in the commit message.

| Site | Change |
|---|---|
| `tests/Croft.Web.E2E/AnalyticsViewCountTests.cs` (whole file) | **Replaced** by `ServerPageViewE2ETests.cs` (`: WebTest`) tests 1, 2 and 4 below. The 204 beacon assertions are deleted with the beacon. The `Total views` expectations (1, 1, 0) are kept |
| `tests/Croft.Web.E2E/StaticBeaconTests.cs` (whole file) | **Deleted**, mapped per test: `FullLoadOfAPost_SendsExactlyOneBeacon` → E2E test 1. `EnhancedNavigationToAnotherPost_…` → E2E test 3. `PagesThatAreNotPosts_SendNoBeacon_OnAFullLoad` and `EnhancedNavigationToPagesThatAreNotPosts_SendsNoBeacon` → Item 2 test 4's page and home rows (the server can't count a page: no header), so no E2E replacement. `TheApisViewCount_RisesByExactlyTheViews` → E2E tests 1 and 3 |
| `tests/Croft.Web.E2E/PostPageTests.cs:146-161` `PostPage_AnonymousVisit_IncrementsViewCountByOne` | **Deleted**, a duplicate of E2E test 1 (same visit, same `Total views: 1`) |
| `tests/Croft.Web.E2E/PostPageTests.cs:177-219` `PostPage_RelatedLinkClick_ShowsNewPostAndCountsItsView` | **Kept**. Delete the beacon wait and the `204`/`PostData` assertions (`:196-197`, `:211-215`). Replace the final `AssertTotalViewsAsync(relPostId, 1)` with `AssertTotalViewsEventuallyAsync(relPostId, 1)`. Its `Page` is a reader through `WebTest` |
| `tests/Croft.Web.E2E/PostPageTests.cs:377-393` `VisitPostCountingBeaconsAsync` | **Deleted** (no callers left) |
| `tests/Croft.Web.E2E/AdminTests.cs:282-300` `PostAnalyticsPage_ShowsTotalViews_AndTheChartData` | **Kept**. The visit uses `NewReaderContextAsync()` and a plain `GotoAsync`. `Total views: 1` becomes `AssertTotalViewsEventuallyAsync(postId, 1)`, then the chart-line assertions run as today |
| `tests/Croft.Web.E2E/AdminTests.cs:700-716` `VisitPostCountingBeaconsAsync` | **Deleted** (no callers left) |
| `tests/Croft.Web.E2E/LargeDataTests.cs:109-124` `PostPage_BecomesInteractiveWithinTwoSeconds` | **Kept** (opt-in `LargeData`). Delete `viewRecorded` and its 204 assertion. The "content rendered" signal is the `.post-hero__title` text check already in the window (`:121`) plus `WaitForInteractiveAsync`. Fix the comment at `:20` and `:111-113`. It runs only in its own suite. Run it once by hand if the large-data stack is available, otherwise say in the report that it was not run |
| `tests/Croft.Web.E2E/CspPublicPagesTests.cs:93-124` `EnhancedNavigation_BetweenReadingPages_SendsTheBeacon_ZeroViolations` | **Kept**, renamed `EnhancedNavigation_BetweenReadingPages_ZeroViolations`. Delete the beacon wait and `beaconResponse.Ok` (`:106-112`). Keep the `hljs` and zero-violation assertions. Rename the step to "enhanced navigation to a post". Fix the class comment at `:10` |
| `tests/Croft.Web.E2E/CspTests.cs:390-399` (chart step) | **Kept**. The visit uses `NewReaderContextAsync()`. `await beacon` becomes `AssertTotalViewsEventuallyAsync(_bannerId, n)`, where n is the count read before the visit + 1 (read it first: other steps may have viewed that post). The step then measures the chart page as today |
| `tests/Croft.Web.Tests/AnalyticsProxyForwardingTests.cs` (whole file) | **Deleted**. Forwarding (address, key, body, UA) → Item 2 test 1. Staff → Item 2 test 4 |
| `tests/Croft.Web.Tests/PageViewBeaconLimitTests.cs` (whole file) | **Deleted**. The 4 KiB body cap belongs to the removed endpoint, and no body is read any more |
| `tests/Croft.Web.Tests/Components/PostPageLoadTests.cs:51-54` (`data-post-id`) | **Deleted**. The attribute is removed, and the post id now travels in the header (Item 2 tests 1-2) |
| `tests/Croft.Web.Tests/ForwardedHeadersOnceTests.cs:32-41`, `:112-121` | **Input change**: probe with `GET /api/media/{guid}`, which goes through the same `ForwardVisitor`. The address assertions stay. The expected status becomes what the media proxy answers through the stub (state it) |
| `tests/Croft.Web.Tests/ClientRequestLimitTests.cs:301-302` | **Input change**: `POST /csp-report` with `Content-Type: application/csp-report` on the raw request. Without it `CspReportEndpoint.cs:28-34` answers 415 before reading the body. The 408 assertion stays |
| `tests/Croft.Web.Tests/Warmup/WebWarmupPlanTests.cs:69-77` `WarmupRequests_AreNeverCountedAsPageViews` | **Kept and made sound.** Forwards are asynchronous now, so after the warm-up GET the sentinel post as a reader (Firefox UA) and wait for its forward, then assert that the sentinel's is the only `analytics` request. The `because` text becomes "warm-up requests send no browser user agent". The assertion itself is unchanged |
| `tests/Croft.Api.Tests/*` posting to `/api/analytics/pageview` | **Unchanged**: the API endpoint stays |

**E2E tests** in `tests/Croft.Web.E2E/ServerPageViewE2ETests.cs` (`: WebTest`), each creating its own
posts:
1. `AnAnonymousReader_IsCountedOnce`: a reader context loads the post, and
   `AssertTotalViewsEventuallyAsync(post, 1)`.
2. `AReload_DoesNotCountAgain`: load, reload, sentinel, and the post shows 1 (the API's
   same-reader-same-day dedupe, end to end; a reload across midnight UTC is covered by the 18e
   grace).
3. `EnhancedNavigation_CountsThePostNavigatedTo`: from the home page, click through to the post.
   Assert it was enhanced, as `CspPublicPagesTests` does with a window marker. The post shows 1.
4. `Staff_AreNotCounted`: the signed-in admin (`Page`, a reader UA through `WebTest`) opens the
   post. An anonymous reader context opens the sentinel, so the sentinel itself counts. The post
   shows 0.
5. `ABot_IsNotCounted`: a context with the Googlebot Smartphone UA opens the post, a reader context
   opens the sentinel, and the post shows 0.

And in `tests/Croft.Web.E2E/ServerPageViewOutputCacheTests.cs` (`: StaticReadingTest`,
`[Category("OutputCache")]`, with the same `[SetUp]` skip as `OutputCacheTests.cs:19-26`):
6. `ACachedPost_IsCounted`: warm the entry with a plain `HttpClient` GET (no UA, so not counted).
   Then a reader context loads the post. Assert that the main document response has an `Age`
   header (it was a hit) and the post shows 1.

Break-it-once (one run of the affected classes each, recorded in the commit, reverted):
- Comment out the `UseMiddleware<PageViewCountingMiddleware>()` line. Tests 1, 3 and 6 must fail.
- Drop the staff check. Test 4 must fail.
- Make `ReaderAgent.IsReader` return true. Test 5 must fail.

**Evidence grep.** It must come back empty, apart from the API's endpoint, its tests and the
historical `docs/briefs/` and `docs/reviews/`:

```
grep -rnI "analytics\.js\|recordPageView\|blogAnalytics\|sendBeacon\|VisitPostCountingBeacons\|W-044\|analytics/pageview\|beacon" \
  src/Croft.Web tests/Croft.Web.Tests tests/Croft.Web.E2E docs/workarounds.md
```

`/_blazor/disconnect` "beacon" mentions in `CircuitCountingHandler.cs`,
`CircuitAdmissionMiddleware.cs`, `CircuitAdmissionTests.cs` and `docs/workarounds.md:66` are
Blazor's own beacon, not ours. List them in the commit as expected hits; any other hit is a miss.

## Item 4: say what is counted

**Stale wording.** Each of these becomes server-side counting:
- `README.md:556-557`: "with every page view it forwards".
- `k8s/secrets.example.md:40-41`: the same.
- `k8s/README.md:396`: warm-up requests send no browser user agent, so they are never counted.
- `AGENTS.md:335`: drop "the page-view beacon" from the reading pages' scripts.
- `src/Croft.Web/Services/ApiImageProxy.cs:31`: "the pairing the page-view forward uses".
- `src/Croft.Web/Components/Pages/Editor/DraftReviewPage.razor:168`: drop the beacon comparison.
- `loadtest/record-assets.py:2-3`: post GETs replayed by k6 are not counted, because k6's UA is not
  a browser's.
- `dev/screenshot-gate/README.md:19-20` and `dev/screenshot-gate/capture/CaptureTests.cs:15`:
  "regardless of view counting".
- The comment- and description-only edits in `src/Croft.Api`, the only API edits allowed:
  `Telemetry/ApiMetrics.cs:18` ("Page views, by deduplication outcome."),
  `Services/AnalyticsService.cs:46` and `Program.cs:174`.

**"Page views" paragraph.** Add a short one to `README.md` "What the app needs":
- counted on the server when a post page is served (also from the cache), with no script and no
  cookie;
- not counted: browser-shaped UAs only (minus the deny tokens), so no bots or link previews; no
  prefetches; no signed-in staff;
- extra tokens through `Croft__Web__PageViews__ExcludedAgentTokens__0`;
- once per reader per post per UTC day (with the midnight grace);
- the two Web metrics;
- per-reader counting needs the ingress to pass the real client address (layer-4 balancer with
  PROXY protocol, see `k8s/README.md` "Client addresses").

If the 410 tombstone was mapped in Item 3, add its pending removal here and in the AGENTS.md
"Pending contracts" style: one line naming the release after which it goes.

**Privacy text.** Edit the existing suggested privacy text (`README.md:614-624`). Its last sentence,
"Nothing is stored about readers who only read.", is false next to page views. Scope it to the
replies feature ("For the replies, nothing is stored about readers who only read.") and name that
change in the commit. Then add a second quoted block **"Page views."**, framed "not legal advice"
the same way:
- when you open a post on this site, including moving to it from another page of the site, the
  server counts the view. No cookie and no script are used, and prefetches made by your browser are
  not counted;
- it stores a keyed hash of your IP address. The address itself is not stored in readable form, and
  the hash changes every day: on one day the same pseudonym appears for every post you view, but
  rows can't be linked across days by the hash;
- it also stores your browser's user-agent string, the page that linked here if your browser sends
  it (for a page of this site, only its path), and the time;
- these rows are used only for per-post view counts, never shared, and deleted after 90 days. The
  per-post totals are kept;
- the legal basis is our legitimate interest in knowing which articles are read (Art. 6(1)(f)
  GDPR). You can object (Art. 21 GDPR) through the contact address in the Impressum;
- the site does not act on Do Not Track or Global Privacy Control: it neither sells nor shares
  data, and the count is first-party and per post;
- since the count needs no script, it also covers readers who block scripts or trackers.

## Finally

Run the API, Web and E2E suites (`dev/run-e2e.sh`, all three passes) once after the last change,
and put the summary lines in your report. Then `requesting-code-review`. Report to the controller
with your commit shas. For after the deploy, add this to your report for the controller: run
smoke-test step 8 (`docs/runbooks/smoke-test.md:33`), which checks that an anonymous view is
counted in production behind the real ingress.

## Out of scope

- Any behaviour change in `src/Croft.Api` (the endpoint, dedupe, hash, columns, retention).
- Renaming paths or scripts to get past blockers (owner decision).
- Honouring DNT or `Sec-GPC` (owner decision 2026-12-04).
- Counting static pages, the home page or list pages.
- Speculation Rules (a later brief; it must revisit prerender counting).
- Bot detection beyond the user agent (IP reputation, rate patterns, JavaScript challenges), and
  matching product tokens outside the parenthesised comment.
- Draining the queue on shutdown.
- Backfilling the views lost since 2026-11-14.

## Amendment history

Record only; the body above is authoritative.

**Round 2 (2026-12-04), from GLM r1 and MiMo r1.** Each finding was checked against `eba15cd`.

- **Delivery** (MiMo C2, GLM I10). **Accepted** (controller ruling): commit locally only, no push or
  PR.
- **Beacon-dependent sites** (MiMo C1, GLM I5). **Accepted**: the full site table in Item 3, from a
  wider grep that also found `WebWarmupPlanTests:69-77` and the `/_blazor/disconnect` false
  positives. The evidence grep now covers `analytics/pageview`, `beacon`, `sendBeacon` and
  `VisitPostCountingBeacons`. Removal and test moves are one item, so each commit is green.
- **HEAD break-it-once** (MiMo I1, GLM I1). **Accepted**: W-101 restores HEAD in its `finally`. The
  break now moves the registration after W-101.
- **`PollUntilAsync` placement** (MiMo I2, GLM I6). **Accepted**: `HaTests : PageTest`. It is now
  an `internal static class Poll`.
- **`/csp-report` probe** (MiMo I3, GLM I7). **Accepted**: `CspReportEndpoint.cs:28-34` answers
  415 without the content type.
- **E2E reload test straddling 00:30 UTC** (MiMo I4). **Rejected**: dedupe is per calendar day. Two
  loads at 00:29:59 and 00:30:01 are the same day, so the second is a duplicate. Only a straddle of
  00:00 matters, and the 18e grace covers it (`AcrossMidnight_AReloadCountsOnce`). GLM r1 reached
  the same conclusion.
- **Privacy text** (MiMo I5, GLM I8). **Accepted**:
  - scope the "Nothing is stored…" sentence (verified at `README.md:623-624`);
  - same-day pseudonym, "not stored in readable form", Art. 21, totals kept;
  - enhanced navigation and prefetch wording, the DNT/GPC statement, the broader population.
- **`bot` break-it-once** (GLM I2). **Accepted**: Googlebot Smartphone also carries `compatible;`.
  The expected failing rows are now Applebot and iMessage.
- **Staff E2E with a HeadlessChrome UA** (GLM I3). **Accepted**: `WebTest` contexts use the reader
  UA, so the staff check is the one that excludes the admin.
- **Vacuous negative rows** (GLM I4). **Accepted**: every non-agent row sends the reader UA. The
  draft row is folded into the 404 row, and a new API test pins draft-by-slug → 404 (GLM checked
  that none existed).
- **iMessage and Signal** (GLM I9). **Accepted**: a wider verify list, an explicit token-less
  fetcher limit, and Telegram, WhatsApp, LinkedIn, Samsung, FxiOS, BingPreview and k6 rows.
- **Dead beacons during rollout** (GLM I11). **Accepted**: decided now (4xx with no Warning, else a
  410 tombstone for one release). The stale-tab wording is corrected.
- **Minor, accepted** (MiMo M1-M8, GLM minors):
  - the header snapshot timing and the `[StreamRendering]` comment; the precedent wording;
  - test 7 scoped to its event;
  - the shared capturing logger extracted from `BackchannelLogoutEndpointTests`;
  - a single `IsReader` signature with options binding and its test, `OrdinalIgnoreCase`;
  - documenting IE11, Opera Mini, Pale Moon, Lynx and Fossibot;
  - all prefetch headers as "contains", plus `X-Moz: prerender`;
  - the L7 balancer note;
  - E2E test 6's class and skip;
  - the null-address note;
  - `skipped` precedence (staff, prefetch, user_agent);
  - the same-origin referrer cut to its path (a tightening);
  - Warning logging on transition, not per failure;
  - the raw-address-in-memory note;
  - the fixed far-future cookie expiry;
  - the stub's list kept off the background thread;
  - the per-item cadence;
  - the 1 s poll;
  - break-it-onces for prefetch, referrer and E2E test 5;
  - the stale-comment list (AGENTS.md, secrets.example, ApiImageProxy, DraftReviewPage,
    WebWarmupPlanTests, loadtest, screenshot gate, the three API comments);
  - the `release/11.0` citation;
  - the endpoint end line (`:676`);
  - the smoke-test step after the deploy.
- **Product-token matching outside parentheses** (GLM minor). **Rejected**: no listed string changes
  its verdict, and rule 1 already rejects every in-comment `AppleWebKit/` case seen (Cardy B,
  Googlebot desktop, bingbot). It adds parsing for no measured gain.
- **Draining the queue on shutdown** (GLM minor). **Rejected**: a drain must outlive
  `stoppingToken` and couples to the host's shutdown timeout. The loss (at most 1024 views per pod
  stop) is documented.
- **Exact test names and paragraph length are over-specified** (GLM G). **Rejected for names**: they
  make the rule-5 mapping and review traceable. The "five lines" cap is dropped.
- **DNT and GPC** (both). Decided by the owner (2026-12-04): **not honoured**. The privacy text says
  so.
