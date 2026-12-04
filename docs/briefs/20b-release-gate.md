# Brief 20b: a release reaches production only after its smoke tests pass (issue #135)

Read AGENTS.md first and follow it. One commit per item. Every item is a workflow or its docs,
which can't be unit tested: per rule 1, the evidence is real GitHub runs, quoted in each commit
message (run URLs, `gh run view` job tables, `gh api` package listings).

**Pushing and dispatching exception:** you MAY push your branch `brief/20b` to `origin` (also the
throwaway break-it-once commit of item 1 and its revert), open ONE draft PR, and dispatch
`release.yml` **on `brief/20b` only** (`gh workflow run release.yml --repo stevedcc/croft --ref
brief/20b -f test_tag=ci-test`), which is the test path: it pushes only `ci-test-<short sha>` and
creates no Release. **Never** push a tag, dispatch on a tag, dispatch `auto-release.yml` with
`dry_run=false`, push to `main`, delete GHCR package versions, or change repository settings,
rulesets or secrets. The real-release parts (item 2, and items 1's `X.Y.Z`/`X.Y`/`latest` tags)
are proven at the next real release by the orchestrator. No `src/` change, so no E2E run.

**Precondition:** the arm64 smoke fix (branch `fix/smoke-platform-inspect`, 288484e: `--platform`
on `docker image inspect` in the Smoke step) must be on `origin/main`. Check with
`git show origin/main:.github/workflows/release.yml | grep -n 'docker image inspect'`: the line
must carry `--platform` (works whether 288484e was merged or squashed).
If it is not merged, **stop and report**: without it every arm64 smoke leg is red and the test
path can't show a green gate. If it is, `git merge origin/main` into `brief/20b` first (merge,
never rebase).

## What the owner saw (facts, verified 2026-12-04)

- v0.7.14 (2026-11-19) and v0.7.15 (2026-12-04) release runs were **red** (both arm64 smoke legs),
  had no GitHub Release, and production ran them anyway (0.7.15 in the footer).
- Why: `release.yml`'s `image` job (`.github/workflows/release.yml:130-146`) builds with
  `push: true` and `tags: ${{ steps.meta.outputs.tags }}`, so `X.Y.Z`, `X.Y` and `latest` exist on
  GHCR before `smoke` (:226) starts. Flux image automation (an `ImagePolicy` of `>=0.6.9`, stable
  tags) commits any new semver tag into the crawford.dev repo within ~7 minutes. `smoke` gates only
  the `release` job (:324).
- GHCR shows it: `gh api '/users/stevedcc/packages/container/croft-api/versions?per_page=15'` lists
  version `1697692737` created 12:35:31Z with tags `0.7.15,0.7,latest`, before the smoke legs ran.
  The fix branch's own test run (12:58:17Z) shows `ci-test-288484e` the same way: the test path tags
  before smoke too.
- Each run also leaves untagged versions (the two platform manifests and the attestation/signature
  artifacts) and one `sha256-<hex>` tag (the referrers fallback tag cosign/attest push, because GHCR
  has no referrers API). Those are not semver, so no `ImagePolicy` selects them.
