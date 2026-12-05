# Brief 20b: a release reaches production only after its smoke tests pass (issue #135)

*Amendment history: round 1 at 1f07228 (drafted against f51a113). Round 2 (2851836) folded in the
GLM r1 and MiMo r1 reviews and #137's review notes for #135; the branch has origin/main 52f90e0
merged in, and line numbers are those of that tree. Round 3 (d71a384): controller ruling, so the
implementer never touches GitHub; pushes, dispatches, re-runs and branch clean-up are the
controller's, at hand-off points H1-H8. Round 4 (8e5aa7b) folded in MiMo r2: strict read-back only
for the run's own tag (I1), re-running pre-change runs (I2), the dispositions table (I3), the
workaround-register reasoning (I4) and the minors M1-M5. Round 5 (4ae9102): the owner's decision
(2026-12-05) on the workaround register; owner action 5 removed. Round 6 (this text) folds in GLM
r2: error text that survives `$(…)` (I1), item 3 moved into H7 so that H7 crosses a real
`release.yml` change (I2), and M1-M9. `release.yml` and `auto-release.yml` are unchanged on main
up to 3d533aa (#145 touched only `scorecard.yml` and an unrelated README section).*

Read AGENTS.md first and follow it. One commit per item. Every item is a workflow or its docs,
which can't be unit tested. Per rule 1, the evidence is real GitHub runs: run URLs, `gh run view`
job tables and `gh api` package listings. Cite jobs and steps by name in commit messages, not by
line number: the line numbers below are for the current tree only.

### You never touch GitHub: the controller does, at hand-off points

This is the controller's ruling, and it replaces any push, PR or dispatch permission. **You never:**
- push;
- open a PR;
- dispatch or re-run a workflow;
- create or delete a branch on GitHub;
- call `gh api`.

The workflow can only be tested from pushed commits, so the brief defines **hand-off points**
(H1–H8 below, in order). At each one:
- **you** commit locally, then stop with a report that names exactly what the controller must do
  (the commands below, filled in with your shas) and the evidence to collect;
- **the controller** does it and resumes you with the run ids and outputs.

Then you check those outputs against the expected results listed here. If one doesn't match,
that is a finding to debug (`systematic-debugging`), not a step to skip.

Because the commits are pushed before their runs exist, the run evidence can't sit in each item's
commit message. Each item's message describes the change and names its hand-offs. **All quoted run
evidence goes into one final `git commit --allow-empty -F <file>` "Brief 20b: release-gate run
evidence"**, after H7, and your final report repeats it. **Item order:** item 1, item 2 and item 3 are
committed at H1, H5 and H7.

What the controller does, and never more:
- pushes exactly the sha you report as `brief/20b`, over SSH: you commit on the local branch
  `brief/20b` of your own worktree and report its full sha; the controller fetches that commit from
  your worktree into its clone and runs `git push origin <sha>:refs/heads/brief/20b` (the API and
  OAuth tokens can't push workflow files; your own remotes are read-only);
- dispatches `gh workflow run release.yml --repo stevedcc/croft --ref brief/20b -f test_tag=ci-test`;
- re-runs the jobs you name;
- reads with `gh api … --paginate`, `gh run view`, `gh run download`, `git ls-remote`,
  `cosign verify` and `gh attestation verify`;
- deletes `ci-test-released` at the end.

Nobody pushes a tag, dispatches on a tag or runs `auto-release.yml` with `dry_run=false` for this
brief. Nobody pushes `main`, creates `released`, deletes GHCR versions, or changes settings,
rulesets or secrets.

Two things are proven only at the next real release, by the controller: item 2 on a stable tag,
and the `X.Y.Z`/`X.Y`/`latest` tags of item 1. No `src/` change, so no E2E run.

### Hand-off points, in order

Every hand-off asks the controller for the same outputs on the run (`<sha7>` is the short sha of
the dispatched commit):
- `gh run view <id> --repo stevedcc/croft --json jobs,attempt --jq '.jobs[] | [.databaseId, .name, .conclusion, .startedAt, .completedAt] | @tsv'`;
- `git ls-remote https://github.com/stevedcc/croft refs/heads/released refs/heads/ci-test-released`, before
  and after the run. `released` must stay absent throughout (it is the owner's, owner action 1);
- `gh run download <id> -n digest-api -n digest-web`, which gives the `.tsv` digests;
- for `croft-api` and `croft-web`:
  `gh api --paginate /users/stevedcc/packages/container/croft-<x>/versions --jq '.[] | select((.metadata.container.tags | index("ci-test-<sha7>")) or .name == "<digest>") | [.name, .created_at, .updated_at, (.metadata.container.tags | join(","))] | @tsv'`;
- the failing step's log lines (`gh run view <id> --log-failed`), and the `Tag` step's log lines
  `<tag> -> <digest>` (the step summary isn't readable with the controller's tools; the log is).

For a run with several attempts, every table is per attempt: `gh run view <id> --attempt <N> --json jobs …`.

**At any hand-off,** if a log shows GitHub refusing a ref change for lack of the `workflows`
permission (H5's branch creation as much as H7's fast-forward), you stop the brief there and report
it (rule 8). Don't change the design.

The hand-offs:

- **H1, green test path (item 1).** You commit item 1. The controller pushes and dispatches.
  - **Extra outputs:** the `Tag` log's `docker buildx version` line, and for both images
    `cosign verify ghcr.io/stevedcc/croft-<x>:ci-test-<sha7> --certificate-identity-regexp '^https://github\.com/stevedcc/croft/\.github/workflows/release\.yml@refs/' --certificate-oidc-issuer https://token.actions.githubusercontent.com`
    and `gh attestation verify oci://ghcr.io/stevedcc/croft-<x>:ci-test-<sha7> --repo stevedcc/croft`.
- **H2, break-it-once A, three attempts of one run.** You commit throwaway A. The controller pushes
  and dispatches. Then:
  - after attempt 1, the controller collects the outputs and re-runs only `Tag`
    (`gh run rerun --job <Tag's databaseId>`; `--job` takes the job id, not the run id). If GitHub
    refuses to re-run a skipped job, the controller reports the exact error text instead: that is
    the attempt-2 evidence (a lone re-run was impossible), and the next step goes ahead;
  - after attempt 2, outputs again, then `gh run rerun <id> --failed`;
  - after attempt 3, outputs again;
  - **if attempt 3 doesn't re-run the four smoke legs** (GLM r2 M4: after a lone `Tag` attempt,
    GitHub might not count attempt 1's legs as failed), the controller reports exactly what GitHub
    did and does nothing else. You record it as a finding against the README's flake-recovery
    promise and stop for the controller. Don't invent another re-run recipe; the README text depends
    on what really works.
- **H3, break-it-once B.** You commit the revert of A and then throwaway B. The controller pushes
  and dispatches.
- **H4, break-it-once C.** You commit the revert of B and then throwaway C. The controller pushes
  and dispatches.
- **H5, `base` creates `ci-test-released` (item 2).** You commit the revert of C and then item 2.
  The controller first checks `git ls-remote https://github.com/stevedcc/croft refs/heads/ci-test-released`
  is empty (deleting a leftover `ci-test-released` if not, and saying so), then pushes and dispatches.
  - **Extra outputs:** `git ls-remote https://github.com/stevedcc/croft refs/heads/ci-test-released`
    after the run, and the read-only compares
    `gh api repos/stevedcc/croft/compare/v0.7.13...v0.7.15 --jq .status` and
    `…/v0.7.15...v0.7.13 --jq .status`.
- **H6, break-it-once D.** You commit throwaway D. The controller runs `git ls-remote` for
  `ci-test-released`, pushes, dispatches, and runs `git ls-remote` again after the run.
- **H7, the `workflows`-permission test, and the final tree.** You commit the revert of D and then
  **item 3**, so that the range `base` fast-forwards over changes `release.yml`'s content for real
  (the header comment), not just a change and its revert (GLM r2 I2). The controller pushes and
  dispatches.
  - `base` must fast-forward `ci-test-released` from H5's commit to this one. Quote
    `git diff --stat <H5 sha> <H7 sha> -- .github/workflows/release.yml`, which must be non-empty.
  - **Extra outputs:** `base`'s full log, and `git ls-remote` for `ci-test-released`.
  - The final tree is this one: H8 adds only an empty commit, so the dispatched tree is the tree
    that merges (GLM r2 M9).
- **H8, clean-up and PR.** You commit the evidence commit (`--allow-empty`), then report.
  - The controller deletes `ci-test-released` (`git push origin --delete ci-test-released`) and
    pushes `brief/20b`.
  - The controller opens one draft PR. Its eventual merge must be a merge commit.
  - **If the brief stops at any earlier hand-off,** the controller still deletes
    `ci-test-released` (GLM r2 M6).

**Precondition (met as of 52f90e0):** the arm64 smoke fix #137 (merge 4c9064a, `--platform` on
`docker image inspect`) is on `origin/main` and merged into this branch (8ebc76a). Check it:
`grep -n 'docker image inspect' .github/workflows/release.yml` must show `--platform`. If you
merge `origin/main` again, merge, never rebase.

## What the owner saw (facts, verified 2026-12-04)

- **The red releases that deployed anyway:**
  - v0.7.14 (2026-11-19), v0.7.15 and v0.7.16 (2026-12-04): each release run was **red** (both
    arm64 smoke legs), had no GitHub Release, and production ran it anyway. 0.7.15 showed in the
    footer, and tag `0.7.16` exists on GHCR.
  - v0.7.17 and v0.7.18 released green after #137.
- **Why.** `release.yml`'s `image` job builds with `push: true` and
  `tags: ${{ steps.meta.outputs.tags }}` (step `Build and push`, :130-146). So `X.Y.Z`, `X.Y` and
  `latest` exist on GHCR before `smoke` (:226) starts.
  - The flux repo's ImagePolicies (`~/sites/flux/bootstrap/apps/crawford-dev-images.yaml`, semver
    `>=0.6.9` on the GHCR tags) commit any new stable tag into `~/sites/crawford.dev` within about
    7 minutes.
  - `smoke` gates only the `release` job (`needs` at :326).
- **GHCR shows it.** `gh api '/users/stevedcc/packages/container/croft-api/versions?per_page=15'`:
  - version `1697692737`, created 12:35:31Z with tags `0.7.15,0.7,latest`, before the smoke legs
    ran;
  - the test run of #137's branch (12:58:17Z) shows `ci-test-288484e` the same way, so the test
    path tags before smoke too;
  - each run also leaves untagged versions (the two platform manifests and the signature or
    attestation artifacts) and one `sha256-<hex>` tag. That tag is the referrers fallback that
    cosign and attest push because GHCR has no referrers API. It is not semver, so no ImagePolicy
    selects it.
- **The k8s base follows the git tag.**
  - `~/sites/flux/bootstrap/apps/crawford-dev.yaml`: GitRepository `croft` has
    `ref: semver: ">=0.6.8"`, and its `k8s/` folder is included into the site as `./croft`.
  - The base names images only as `croft-api` and `croft-web` (`k8s/api-deployment.yaml:80,132`,
    `k8s/web-deployment.yaml:90,117`). The site's `images:` block (`newTag`, which image
    automation sets) supplies the version.
  - `auto-release.yml` step `Tag and push` (:152) pushes the git tag **before** step
    `Dispatch the release` (:168). A hand-made release is a pushed tag too.
  - **So a red release N rolls base N onto images N-1** and leaves that untested pair running
    until the next green release. A base that adds an env var, a probe path or an init-container
    argument the old image doesn't know breaks the pods. Item 2 gates the base too.
