# Brief 22a: responsive images for banners and post bodies (issue #174)

Detail: full

Read AGENTS.md first and follow it. One commit per item, TDD, break-it-once where named, E2E twice
at the end. Every suite goes through `dev/with-suite-lock.sh`. Don't push and don't open a PR.

Running at the same time: 21b (CSS build step in `Croft.Web.csproj`) and 21c (alt text in the
editor: `PostEditPage.razor`, `MarkdownEditor.razor`, `editor.js`). Don't edit those files.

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
  width. Height = round(width x natural height / natural width), at least 1.
- URL: `GET /api/media/{id:guid}/{width:int}.webp`, on the API and proxied by the Web at the same path.
  The width is in the path, not the query, because `MediaCachePolicy` keys on the path alone.
- Encoding: a JPEG or WebP source gives lossy quality 82. A PNG source (diagrams, screenshots) is
  encoded both lossless and lossy quality 90, and the smaller is kept. Downscale with
  `SKCubicResampler.Mitchell` or mipmapped linear sampling, whichever shows no aliasing on fine
  text; decode into sRGB so a wide-gamut source keeps its colours. Alpha is kept.
- EXIF orientation is applied (`codec.EncodedOrigin`): variants and the recorded width and height
  are of the upright image. `SKBitmap.Decode` ignores it, so a phone photo would come out sideways.
- A variant whose bytes are not fewer than the original's is not stored.
- No variants for: animated images (`codec.FrameCount > 1`), GIFs, images over **16 megapixels**, a
  side over 16,383 px, files Skia can't decode, missing files. They are marked processed. Width and height
  are recorded whenever the header can be read.

**Memory.** The API pod's limit is 512 MiB. 16 MP x 4 bytes = 64 MiB decoded, up to 64 MiB for an
upright copy and up to 64 MiB for the largest target: 192 MiB, plus the encoder. So: one image at a
time per pod, one variant's surface alive at a time, everything disposed, dimensions checked from
the header before decoding.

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
   `CacheGroup.All` notified (`SaveAndNotifyAsync`), so cached pages pick the variants up.
4. An asset deleted meanwhile, or any failure to save: the files written are deleted. A failing image logs a
   Warning (asset id and exception type) and never stops the loop. An `IOException` leaves the
   asset for a later attempt; an undecodable image is marked processed.

`MediaService.DeleteAsync` collects the variant paths before the rows go and deletes those files
with the original, with the same exception handling.

### Serving
`MediaController`: the variant endpoint uses **the same access decision as the original**, extracted into one method both
actions call: a post-specific asset of an unpublished post is refused for anyone but
Admin and Editor, and is `no-store` for them; public ones are `public, max-age=86400`.
`nosniff` as today. Unknown width, or an asset without that variant: 404 (never the original).
The Web proxy endpoint mirrors the existing one, metadata and `CacheOutput` included.
Both hosts' media rate-limit partitions match by the prefix `/api/media` already. Update the
endpoint authorization table test.

### Contracts (`Croft.Shared`)
```csharp
/// The upright natural size and the widths that exist, ascending. Null on a DTO: not processed yet.
public record ImageSizesDto(int Width, int Height, IReadOnlyList<int> VariantWidths);
public record PostImageDto(Guid Id, ImageSizesDto Sizes);
```
Optional trailing members, null by default, so an old pod and a new pod can talk to each other:
`BannerRefDto.Sizes`, `MediaAssetDto.Sizes`, `PostDto.Images` (`IReadOnlyList<PostImageDto>?`).
`Images` covers the media ids the post's Markdown refers to as `/api/media/{guid}`, found with a
generated regex, looked up in one query, processed assets only.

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
**Check each against the rendered boxes** at 412 x 823 (DPR 1.75), 1350 x 940 and 2560 x 1440 and
correct a number that is wrong by more than 15 %, recording what you measured.

- `BannerOrFallback` gets a `Sizes` string/kind parameter and `Priority` (bool). `Priority`:
  `fetchpriority="high"`, set by the featured card and the post hero only.