- The k8s base: the crawford.dev deploy repo includes `croft/` from the flux repo's `croft`
  GitRepository, which (crawford.dev README "A Croft release deploys itself"; brief 15c "the
  GitRepository semver ref") follows the newest `vX.Y.Z` **git tag** by semver. The base names
  images only as `croft-api` / `croft-web` (`k8s/api-deployment.yaml:80,132`,
  `k8s/web-deployment.yaml:90,117`); the site's `images:` block (`newTag`, set by image
  automation) supplies the version. `auto-release.yml:152-166` pushes the git tag **before**
  release.yml runs, and a hand-made release is a pushed tag too. So today a red release rolls the
  base of version N onto the images of N-1 and leaves them paired that way until the next green
  release: an untested pairing (a base that adds an env var, a probe path or an init-container
  argument the old image doesn't know breaks the pods). Item 2 gates the base too.
- No repository test reads `release.yml` (`grep -rn 'release\.yml\|\.github' tests/ --include=*.cs`:
  only a comment in `tests/Croft.Api.Tests/ReadyToRunPublishTests.cs:85`; that test reads the
  Dockerfiles, which this brief doesn't touch). It must stay green anyway (it is in the opt-in
  `ReadyToRun` category; not required here since no Dockerfile changes).

## Item 1: images are tagged only after every smoke leg passed

### 1a. `image` pushes by digest only

In the `Build and push` step (docker/build-push-action v7.4.0, keep the pin):
- remove `push: true` and `tags:`;
- add `outputs: type=image,name=${{ env.IMAGE }},push-by-digest=true,name-canonical=true,push=true`.

Why both removals: the action documents `push` as "a shorthand for `--output=type=registry`"
(README at v7.4.0, inputs table), so keeping it next to `outputs` adds a second, tag-pushing
exporter; and with `push-by-digest=true` the image exporter pushes "without name" (docs:
build/exporters/image-registry, `push-by-digest` row), so tags would be meaningless there anyway.
Keep `platforms`, `provenance: false`, `sbom: false`, `build-args`, `labels`, `annotations`
(index-level annotations stay: `DOCKER_METADATA_ANNOTATIONS_LEVELS: manifest,index`). The
two-platform build still produces one OCI index; `steps.build.outputs.digest` is its digest.

Keep the `meta` step unchanged: its `tags` output is now the list the `tag` job applies, and its
`version` output still names the bundle and the `.tsv` row.

### 1b. The checks read the digest

- `Check the pushed index and its signature`: `docker manifest inspect "$IMAGE@$DIGEST"` instead
  of `"$IMAGE:$VERSION"` (there is no tag yet), and the error message names `$IMAGE@$DIGEST`. The
  platform check (`linux/amd64,linux/arm64`) and `cosign verify "$IMAGE@$DIGEST"` stay as they are.
- `Attest build provenance`, `Keep the provenance bundle`, `Sign (keyless)` are unchanged (they
  already work on the digest).
- `Record the digest`: keep `digest/<image>.tsv` exactly as it is (`image<TAB>version<TAB>digest`;
  `smoke` and `release` read it with `read -r image version digest`), and also write
  `digest/<image>.tags` with `printf '%s\n' "$TAGS"` where `TAGS: ${{ steps.meta.outputs.tags }}`
  (one full reference per line, e.g. `ghcr.io/stevedcc/croft-api:0.7.16`). Change the step summary
  heading to `### $IMAGE@$DIGEST (to be tagged $VERSION after smoke)`. Upload both files in the same
  `digest-<image>` artifact (`path: digest/${{ matrix.image }}.*`, `if-no-files-found: error`). The
  `release` job's `cat digest/api.tsv digest/web.tsv` is unaffected by the extra files.

`smoke` is unchanged: it already runs `$image@$digest` from the artifact.

### 1c. A new `tag` job

After `smoke`, before `release`:

```yaml
  # Adds the tags only to the digest every smoke leg ran. `needs: smoke` waits for all four matrix
  # legs and is skipped unless all succeeded; the image job's index/platform/signature check is
  # part of `image`. Nothing on GHCR carries a tag (so nothing deploys) before this job runs.
  tag:
    name: Tag (${{ matrix.image }})
    needs: [image, smoke]
    runs-on: ubuntu-latest
    timeout-minutes: 10
    permissions:
      contents: read
      packages: write
    strategy:
      matrix:
        image: [api, web]
    steps:
      - Download the digest (actions/download-artifact, same pin, name digest-${{ matrix.image }}, path digest)
      - Set up Buildx (docker/setup-buildx-action, same pin)
      - Log in to GHCR (docker/login-action, same pin)
      - name: Tag the tested digest
        run: (below)
```

The script, fail closed:

```bash
IFS=$'\t' read -r image version digest < "digest/$APP.tsv"
mapfile -t tags < "digest/$APP.tags"
(( ${#tags[@]} > 0 )) || { echo "::error::no tags recorded for $image"; exit 1; }
args=()
for t in "${tags[@]}"; do
  [[ "$t" == "$image:"* ]] || { echo "::error::tag '$t' is not a tag of $image"; exit 1; }
  args+=(--tag "$t")
done
docker buildx imagetools create "${args[@]}" "$image@$digest"
for t in "${tags[@]}"; do
  got=$(docker buildx imagetools inspect "$t" --format '{{json .Manifest}}' | jq -r .digest)
  echo "$t -> $got"
  if [[ "$got" != "$digest" ]]; then
    echo "::error::$t points at $got, not the smoke-tested $digest"
    exit 1
  fi
done
```

with `env: APP: ${{ matrix.image }}`. Then a step summary line per tag (`### $t` + the digest).

**Why `imagetools create` with one source keeps the digest** (cite this in the commit message):
- Docs (docs.docker.com/reference/cli/docker/buildx/imagetools/create/): "If only one source is
  specified and that source is a manifest list or image index, create performs a carbon copy."
- Source (docker/buildx `util/imagetools/create.go`, `combine`): `// on single source, return
  original bytes` / `if len(srcs) == 1 && len(ann) == 0 {` … `case
  images.MediaTypeDockerSchema2ManifestList, ocispecs.MediaTypeImageIndex:` … `return dts[0],
  srcs[0].Desc, srcMap, nil`; then `filterPlatforms` with no `--platform` matches every manifest
  and returns the bytes unchanged (`// all platforms matched, no need to rewrite index`) unless it
  pulls in a BuildKit attestation manifest (`application/vnd.docker.attestation.manifest.v1+json`)
  as a referrer of a platform manifest, which this build has none of (`provenance: false`,
  `sbom: false`; our attestation's subject is the index).
- So: no `--annotation`, no `--platform`, exactly one source, or the digest changes. The
  inspect loop above is the tripwire in case a future buildx changes that; if it fires, the tag
  already points at a re-written index of the same tested platform manifests (no untested code
  deploys), but the signature and attestation no longer match the tag's digest: the job fails and
  the run is red, which is what we want.

### 1d. `release` needs `tag`

`needs: [image, smoke, tag]`; nothing else in the job changes. The test path has no `release`
job (its `if:` is a `v*` ref), so there the run ends with `tag`.

### Evidence for item 1 (commit message)

1. **Green test path:** push, dispatch on `brief/20b`, wait for the run. Quote:
   - `gh run view <id> --repo stevedcc/croft --json jobs --jq '.jobs[] | [.name, .conclusion,
     .startedAt, .completedAt] | @tsv'`: both `Tag` jobs started after the last of the four
     `Smoke` jobs completed.
   - For both packages (`croft-api`, `croft-web`): `gh api
     '/users/stevedcc/packages/container/croft-<x>/versions?per_page=30' --jq '.[] |
     select(.metadata.container.tags | index("ci-test-<sha7>")) | [.name, .created_at,
     .updated_at] | @tsv'`: `.name` equals the digest in the run's `digest-<x>` artifact / step
     summary, and that version's `created_at` is before the smoke legs (pushed by digest), while
     the tag appeared at the `Tag` job (if GHCR's `updated_at` doesn't move on tagging, say so; the
     job table plus the break-it-once below is the proof).
   - `cosign verify ghcr.io/stevedcc/croft-api:ci-test-<sha7> --certificate-identity-regexp
     '^https://github\.com/stevedcc/croft/\.github/workflows/release\.yml@refs/'
     --certificate-oidc-issuer https://token.actions.githubusercontent.com` and `gh attestation
     verify oci://ghcr.io/stevedcc/croft-api:ci-test-<sha7> --repo stevedcc/croft` both pass (the
     tag resolves to the signed, attested digest). Same for `croft-web`.
2. **Break-it-once:** a throwaway commit on `brief/20b` that sets the Smoke step's
   `EXPECTED_VERSION: ${{ needs.version.outputs.app }}-broken`; push, dispatch. Quote: all four
   `Smoke` legs `failure` ("the image reports version …"), both `Tag` jobs `skipped`; for both
   packages no version carries `ci-test-<that sha7>` (`gh api … --jq '[.[] |
   select(.metadata.container.tags | index("ci-test-<sha7>"))] | length'` → `0`), while the
   untagged index whose `.name` is that run's recorded digest exists (`select(.name ==
   "<digest>") | .metadata.container.tags` → `[]`, or only a `sha256-…` referrers tag). Then
   `git revert` the throwaway commit (keep both in history so the cited sha stays reachable) and
   make the green run of step 1 on the revert or a later commit.

## Item 2: the k8s base follows a `released` branch that only a green release moves

Minimal gate for the base: release.yml moves a branch `released` to the release commit once the
GitHub Release exists; the owner points the flux repo's `croft` GitRepository at
`ref.branch: released` instead of the semver tag ref. Moving git tags from a workflow is not an
option (the `protect release tags` ruleset forbids `update` on `refs/tags/v*`), and a non-`v`
"verified" tag can't be selected by Flux's semver ref. A branch can, and the existing rulesets
cover `~DEFAULT_BRANCH` only, so `GITHUB_TOKEN` with `contents: write` may create and fast-forward
it.

New job at the end of `release.yml`:

```yaml
  # The k8s base for production (the flux repo's `croft` GitRepository follows this branch). Moves
  # only after the images are tagged and the Release exists, only for stable tags, and only forward.
  base:
    name: Move the released branch
    if: startsWith(github.ref, 'refs/tags/v') && !contains(github.ref_name, '-')
    needs: [release]
    runs-on: ubuntu-latest
    timeout-minutes: 5
    permissions:
      contents: write
```

One step (`GH_TOKEN: ${{ github.token }}`), using the REST API, no checkout:
- `current=$(gh api "repos/$GITHUB_REPOSITORY/git/ref/heads/released" --jq .object.sha)`; on a
  404, create it: `gh api -X POST "repos/$GITHUB_REPOSITORY/git/refs" -f ref=refs/heads/released
  -f sha="$GITHUB_SHA"` and stop. Any other error fails the job (don't treat every failure as
  "missing": check the status, e.g. `gh api … 2>err` and `grep -q 'HTTP 404' err`).
- `status=$(gh api "repos/$GITHUB_REPOSITORY/compare/$current...$GITHUB_SHA" --jq .status)`:
  `identical` → notice, done; `ahead` → `gh api -X PATCH
  "repos/$GITHUB_REPOSITORY/git/refs/heads/released" -f sha="$GITHUB_SHA" -F force=false`;
  `behind` → `::notice::` "an older release finished after a newer one; released stays at
  $current", done; `diverged` → `::error::`, exit 1 (releases are commits of linear `main`, so
  this means something is wrong).
- Step summary: `released: <old> -> <new> ($GITHUB_REF_NAME)`.

`$GITHUB_SHA` is the tagged commit both for a pushed tag and for a dispatch on a tag ref (the
existing `release` job relies on the same ref).

**Evidence:** this job runs only on a stable tag, which you may not create. Show the YAML parses
(`python3 -c 'import yaml,sys; yaml.safe_load(open(sys.argv[1]))' .github/workflows/release.yml`)
and the job graph (`yq '.jobs | to_entries[] | [.key, (.value.needs // [])]' …` or python), and
walk the script against the live API read-only: run the `compare` call by hand for
`v0.7.13...v0.7.15` (`ahead`) and `v0.7.15...v0.7.13` (`behind`) and quote the statuses. Say in
the commit message that the first stable release after merge creates the branch and the
orchestrator checks it (`gh api repos/stevedcc/croft/git/ref/heads/released --jq .object.sha`
equals `git rev-parse vX.Y.Z^{commit}`).

## Item 3: docs

- `release.yml` header comment: images are pushed by digest, smoke-tested, then tagged; a red
  run tags nothing and moves nothing; the `released` branch.
- README "Releases":
  - the "Before anything is released" sentence becomes literally true: say that no tag (`X.Y.Z`,
    `X.Y`, `latest`, `ci-test-<sha>`) exists on GHCR until every smoke leg passed, so Flux deploys
    nothing from a red run; a red run leaves an untagged index on GHCR (harmless, GHCR keeps it; no
    clean-up).
  - **A red release:** its `vX.Y.Z` git tag stays (the ruleset protects it) but ships nothing. If
    the failure was a flake, re-run the failed jobs (the `tag` job then tags the same tested
    digest); otherwise fix it on `main` and release the next patch (auto-release counts from the
    highest git tag, so the red version number is simply skipped).
  - the `released` branch: what moves it and that the k8s base for production follows it; "hold a
    version" now means suspending the ImageUpdateAutomation and pinning the GitRepository.
  - the test path paragraph: `ci-test-<short sha>` too appears only after its smoke legs passed.
- AGENTS.md points at README "Releases" already; no change there.

## Finally

API and Web suites once after the last change (`dev/with-suite-lock.sh dotnet test
tests/Croft.Api.Tests --no-build`, same for `tests/Croft.Web.Tests`), summary lines in your report
(nothing in `src/` changed; this shows the tree is still green). Then `requesting-code-review`.
In the report, list the run URLs of item 1's two dispatches and the owner actions below.

## Owner actions (not the agent's; the orchestrator relays them)

1. In the flux repo (`bootstrap/apps/crawford-dev.yaml`, GitRepository `croft`): after the first
   green stable release has created `released`, change `spec.ref` from the semver range to
   `branch: released`. Until then the base keeps following the git tag (today's behaviour).
2. Optional: a ruleset on `refs/heads/released` with `deletion` and `non_fast_forward` (no
   `update` rule, or the workflow can't move it).
3. crawford.dev repo: its README ("A Croft release deploys itself") and `kustomization.yaml`'s
   comment on `croft` describe the base ref; `fetch-croft-base.sh` takes a tag (for a local diff,
   `released` is `https://github.com/stevedcc/croft/archive/refs/heads/released.tar.gz`).

## Out of scope

- `auto-release.yml` (it still tags first and dispatches; the gate is in release.yml and the
  `released` branch).
- Cleaning up untagged GHCR versions (GHCR has no retention by default; storage for public
  packages is free; a cleanup is a separate decision).
- The arm64 smoke fix itself (`fix/smoke-platform-inspect`).
- Dockerfiles, `src/`, cosign/attestation changes, any repository setting or ruleset.