- **No repository test reads `release.yml`.**
  `grep -rn 'release\.yml\|\.github' tests/ --include=*.cs` finds only a comment in
  `tests/Croft.Api.Tests/ReadyToRunPublishTests.cs:85`, and that test reads the Dockerfiles.
- **Workaround register: no entries. This is the owner's decision (2026-12-05):** "they're not
  workarounds, they're safety checks". MiMo r2 I4 raised the question. The reasoning behind the
  decision:
  - AGENTS.md registers code that exists "only because a framework, library, browser or platform
    behaves a certain way", so that an upgrade can remove it. Nothing here would be removed if
    GitHub or buildx changed.
  - **The smoke markers** check the gate's own invariant: four legs passed on this digest. If GitHub
    re-evaluated `needs:` for a lone re-run, the check would stay, as defence in depth.
  - **The dry-run pre-check and the read-back** assert that the bytes we tag are the bytes we
    tested. A buildx that re-wrote the index would be behaving legitimately; we refuse it rather than
    compensate for it.
  - **`head -c -1`** parses the documented dry-run output (`fmt.Printf("%s\n", dt)`); a comment on
    that line says so.
  - The scan roots (`WorkaroundRegisterTests` scans only `src`, `tests`, `k8s` and `dev`) are not the
    reason. Don't add `.github` to `ScannedRoots` or any `docs/workarounds.md` entry.
  - Comments in `release.yml` document the checks (item 3).

