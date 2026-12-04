# Brief 20a: page views are counted on the server when a post page is served (issue #130)

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named. No pushes
except your branch `brief/20a` to `origin` and ONE draft PR. Every suite goes through
`dev/with-suite-lock.sh`. This brief changes `src/Croft.Web` and what the browser loads, so the E2E
suite runs at the end (`dev/run-e2e.sh`, all three passes, default instances unless the controller
gives you others).

This brief adds **no migration** and changes **nothing in `src/Croft.Api`** (the API endpoint stays
exactly as it is; see "Rolling deploy" below). CSP impact: none. The policy is unchanged. Every
document loads one script fewer (`js/analytics.js`), and `connect-src 'self'` stays because
enhanced navigation still fetches pages.

## What is wrong now

`PageViews` has had no new rows since 2026-11-14 (issue #130). The pipeline works when a browser
sends the beacon (checked by hand on 2026-11-21). The cause was confirmed on 2026-12-04: EasyPrivacy
(on by default in uBlock Origin, AdGuard and Brave Shields) has the generic rule
`/analytics/pageview` (line 328 of `https://easylist.to/easylist/easyprivacy.txt`). That rule
matches the beacon, so readers with a content blocker send nothing. Croft's readers come from
Mastodon, Bluesky and #infosec, and most of them run a blocker.

How a view is counted today:

1. `Post.razor:45` renders `data-post-id="@_post.Id"` on `.post-layout`.
2. `wwwroot/js/static-glue.js:43` calls `recordPostView()` (`:70-78`) on every boot (the first load
   or an enhanced navigation). It reads `data-post-id` and calls
   `window.blogAnalytics.recordPageView`.
3. `wwwroot/js/analytics.js` (loaded on **every** document, `App.razor:77`) posts
   `{postId, referrer: document.referrer}` with `navigator.sendBeacon` as `text/plain`. That is the
   reason for W-044 (`docs/workarounds.md:397`).
4. The Web endpoint `POST /api/analytics/pageview` (`Program.cs:595-679`):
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
   `10.42.0.0/16` (`k8s/configmap.yaml:73`), Traefik's pod network (HAProxy → Traefik → Web, see
   `k8s/README.md` "Client addresses"). After that middleware, `Connection.RemoteIpAddress` is the
   reader.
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
8. `HeadRequestMiddleware` (W-101, `Program.cs:527-529`) turns a `HEAD` into a `GET` for the rest
   of the pipeline. A check placed after it can't tell the two apart.
9. The warm-up (`WebWarmupPlan.cs:26`) GETs a post over loopback with a plain `HttpClient`, which
   sends **no `User-Agent`**. `k8s/README.md:396` says warm-up requests are never counted "(only the
   browser's beacon counts)".

## The design (owner decision 2026-12-04: count on the server, no JavaScript; never rename to get past blockers)

**Where.** A new middleware, `Croft.Web.Analytics.PageViewCountingMiddleware`, registered with
`app.UseMiddleware<PageViewCountingMiddleware>()` **directly before the W-101 block**
(`Program.cs:527`). That puts it after the exception handler and outside `HeadRequestMiddleware`,
so it sees the real method. It is also outside the output cache, so cache hits pass through it. It
calls `await next(context)` and decides **afterwards**. By then routing, authentication and the
page (or the cache) have run, and `context.User` and the status code are final. It never throws
into the pipeline. An exception from `next` propagates untouched and nothing is counted.

**How it knows the post, also on a cache hit.** `Post.razor` sets the response header
`Croft-Post-Id: <post id, "D" format>`, through `[CascadingParameter] HttpContext?` (the precedent is
`MastodonReply.razor:43,77`). It sets the header only after the null/`PostKind.Page` check
(`Post.razor:82-95`), so a 404 never carries it. The output cache stores and replays response headers:
- `OutputCacheEntry.CopyHeadersFrom` keeps every header except `Request-Id`, `Content-Length` and
  `Age` (`OutputCacheEntryFormatter.IgnoredHeaders`, aspnetcore `main` at 4ab0162);
- `OutputCacheMiddleware.TryServeCachedResponseAsync` replays them with `CopyHeadersTo`.

So a hit carries the same header. The header is left on the response. It is not secret: the post id
is public, and the API returns it on `GET /api/posts/{slug}`. Put the name in one constant,
`PageViewHeader.Name`, used by the page and the middleware. W-098 shows that the cache's serializer
rewrites *known* header values. A GUID is not one of them, and the cache-hit test below pins that.
Don't use the route slug instead: that would need an API contract change (see "Rolling deploy").