- Related thumbnails: `loading="lazy"`. List cards stay eager (they can be the LCP element on list pages).
- Body images: `MarkdownRenderer` gets the post's images through `MarkdownRenderOptions`. Only an
  image whose URL is exactly `/api/media/{guid}` is touched. `loading="lazy"` on all of them if the
  post has a banner; without a banner the first one stays eager. Alt, title and link behaviour are unchanged.
  Images inside links work the same. Every page that renders a post passes them (`Post`, `StaticPage`,
  `DraftReviewPage`, the editor preview through `_post` only if that needs no change to
  `PostEditPage.razor`; otherwise leave the preview as it is).
- Lazy loading needs the dimensions to keep layout shift at 0: an own image whose size is not
  known yet is not lazy.
- CSS may need `height: auto` where the new attributes would otherwise win (the body has it already).

CSP impact: none (`img-src 'self'`, attributes only, no inline styles). `og:image` and the feed keep the original.

## Items

**Item 1: storage, processing and serving (API).** Tests, against real images generated in the test
with Skia:
- 2400 x 1030 PNG: exactly the six widths, each decodes as WebP with the expected size and has fewer bytes than the original.
- 700 px wide: only 320 and 640. 300 px wide: none, processed, dimensions recorded.
- JPEG with EXIF orientation 6, 800 x 600 stored: recorded as 600 x 800, and a marked corner is in the right place in a variant.
- Transparent PNG keeps alpha. Animated GIF, animated WebP, a 5000 x 4000 image, and a corrupt file with a valid
  header: no variants, processed, and the next asset in the queue is still processed.
- Draft post's image: variant is 401/403 for anonymous exactly as the original is, 200 with `no-store` for Editor; after publishing, 200 with `public, max-age=86400`. Break-it-once: skip the shared check in the variant action; the anonymous row must fail.
- Unknown width 404. Delete removes every variant file and row. Delete during processing leaves no files behind.
- Two services running at once process each asset once. An asset with three attempts is not claimed again; an abandoned claim is taken after 10 minutes (fixed clock).
- Existing rows (inserted with nulls) are backfilled at start.

**Item 2: contracts and API reads.** `Sizes` on banners in lists and posts, `Images` on posts (two images, one id
that does not exist, one repeated id, an external URL). A cached public read shows the variants after processing. The query count for a post read grows by at
most one, and by none for a post without media links.

**Item 3: Web markup.** bUnit and renderer tests for each surface, the null cases, R under a German culture (`2.3301`, not
`2,3301`), an external image untouched, the no-banner first-image rule. Plus the proxy endpoint and its caching.

**Item 4: what the browser does (E2E).** At 412 x 823 with DPR 1.75 and at 1350 x 940 with DPR 1, on a home page and a post created by the test with a
2400 x 1030 banner and a 2400 x 1500 body image: wait for the variants, then assert from the **network responses** which width was downloaded
(featured on mobile: 1280), `naturalWidth > 0`, that the original was not requested, that the body image is requested only after scrolling near
it, and that cumulative layout shift is 0 (`PerformanceObserver`, `layout-shift`). Use a body image far enough down that Chromium's lazy-load margin does not reach it.
Break-it-once: drop `sizes`; the width assertion must fail.

**Item 5: evidence and docs.** Run the API image with `--memory 512m` (or the API process under an equivalent limit, if the container rules don't
allow it) and process a 16 MP PNG and a 16 MP JPEG: report peak memory, time per image, and that it isn't killed. If the peak leaves less
than 100 MiB free, stop and report. Put a real diagram with small text through it and say what the 640 and 1280 variants look like
at 100 %. README/k8s README: one paragraph (what is generated, disk use, the 16 MP limit). Then the three suites, E2E twice.

## Out of scope
Longer `max-age` for media; AVIF; the admin media grid; cropping; `og:image`; changing the upload size limit; linking body images to the original.