## Item 1: images are tagged only after every smoke leg passed, and only as the tested digest

Job graph after this item:

```
version → image (api, web) → smoke (4 legs) → tag (one job, both images) → release
```

`base` (item 2) also hangs off `tag`.

### 1a. `image` pushes by digest only

In step `Build and push` (docker/build-push-action v7.4.0; keep the pin):
- remove `push: true` and `tags:`;
- add `outputs: type=image,name=${{ env.IMAGE }},push-by-digest=true,name-canonical=true,push=true`.

Both removals are needed:
- The action documents `push` as "a shorthand for `--output=type=registry`" (`action.yml` at
  v7.4.0). It is passed as a separate `--push`, so it would add a second exporter that pushes tags.
- BuildKit refuses a tagged ref with `push-by-digest` ("can't push tagged ref %s by digest",
  `util/push/push.go`). The exporter docs describe `push-by-digest` as "Push image without name"
  (docs.docker.com/build/exporters/image-registry).

Keep `platforms`, `provenance: false`, `sbom: false`, `build-args`, `labels` and `annotations`.
Index-level annotations stay (`DOCKER_METADATA_ANNOTATIONS_LEVELS: manifest,index`) and survive the
carbon copy in 1d. `steps.build.outputs.digest` is the **index** digest: BuildKit's
`containerimage.digest` is the top-level descriptor. The platform check in 1b proves it on every
run.

Keep the `meta` step unchanged. Its `tags` output is now the list that `tag` applies, and its
`version` output still names the bundle and the `.tsv` row.

### 1b. The image job's checks read the digest

- **Step `Check the pushed index and its signature`:** `docker manifest inspect "$IMAGE@$DIGEST"`
  instead of `"$IMAGE:$VERSION"`, because no tag exists yet. The error message names
  `$IMAGE@$DIGEST`. The platform check (`linux/amd64,linux/arm64`) and
  `cosign verify "$IMAGE@$DIGEST"` stay.
- **Unchanged:** `Attest build provenance`, `Keep the provenance bundle` and `Sign (keyless)`.
  They already work on the digest.
- **Step `Record the digest`:**
  - keep `digest/<image>.tsv` exactly as it is (`image<TAB>version<TAB>digest`). `smoke`, `tag`
    and `release` read it with `read -r image version digest`;
  - also write `digest/<image>.tags` with `printf '%s\n' "$TAGS"`, where
    `TAGS: ${{ steps.meta.outputs.tags }}`. That is one full reference per line, for example
    `ghcr.io/stevedcc/croft-api:0.7.19`;
  - change the step summary heading to `### $IMAGE@$DIGEST (tagged $VERSION after smoke)`.
- **Upload both files in the same `digest-<image>` artifact:**
  - `path: digest/${{ matrix.image }}.*`, with `if-no-files-found: error`;
  - `overwrite: true` on this upload and on the provenance upload. Then a re-run of an `image` leg
    that failed after its first upload replaces the artifact instead of failing with "already
    exists" (GLM F15);
  - the `release` job's `cat digest/api.tsv digest/web.tsv` ignores the extra files.

### 1c. Each smoke leg records that it passed

The `smoke` job keeps running `$image@$digest` from the artifact. Changes:

- **A marker upload as the leg's LAST step.** It runs only when everything before it succeeded, so
  a failed leg uploads nothing:
  - first `printf '%s\n' "$digest" > "smoke/$APP-$ARCH.digest"` (read `digest` from the `.tsv`
    again, or write it to `$GITHUB_ENV` in the probe step);
  - then actions/upload-artifact (same pin) with `name: smoke-${{ matrix.image }}-${{ matrix.arch }}`,
    `path: smoke/`, `if-no-files-found: error`, `overwrite: true` and `retention-days: 7`.
  - Why (MiMo F1, GLM F4): GitHub lets anyone with write access re-run a single job, and "jobs that
    aren't included keep their outputs from the previous attempt". Whether a re-run `tag` would be
    skipped again because the attempt-1 `smoke` failed is not documented. The `needs:` graph alone
    is therefore not the gate: the markers are, and `tag` checks them (1d).
- **The probe step's `--platform` comment** (#137 review note): replace the current two comment
  lines with the precise mechanism.
  - Without `--platform`, `docker image inspect` of a multi-platform reference picks the **host's**
    platform entry of the index (moby `daemon/containerd`, the platform matcher). On an amd64
    runner, after an arm64-only pull, that entry's config isn't in the local store, so the format
    prints empty fields: `/`.
  - That is why the amd64 legs passed and only the arm64 legs failed.
