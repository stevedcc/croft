# Brief 22a: responsive images for banners and post bodies (issue #174)

Detail: full

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named, E2E twice
at the end. Every suite goes through `dev/with-suite-lock.sh`. Don't push and don't open a PR.

Running at the same time: 21b (CSS build step in `Croft.Web.csproj`) and 21c (alt text in the
editor: `PostEditPage.razor`, `MarkdownEditor.razor`, `editor.js`). Don't edit those files. Your E2E instances are 4..6.

## What is wrong now

Every image is served as uploaded. Measured on crawford.dev, 2026-12-25 (Lighthouse 13.9.0, mobile,
device pixel ratio 1.75):

| Image | File | Natural size | Box on mobile (CSS px) |
|---|---|---|---|
| Featured card banner (home, LCP 3.6 s) | 262 KB PNG | 2400 x 1030 | 380 x 285 |
| Post hero (same banner, LCP 4.3 s) | 262 KB PNG | 2400 x 1030 | 380 x 251 |
| List card banner | 41 KB WebP | 2400 x 900 | 129 x 234 |
| Image in the post body, 3,200 px down | 533 KB PNG | 2400 x 1500 | 380 x 238 |

## The design

### Variants
- Widths: **320, 640, 960, 1280, 1600, 2048**, WebP, only those strictly smaller than the natural
  width. Height = `Math.Round(width x natural height / natural width, MidpointRounding.AwayFromZero)`, at least 1.
- URL: `GET /api/media/{id:guid}/{width:int}.webp`, on the API and proxied by the Web at the same path.
  The width is in the path, not the query, because `MediaCachePolicy` keys on the path alone.
- Encoding: a JPEG or WebP source gives lossy quality 82. A PNG source (diagrams, screenshots) is
  encoded both lossless and lossy quality 90, and the smaller is kept; a target over **4,000,000 px**
  gets the lossy pass only (the lossless encoder needs about 32 bytes a pixel). Downscale with
  `SKCubicResampler.Mitchell` or mipmapped linear sampling, whichever shows no aliasing on fine
  text; decode into sRGB (a wide-gamut source is
  converted to sRGB, not reinterpreted: a Display P3 patch decodes to its sRGB equivalent within 3 per channel). Alpha is kept.
- EXIF orientation is applied (`codec.EncodedOrigin`): variants and the recorded width and height
  are of the upright image. `SKBitmap.Decode` ignores it, so a phone photo would come out sideways.
- A variant whose bytes are not fewer than the original's is not stored.
- A target over **8,000,000 px** (a very tall image) is not made; smaller widths still are.
- No variants for: animated images (`codec.FrameCount > 1`), any GIF, images over **16,000,000 px**, a
  side over 16,383 px, files Skia can't decode, an original that is gone (`FileNotFoundException` or `DirectoryNotFoundException` **when opening the original**; the same exception while writing a variant is an ordinary I/O failure).
  They are marked processed at once and not retried. Width and height are recorded whenever the header can be read; otherwise they stay null.

**Memory.** The API pod's limit is 512 MiB. The source is at most 16 MP x 4 bytes = 61 MiB decoded; an upright copy
is another 61 MiB, and the first is released before any target is made. Then the worst cases are: a 4 MP target, 61 + 15 + lossless encoder 122
(4 MP x 32 bytes) = 198 MiB; an 8 MP target, 61 + 31 + the lossy encoder at about 22 bytes a pixel, 168 = 260 MiB. Without the 4 MP rule a 2400 x 6600 screenshot
needs about 350 MiB for the encoder alone. So: one image at a time per pod, one target alive at a time, everything disposed,
dimensions checked from the header before decoding, and Skia's synchronous work on a dedicated thread, not the pool.

### Data (one additive migration)
- `MediaAsset`: `Width int?`, `Height int?`, `VariantsProcessedAt timestamptz?`,
  `VariantsClaimedAt timestamptz?`, `VariantAttempts int not null default 0`.
- New table `MediaVariants`: key (`MediaAssetId`, `Width`), `Height`, `FilePath`, cascade delete
  from `MediaAssets`. Files go through `IFileStorage` in folder `variants/{assetId:N}`.