**Counted** only when all of these hold:

| Check | Rule |
|---|---|
| Method | the original request method is `GET` (read it on entry, before `next`) |
| Status | `context.Response.StatusCode == 200` after `next` |
| Post | the `Croft-Post-Id` response header parses as a `Guid` |
| Staff | the user is not signed in as Admin or Editor (today's baseline, `Program.cs:603-610`). A signed-in user with no role counts, as today |
| Prefetch | none of these: `Sec-Purpose` containing `prefetch` (covers `prefetch;prerender`), `Purpose: prefetch`, `X-Purpose: preview`, `X-Moz: prefetch` (all compared case-insensitively) |
| Agent | `ReaderAgent.IsReader(userAgent)` (below) |

- **304s are not counted.** Reading pages send no `ETag` or `Last-Modified`, so browsers never
  revalidate them. Confirm this with `curl -sI` against a post on the E2E stack and paste the headers
  into the Item 2 commit. If either header is there, stop and report.
- **Enhanced navigation counts.** Blazor's fetch between reading pages (`Accept: text/html;
  blazor-enhanced-nav=on`) is a real view, and the beacon counted it too. Its `Referer` is the
  previous Croft page, where the beacon sent the stale `document.referrer`. That is more accurate,
  and it is the same kind of data.
- **Prerender undercounts.** A prerendered page that the reader later opens is not counted. Croft
  emits no Speculation Rules (no `speculationrules` in `src/`), so this happens only for browser-initiated
  prerenders. The brief that adopts Speculation Rules must revisit this. Say so in a comment.
- **DNT and `Sec-GPC` are not honoured.** The data stored is exactly what the beacon stored, and the
  beacon never honoured them either. What is kept:
  - the day-salted HMAC of the address (never the address; rows can't be linked across days);
  - the UA, the referrer and the time;
  - first-party only, never shared or sold, deleted after `Croft:Analytics:RetentionDays` (90).

  GPC is a do-not-sell/share signal and none of that happens. DNT has no defined meaning.

**`ReaderAgent.IsReader(string? userAgent)`**, an allow-list of browser-shaped agents minus a short
deny list. A pure allow-list can't work here: Googlebot Smartphone, Applebot and iMessage's preview
copy a real Chrome or Safari string and append their own token. A UA counts when:
1. it starts with `Mozilla/5.0 (` (ordinal), **and**
2. it contains `AppleWebKit/` or `Gecko/` (ordinal; Chrome, Edge and Safari have the first, Firefox
   the second), **and**
3. it contains none of these, case-insensitively: `bot`, `crawl`, `spider`, `compatible;`,
   `headless`, `lighthouse`, or any operator token from `Croft:Web:PageViews:ExcludedAgentTokens`
   (a string array, empty by default). The operator's tokens add to the built-in ones and never
   replace them.

A null, empty or whitespace UA is not a reader, which covers the warm-up. Known cost: a phone whose
model name contains "bot" (Cubot) is not counted. Put that in the doc comment.

Test data. Use these verbatim and cite the source in a comment beside each.

Counted:
- Firefox: `Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0`
- Chrome: `Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36`
- Edge: the Chrome string + ` Edg/131.0.0.0`
- Android Chrome: `Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36`
- iPhone Safari: `Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1`

Not counted (each fails a numbered rule above):
- Mastodon's link-preview fetcher (`FetchLinkCardService`: `"#{Mastodon::Version.user_agent} Bot"`,
  with `user_agent` = `Mastodon/<v> (http.rb/<v>; +https://<domain>/)`):
  `Mastodon/4.3.2 (http.rb/5.2.0; +https://mastodon.social/) Bot` (1)
- Bluesky Cardy B (bluesky-social/social-app#6521, "keep stable a long time"):
  `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Bluesky Cardyb/1.1; +mailto:support@bsky.app) Chrome/W.X.Y.Z Safari/537.36`
  (1, 3)
- Slack: `Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)` (1)
- Discord: `Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)` (2, 3)
- X: `Twitterbot/1.0` (1)
- Facebook: `facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)` (1)
- Googlebot desktop: `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Googlebot/2.1; +http://www.google.com/bot.html) Chrome/131.0.6778.204 Safari/537.36` (1, 3)
- Googlebot Smartphone: `Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.204 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)` (3)
- bingbot: `Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm) Chrome/131.0.0.0 Safari/537.36` (1, 3)
- Applebot: `Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_5) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/13.1.1 Safari/605.1.15 (Applebot/0.1; +http://www.apple.com/go/applebot)` (3)
- iMessage preview: `Mozilla/5.0 (Macintosh; Intel Mac OS X 10_11_1) AppleWebKit/601.2.4 (KHTML, like Gecko) Version/9.0.1 Safari/601.2.4 facebookexternalhit/1.1 Facebot Twitterbot/1.0` (3)
- Headless Chromium: `Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36` (3)
- PageSpeed: the Android Chrome string + ` Chrome-Lighthouse` (3)
- Tools: `curl/8.11.1`, `python-requests/2.32.3` (1)
- No agent: `null`, `""`, `"   "`

Before you rely on the Mastodon, Slack, Discord and Twitterbot strings, check them against a
current source (the projects' docs or code). Write in the Item 1 commit which you checked and
where. If a real string fails the rule the other way (a fetcher counted, or a browser dropped),
stop and report. Don't bend the rule silently.

**Off the request path.** On a counted request the middleware writes a
`PageViewHit(Guid PostId, string? VisitorIp, string? UserAgent, string? Referrer)` into a singleton
`PageViewQueue`. Every field is captured from the `HttpContext` at that moment: the IP from
`Connection.RemoteIpAddress`, the referrer from the `Referer` header (null when absent), the UA as
sent.
- The queue: `Channel.CreateBounded<PageViewHit>(new BoundedChannelOptions(1024) { SingleReader =
  true, FullMode = BoundedChannelFullMode.Wait })`, written **only** with `TryWrite`. Never use
  `WriteAsync`: the response must not wait.
- `TryWrite` returning false means the view is dropped, counted as `dropped`, with no log line per
  drop (an outage already shows up as forward failures).
- Capacity is a `const int Capacity = 1024`, with a comment: a burst of 1024 views while the API is
  slow, at one forward at a time.

A `PageViewForwarder : BackgroundService` reads the channel with `ReadAllAsync(stoppingToken)` and
sends each hit, one at a time, through the `"BlogApi"` named client:
- the request is `POST /api/analytics/pageview` with `JsonContent.Create(new PageViewRequest(hit.PostId, hit.Referrer))`
  and the `User-Agent` set with `TryAddWithoutValidation` as today;
- split `ApiImageProxy.ForwardVisitor` into an overload that takes `string? visitorIp`. The
  `HttpContext` one calls it, and the forwarder uses it (no copy of the header logic);
- a non-2xx answer or an exception (not cancellation by `stoppingToken`) counts as `failed`, logs
  one **Warning** through a `[LoggerMessage]` method `PageViewForwardFailed` (the post id plus the
  status code or the exception type name; **never** the IP, UA or referrer), and the loop goes on;
- success counts as `sent`;
- on shutdown, hits still in the queue are lost (at most 1024 views per pod stop). Say so in the doc
  comment.

The forwarder uses no clock. The API stamps the view with its own `TimeProvider`. If anything you
add needs the time, inject `TimeProvider` (owner rule: tests never use the real clock; issue #133).

**Metrics** (`Telemetry/WebMetrics.cs`, same shape as the others, attribute values pinned):
- `croft.web.page_views.forwarded` (`{view}`), `outcome` = `sent` | `failed` | `dropped`;
- `croft.web.page_views.skipped` (`{view}`), `reason` = `staff` | `user_agent` | `prefetch`.

Record `skipped` only for requests that passed the method, status and post checks, so it counts
real post views that were left out (bots seen, not every image request). The API's
`croft.page_views.recorded` is unchanged.

**Rolling deploy.** The API is untouched. The new Web posts to the same API endpoint with the same
`PageViewRequest`, so a new Web pod works with an old API pod and the reverse, with no
expand/contract step.
- **Lost views.** A page served by an old Web pod sends its beacon to the Web host. When that lands
  on a new pod, which no longer has the endpoint, the view is lost. This lasts only for the rollout
  minutes, and tabs left open keep sending dead beacons.
- **No double counts.** A new pod counts the page it serves, and no beacon reaches a pod that still
  has the endpoint unless an old pod served the page (which didn't count it). Same-IP same-day dedupe
  in the API covers any overlap.

Record in the Item 3 commit what a new pod answers to `POST /api/analytics/pageview`, and that it
logs nothing at Warning or above. If it logs a Warning or Error, stop and report.

## Item 1: `ReaderAgent`, test first

`src/Croft.Web/Analytics/ReaderAgent.cs`. It is a static `IsReader(string? userAgent,
IReadOnlyList<string> extraTokens)` plus a small options record read from
`Croft:Web:PageViews:ExcludedAgentTokens`, bound once at startup (blank entries ignored).

Tests in `tests/Croft.Web.Tests/Analytics/ReaderAgentTests.cs`, no container:
- one `[Theory]` row per string above, with the expected result;
- an operator token (`"Cubot"`) drops a Firefox-shaped UA that contains it, and the built-in tokens
  still apply when the operator list is empty or set.

Break-it-once: drop rule 3's `bot` token. The Googlebot Smartphone, Applebot and iMessage rows must
fail. Revert.

## Item 2: the count, outside the cache

The middleware, `PageViewHeader`, `PageViewQueue`, `PageViewForwarder`, the `Post.razor` header,
the registrations in `Program.cs` and the metrics, all as designed above.

Tests in `tests/Croft.Web.Tests/Analytics/ServerPageViewTests.cs`:
- the factory shape is `ForwardedHeadersOnceTests.CreateFactory`: `RemoteIpStartupFilter` peer
  `10.42.1.5`, `KnownNetworks` `10.42.0.0/16`, so `X-Forwarded-For` picks the client per request;
- `StubBlogApiHandler` is seeded with a published post and a second "sentinel" post;
- a capturing `DelegatingHandler` records each forwarded page view (path, headers, body) in a
  `Channel`, and counts the `GET /api/posts/{slug}` reads;
- the output cache is at its default (on, 1 minute) unless a test says otherwise.

**Waiting.** Waits are on the channel, with `WaitAsync(TimeSpan.FromSeconds(10))`. A test that
expects **no** forward uses the sentinel: after the request under test (body read to the end), GET
the sentinel post with a counted UA from another client, wait for its forward, then assert that it
is the **only** one. The queue has one reader and is first in, first out, and the decision is made
before the response completes, so anything the first request queued would have arrived first. No
sleeps, no "wait and see nothing".

1. `AnAnonymousGetOfAPost_ForwardsOneView_WithItsIdReferrerVisitorKeyAndAgent`: one forward to
   `/api/analytics/pageview`, with:
   - body `postId` = the post's id and `referrer` = the request's `Referer`
     (`https://mastodon.example/@a/1`);
   - `X-Visitor-IP` = the `X-Forwarded-For` client and `X-Analytics-Key` = the ingest key;
   - `User-Agent` = the Firefox string.

   Also: no `Referer` gives a `null` referrer.
2. `ACachedPost_StillCountsForTheNextReader`: client A, then client B, both GET the post.
   - The stub saw **one** `GET /api/posts/{slug}`.
   - B's response has an `Age` header (it was a hit).
   - Two forwards arrive, with A's and B's addresses and the same post id.

   Break-it-once: move the `UseMiddleware<PageViewCountingMiddleware>()` line to just after
   `UseReadingPageCache` (inside the cache). This test must fail (B is not forwarded) while test 1
   passes. Revert.
3. `TheSameReaderTwice_IsForwardedTwice_TheApiDedupes`: two forwards with the same address. The
   once-per-reader-per-day rule is the API's, already pinned by
   `AnalyticsControllerTests.RecordPageView_SameIpSameDay_CountsOnce_NextDayTwice` and the midnight
   tests (18e). Name them in the test's comment, and don't duplicate them. The E2E reload test
   (Item 4) checks the two apps together.
4. `[Theory] NotCounted` (sentinel pattern), one row each:
   - `HEAD` of the post;
   - an unknown slug (404);
   - a draft (the stub answers 404, as the API answers an anonymous reader: name the API test that
     pins it, or add one to `PostsControllerTests` if none does);
   - a page at `/{slug}`, and the home page;
   - each prefetch header form;
   - each not-counted UA from Item 1 (a representative five is enough here: Mastodon, Cardy B,
     Googlebot Smartphone, curl, none);
   - an Admin and an Editor cookie (`AuthCookie.SignInAsync`, as `AnalyticsProxyForwardingTests` does).

   Also assert `croft.web.page_views.skipped` for one staff, one agent and one prefetch row (the
   `WebMetricsTests` listener; put the class in its `CroftMetricsGroup` collection).

   Break-it-once: make the method check read `context.Request.Method` after `next` instead of on
   entry. The `HEAD` row must fail. Revert.
5. `AnEnhancedNavigationFetch_Counts`: a GET with `Accept: text/html; blazor-enhanced-nav=on` is
   forwarded.
6. `TheResponseDoesNotWaitForTheApi`: the capturing handler holds the page-view POST on a
   `TaskCompletionSource`. The post's GET completes with 200 while it is held (await the GET with a
   10 s `WaitAsync`, then release).
7. `AFailingForward_LogsOneWarning_AndIsCounted`: the handler answers 500 for the page-view POST.
   - One Warning `PageViewForwardFailed` is logged (a capturing logger provider, as other Web tests
     do; find one, don't build a second).
   - It contains the post id and not the visitor address, the UA or the referrer.
   - `forwarded{outcome=failed}` is 1, and the next view is still forwarded (the loop survived).
   - A thrown `HttpRequestException` gives the same result.
8. `AFullQueue_DropsAndCounts`: a unit test on `PageViewQueue` with a test-only capacity of 2 (an
   `internal` constructor) and no reader: the third `TryWrite` returns false and
   `forwarded{outcome=dropped}` is 1.

Break-it-once for test 1: remove the header line in `Post.razor`. Tests 1 and 2 must fail. Revert.

## Item 3: remove the beacon, retire W-044

- Delete `wwwroot/js/analytics.js`.
- `App.razor:77`: remove the script tag.
- `static-glue.js`: remove `recordPostView` (`:70-78`) and its call (`:43`).
- `Post.razor:45`: remove `data-post-id` (nothing else reads it).
- `Program.cs`: remove `MaxBeaconBytes`, the endpoint at `:597-679`, `ReadAtMostAsync` (`:1071`,
  used only there) and the CSP comment at `:274-276`. Keep the sentence about no contributor if it
  still says something true. Otherwise drop it.
- `SiteFilesService.cs:36`: remove `/api/analytics/pageview`. The `/api/` prefix is still reserved
  (`ReservedPrefixes`), so a site file there still fails startup. Show in the commit that the
  existing SiteFiles test for `/api/` paths still passes.
- `docs/workarounds.md`:
  - remove the `### W-044` entry and its markers;
  - add a line under "Retired" (the register's rule: plain line, ID never reused): the page-view
    beacon was removed in brief 20a (issue #130), views are counted on the server, nothing parses a
    `text/plain` body any more;
  - add one sentence to W-101's "Our code": `PageViewCountingMiddleware` sits outside
    `HeadRequestMiddleware` so it sees the real method.

  `WorkaroundRegisterTests` must pass.
- Tests that used the beacon endpoint only as a probe. These are rule-5-sanctioned input changes;
  name each in the commit message.
  - `ForwardedHeadersOnceTests` (`:32-41`, `:112-121`): probe with `GET /api/media/{guid}` instead.
    It goes through the same `ForwardVisitor`. The assertions on the address stay as they are; the
    expected status becomes whatever the media proxy answers with the stub.
  - `ClientRequestLimitTests.ARequestBodySentSlowerThanTheMinimumRate_IsAborted` (`:302`): use
    `POST /csp-report`, which reads its body. The 408 assertion stays.
- Tests of the removed feature. Delete them and say so in the commit:
  - `AnalyticsProxyForwardingTests` (forwarding and staff are now covered by Item 2 tests 1 and 4);
  - `PageViewBeaconLimitTests`;
  - the `data-post-id` assertion at `PostPageLoadTests.cs:53-54`.

  Before you delete them, check that every behaviour they pinned is either gone or covered by an
  Item 2 test. List the mapping in the commit message.

Break-it-once: none (removal). Evidence instead: `grep -rn "analytics.js\|recordPageView\|blogAnalytics\|W-044" src tests docs/workarounds.md`
is empty, plus the endpoint check from "Rolling deploy" above.

## Item 4: E2E, outcome on the admin page

Replace `StaticBeaconTests.cs` and rewrite `AnalyticsViewCountTests.cs` as
`ServerPageViewE2ETests`. The beacon routing goes; the outcome assertions stay. Rule 5: the
"answered 204" beacon assertions go with the beacon, and the view-count assertions are kept with
their expected values. Say so in the commit.

- **Reader contexts** are created with `UserAgent` = the Firefox string from Item 1. Playwright's
  headless Chromium sends `HeadlessChrome`, which is (rightly) not counted. A comment says so.
- **Waiting.** The count is asynchronous by design, so the tests poll a concrete outcome, the
  admin analytics page's `Total views: N`. Move `HaTests.PollUntilAsync` (`HaTests.cs:468-480`)
  into `WebTest` as a `protected static` helper. `HaTests` uses it from there; don't copy it. Call it
  with a 250 ms interval and a 15 s timeout, and reload the analytics page each round.
- **Negative cases** use the sentinel: after the visit under test, the same reader opens a second,
  fresh post, and the test waits until that post shows 1. The queue is first in, first out, so the
  earlier visit has been decided by then. Only then assert the first post's count.

Tests (each creates its own posts):
1. `AnAnonymousReader_IsCountedOnce`: load the post, and the admin page shows `Total views: 1`.
2. `AReload_DoesNotCountAgain`: load, reload, sentinel, and the post shows 1 (the API's
   same-reader-same-day dedupe, end to end).
3. `EnhancedNavigation_CountsThePostNavigatedTo`: from the home page, click through to the post (an
   enhanced navigation; assert it was one, as `StaticBeaconTests` does today), and the post shows 1.
4. `Staff_AreNotCounted`: the signed-in admin opens the post, then the sentinel (as an anonymous
   reader in a second context, so the sentinel itself counts), and the post shows 0.
5. `ABot_IsNotCounted`: a context with the Googlebot Smartphone UA opens the post, then the
   sentinel from a Firefox context, and the post shows 0.
6. In the `OutputCache` category (beside `OutputCacheTests`):
   `ACachedPost_IsCounted`. Warm the entry with a plain `HttpClient` GET (no UA, so not counted).
   Then a Firefox context loads the post. Assert that the main document response has an `Age`
   header (it was a hit), and the post shows 1.

- `CspTests.cs:390-399`: the chart step waits for the beacon. Make that visit with a Firefox
  anonymous context and replace `await beacon` with `PollUntilAsync` on the post's
  `Total views: 1` (or more). Keep the rest of that step.

Break-it-once (one run of the affected classes each, recorded in the commit):
- Comment out the `UseMiddleware<PageViewCountingMiddleware>()` line. Tests 1, 3 and 6 must fail.
- Drop the staff check. Test 4 must fail.

Revert both.

## Item 5: say what is counted

- `README.md:556-557`: the Web app sends the ingest key "with every page view it forwards" (not
  "every page-view beacon").
- `k8s/README.md:396`: warm-up requests are never counted, because they send no browser user agent
  (not "only the browser's beacon counts").
- In `README.md` "What the app needs", one short paragraph **"Page views"**, five lines at most:
  - counted on the server when a post page is served (also from the cache), with no script and no
    cookie;
  - not counted: bots and link previews (browser-shaped UAs only, minus the deny tokens), prefetches
    and signed-in staff;
  - extra tokens through `Croft__Web__PageViews__ExcludedAgentTokens__0`;
  - once per reader per post per UTC day (with the midnight grace);
  - the two Web metrics.
- Beside the existing "Suggested text for the privacy page" (`README.md:614`), add a second quoted
  block **"Page views."**:
  - when you open a post, the server counts the view, with no cookie and no script;
  - it stores a keyed hash of your IP address that changes every day (the address itself is not
    stored, and views cannot be linked across days), your browser's user-agent string, the address
    of the page that linked here if your browser sends it, and the time;
  - it is used only for per-post view counts, never shared, and deleted after 90 days;
  - legal basis Art. 6(1)(f) GDPR.

  Same "not legal advice" framing as the existing block.

## Finally

API, Web and E2E suites once after the last change, summary lines in your report
(`dev/run-e2e.sh`, all three passes). Then `requesting-code-review`.

## Out of scope

- Any change in `src/Croft.Api`: the endpoint, the dedupe, the hash, the stored columns, the
  retention.
- Renaming paths or scripts to get past blockers (owner decision).
- Counting static pages, the home page or list pages.
- Speculation Rules (a later brief; it must revisit prerender counting).
- Bot detection beyond the user agent (IP reputation, rate patterns, JavaScript challenges).
- Backfilling the views lost since 2026-11-14.