- **Next to `runs-on: ubuntu-latest` of `smoke`**, add a comment: `docker image inspect --platform`
  needs API 1.49, that is Docker ≥ 28.1 (docs.docker.com/reference/cli/docker/image/inspect, "API
  1.49+"). `ubuntu-24.04` ships 28.0.4, so don't pin this job to it; `ubuntu-latest` (26.04) has
  29.x.

### 1d. A new `tag` job: one job, both images, fail closed

```yaml
  # Tags only the digests every smoke leg ran, and only as those exact digests. Before this job the
  # run's images carry no version tag (only the `sha256-…` referrers fallback tag that cosign and
  # attest add, which no ImagePolicy selects), so Flux deploys nothing. `needs: smoke` waits for all four legs,
  # but a single job can be re-run on its own, so the job also checks the four smoke markers.
  # One job for both images keeps the window in which croft-api and croft-web differ short.
  # On the test path the run ends here (no Release); `base` (item 2) follows on both paths.
  tag:
    name: Tag
    needs: [image, smoke]
    runs-on: ubuntu-latest
    timeout-minutes: 10
    permissions:
      contents: read
      packages: write
```

**Steps.** Use the same pins as the rest of the file:
1. download-artifact with `pattern: digest-*`, `path: digest` and `merge-multiple: true`;
2. download-artifact with `pattern: smoke-*`, `path: smoke` and `merge-multiple: true`;
3. Set up Buildx;
4. Log in to GHCR;
5. `Tag the tested digests`, with `set -euo pipefail` and the script below.

```bash
# 1. Every leg passed for exactly the digest recorded in this attempt (fail closed).
for app in api web; do
  IFS=$'\t' read -r image version digest < "digest/$app.tsv"
  for arch in amd64 arm64; do
    marker="smoke/$app-$arch.digest"
    [[ -f "$marker" ]] || { echo "::error::no passing smoke leg for $app/$arch"; exit 1; }
    [[ "$(cat "$marker")" == "$digest" ]] || { echo "::error::smoke $app/$arch ran $(cat "$marker"), not $digest"; exit 1; }
  done
done

# The run's own tag is $image:$version (X.Y.Z, X.Y.Z-pre, or ci-test-<sha7>): no other run writes
# it, so it is checked strictly. X.Y and latest are shared between releases (last writer wins,
# README), so they are only reported.
digest_of() {  # the sha256 of a tag's raw manifest bytes; fails (prints nothing) if it doesn't exist
  docker buildx imagetools inspect --raw "$1" > raw.json || return 1
  echo "sha256:$(sha256sum raw.json | cut -d' ' -f1)"
}
# Callers print the error themselves: `got=$(digest_of …)` captures stdout, so an ::error:: line
# printed inside the function would be swallowed (GLM r2 I1).

# 2. Before any push: what imagetools would publish must be the tested bytes, for both images.
for app in api web; do
  IFS=$'\t' read -r image version digest < "digest/$app.tsv"
  mapfile -t tags < "digest/$app.tags"
  own="$image:$version"
  printf '%s\n' "${tags[@]}" | grep -qxF "$own" || { echo "::error::the run's own tag $own is not among the recorded tags"; exit 1; }
  for t in "${tags[@]}"; do
    [[ "$t" == "$image:"* ]] || { echo "::error::'$t' is not a tag of $image"; exit 1; }
  done
  # --dry-run prints the bytes it would push plus one newline (fmt.Printf("%s\n", dt)): drop it.
  would_be="sha256:$(docker buildx imagetools create --dry-run --tag "$own" "$image@$digest" | head -c -1 | sha256sum | cut -d' ' -f1)"
  [[ "$would_be" == "$digest" ]] || { echo "::error::imagetools would publish $would_be for $image, not the tested $digest"; exit 1; }
done

# 3. Push the tags, then read them back: the own tag strictly, the shared ones as a notice.
for app in api web; do
  IFS=$'\t' read -r image version digest < "digest/$app.tsv"
  mapfile -t tags < "digest/$app.tags"
  own="$image:$version"
  args=(); for t in "${tags[@]}"; do args+=(--tag "$t"); done
  docker buildx imagetools create "${args[@]}" "$image@$digest"
  for t in "${tags[@]}"; do
    got=$(digest_of "$t") || { echo "::error::$t does not exist"; exit 1; }
    echo "$t -> $got"
    if [[ "$got" != "$digest" ]]; then
      if [[ "$t" == "$own" ]]; then echo "::error::$t points at $got, not the tested $digest"; exit 1; fi
      echo "::notice::$t points at $got: another release tagged it after this one (shared tag, last writer wins)"
    fi
  done
done
```

**What is checked, exactly** (MiMo r2 I1):
- **The run's own tag** (`$image:$version`, which is `X.Y.Z` on a release and `ci-test-<sha7>` on the
  test path) must be in the recorded list and must resolve to the tested digest. Otherwise the job
  fails.
- **The shared tags** `X.Y` and `latest` are pre-checked with the same bytes (one push writes the
  same `dt` to every tag). After the push they are only reported, because a concurrent newer release
  may legitimately have moved them.
- **The read-back hashes the raw bytes** (`imagetools inspect --raw` into a file; `$(…)` would strip a
  trailing newline). It does not use `{{json .Manifest}}`'s `digest`, which buildx synthesises
  (MiMo r2 M4).
- **H1 must show that `.tsv`'s `version` is `ci-test-<sha7>` on the test path** (metadata-action's
  `version` output). If it isn't, that is a finding: stop and report, don't adapt the check.

Then write a step summary line per tag (the log lines above are what the controller collects). Also print `docker buildx version` in the log: the CLI
floats with the runner image, and the pre-check is what makes that safe.

**Why one source keeps the digest, and why the pre-check is exact** (cite in the commit message;
docker/buildx at tag **v0.39.1**, the version on `ubuntu-latest` today):
- **Docs** (docs.docker.com/reference/cli/docker/buildx/imagetools/create/): "If only one source is
  specified and that source is a manifest list or image index, create performs a carbon copy."
- **Source, `util/imagetools/create.go`, `combine`:** `// on single source, return original bytes`
  / `if len(srcs) == 1 && len(ann) == 0 {` … `case images.MediaTypeDockerSchema2ManifestList,
  ocispecs.MediaTypeImageIndex:` … `return dts[0], srcs[0].Desc, srcMap, nil`.
- **Source, `filterPlatforms`:** with no `--platform` it returns the bytes unchanged
  (`// all platforms matched, no need to rewrite index`). The one exception is when it pulls in a
  BuildKit attestation manifest (`application/vnd.docker.attestation.manifest.v1+json`) as a
  referrer of a platform manifest. This build has none (`provenance: false`, `sbom: false`). Our
  attestation's subject is the index, and live, the platform manifests have neither referrers nor a
  fallback tag.
- **The pre-check:** `commands/imagetools/create.go` handles `--dry-run` with `fmt.Printf("%s\n", dt)`
  and returns before any push. These are exactly the bytes a real create pushes, plus one newline,
  so `head -c -1 | sha256sum` is the digest it would publish.