### Processing
A hosted service, `MediaVariantService`. At start, when an upload nudges it (an in-process signal),
and every 5 minutes, it works through assets with `VariantsProcessedAt` null, oldest first. This is
both the backfill and the normal path; the upload request itself does not wait for it.
1. **Claim** under `BackgroundJobLock` with a new `BackgroundJobIds.MediaVariants = 7`: one
   asset with no claim or a claim older than 10 minutes, and `VariantAttempts < 3`. Set the claim and increment
   the attempts, and commit. The attempt is committed **before** decoding, so an image that kills
   the process (out of memory, a native crash) is tried at most three times, not forever.
2. **Work** outside the lock and outside any transaction.
3. **Save** the rows, the dimensions and `VariantsProcessedAt` in one short transaction, with
   `CacheGroup.All` notified (`SaveAndNotifyAsync`), so the API's cached reads pick the variants up. (The Web's output
   cache follows within its minute; that lag is accepted.)
4. An asset deleted meanwhile, or any failure to save: the files written are deleted. A failing image logs a
   Warning (asset id and exception type) and the loop goes on. Any other `IOException`, or `UnauthorizedAccessException`, leaves the
   asset for a later attempt.
5. A failed tick (the claim, the database) is caught, logged as Error and retried at the next interval, as the other
   services do: an exception escaping `ExecuteAsync` stops the host. Add the row `MediaVariants_KeepsTicking_AfterAFailedTick`
   to `BackgroundServiceSurvivalTests`.

**Both delete paths** remove the variant files: `MediaService.DeleteAsync`, and `PostService.DeleteAsync`, whose post delete
cascades to its media rows. Each locks the asset rows (`FOR UPDATE`) in its transaction, collects the variant paths, deletes the rows, and after
the commit deletes the files with the existing exception handling. With an explicit transaction open, `SaveAndNotifyAsync` does not clear this pod's own read cache, so call
`InvalidateLocalAsync` after the commit. The save in step 3 locks the asset row the same way, so either the
delete sees the variants or the save finds no asset and cleans up. A process killed between writing files and saving can leave unreferenced files: accepted, say so in the docs.

### Serving
`MediaController`: the variant endpoint uses **the same access decision as the original**, the existing code moved unchanged into one method both
actions call (including its branch for an asset whose post is gone): a post-specific asset of an unpublished post is refused for anyone but
Admin and Editor, and is `no-store` for them; public ones are `public, max-age=86400`.
`nosniff` as today. Unknown width, or an asset without that variant: 404 (never the original).
Anonymous reads may use a read replica: when the replica has no such variant row, look once on the primary before answering 404, because browsers
do not fall back from `srcset` to `src`.
The Web proxy endpoint mirrors the existing one, metadata and `CacheOutput` included.
Both hosts' media rate-limit partitions match by the prefix `/api/media` already. Update the
endpoint authorization table test.

### Contracts (`Croft.Shared`)
```csharp
/// The upright natural size and the widths that exist, ascending. Null on a DTO: dimensions unknown.
public record ImageSizesDto(int Width, int Height, IReadOnlyList<int> VariantWidths);
public record PostImageDto(Guid Id, ImageSizesDto Sizes);
```
Optional trailing members, null by default, so an old pod and a new pod can talk to each other:
`BannerRefDto.Sizes`, `MediaAssetDto.Sizes`, `PostDto.Images` (`IReadOnlyList<PostImageDto>?`).
`Images` covers the media ids the post's Markdown refers to as `/api/media/{guid}`, found with a
generated regex: one entry per id, in order of first appearance, only processed assets whose
dimensions are known. The banner's sizes and the body images' come from **one** combined query.

### Markup
A small helper in the Web app builds `srcset` and is the only place that does:
- `src` stays the original URL (old browsers, and the full-size original stays reachable).
- `srcset`: each variant as `/api/media/{id}/{w}.webp {w}w`. If the natural width is 2048 or less,
  the original is added as `{url} {naturalWidth}w`. Over 2048 it is not offered.
- No sizes, or no variants: no `srcset` and no `sizes`; `width` and `height` still appear if known.
- `width` and `height` attributes are the natural size.