- **So the rules are:** exactly one source, no `--annotation`, no `--platform`. Any change in
  buildx now fails the job **before** a tag exists (GLM F1, MiMo F2). The read-back loop stays as a
  second check.
- **The residual, stated honestly:** if a push itself fails half-way (a registry error between two
  tags), some tags may exist. Each of them points at the tested, signed digest: the pre-check
  passed, and every tag gets the same bytes.
- **A failure between the two images** leaves `croft-api` at N and `croft-web` at N-1 until
  "Re-run failed jobs" repairs it. Both are tested images, but the pair is mixed (GLM r2 M2).

### 1e. `release` needs `tag`

`needs: [image, smoke, tag]`; nothing else in the job changes.
- `release` deploys nothing (Flux reads tags and branches, not Releases), so it gets no extra guard.
  The markers guard `tag`, and item 2 guards `base` (MiMo F1, partly declined for `release` for
  that reason).
- `gh release create` is not re-run-safe: it fails if the Release exists. That doesn't block
  deployment because `base` no longer waits for `release` (item 2).

### Evidence for item 1 (from H1-H4, into the final evidence commit)

Use `--paginate` on every `gh api …/versions` call: a run leaves about five versions per image, so
one page can miss the digest (GLM F14). `<sha7>` is the dispatched commit's short sha.

**1. Green test path (H1).** Quote:
- the job table from
  `gh run view <id> --repo stevedcc/croft --json jobs --jq '.jobs[] | [.name, .conclusion, .startedAt, .completedAt] | @tsv'`.
  `Tag` must start after the last of the four `Smoke` legs completed;
- for both `croft-api` and `croft-web`:
  `gh api --paginate '/users/stevedcc/packages/container/croft-<x>/versions' --jq '.[] | select(.metadata.container.tags | index("ci-test-<sha7>")) | [.name, .created_at, .updated_at] | @tsv'`.
  `.name` must equal the digest in the run's `digest-<x>` artifact and step summary, and
  `created_at` must be before the smoke legs, because the version was pushed by digest. If
  `updated_at` doesn't move on tagging, say so;
- `cosign verify ghcr.io/stevedcc/croft-<x>:ci-test-<sha7> --certificate-identity-regexp '^https://github\.com/stevedcc/croft/\.github/workflows/release\.yml@refs/' --certificate-oidc-issuer https://token.actions.githubusercontent.com`
  and `gh attestation verify oci://ghcr.io/stevedcc/croft-<x>:ci-test-<sha7> --repo stevedcc/croft`
  both pass for both images;
- the `docker buildx version` line from the `Tag` log.

**2. Break-it-once A: a red smoke, a lone `tag` re-run, then the flake recovery** (MiMo F7a, F7b).
- **The throwaway commit** sets the probe step's
  `EXPECTED_VERSION: ${{ github.run_attempt == 1 && format('{0}-broken', needs.version.outputs.app) || needs.version.outputs.app }}`.
  Hand-off H2.
- **Attempt 1:** all four `Smoke` legs fail ("the image reports version …") and `Tag` is skipped.
  For both packages, no version carries `ci-test-<sha7>`:
  `gh api --paginate … --jq '.[] | select(.metadata.container.tags | index("ci-test-<sha7>")) | .name'`
  prints nothing. Don't use `length`: with `--paginate`, `--jq` runs per page and prints one `0`
  per page. The untagged index named after the recorded digest exists
  (`select(.name == "<digest>") | .metadata.container.tags` gives `[]` or only a `sha256-…` tag).
- **Attempt 2:** re-run **only** `Tag`
  (the controller, in H2). Quote what GitHub
  does, skipped or run. If it ran, the marker check must refuse ("no passing smoke leg"). Either
  way, `ci-test-<sha7>` is still absent.
- **Attempt 3:** "Re-run failed jobs" (the controller, in H2). The smoke legs pass (attempt ≠ 1), and `Tag` tags
  **the same digest** as attempt 1: quote the `.tsv` digest from both attempts and the tag's
  `.name`. This proves the README's flake-recovery promise.
- **Revert** the throwaway commit with `git revert`, keeping both in history so the cited sha stays
  reachable.

**3. Break-it-once B: the graph alone does not gate** (MiMo F7b).
- **The throwaway commit** sets `tag`'s `needs: [image]` (smoke not awaited) and
  `EXPECTED_VERSION: ${{ needs.version.outputs.app }}-broken`. Hand-off H3.
- **Expected:** `Tag` runs and fails on the marker check ("no passing smoke leg …"), whether it
  started before or after the legs failed. No `ci-test-<sha7>` tag exists.
- **Revert** the throwaway commit.

**4. Break-it-once C: the pre-check refuses a re-written index** (GLM F13).
- **The throwaway commit** adds `--annotation 'index:org.croft.break=1'` to **both** the `--dry-run`
  and the real `create` in step 3 of the script. An annotation forces buildx off the carbon-copy
  path. Smoke stays healthy. Hand-off H4.
- **Expected:** `Tag` fails with "imagetools would publish sha256:… not the tested …", and no
  `ci-test-<sha7>` tag exists for either image.
- **Revert** the throwaway commit.

**5. actionlint** on all workflows, before and after (GLM F12). Run it the way brief 18b did: `go
run github.com/rhysd/actionlint/cmd/actionlint@<a version at least two weeks old>`, or the release
binary in the scratch directory with its checksum verified. No container with a bind mount
(AGENTS.md "Containers"). Also run `shellcheck` on the `tag` script if it is installed; say so if it
isn't.

## Item 2: the k8s base follows a branch that only a tested, tagged release moves

The flux repo's `croft` GitRepository will follow `ref.branch: released` instead of
`semver: ">=0.6.8"` (owner actions 1-2). Release.yml moves that branch, forward only, once both
images carry the release's tags.

**Alternatives considered:**
- **Moving a git tag:** the `protect release tags` ruleset forbids `update` on `refs/tags/v*`.
- **A non-`v` "verified" tag:** Flux's semver ref can't select it. A moving non-`v` tag with
  `ref.tag` would work in Flux, but a moving tag is worse practice than a branch.
- **Creating `vX.Y.Z` at the end of a green run:** this would redesign the trigger and
  `auto-release.yml`.