Banners are `object-fit: cover`, so the rendered image is wider than its box when the box is
narrower than the image's ratio: needed width = max(box width, box height x R), R = natural
width / height. Worked example, the featured card on mobile: max(380, 285 x 2.33) = 664 CSS px,
x 1.75 = 1,162 device px, so the browser should pick **1280**, not 960. `sizes` per surface, R
formatted with the invariant culture to 4 decimals:

| Surface | `sizes` |
|---|---|
| Featured card | `(max-width: 959.98px) max(100vw - 32px, min(75vw - 24px, 420px) * R), max(min(100vw - 56px, 1280px), 420px * R)` |
| List card | `(max-width: 959.98px) max(34vw, 240px * R), max(min(34vw, 436px), 190px * R)` |
| Post hero | `(max-width: 959.98px) max(100vw - 32px, 300px * R), max(min(100vw - 56px, 1280px), 400px * R)` |
| Related thumbnail | `(max-width: 959.98px) max(100vw - 32px, (56.25vw - 18px) * R), max(270px, 152px * R)` |
| Body image | `(max-width: 959.98px) min(100vw - 32px, Wpx), min(100vw - 56px, 800px, Wpx)`, W = natural width |

The desktop values ignore the sidebar on purpose (it can be collapsed). The layout numbers come from
reading the CSS (`main` padding 28/16 px, 80rem content cap, 21/9 and 4/3 with a 420 px cap).
**Check against the rendered boxes** at 412 x 823 (DPR 1.75), 700 x 900, 1350 x 940 and 2560 x 1440, and record the measurements in the commit
message. Correct a value only if it **underestimates** the need by more than 15 % (a soft image), or overestimates it by more than 15 % at 412 or 2560. The
overestimates at 1350 (the sidebar) and of related thumbnails at 700 (three columns from about 632 px) are accepted. The hero's 300 and 400 px
are above its 240 and 360 px minimums because it grows with its title.

- `BannerOrFallback` gets `[Parameter] ImageSurface? Surface` (enum `FeaturedCard, ListCard, PostHero, RelatedThumbnail, Body`). The helper
  derives `srcset`, `sizes`, `loading` and `fetchpriority` from the surface and the sizes; callers format nothing. `PostHero.BannerRef` must pass `Sizes` through.
- `fetchpriority="high"`: `FeaturedCard` and `PostHero` only. `RelatedThumbnail`: `loading="lazy"`. List cards stay eager (they can be the LCP element on list pages).
- Body images: `MarkdownRenderer` gets the post's images through `MarkdownRenderOptions`. Only an
  image whose URL is exactly `/api/media/{guid}` is touched. `loading="lazy"` on all of them if the
  post has a banner; without a banner the first one stays eager. Alt, title and link behaviour are unchanged.
  Images inside links work the same. Every page that renders a post passes them (`Post`, `StaticPage`,
  `DraftReviewPage`, the editor preview through `_post` only if that needs no change to
  `PostEditPage.razor`; otherwise leave the preview as it is).
- Lazy loading needs the dimensions to keep layout shift at 0: an own image whose size is not
  known is not lazy. A 2x desktop may pick a small original PNG over the 1600 variant: accepted, no worse than today.
- CSS may need `height: auto` where the new attributes would otherwise win (the body has it already).

CSP impact: none (`img-src 'self'`, attributes only, no inline styles). `og:image` and the feed keep the original.

## Items