**Why a branch works:** the branch rulesets cover only `~DEFAULT_BRANCH`, so `GITHUB_TOKEN` with
`contents: write` may create and fast-forward `released`.

**Open risk the implementer must test, not assume** (coordinator fact 4): GitHub may refuse a ref
update from `GITHUB_TOKEN` that brings in workflow-file changes ("refusing to allow a GitHub App to
create or update workflow … without `workflows` permission"). `GITHUB_TOKEN` can't hold that
permission.
- **Evidence it may be fine:** bot-created **tags** at workflow-changing commits worked: v0.7.10
  (`codeql.yml`, `scorecard.yml`), v0.7.11 (`release.yml`), v0.7.18 (`codeql.yml`,
  `scorecard.yml`).
- **Unknown:** whether a **branch** fast-forward over such commits is refused. Evidence step 2
  tests exactly that. **If GitHub refuses, stop and report (rule 8)**: do not switch to a token,
  another API or a tag on your own. The owner decides (owner action 4).

**The job.** It runs on both paths (GLM F8), so the script runs before production depends on it.
The test path moves the throwaway branch `ci-test-released`. It needs `tag`, not `release` (GLM
F2): a Release-API failure must not leave images N on base N-1. Images go first, because an old
base with a new image only delays a rollout, while a new base with old images breaks the pods it
replaced.

```yaml
  # The k8s base for production: the flux repo's `croft` GitRepository follows `released`.
  # Moves only after both images carry this run's tags (checked here, not trusted from `needs`),
  # only forward, and only for stable tags; the test path moves `ci-test-released` instead.
  base:
    name: Move the released branch
    if: ${{ !startsWith(github.ref, 'refs/tags/v') || !contains(github.ref_name, '-') }}
    needs: [tag]
    runs-on: ubuntu-latest
    timeout-minutes: 5
    permissions:
      contents: write
      packages: read
    env:
      BRANCH: ${{ startsWith(github.ref, 'refs/tags/v') && 'released' || 'ci-test-released' }}
```

The `if:` skips prerelease tags only: a stable tag or a branch runs.

**Steps:** download-artifact `digest-*` (merge-multiple), then Set up Buildx, then Log in to GHCR,
then one script step with `GH_TOKEN: ${{ github.token }}` and `set -euo pipefail`. The script:
- **Guard (MiMo F1, r2 I1, r2 M3).** For `api` and `web`, read `digest/<app>.tsv`. **The run's own
  tag** `$image:$version` must resolve to the recorded digest, using the same `digest_of` as `tag`
  (raw bytes into a file, then `sha256sum`). Shared tags (`X.Y`, `latest`) are not checked here: a
  newer release may own them by now.
  - A missing tag fails with `::error::<ref> does not exist`. The caller prints it
    (`got=$(digest_of "$own") || { echo "::error::$own does not exist"; exit 1; }`), because
    `$(…)` would swallow a line printed inside the function (GLM r2 I1).
  - A wrong digest fails with `::error::<ref> points at <got>, not the tested <digest>`.
  - So a lone re-run of `base` after a red `tag` moves nothing.
- **The target commit.**
  - On a tag: `target=$(gh api "repos/$GITHUB_REPOSITORY/commits/$GITHUB_REF_NAME" --jq .sha)`.
    This peels an annotated tag to its commit; don't rely on `GITHUB_SHA`'s meaning for tag refs
    (GLM F11).
  - On a branch: `target=$GITHUB_SHA`, the commit the run built (the branch may have moved since).
- **Up to 3 attempts, then a race is an error** (MiMo F5, GLM F9):
  1. `current=$(git ls-remote "https://github.com/$GITHUB_REPOSITORY" "refs/heads/$BRANCH" | cut -f1)`.
     The repo is public. Empty output with exit 0 means the branch is missing, and a non-zero exit
     fails the job. No error-text sniffing.
  2. **Missing:** `gh api -X POST "repos/$GITHUB_REPOSITORY/git/refs" -f ref="refs/heads/$BRANCH" -f sha="$target"`.
     On success, done. On failure, start the next attempt: someone else created it, so compare
     against theirs.
  3. **Present:**
     `status=$(gh api "repos/$GITHUB_REPOSITORY/compare/$current...$target" --jq .status)`.
     - `identical` → notice, done.
     - `ahead` →
       `gh api -X PATCH "repos/$GITHUB_REPOSITORY/git/refs/heads/$BRANCH" -f sha="$target" -F force=false`.
       This is fast-forward only. On success, done; on failure, start the next attempt.
     - `behind` → `::notice::` "an older release finished after a newer one; $BRANCH stays at
       $current", done.
     - `diverged` → `::error::`, exit 1. Releases are commits of linear `main`, so this means
       something is wrong.
     - anything else (`*)`) → `::error::unexpected compare status '$status'`, exit 1. The REST
       API's enum has only the four above, but a green job that didn't move the branch must be
       impossible (GLM r2 M1).
  4. After 3 attempts without success → `::error::`, exit 1. Quote the last `gh api` error in the
     log: if it names the `workflows` permission, that is the open risk above.
- **Step summary:** `$BRANCH: <old> -> <new> ($GITHUB_REF_NAME)`.

### Evidence for item 2 (from H5-H7, into the final evidence commit)

1. **H5: the first run with this commit creates `ci-test-released`.** Quote `base`'s log and
   `git ls-remote origin refs/heads/ci-test-released`, whose sha equals the dispatched commit.
2. **The fast-forward over a workflow change (H7).** H7's commit (revert of D, then item 3) is the
   target, so the range from H5's commit changes `release.yml`'s content (item 3's header comment)
   as well as containing D and its revert.
   - `base` must fast-forward `ci-test-released` across that range. Quote the `compare` status
     `ahead`, the new sha, and the non-empty `git diff --stat` above.
   - If GitHub refuses with the `workflows` permission message, stop and report with the run URL.
3. **Break-it-once D: the guard refuses untagged images.**
   - **The throwaway commit** sets `base`'s `needs: [image]` and makes smoke fail
     (`EXPECTED_VERSION: …-broken`), so `tag` never runs. Hand-off H6.
   - **Expected:** `base` fails with `::error::ghcr.io/stevedcc/croft-api:ci-test-<sha7> does not exist`,
     and `ci-test-released` doesn't move: quote `git ls-remote` before and after.
   - **Revert** the throwaway commit at H7, together with item 3 (step 2).
   - **Not covered by a break-it-once** (GLM r2 M7, accepted): the guard's wrong-digest branch, and
     `behind` on a real move. The guard's two branches share `digest_of` and differ only in the
     comparison. `behind` is checked read-only through the compare API (step 4). Say so in the
     evidence commit.
4. **The `behind` and `ahead` paths against the live API, read-only (the controller, in H5):** `compare` for
   `v0.7.13...v0.7.15` (`ahead`) and `v0.7.15...v0.7.13` (`behind`) and quote the statuses.
5. **actionlint** again.
6. **Finally:** the controller deletes `ci-test-released` (H8).
7. **The stable path is verified by the controller at the next stable release:**
   `git ls-remote origin refs/heads/released` must equal `git rev-parse vX.Y.Z^{commit}`. Say
   that in the commit message.

## Item 3: docs

**The `release.yml` header comment.** State what runs when, and what a failure means (MiMo F3, GLM
F5):
- **Order:** images are pushed by digest, smoke-tested, then tagged, and then `release` and `base`
  run.
- **Nothing is tagged on GHCR, and `released` doesn't move, unless all four smoke legs passed on
  that digest in this run** (in this or an earlier attempt: a leg's marker from a passing attempt
  stays). So a red smoke ships nothing (MiMo r2 M1).
- **A `tag` failure can leave some tags** (1d's residual). Each points at the tested, signed digest,
  because the pre-check ran before any push.
- **A failure after `tag`** (`release` or `base`) leaves tested, signed images deployed, so the run
  is red with the release live. Repair it with "Re-run failed jobs".
- **Why `tag` is one job, why it checks the markers, and why it runs the dry-run pre-check:** say it
  in one line each.

**README "Releases":**
- **Rewrite the "Before anything is released" sentence:** no tag (`X.Y.Z`, `X.Y`, `latest`,
  `ci-test-<sha>`) exists on GHCR until every smoke leg passed, so Flux deploys nothing from a red
  run. Add the post-`tag` case above.
- **A red run leaves an untagged index on GHCR.** It is harmless, and there is no clean-up.
- **A red release:**
  - Its `vX.Y.Z` git tag stays, because the ruleset protects it.
  - If the failure was a flake, use **Re-run failed jobs**: smoke runs again, and `tag` tags the
    same tested digest.
  - **Re-run all jobs** is safe for production too: it rebuilds, and the new digest is smoke-tested
    again before anything is tagged. But on a run whose GitHub Release already exists, it re-tags
    `X.Y.Z` to the new digest, and `GitHub Release` then fails (the Release exists), so the run ends
    red. The Release body and its bundle assets still name the old digest. Prefer "Re-run failed
    jobs" (GLM r2 M3).
  - Otherwise, fix it on `main` and release the next patch. `auto-release` counts from the highest
    git tag, so the red version number is skipped.
- **Never dispatch, and never re-run in any form, a `release.yml` run whose workflow predates this
  change** (GLM F4, MiMo r2 I2). A dispatch on an old tag uses that tag's old workflow file. Re-running
  an old run uses the file of that run's commit, and the old file tags before smoke.
  - "Re-run all jobs" on, say, v0.7.16's red run (re-runnable for 30 days) rebuilds and pushes
    `0.7.16`, `0.7` and `latest` before its smoke legs, all over again.
  - Flux is unaffected, because its ImagePolicy picks the highest semver tag. But `latest` and `0.7`
    would land on an untested digest.
  - **Mitigation:** this rule in the README, plus owner action 5. No check can be added to an old
    workflow file, so it is guidance.
- **The `released` branch:**
  - what moves it, and that production's k8s base follows it **from the moment the flux repo points
    at it** (MiMo F4);
  - "hold a version" now means suspending the ImageUpdateAutomation and pinning the GitRepository
    (`tag: vX.Y.Z`).
- **`latest` and `X.Y`** follow whichever release's `tag` job finished last. Two releases running at
  once can leave them on the older version (MiMo F6, GLM F6). Flux is unaffected: the ImagePolicy
  picks the highest semver tag, and `released` only moves forward. There is no `concurrency:`
  group, because a group keeps one pending run and would cancel a queued release.
- **The test path paragraph:**
  - `ci-test-<short sha>` too appears only after its smoke legs passed;
  - a test build also moves the branch `ci-test-released`, never `released`. Delete
    `ci-test-released` after testing (GLM r2 M6).
- **0.7.14, 0.7.15 and 0.7.16 were deployed without a passing smoke run.** List them in the README
  as untested releases (GLM r2 M8).

AGENTS.md already points at README "Releases"; no change there.

## Finally

Run the API and Web suites once after the last change (`dev/with-suite-lock.sh dotnet test
tests/Croft.Api.Tests --no-build`, same for `tests/Croft.Web.Tests`). Put the summary lines in your
report: nothing in `src/` changed, and this shows the tree is still green. Then
`requesting-code-review`.

In the report, list:
- every run URL with its attempt numbers;
- what the controller must do at H8 (delete `ci-test-released`, push, open the draft PR);
- the owner actions below.

## Owner actions (not the agent's; the orchestrator relays them)

1. **Before the merge (a precondition of merging the PR, GLM r2):** create `released` at the commit
   of the newest stable tag, which is what the base follows today (v0.7.18 now):
   `gh api -X POST repos/stevedcc/croft/git/refs -f ref=refs/heads/released -f sha=$(git rev-parse vX.Y.Z^{commit})`.
   Owner, or the orchestrator with the owner's yes. Otherwise a red first release after the merge
   repeats the incident with nothing to switch to (GLM F3, MiMo F4).
   - Between this and the merge, a release made with the old workflow leaves the base where it is
     while the images move ahead. That is the safe direction: an old base with a new image only
     delays a rollout. The first release after the merge moves the base again.
2. **Then, still before the merge,** in `~/sites/flux/bootstrap/apps/crawford-dev.yaml`, GitRepository
   `croft`: replace `ref: semver: ">=0.6.8"` with `ref: branch: released`, and update its comments
   (the header's "the base follows the tag by semver", and "To hold a version, replace this with
   `tag: vX.Y.Z`", which stays true). Check that the `croft` GitRepository is Ready on `released`
   before merging.
3. **Recommended:** a ruleset on `refs/heads/released` with `deletion` and `non_fast_forward` only.
   No `update`, `pull_request` or `required_status_checks` rule: any of those blocks the workflow
   (GLM F10).
4. **If item 2's evidence shows GitHub refusing the fast-forward** (no `workflows` permission for
   `GITHUB_TOKEN`), decide between:
   - a GitHub App or fine-grained token with `contents` and `workflows` write, as a secret for the
     `base` job only;
   - a moving non-`v` tag `released` with Flux `ref.tag`, if tags are not refused (bot tags at
     workflow-changing commits have worked);
   - moving tag creation to the end of a green release run, which redesigns `auto-release.yml`.
5. **After the merge, never re-run (in any form) or dispatch a `release.yml` run from before the
   merge,** red v0.7.14-v0.7.16 included: the old workflow tags before smoke. Their runs stay
   re-runnable for 30 days after they ran.
   - **Optional, the owner's call (GLM r2 M8):** delete those pre-merge runs (`gh run delete <id>`)
     so they can't be re-run at all. This loses their logs, including the record of the #135
     incident, so keep the red runs' URLs and failing lines in #135 first.
6. **`~/sites/crawford.dev`:**
   - its README ("A Croft release deploys itself") and `kustomization.yaml`'s comment on `croft`
     describe the base ref;
   - `fetch-croft-base.sh` takes a tag. For a local diff, the `released` base is
     `https://github.com/stevedcc/croft/archive/refs/heads/released.tar.gz`.

## Review dispositions

Every round-1 finding gets one line here, including those folded in without a citation (MiMo r2 I3).

MiMo r1:
- **F1:** smoke markers (1c, 1d), the guard in `base`, and break-it-once A and B. Declined for
  `release` (1e).
- **F2:** the dry-run pre-check (1d).
- **F3:** item 3 wording.
- **F4:** owner actions 1-2, and the README.
- **F5:** the 3-attempt loop (item 2).
- **F6:** documented in item 3.
- **F7a/b:** break-it-once A and B. **F7c:** one `tag` job. **F7d:** the controller proves the
  stable path.
- **F8:** the workaround-register reasoning in the facts section, now with its reasons (r2 I4).
- **F9:** line numbers are for the 52f90e0 tree only, and commit messages cite jobs and steps by
  name (top of the brief).

GLM r1:
- **F1:** the pre-check.
- **F2:** `base` needs `tag`.
- **F3:** owner action 1.
- **F4:** the markers, the README re-run guidance, and the never-dispatch-or-re-run rule (extended
  by r2 I2).
- **F5:** item 3.
- **F6:** documented.
- **F7:** the single `tag` job (1d).
- **F8:** `base` runs on the test path (H5-H7).
- **F9:** the loop.
- **F10:** owner action 3.
- **F11:** the commit is peeled through the commits API.
- **F12:** actionlint.
- **F13:** break-it-once C.
- **F14:** `--paginate`.
- **F15:** `overwrite: true`.
- **F16:** the facts are updated (v0.7.16 red and deployed, the precondition met, v0.7.17/18 green,
  lines re-anchored after merging 52f90e0).
- **F17:** buildx citations are at tag v0.39.1 (1d).

MiMo r2:
- **I1:** strict check for the own tag only; shared tags reported (1d, `base` guard).
- **I2:** the never-re-run rule and owner action 5.
- **I3:** this section.
- **I4:** settled by the owner's decision of 2026-12-05 (no register entries: these are safety
  checks), recorded in the facts section.
- **M1:** item 3 wording.
- **M2:** the hand-off one-liners (log lines, `--attempt`, a refused lone re-run, a leftover
  `ci-test-released`).
- **M3:** `digest_of`'s error text, and the stop rule at any hand-off.
- **M4:** the raw-bytes read-back, and the newline comment.
- **M5:** the controller pushes the reported sha.

GLM r2 (reviewed 8e5aa7b):
- **I1:** callers print the `::error::` (1d, `base` guard). H6's expected text is now obtainable.
- **I2:** item 3 is committed at H7, so H7's range changes `release.yml` content; H7 quotes the
  non-empty diff.
- **M1:** the `*)` arm in `base`.
- **M2:** the mixed api/web state, documented next to 1d's residual.
- **M3:** README: "Re-run all jobs" on a released tag ends red at `GitHub Release`, and the Release
  keeps the old digest.
- **M4:** H2's rule if attempt 3 doesn't re-run the legs: report and stop, no improvised recipe.
- **M5:**
  - (a) amendment history fixed;
  - (b) **rejected as of 4ae9102.** At 8e5aa7b the disposition said action 6, which was right then.
    Round 5 removed the register action, so the never-re-run rule is now owner action 5 and the
    disposition says 5;
  - (c) "Two things";
  - (d) the per-page `length` replaced by a listing that must be empty;
  - (e) `gh run rerun --job <job id>`;
  - (f) the `tag` comment mentions the `sha256-…` fallback tag.
- **M6:** README, and clean-up at any stop.
- **M7:** noted in item 2's evidence.
- **M8:** an optional owner action, and the untested 0.7.14-0.7.16 in the README.
- **M9:** the final tree is the one H7 dispatched.
- **Cheap additions:** `databaseId` in the job table; `ls-remote` of `released` and
  `ci-test-released` before and after each run.
- **Upgrade path:** owner actions 1-2 are now preconditions of the merge.

## Out of scope

- `auto-release.yml`: it still tags first and dispatches. The gate is in release.yml and the
  `released` branch.
- Cleaning up untagged GHCR versions. GHCR has no retention by default and storage for public
  packages is free; a clean-up is a separate decision.
- Ordering `latest`/`X.Y` across concurrent releases: documented in item 3, not fixed.
- Pinning buildx (`setup-buildx-action` `version:`). The dry-run pre-check makes a changed buildx
  fail before any tag exists; a pin would add a Renovate-maintained version without adding safety.
- Dockerfiles, `src/`, cosign/attestation changes, and any repository setting or ruleset.