**Item 1: storage, processing and serving (API).** Tests, against real images generated in the test with Skia. Skia
cannot write GIF, animated WebP or EXIF: hand-assemble those bytes (a one-pixel GIF with its frame repeated; a `VP8X`/`ANIM`/`ANMF` wrapper; an APP1 orientation segment after
the JPEG's SOI).
- 2400 x 1030 PNG with photo-like content (seeded noise over gradients): exactly the six widths, each decodes as WebP with the expected size and has fewer bytes than the original.
- 700 px wide: only 320 and 640. 300 px wide: none, processed, dimensions recorded.
- A 2400 px wide source so small that some variants are larger: the stored widths are exactly those with fewer bytes (the test encodes them itself to know which).
- PNG source: the stored bytes equal the smaller of the lossless and q90 encodes, which the test makes through the same internal resize and encode functions, once with a flat diagram (lossless wins) and once with noise (lossy wins). The chunk type (`VP8L` or `VP8 `) confirms it. JPEG source: equal to the q82 encode made the same way. A Display P3 source: the sRGB tolerance above.
- Limits: exactly 16,000,000 px (4000 x 4000) is processed, 4001 x 4000 is not; a 2400 x 6600 PNG gets lossy for its targets over 4 MP and no target over 8 MP.
- JPEG with EXIF orientation 6, 800 x 600 stored: recorded as 600 x 800, and a marked corner is in the right place in a variant.
- Transparent PNG keeps alpha. Static GIF, animated GIF, animated WebP, a 5000 x 4000 image: no variants, processed, dimensions recorded. A corrupt file with valid magic bytes: processed, no
  dimensions. After each, the next asset in the queue is still processed.
- A missing file: processed on the first attempt. An `IOException` on read once, then success: processed on the second attempt.
- Draft post's image: variant is 401/403 for anonymous exactly as the original is, 200 with `no-store` for Editor; after publishing, 200 with `public, max-age=86400`. Break-it-once: skip the shared check in the variant action; the anonymous row must fail.
- With `Database:ReadHost` set (the seam `ReadReplicaRoutingTests` uses) and the variant row only on the primary, an anonymous GET answers 200; an unknown width answers 404 after one look at the primary.
- Unknown width 404. Deleting an asset, and deleting its post (extend `DeletePost_WithPostSpecificAsset_RemovesFileFromStorage`), each remove every variant file and row.
  Delete during processing, held at both points with a blocking `IFileStorage` decorator (while writing files, and just before the save), leaves no files.
- An upload is processed by the nudge, with the clock fixed so the tick cannot have fired.
- Two services running at once process each asset once. An asset with three attempts is not claimed again; an abandoned claim is taken after 10 minutes (fixed clock).
- Existing rows (inserted with nulls) are backfilled at start.

**Item 2: contracts and API reads.** `Sizes` on banners in lists and posts, `Images` on posts (two images, one id
that does not exist, one repeated id, an external URL). A cached public read shows the variants after processing. Query counts for a post read against today's baseline: banner plus two images, at most +1; banner only, at most +1; neither,
+0. The budget in `PublicPageQueryBaselineTests` still holds.

**Item 3: Web markup.** bUnit and renderer tests for each surface, the null cases, R under a German culture (`2.3301`, not
`2,3301`), an external image untouched, the no-banner first-image rule. Plus the proxy endpoint and its caching.

**Item 4: what the browser does (E2E).** At 412 x 823 with DPR 1.75 and at 1350 x 940 with DPR 1, on a home page and a post created by the test with a
2400 x 1030 banner and a 2400 x 1500 body image: wait for the variants, then assert from the **network responses** which width was downloaded
(featured on mobile: 1280), `naturalWidth > 0`, that the original was not requested, that the body image is requested only after scrolling near
it, and that no `layout-shift` entry (`PerformanceObserver`) has an image, or an element after one, among its
sources; measure the page before your change first and report both numbers. Use images without a `title` (`post.js` wraps those in a figure). Use a body image far enough down that Chromium's lazy-load margin does not reach it.
Break-it-once: drop `sizes`; the width assertion must fail.

**Item 5: evidence and docs.** Run the published API under `systemd-run --user --scope -p MemoryMax=512M -p MemorySwapMax=0 -p CPUQuota=50%`
(you run on the workstation, where this works: checked 2026-12-25) and process a 4000 x 4000 PNG and JPEG, a 2400 x 6600 PNG and a 2048 x 3900 PNG: report peak memory, time per image, and that it isn't killed. If the peak leaves less
than 100 MiB free, stop and report. Put a real diagram with small text through it and say what the 640 and 1280 variants look like
at 100 %. README/k8s README: one paragraph (what is generated, disk use, the pixel limits, possible unreferenced files after a crash, and that during the first rollout an old API pod
answers 404 for a variant, so roll the API before the Web). Then the three suites, E2E twice.

## Out of scope
Longer `max-age` for media; AVIF; the admin media grid; cropping; `og:image`; changing the upload size limit; linking body images to the original.
