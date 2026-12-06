# Brief 20b: a release reaches production only after its smoke tests pass (issue #135)

*Amendment history, by commit. The round numbers are the commit subjects; "round 5" is the review
round on d6078a8, and no commit carries it.
- 1f07228: the first draft, against f51a113.
- 2851836 "round 2 (GLM r1 + MiMo r1)": #137's notes for #135, and origin/main 52f90e0 merged in.
- d71a384 "controller runs pushes and dispatches": the implementer never touches GitHub (H1-H8).
- 8e5aa7b "round 3 (MiMo r2)": the own tag checked strictly, re-running pre-change runs, the
  dispositions and the register reasoning.
- 4ae9102 "owner decision on the register" (2026-12-05).
- d6078a8 "round 4 (GLM r2)": error text outside `$(…)`, and item 3 moved into H7.
- 2d395bb "round 6 (GLM r5 + MiMo r5)": the first cut-over procedure.
- 78c30da "round 7 (GLM r6 + MiMo r6)":
  - item 4: `auto-release.yml` refuses to tag a commit without the gate;
  - the cut-over rebuilt on item 4, with a race-free freeze that also disables `release.yml`,
    rechecks at every step, and an abort path;
  - the false statements about main corrected.
- 62fa6b5 "round 8 (GLM r7 + MiMo r7)":
  - H7b's expected output is computed from the real `Decide`;
  - the ungated-commit rule names re-runs of pre-merge `auto-release.yml` runs;
  - the cut-over rechecks without syncing, persists `T`, and reads only remote state;
  - item 4's test is self-contained in a temporary repository;
  - the minors.
- e996616 "round 9 (GLM r8 + MiMo r8)":
  - every helper checks each step itself, because `set -e` is ignored in functions used as
    conditions;
  - `T` is fixed when `release.yml` is disabled, and the seed refuses a newer tag or one without
    images;
  - the minors.
- af6f3b5 "round 10 (GLM r9 + MiMo r9)":
  - item 5: the cut-over helpers become a tested file in the repo, which the owner sources;
  - `T` is the newest stable tag with both images, so there is no deadlock and no override flag;
  - `quiet` selects runs by workflow file, after checking that both workflows exist;
  - the minors.
- 5d23fe4 "round 11 (GLM r10 + MiMo r10)":
  - the controller's process decision: item 5 specifies a behaviour contract per helper, plus the
    required test cases and the stub's fidelity, instead of bash in prose. The implementer writes
    the code, and the code review audits the real bash;
  - the owner procedure's sub-shell handling is fixed (MiMo r10 I3);
  - the minors.
- a608c1d "round 12 (GLM r11 + MiMo r11)":
  - `newest_with_images` stops on any half-imaged tag;
  - the both-contexts rule covers every helper;
  - the stub is specified as a table from gh's real behaviour;
  - an empty `ci` listing is refused;
  - a helper's output is captured only by a plain assignment on its own line (`V=$(helper)`),
    never inside a larger command;
  - pause, resume and clean-up are defined;
  - the minors.
- 49fd4cd "round 13 (GLM r12 + MiMo r12)": both reviewers ready;
  - `wait_quiet`'s waits are asserted;
  - the stub's `null` rule is stated as gh's;
  - the minors.
- This commit, "final fold (GLM r13 + MiMo r13)". No further review round; the code review audits
  the implementation. It folds:
  - the stub's `--jq` rule for non-scalars, and gh's error body;
  - `tag_next_patch`'s refusals assert that nothing was tagged;
  - `wait_quiet`'s traces are pinned;
  - two more break-it-once checks;
  - the minors.

**Main since 52f90e0** (verified at cb26bbf, 2026-12-05): about 25 commits over about 80 files:
- `src/`, `tests/`, `AGENTS.md`, `README.md` and `docs/`, including briefs 20a and 21a;
- `scorecard.yml` and two `k8s` docs files.

They do **not** touch `release.yml`, `auto-release.yml` or any `k8s/*.yaml`. So the branch must
merge `origin/main` before H1 (see "Precondition").*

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
evidence goes into one final empty commit "Brief 20b: release-gate run evidence"**, after H7, and
your final report repeats it.
- `git diff --cached --quiet` must succeed first (nothing staged: AGENTS.md rule 9).
- Write the message to a file outside the tree, in `/tmp` (for example `/tmp/20b-evidence.msg`).
- Then `git commit --allow-empty -F /tmp/20b-evidence.msg`, and delete the file.

**Item order:** item 1 is committed at H1, item 2 at H5, and items 3, 4 and 5 at H7.

What the controller does, and never more:
- pushes exactly the sha you report as `brief/20b`, over SSH: you commit on the local branch
  `brief/20b` of your own worktree and report its full sha; the controller fetches that commit from
  your worktree into its clone and runs `git push origin <sha>:refs/heads/brief/20b` (the API and
  OAuth tokens can't push workflow files; your own remotes are read-only);
- dispatches `gh workflow run release.yml --repo stevedcc/croft --ref brief/20b -f test_tag=ci-test`,
  and at H7b `gh workflow run auto-release.yml --repo stevedcc/croft --ref brief/20b -f sha=<full sha> -f dry_run=true`
  (a dry run tags nothing);
- re-runs the jobs you name. A lone job goes through the API, so GitHub's reason comes back if it
  refuses: `gh api -X POST repos/stevedcc/croft/actions/jobs/<databaseId>/rerun`. `gh run rerun --job`
  drops the reason (cli/cli `rerun.go` maps a 403 to "job N cannot be rerun"; MiMo r6 M6);
- reads with `gh api … --paginate`, `gh run view` (including `--log`), `gh run download`,
  `git ls-remote`, `cosign verify` and `gh attestation verify`;
- deletes `ci-test-released`: at H8, at any stop, and a leftover one before H5. Those are the only
  times.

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
  and after the run. `released` must stay absent from H1 to H8: the owner's cut-over (owner steps
  0-8) starts only after H8's report. If `released` appears during the hand-offs, stop and report;
  nothing in the workflow may create it on the test path;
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
- **H2, break-it-once A: one run, several attempts.** You commit throwaway A. The controller pushes
  and dispatches.
  - **What GitHub documents** ("Re-running workflows and jobs"): "When you re-run failed jobs or a
    specific job, GitHub also re-runs the jobs that depend on them. Jobs that aren't included keep
    their outputs from the previous attempt". So a lone `Tag` re-run leaves the red smoke legs as
    they are, and the marker check must refuse. gh's own help says "including dependencies", which
    reads the other way; the docs sentence is the one that counts (MiMo r6 M5).
  - **Step a:** after attempt 1, the controller collects the outputs, then re-runs only `Tag` through
    the API, with the `databaseId` from the job table.
  - **Branch a1, GitHub accepts the lone re-run.** That is attempt 2. Collect the outputs. Then run
    `gh run rerun <id> -R stevedcc/croft --failed`, which is attempt 3.
  - **Branch a2, GitHub refuses it.** The controller reports the API's message. No attempt was
    created, so the `--failed` re-run is attempt 2.
  - **Step b:** after the `--failed` attempt, collect the outputs. It must have re-run both the four
    smoke legs and `Tag`.
  - **Branch b2, it didn't.** The controller reports what GitHub did. Then the defined fallback, and
    nothing else: dispatch the same head again (still throwaway A), and after that run's attempt 1
    fails, `--failed` directly. That second run is the flake-recovery evidence. If it fails too, you
    record a finding against the README's promise and stop.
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
- **H7, the `workflows`-permission test, and the final tree.** You commit the revert of D, then
  **item 3**, then **item 4**, then **item 5** (offline, but its files are in `.github/scripts/`,
  which the final-tree rule covers), so that the range `base` fast-forwards over changes `release.yml`'s
  content for real (the header comment and the gate marker), not just a change and its revert (GLM
  r2 I2). The controller pushes and dispatches.
  - `base` must fast-forward `ci-test-released` from H5's commit to this one. **You** run
    `git diff --stat <H5 sha> <H7 sha> -- .github/workflows/release.yml` locally before the H7
    report and quote it; it must be non-empty.
  - **Extra outputs:** `base`'s full log, and `git ls-remote` for `ci-test-released`.
  - **The final tree.** H8 adds only an empty commit. So the merged tree equals H7's dispatched tree
    in `.github/workflows/`, `.github/scripts/` and `k8s/`, as long as main doesn't change those
    paths after H7. Other paths from main are covered by the PR's own `ci` on the merge ref.
    - A review fix that touches any of those paths repeats H7 and H7b on the new head.
    - So does main changing them before the merge: merge it in first (see "Precondition" for how).
- **H7b, auto-release refuses ungated commits (item 4).** No new commit. The controller dispatches
  three dry runs of `auto-release.yml` on `brief/20b`, **one at a time**: they share the
  `auto-release` concurrency group, so a second pending run would cancel the first (GLM r7 Minor 5).
  Each wait for the previous run to complete. The `sha` inputs (full shas):
  - (a) `git rev-parse v0.8.0^{commit}`, a pre-gate release commit;
  - (b) 5e4846d's full sha ("Update NuGet packages", by renovate[bot]), a pre-gate commit.
    - It came in through #151's merge f2a0bab and is now contained in v0.8.1 (hand-tagged
      2026-12-05).
    - The gate is judged before "already released", so the dry run still shows the refusal (GLM r7
      Minor 4).
  - (c) **item 4's commit** (not just "the head": a later fix-up commit would have a different diff,
    GLM r8 M7), a gated commit.
  - **Outputs:** each run's `gh run view <id> --log` lines from the `Check the release gate` and
    `Decide` steps, and `git ls-remote --tags origin` before and after (no new tag).
- **H8, clean-up and PR.** You commit the evidence commit (`--allow-empty`), then report.
  - The controller deletes `ci-test-released` (`git push origin --delete ci-test-released`) and
    pushes `brief/20b`.
  - The controller opens one draft PR. Its eventual merge must be a merge commit.
  - **If the brief stops at any earlier hand-off,** the controller still deletes
    `ci-test-released` (GLM r2 M6).

**Precondition.** The arm64 smoke fix #137 (merge 4c9064a, `--platform` on `docker image inspect`)
is on `origin/main`.
- **Before H1, merge `origin/main` into `brief/20b`.** The branch has 52f90e0, and main has about 25
  commits more. The runs must build main's tree.
- **This is the one statement of the rule: merge, never rebase.**
- Then `grep -n 'docker image inspect' .github/workflows/release.yml` must show `--platform`.

## What the owner saw (facts, verified 2026-12-04, updated 2026-12-05)

- **The red releases that deployed anyway:**
  - v0.7.14 (2026-11-19), v0.7.15 and v0.7.16 (2026-12-04): each release run was **red** (both
    arm64 smoke legs), had no GitHub Release, and production ran it anyway. 0.7.15 showed in the
    footer, and tag `0.7.16` exists on GHCR.
  - v0.7.17, v0.7.18 and v0.8.0 (2026-12-05) released green after #137. More may follow before
    the merge: the cut-over picks `T` by its images at the time (owner step 2.3); it never names
    a version.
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
    `ghcr.io/stevedcc/croft-api:X.Y.Z`;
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
# The sha256 of a tag's raw manifest bytes. `imagetools inspect --raw` prints the bytes with no
# added newline (buildx v0.39.1 util/imagetools/printers.go:67), so the file's hash is the digest.
# Fails, printing nothing, if the tag can't be read: missing, or any registry/auth error.
# THE rule for every call site (here and in `base`): the caller prints the ::error::, because
# `got=$(digest_of …)` captures stdout and would swallow a line printed in here (GLM r2 I1).
digest_of() {
  docker buildx imagetools inspect --raw "$1" > raw.json || return 1
  echo "sha256:$(sha256sum raw.json | cut -d' ' -f1)"
}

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
  docker buildx imagetools create --dry-run --tag "$own" "$image@$digest" > dry.json \
    || { echo "::error::imagetools create --dry-run failed for $image@$digest"; exit 1; }
  would_be="sha256:$(head -c -1 dry.json | sha256sum | cut -d' ' -f1)"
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
    got=$(digest_of "$t") || { echo "::error::$t does not exist or could not be read"; exit 1; }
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
- **The read-back hashes the raw bytes** (`imagetools inspect --raw`, which adds no newline, into a
  file; `$(…)` would strip a trailing newline if there were one). It does not use `{{json .Manifest}}`'s `digest`, which buildx synthesises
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
- the job table (the common hand-off output): `Tag` must start after the last of the four `Smoke`
  legs completed;
- the versions listing (the common hand-off output), for both `croft-api` and `croft-web`: the
  version tagged `ci-test-<sha7>` must have `.name` equal to the digest in the run's `digest-<x>`
  artifact, and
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
- **The lone `Tag` re-run (H2 step a):** quote what GitHub did.
  - **a1, accepted:** `Tag` ran as attempt 2 and failed on the marker check ("no passing smoke leg").
  - **a2, refused:** quote the API's message. No attempt was created.
  - Either way, `ci-test-<sha7>` is still absent.
- **The `--failed` attempt** (number 3 after a1, number 2 after a2): the smoke legs pass (attempt ≠ 1),
  and `Tag` tags **the same digest** as attempt 1. Quote the `.tsv` digest of both attempts and the
  tag's `.name`. This proves the README's flake-recovery promise.
- **The b2 fallback:** if the `--failed` attempt didn't re-run the legs and `Tag`, the evidence comes
  from the second dispatched run instead: its attempt 1 is red, and its `--failed` attempt is green
  with one digest. Say which branch you are reporting, and quote the attempt numbers as GitHub shows
  them.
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
`semver: ">=0.6.8"` (the cut-over, owner steps 0-8). Release.yml moves that branch, forward only, once both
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
  another API or a tag on your own. The owner decides (owner step 10).

**The job.** It runs on both paths (GLM F8), so the script runs before production depends on it.
The test path moves the throwaway branch `ci-test-released`. It needs `tag`, not `release` (GLM
F2): a Release-API failure must not leave images N on base N-1.
- **Why images first:** a new base can need new images (a new env var, a probe path, an
  init-container argument), and that breaks pods at once.
- **The reverse is not free either:** if the release changed the base, new images on the old base
  can fail too. That is why the cut-over avoids both.
- **Within one run, the job order is a gate, not an ordering:** image automation lags up to about 7
  minutes behind the tags, so the base can land first.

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
  - A missing or unreadable tag fails with `::error::<ref> does not exist or could not be read`,
    printed by the caller per the `digest_of` rule in 1d.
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
2. **The fast-forward over a workflow change (H7).** H7's head (revert of D, items 3 and 4) is the
   target, so the range from H5's commit changes `release.yml`'s content (the header comment and
   the gate marker) as well as containing D and its revert.
   - `base` must fast-forward `ci-test-released` across that range. Quote the `compare` status
     `ahead`, the new sha, and the non-empty `git diff --stat` above.
   - If GitHub refuses with the `workflows` permission message, stop and report with the run URL.
3. **Break-it-once D: the guard refuses untagged images.**
   - **The throwaway commit** sets `base`'s `needs: [image]` and makes smoke fail
     (`EXPECTED_VERSION: …-broken`), so `tag` never runs. Hand-off H6.
   - **Expected:** `base` fails with `::error::ghcr.io/stevedcc/croft-api:ci-test-<sha7> does not exist or could not be read`,
     and `ci-test-released` doesn't move: quote `git ls-remote` before and after.
   - **Revert** the throwaway commit at H7, together with items 3 and 4 (step 2).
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
- **THE ungated-commit rule.** It is stated here once; item 4 and owner step 9 point here.
  - **When it binds** (MiMo r8 M5): this README text ships with the merge and states the rule
    without a time limit. For this brief, it binds from the cut-over's freeze (owner step 2) on.
    The time scope is stated only here (GLM r9 M13).
  - **Before the freeze,** hand-tagging main as today is fine: v0.8.1 was such a tag, on the ungated
    cb26bbf.
  - **What an abort does to it:** see "Abort and resume".
  - The bullets below are README text. They name no brief-internal helper or step (GLM r9, outside
    the diff).

  Never, on a commit without the gate:
  - create a `v*` tag, whether by `git push` or through the API (MiMo r9 M6);
  - dispatch `release.yml`;
  - re-run, in any form, a `release.yml` run.

  And never re-run, in any form, an `auto-release.yml` run created from main before the merge
  (GLM r8 M6). Run that way, it is the old auto-release.
  - **Check a commit** with `bash .github/scripts/release-gate.sh <sha>` from a checkout of main
    after this change. Exit 0 means gated.
  - **Why code can't guard this:** "Each workflow run will use the version of the workflow that is
    present in the associated commit SHA or Git ref of the event" (GitHub docs, "Workflows").
    - For a pushed tag, that commit is the "Tip commit pushed to the ref".
    - For `workflow_dispatch`, it is the "Last commit on the `GITHUB_REF` branch or tag" ("Events
      that trigger workflows").
    - A re-run "will also use the same `GITHUB_SHA` (commit SHA) and `GITHUB_REF` (git ref) of the
      original event" ("Re-running workflows and jobs").
    - So a re-run of a pre-merge `auto-release.yml` run runs the **old** auto-release, the one at
      pre-merge main. It has no gate check. At worst (a Renovate commit that no stable tag
      contains, which the old `Decide` still requires) it tags its commit and dispatches the old
      `release.yml` on that tag (MiMo r7 I2, GLM r7 I2, GLM r8 M6).
    - On an ungated commit, every one of these runs the old file, which tags before smoke.
  - **Which re-runs are safe:** those whose run executes a gated workflow file.
    - A `release.yml` run on a gated tag or branch.
    - An `auto-release.yml` run created from main after the merge: its commit is post-merge main,
      which has item 4's check.
    - Any `auto-release.yml` dispatch at a ref of main, old copies included: a dispatch is always a
      dry run, and "Refuse a dispatch that would tag" exits 1 otherwise. All six copies on main
      have that step (GLM r9 M12, verified); copies on unmerged branches were not checked
      (MiMo r8 M6).
  - **What code does guard:** a **new** `auto-release.yml` run from `workflow_run`, whose commit is
    the "Last commit on default branch". After the merge, every such run is the new copy (item 4).
  - **After this change is merged, every path that can tag before smoke is one of the four above:**
    a hand tag, a `release.yml` dispatch, a `release.yml` re-run, and a pre-merge auto-release
    re-run. Before the merge, a new auto-release run does it too; that is why the cut-over freezes
    it (GLM r9 M12).
  - **The old runs:** "Re-run all jobs" on, say, v0.7.16's red run (re-runnable for 30 days: "You can
    re-run a workflow run … up to 30 days after its initial run") would push `0.7.16`, `0.7` and
    `latest` before its smoke legs again. Flux is unaffected, because its ImagePolicy picks the
    highest semver tag. But `latest` and `0.7` would land on an untested digest.
- **A dependency update merged before item 4 ships** never releases by itself (item 4 refuses it). It
  ships with the next release of a gated commit; a maintainer hand-tags main's head as the next patch
  once it is gated.
- **The `released` branch:**
  - what moves it, and that production's k8s base follows it **from the moment the flux repo points
    at it** (MiMo F4);
  - "hold a version" now means suspending the ImageUpdateAutomation and pinning the GitRepository
    (`tag: vX.Y.Z`).
- **`latest` and `X.Y`** follow whichever release's `tag` job finished last. Two releases running at
  once can leave them on the older version (MiMo F6, GLM F6). Flux is unaffected: the ImagePolicy
  picks the highest semver tag, and `released` only moves forward. There is no `concurrency:`
  group, because a group keeps one pending run and would cancel a queued release.
  - The same goes for a late repair. "Re-run failed jobs" on release N after N+1 was tagged moves
    `X.Y` and `latest` back to N, silently: they equal N's digest, so the read-back passes (GLM r5
    Minor 7).
- **The test path paragraph:**
  - `ci-test-<short sha>` too appears only after its smoke legs passed;
  - a test build also moves the branch `ci-test-released`, never `released`. Delete
    `ci-test-released` after testing (GLM r2 M6).
- **0.7.14, 0.7.15 and 0.7.16 were deployed without a passing smoke run.** List them in the README
  as untested releases (GLM r2 M8).

AGENTS.md already points at README "Releases"; no change there.

## Item 4: `auto-release.yml` refuses to tag a commit without the gate

**What is wrong.** `auto-release.yml` tags a Renovate commit and dispatches `release.yml` on the
tag. That run uses **the tagged commit's** `release.yml`.
- A Renovate commit merged before this brief's merge (GLM r6 C1) carries the old file, which tags
  before smoke. Its `ci` can finish 10-14 minutes later, after the cut-over.
- It would release through the old workflow: un-gated images, and no `base` job.

**Why a check in `auto-release.yml` works.** It is triggered by `workflow_run`, so it always runs
the **default branch's** copy of itself. The docs give that event's commit as "Last commit on default
branch", and add "This event will only trigger a workflow run if the workflow file exists on the
default branch" ("Events that trigger workflows"). From the merge on, every decision is made by
the new copy, whichever commit it judges.

**What to do.**
1. **A new script, `.github/scripts/release-gate.sh <sha>`.** It is bash and git only (no `yq`:
   it is not on this machine, and the check must run the same here and on the runner). It runs
   with `set -euo pipefail`, and its exit codes are:
   - **2** when `<sha>` is not a commit (`git cat-file -e "$sha^{commit}"`);
   - **1**, printing one reason line, when the commit has no `.github/workflows/release.yml`, or
     when that file (`git show "$sha:.github/workflows/release.yml"`) lacks **any** of:
     - the exact marker line `# croft-release-gate: 1`, which item 4 adds to `release.yml`'s
       header. The script holds it as one literal string, not built from parts, because item 5's
       `gated` checks main's script for that literal. Item 5's test asserts that the literal is in
       the script (MiMo r9 M1, GLM r9 M5);
     - a line `  tag:` (the `tag` job);
     - a line `    needs: [tag]` (the `base` job's; `    needs: [image, smoke]` would not
       discriminate, because the old `release` job has it too, MiMo r7 M2);
     - `push-by-digest=true`;
     - a line `  base:`.
   - **0** when everything is present.
   - Marker and structure both count: a marker without the gate, or the gate without the marker,
     is refused.
   - **It is a textual check** (line matches), so a file with these strings in comments would pass.
     It refuses old files, which is its job. It doesn't defend against crafted ones: those would
     need a reviewed commit on main (MiMo r7 M2).
2. **The marker line in `release.yml`'s header**, committed in this item: the gate is complete only
   once items 1 and 2 are in.
3. **`auto-release.yml`.** After `Checkout` (which checks out the judged `SHA` with
   `fetch-depth: 0`, so every branch is present), add a step `Check the release gate`.
   - It takes the script from **the workflow's own commit**: the judged commit may predate the
     script.
   - Script:
     `git show "$WORKFLOW_SHA:.github/scripts/release-gate.sh" > "$RUNNER_TEMP/release-gate.sh"`
     (`WORKFLOW_SHA: ${{ github.workflow_sha }}`; a failed `git show` fails the step), then
     `bash "$RUNNER_TEMP/release-gate.sh" "$SHA"`:
     - exit 0 → `present=true`;
     - exit 1 → `present=false` and its reason;
     - anything else → the step fails.
     Write both to `$GITHUB_OUTPUT` and print them.
   - `Decide` checks it **first**, so a dry run shows it for any commit. If it is `false`, the
     decision is "commit `<sha>` predates the release gate (`<reason>`): no release; its changes ship
     with the next release of a gated commit", and nothing else is judged.
   - Update the header comment to match.
4. **A test, `.github/scripts/release-gate-test.sh`.** Workflows have no tests in this repo today:
   `tests/` reads no `.github` file, and `auto-release.yml`'s only test hook is its dry run.
   - **Run it** from the repo root after `git fetch origin --tags`. If `v0.8.0` or 5e4846d is
     missing, it exits 2 with that hint (GLM r7 Minor 10).
   - **It never touches your worktree, index, branches or worktrees** (GLM r7 I4). Real commits are
     only read (`git show`, `git cat-file`). Synthetic commits are built in a throwaway repository
     it creates itself:
     - `script="$(git rev-parse --show-toplevel)/.github/scripts/release-gate.sh"`, an absolute path,
       because the synthetic cases run in another directory;
     - `tmp=$(mktemp -d)` with `trap 'rm -rf "$tmp"' EXIT`, then `git init -q "$tmp"`;
     - `mkdir -p "$tmp/.github/workflows"` (GLM r9 M11), then each variant is
       `git show HEAD:.github/workflows/release.yml` with one change, written to
       `$tmp/.github/workflows/release.yml`;
     - then `git -C "$tmp" add .github/workflows/release.yml` and
       `git -C "$tmp" -c user.name=test -c user.email=test@invalid -c commit.gpgsign=false commit -q -m <case>`;
     - run the script with `(cd "$tmp" && bash "$script" "$(git -C "$tmp" rev-parse HEAD)")`.
   - **Assertions:**
     - exit 1 for `v0.8.0^{commit}` and for 5e4846d (pre-gate, in this repo);
     - exit 0 for `HEAD` (gated, after this item);
     - exit 2 for a sha that doesn't exist;
     - in the temporary repository: exit 0 for the unchanged file. Then exit 1 for each of **five**
       variants, one per required string with that string removed (GLM r8 M8): the marker line,
       `  tag:`, `    needs: [tag]`, `push-by-digest=true` and `  base:`. A loop over the five
       strings is enough. Every requirement then has a failing case, so dropping any of them from
       the script turns the test red.

   It is not wired into `ci.yml` (shallow checkout, no tags); say so in the commit message.
5. **README "Releases":** one paragraph that auto-release refuses ungated commits and why, pointing
   to the ungated-commit rule in item 3.

**Tests and evidence.**
- **Before the change:** run `release-gate-test.sh` with only the test written. It fails, because
  the script is missing. **After:** it passes. Quote both.
- **Break-it-once:** remove the `push-by-digest=true` requirement from the script. The test's
  "without `push-by-digest=true`" case then exits 0, and the test fails, with no edit to the test.
  Revert, and the test passes. Quote both.
- **H7b** (dry runs through the controller):
  - (a) and (b) print the "predates the release gate" decision;
  - (c) prints `present=true`, then `Decide`'s allow-list decision. With item 4's files as specified
    (`git diff --name-only` sorts `-test` before `.sh`, and `.github/` before `README.md`), the line
    is exactly:
    `not a dependency-only merge (outside the allow-list: .github/scripts/release-gate-test.sh .github/scripts/release-gate.sh README.md): no release`.
    - Item 4's commit also touches `release.yml` and `auto-release.yml`, which are on the
      allow-list.
    - `Decide` checks the allow-list before the author (MiMo r7 I1, GLM r7 I3, GLM r8 M7).
    - If the commit's file list differs, the expected list is that commit's off-list files, in that
      order;
  - `git ls-remote --tags origin` is unchanged.
- **actionlint** on `auto-release.yml`, and `shellcheck` on both scripts if it is installed.

## Item 5: the cut-over helpers are a tested file, which the owner sources

**What is wrong.** The owner procedure needs helper functions that run with the owner's token. They
create the branch production follows, and they steer the freeze. Bash written into this brief has
twice hidden a "succeeds without checking" bug from careful reading (GLM r8 I1, GLM r9 I2).
- **The controller's ruling (round 11):** the brief gives a **behaviour contract** for each helper,
  the **required test cases**, and the **stub's fidelity rules**.
- **You write the code.** The code review audits the real bash against this contract. Item 5 has
  no code to copy. The owner's loading block (under "Owner actions") is normative procedure, not
  library code (MiMo r11 F5, GLM r11 Minor 1).

### 5a. The file and its general rules

`.github/scripts/cutover-helpers.sh` is a library the owner **sources** in a sub-shell with
`set -euo pipefail` and `shopt -s inherit_errexit`.

- **G1. Sourced, never executed.**
  - Executed directly, it prints a message and exits 2. Test `${BASH_SOURCE[0]}` against `$0`
    (MiMo r10 M9).
  - Sourced under bash older than 4.4, it returns 2 with a message.
  - It sets no shell options.
  - It defines `STATE` as `<absolute git dir of the current clone>/croft-cutover`, and `REPO`
    as `stevedcc/croft`.
  - Sourced outside a git clone, it returns 2 before defining anything. `STATE` must never be a
    path such as `/croft-cutover`, which `cutover_done` would delete (GLM r12 M13).
  - The owner host is Linux or macOS (bash 4.4 or later). The procedure and the test run on
    POSIX **systems** only: they are bash scripts, not POSIX `sh`, and they avoid GNU-only options
    (`mktemp -d` always gets a template such as `"${TMPDIR:-/tmp}/croft20b.XXXXXX"`, and no
    `sed -i`) (GLM r12 checklist 3, MiMo r13 nit, GLM r13 nit).
- **G2. The rule:** **no helper returns 0 unless it performed its check and the check passed.**
  Any error is non-zero:
  - a failed command;
  - unexpected or unparsable output;
  - a missing or invalid argument. Missing arguments are caught with `${1:-}` and a message, not by
    `set -u` (MiMo r10 M6).

  No helper relies on `set -e`: bash ignores it inside functions called from `if`, `while`, `&&`,
  `||` or `!`. Every step checks its own status.
- **G3. Return codes:**
  - **0** means yes, or done;
  - **1** means a valid "no", or a refusal for a stated reason;
  - **2** means "could not check": an error, or invalid input;
  - **3** is used only where stated.
- **G4. Output:**
  - messages go to stderr;
  - stdout carries only the documented output;
  - every write to GitHub, `$STATE` or a tag is preceded by its checks and followed by a read-back;
  - on any non-zero return, stdout is empty (MiMo r11 F6). So the "Output" column is stdout only
    on success; reasons, prompts and progress always go to stderr (MiMo r12 M1, GLM r12 M1);
  - temporary files live inside `$STATE` and go with `cutover_done` (GLM r11 nit).
- **G5. `.gitattributes`** is created (it exists on neither main nor the branch) with
  `*.sh text eol=lf`, so that a Windows clone with `core.autocrlf` can't break the scripts with CRLF
  (MiMo r11 F8). It is an item 5 deliverable, committed in item 5.
  - No renormalisation is needed: every tracked `.sh` blob is already LF (GLM r12 M7).

### 5b. The contracts

Where a step below says "requires", a failed requirement returns that requirement's code and writes
nothing.

| Helper | Checks and does | Output | Returns |
|---|---|---|---|
| `stable_tags` | `git ls-remote --tags --refs origin`; keeps `^v[0-9]+\.[0-9]+\.[0-9]+$`; sorts newest first with `sort -V` | one tag per line, possibly none | 0; 2 if `ls-remote` fails |
| `latest_tag` | the first of `stable_tags` | the tag | 0; 1 if there is no stable tag; 2 on error |
| `tag_commit TAG` | requires a stable-tag argument; the peeled `^{}` commit for an annotated tag, else the tag's own | 40-hex commit | 0; 1 if the tag is not on origin; 2 on error or a bad argument |
| `released_at` | `ls-remote origin refs/heads/released` | 40-hex commit, or nothing when the branch is absent | 0; 2 on error, or when a non-empty listing doesn't parse to 40 hex (GLM r10 M11) |
| `note KEY VALUE` / `noted KEY` | `KEY` must be `T` or `L` in both (MiMo r10 M6), `VALUE` a stable tag; `note` writes atomically (temporary file, then rename) | `noted` prints the value | 0; 2 on a bad argument, a failed write or read-back, a missing file ("do step 2.3 first, in this clone"), or an invalid content |
| `has_images TAG` | lists **every page** of the GHCR versions of `croft-api` and of `croft-web`; a version counts only if its `tags` has `X.Y.Z` **as an element** (exact equality: `0.8.10` is not `0.8.1`); `tags` being `null`, `[]` or missing means absent. Its `--jq` expressions produce scalars only, for example by streaming `.metadata.container.tags[]?` (MiMo r13 I-1) | — | 0 if both images exist; 1 if neither; **3** if exactly one; 2 if the API fails or on a bad argument |
| `newest_with_images` | walks the 10 newest `stable_tags`, newest first, calling `has_images` on each until it finds one with both images | the first tag with both images; each newer image-less tag is reported on stderr as unreleased | 0; 1 if none within the 10; **3, propagated, as soon as any tag it walks has exactly one image**, i.e. any half-imaged tag newer than the first fully-imaged one, wherever it sits (GLM r11 I1); 2 on error |
| `fix_T` | requires both workflows `disabled_manually` (it belongs to step 2.3); `T` from `newest_with_images`, `L` from `latest_tag`; writes both with `note` and reads them back | `T=… L=…` | 0; propagates 1, 2 and 3; 1 if a workflow is not disabled |
| `sync_released` | requires both workflows `disabled_manually` (the check-then-write window is safe only during the freeze, MiMo r10 M7); requires `noted T` (a failure is 2) and `newest_with_images` to equal it (a different tag is 1; its 2 or 3 is passed through), with no write in any of these cases; `C` = `tag_commit T`. `released` absent: create it at `C`. At `C`: nothing to do. Behind `C` (compare says `ahead`): fast-forward with `force=false`. Anything else: 1, no write. Then requires `released_at` to equal `C` (else 2) | `released at C = T` | 0; 1 refused; 2 on error or a read-back mismatch; 3 passed through from `newest_with_images` (GLM r13 Minor 4) |
| `new_tag` | compares `latest_tag` with `noted L` | the newer tag, or nothing | 0; 2 on error, including `latest_tag` returning 1 (no stable tag means it could not compare; MiMo r11 F6) |
| `expected_flux_revision` | `noted L` and `tag_commit L` (GLM r10 M5) | `<L>@sha1:<commit>` | 0; 2 on any error, with nothing on stdout |
| `gated REF` | fetches `origin main` and tags; requires `origin/main:.github/scripts/release-gate.sh` to exist, be non-empty and contain the literal `# croft-release-gate: 1`; writes it to a temporary name and renames it into place, **rewritten on every call** (never reused, GLM r12 M6, GLM r13 nit), and runs that on `REF` | nothing on stdout; the script's reason line goes to stderr | the script's 0, 1 or 2; any other code becomes 2; a failed requirement is 2 |
| `workflow_state FILE` | `gh api repos/$REPO/actions/workflows/FILE`; requires `.path` to be `.github/workflows/FILE` | the state | 0; 2 on error or a path mismatch |
| `assert_workflow_state FILE STATE` | `STATE` is `active` or `disabled_manually` | — | 0 if equal; 1 if not; 2 on error (MiMo r10 I2, GLM r10 M2/M10) |
| `quiet` | for `auto-release.yml`, then `release.yml`: `workflow_state` must succeed; `gh run list -R stevedcc/croft --workflow FILE --limit 100 --json status,databaseId` must succeed **and list at least one run**, because both workflows have history and an empty list means the selection matched nothing (the vacuous-pass family). Unfinished means `status != completed`. State two things in a comment: the assumption that an unfinished run is among a workflow's 100 newest (MiMo r10 M2), and why auto-release is listed first and `wait_quiet` needs two passes (auto-release waits up to 60 s for its dispatched run to be listed before it finishes; GLM r11 Minor 5) | the unfinished runs, on stderr | 0 if none; 1 if some; 2 if any check fails |
| `wait_quiet` | `quiet` until it returns 0 twice in a row at least 120 s apart; after a 1, wait 30 s and start again | — | 0; 2 as soon as `quiet` returns 2 |
| `preflight` | read-only. It prints `gh --version` to stderr (GLM r10 M7; a failure of it is 2) and requires: `sort -V` orders `v0.10.0` after `v0.9.0`; `origin` is exactly `git@github.com:stevedcc/croft(.git)` or `https://github.com/stevedcc/croft(.git)`, anchored at both ends (GLM r10 M4); `gh auth status`; `.permissions.admin` true on the repository (rulesets and workflow toggles need it, GLM r10 M13); both workflows `active`; `quiet` is 0; `newest_with_images` is 0 | the `T` the cut-over would pick | 0 only if all pass. Otherwise the first failing requirement's code: **1** when a condition was checked and is false (wrong origin, `sort -V` misorders, `gh auth status` says not logged in, not admin, a workflow not `active`), **2** when a check could not run (a command failed, output unparsable), and a helper's own 1, 2 or 3 passed through (`quiet`, `newest_with_images`; MiMo r11 F6) |
| `tag_next_patch` | fetches main and tags; pins `H` = `origin/main^{commit}`; `N` = `latest_tag`; an empty `N..H` means nothing to do. Then it requires, in order: **a `ci` run exists** for `H` (push event, branch main): an empty listing is 2, "no `ci` run for H, could not check" (GLM r11 I4, MiMo r11 F3); `H`'s newest such run, **the one with the greatest `databaseId`** (gh documents no order for the listing; GLM r13 Minor 1, MiMo r13 M2), completed with `success` (an unfinished or failed run is 1; the README's hand-tag rule, GLM r10 M6); `gated H` is 0, passing a 1 or 2 through as is (GLM r10 M3); `v` = `N` with the patch number plus one; **`v` exists nowhere**: not on origin (else 1, "taken, run again") and not locally (else 2, "leftover local tag: delete it", MiMo r10 M4, GLM r11 Minor 7); the answer `y` at a prompt (else 1). Then it creates `v` on `H`, pushes it to `origin`, and reads back that origin's `v` points at `H` (else 2). If the push fails, it deletes the local tag and returns 1 when origin now has `v` (taken meanwhile) and 2 for any other push failure (GLM r12 M10). If the "does origin now have `v`" query itself fails, that is 2 under G3, not a guess (MiMo r13 M5). No stable tag at all (`latest_tag` 1) is 2 | `tagged v on H`; the prompt and messages on stderr | 0 when tagged or nothing to do; 1 refused; 2 on error |
| `cutover_done` | removes `$STATE` | — | 0; 2 on failure |

### 5c. The test, `.github/scripts/cutover-helpers-test.sh`

- **It never contacts GitHub or the real origin, and never touches your worktree, index or
  branches.** Everything happens in a `mktemp -d` directory with an EXIT trap.
- **Its own first assertion** is that the clone's `origin` is the temporary bare repository, before
  any helper runs, because `gated` fetches.

**Fixtures:**
- **A real bare repository as `origin`,** holding:
  - an annotated and a lightweight stable tag;
  - a pre-release tag;
  - `v0.9.0` and `v0.10.0`;
  - more than 10 stable tags for the 10-tag window;
  - `release-gate.sh` variants on `main`, as each case needs.
- **A real clone of it as the working repository,** set up with `user.name`, `user.email`,
  `commit.gpgsign=false` and `tag.gpgSign=false` (GLM r10 M8).
- **`preflight`'s origin check** points at the real URL. The test sets one documented variable, read
  only by `preflight`, that replaces the expected origin. That is the file's only test hook.

**The stub `gh`** goes first on `PATH`.
- **Its behaviour is defined from gh's real behaviour, call by call, not from what the helpers
  happen to call** (GLM r11 I3). GLM r10 and r11 checked these facts in cli/cli's source:
  `pkg/cmd/workflow/shared/shared.go`, `pkg/cmd/run/list/list.go` and `list_test.go`.
- **It accepts only the invocations in the table.** Any other invocation is logged as unknown and
  exits 1 with nothing on stdout. The test asserts that the log holds no unknown call.

| Invocation | Real gh behaviour the stub must reproduce |
|---|---|
| `gh --version` | prints a version line, exit 0 |
| `gh auth status` | exit 0 when the case says logged in, otherwise exit 1 with a message on stderr |
| `gh api repos/stevedcc/croft [--jq …]` | the repository object from the case file (including `.permissions.admin`); `--jq` applied |
| `gh api repos/stevedcc/croft/actions/workflows/<F> [--jq …]` | `F` is a **file name**: the workflow object (`path`, `state`: `active` or `disabled_manually`) whatever its state; an unknown file exits 1 with an error on stderr and nothing on stdout |
| `gh run list -R stevedcc/croft --workflow <F> --limit <n> --json <fields> [--jq …]` | `F` resolves the way gh resolves it: a file name or id resolves **whatever the workflow's state**; a workflow **name** resolves only among `active` workflows (without `--all`), so a disabled workflow selected by name exits 1, "could not find any workflows named …". A selector that doesn't resolve exits 1. A resolved workflow with no runs prints `[]` and exits 0. Run lists come from per-case files keyed by the selector, so each workflow can be busy or empty on its own |
| `gh run list -R stevedcc/croft --workflow ci.yml --commit <sha> --event push --branch main --json <fields> [--jq …]` | the `ci` runs for that commit from the case file, possibly `[]` (exit 0) |
| `gh api --paginate /users/stevedcc/packages/container/croft-<x>/versions --jq …` | one fixture file per page; the filter applies **per page** and output is concatenated. Versions carry `metadata.container.tags` as a list, `[]`, `null`, or no key at all |
| `gh api repos/stevedcc/croft/compare/<a>...<b> --jq .status` | the status computed from the bare repository with `git merge-base` (`identical`, `ahead`, `behind`, `diverged`) |
| `gh api -X POST repos/stevedcc/croft/git/refs -f ref=refs/heads/released -f sha=<c>` | `git update-ref` in the bare origin; exit 1 (HTTP 422) if the ref exists |
| `gh api -X PATCH repos/stevedcc/croft/git/refs/heads/released -f sha=<c> -F force=false` | `git update-ref` with the old value; exit 1 (HTTP 422) unless `<c>` descends from the old commit |
| any call, when the case marks it failing | exit 1, with the error on stderr. **For `gh api`,** the HTTP error body from the case file is printed **unfiltered** on stdout (`--jq` is skipped), and stderr gets `gh: <message> (HTTP <status>)`, as cli's own `api_test.go` expects (GLM r13 Minor 5). For `gh run list` and `gh auth status`, nothing goes on stdout. For a `--paginate` call failing on page *n*, the filtered pages before it are printed first, then the error body (GLM r12 M9). Helpers judge by exit status, never by what was printed |

- **`--jq`** reproduces go-gh's `pkg/jq` output, one line per result (MiMo r13 I-1, GLM r13
  Minor 5):
  - a string is printed raw (unquoted);
  - `null` is an empty line (`jsonScalarToString` maps `nil` to `""`);
  - other scalars are printed as JSON. go-gh prints non-integral floats with two decimals; no helper
    reads a float, so the stub need not copy that;
  - an array or object is **compact JSON on one line**.

  One way to get this with the real jq is
  `jq -r '<filter> | if type == "null" then "" elif type == "array" or type == "object" then tojson else . end'`.
  - Unlike a blanket "`null` line to empty" rule, this keeps a string whose value is `"null"`
    printed as `null`, as gh does. No helper can meet that case.
  - A jq error in the filter exits 1, as gh does.
- **Empty lines and missing fields** (MiMo r13 M3, GLM r13 nit):
  - For a field whose value the check **requires** (`workflow_state`'s `.state`, `preflight`'s
    `.permissions.admin`), an empty line, a `null` or a missing key is unparsable (2). A required
    case serves each with the field missing.
  - For `.tags` in `has_images`, `null`, `[]` and a missing key all mean "absent". After jq, a
    missing key and an explicit `null` look the same, and that is intended.
- **Every call is logged with its exact arguments.** Writes are asserted by those arguments.
- **What no offline stub can prove, as a residual:** that GitHub's API paths are what the table
  says, and gh's gojq versus jq. Every contract maps any gh failure to 2, so neither can turn a
  failure into a success.
- **The live check** that a disabled workflow still lists by file is stated at step 2.3.2
  (GLM r12 M12).

**Other stubs:**
- `sleep` records its argument and returns at once.
- The prompt's answer comes on stdin.
- **Git hooks in the bare origin** stage the push races (MiMo r13 M5, GLM r13 nit):
  - a `pre-receive` hook that first creates `refs/tags/v` pointing elsewhere and then rejects the
    push gives "taken meanwhile";
  - a `post-receive` hook that moves `refs/tags/v` after the push gives the read-back mismatch.
- One case needs a malformed `ls-remote` line for `released_at`. A small `git` wrapper intercepts
  only that call, in that case only.
- **"`git` fails" cases** (`ls-remote`, fetch) point `origin` at a nonexistent path for that case
  (`git remote set-url origin /nonexistent`) and restore it afterwards (GLM r11 Minor 6).

**Required cases.** Assert exact return codes, not just "non-zero", and an empty stdout on every
non-zero return.
- Run **every case of every helper** in two contexts: bare in a
  `set -euo pipefail; shopt -s inherit_errexit` sub-shell, and inside `if` (GLM r11 I2).
- Also run `gated`'s and `tag_next_patch`'s cases under `||`, the way steps 6 and 7 call them.
- **Each context starts from a fresh fixture and an empty stub log** (GLM r12 M2). Otherwise a
  stateful case such as `sync_released` "create" or `cutover_done` passes on the first context's
  residue.
- **`stable_tags` / `latest_tag`:** no tags (1); only a pre-release (1); `v0.10.0` beats `v0.9.0`;
  `ls-remote` fails (2).
- **`tag_commit`:**
  - annotated (peeled), lightweight, absent (1);
  - a bad argument (2), and a missing argument (2, with a message, not `set -u`).
- **`released_at`:** absent (empty, 0); present (the printed commit equals the branch head);
  `ls-remote` fails (2); a malformed line (2).
- **`note` / `noted`:** a round trip; a bad key (2); a bad value (2); an invalid content in the file
  (2); `$STATE/T` pre-created as a directory, so that the read-back fails (2; MiMo r13 M4); a
  write that fails (a
  read-only `$STATE`: 2); a missing file (2, with the
  message).
- **`has_images`:**
  - both present (0), one (3), none (1);
  - a bad argument and a missing argument (2);
  - the version only on page 2 (0);
  - a `tags` list long enough that jq would pretty-print it over several lines (0, found);
  - `v0.8.1` against `tags: ["0.8.10"]` (absent);
  - the `tags` key missing (absent; same as `null`);
  - `tags: null` and `tags: []` (absent);
  - the tag at index 0 of `tags`;
  - the listing fails (2), and the listing fails **on page 2 with the matching version on page 1**
    (2: a helper that loses gh's status in a pipeline would answer 0; GLM r13 Minor 2).
- **`newest_with_images`:**
  - picks the newest with both images, and reports newer image-less tags;
  - a half-imaged tag first (3, **propagated**);
  - a half-imaged tag **behind** an image-less one: `v0.8.3` none, `v0.8.2` one image, `v0.8.1`
    both, which must give 3, not `v0.8.1` (GLM r11 I1);
  - none within the 10 newest (1), with an image-bearing 11th tag that must not be picked;
  - an error (2), from `stable_tags` failing and from `has_images` failing (GLM r12 M3).
- **`fix_T`:**
  - writes and reads back `T` and `L`, with `L` newer than `T`;
  - a workflow still `active` (1);
  - propagates 1, 2 and 3. The 3 comes from the case `v0.8.3` none / `v0.8.2` one image / `v0.8.1`
    both (MiMo r12 M3).
- **`sync_released`**, after each case asserting the bare origin's `released` and the stub log:
  - create;
  - identical (no write call);
  - fast-forward;
  - `behind` and `diverged` (1, no write);
  - a newer tag gained images (1, no write);
  - a workflow not disabled (1, no write);
  - no noted `T` (2, no write);
  - `newest_with_images` failing inside it (2, no write), and a newer half-imaged tag (3, no
    write) (GLM r12 M3, MiMo r12 M4);
  - compare, POST and PATCH failures (2);
  - **a read-back mismatch**: a stub hook moves the ref after an accepted PATCH (2).
- **`new_tag`:** none; a newer tag; no stable tag at all (2); no noted `L` (2; MiMo r13 M6).
- **`expected_flux_revision`:** the value; a missing `L` (2, empty stdout).
- **`gated`:**
  - the fetch fails;
  - `git show` fails;
  - the script is empty;
  - the script lacks the marker literal (each 2);
  - the script's 0, 1 and 2 are passed through, and another code becomes 2;
  - a stale copy left in `$STATE` that exits 0, while the fixture's script on `origin/main`
    refuses: `gated` returns the fixture script's 1, never the stale copy's 0 (GLM r13 Minor 3).
- **`workflow_state` / `assert_workflow_state`:**
  - a state argument outside `active`/`disabled_manually` (2);
  - active;
  - `disabled_manually` (resolves; 0 or 1 as asserted);
  - unknown file (2);
  - a path mismatch (2).
- **`quiet`:**
  - a disabled workflow with history and no unfinished run (0);
  - busy in `auto-release.yml` only (1), and in `release.yml` only (1);
  - an unknown workflow (2);
  - a listing failure (2);
  - **an empty run list for one workflow (2)**;
  - auto-release is listed before release, as the stub log shows.
- **`wait_quiet`:**
  - **Each case asserts its full trace from the stub log:** the number of `quiet` cycles, the exact
    sleeps in order, the return code, and that every queued response was consumed. Nothing may be
    called after the return (GLM r13 I2, MiMo r13 M1, GLM r12 I1). One cycle is one `quiet`, which
    lists both workflows.
    - 0/0: 2 cycles; sleeps [≥120]; returns 0.
    - 1/1/0/0: 4 cycles; sleeps [30, 30, ≥120]; returns 0.
    - 0/1/0/0: 4 cycles; sleeps [≥120, 30, ≥120]; returns 0.
    - 2: 1 cycle; no sleep; returns 2.
    - 0/2: 2 cycles; sleeps [≥120]; returns 2.
  - A `sleep 10` and a return after the first 0 must both fail these cases.
- **`preflight`:** all pass (0, prints `T`), and each requirement failing alone, with the code its
  contract gives (1 for a false condition, a helper's code passed through):
  - origin wrong, including a host prefix such as `notgithub.com`;
  - `sort -V` (through a stub `sort`);
  - not logged in;
  - not admin;
  - a workflow disabled;
  - busy;
  - no images;
  - a half-imaged tag (3, passed through);
  - `quiet` erroring (2, passed through);
  - `gh --version` failing (2);
  - `.permissions.admin` missing (2: the empty line is unparsable) (GLM r12 M3, MiMo r12 M4).
- **`tag_next_patch`:**
  - **After every case that does not end in "tagged",** the bare origin's tags and the clone's local
    tags equal what the fixture started with (GLM r13 I1). This is the same rule as
    `sync_released`'s "no write".
  - nothing to tag (0, no tag);
  - its fetch fails (2);
  - no stable tag at all (2);
  - `ci` unfinished (1, no tag) (GLM r12 M3);
  - **no `ci` run listed for `H`** (`[]`: 2, no tag; GLM r11 I4, MiMo r11 F3);
  - `ci` not green (1);
  - two `ci` runs for `H`: the newest (greatest `databaseId`) failed and an older one succeeded
    (1). List them oldest-first in the fixture, so that a helper trusting the order fails
    (GLM r13 Minor 1, MiMo r13 M2);
  - not gated (1), and `gated` erroring (2);
  - answered `n` (1, no tag);
  - `v` already on origin (1);
  - a leftover local tag (2);
  - the push refused because origin got `v` meanwhile (the `pre-receive` hook: 1, the local tag
    removed);
  - the "does origin have `v`" query failing after a refused push (2);
  - the push failing otherwise (2, the local tag removed);
  - the read-back mismatch: the `post-receive` hook moves origin's `v` after the push (2)
    (MiMo r12 M4);
  - **success**: with `N = v0.8.1`, `v0.8.2` exists on the bare origin and points at `H`
    (MiMo r10 I4).
- **`cutover_done`:** removes `$STATE` (0); a removal that fails (2). Sourcing outside a clone
  returns 2 and defines no `STATE` (G1).
- **`workflow_state`:** the `.state` field missing (2).
- **Teardown:** a case that makes `$STATE` read-only restores write permission in its own teardown,
  so the EXIT trap can remove the tree (MiMo r12 M6).
- **Cross-file assertions:**
  - `release-gate.sh` contains the literal `# croft-release-gate: 1`;
  - `.github/workflows/release.yml` and `auto-release.yml` exist under the file names `quiet` uses,
    and `ci.yml` under the name `tag_next_patch` selects (GLM r12 M4);
  - executing the library directly exits 2 (G1);
  - `.gitattributes` has the line `*.sh text eol=lf` (G5; MiMo r13 nit).
- **`gh auth status` failing for a reason other than login** is not modelled. The contract maps it
  to 2 and it fails closed; it is a residual (MiMo r13 M7).

**Prerequisites** (GLM r10 M8):
- `jq` and bash 4.4 or later. Report `bash --version`.
- `shellcheck` on both scripts if it is installed, as in items 1 and 4; say so if it isn't.
- `bash -n` always.
- The test is not wired into `ci.yml` (MiMo r10 M5). Say so in the commit message.

### 5d. Evidence (into the final evidence commit)

- **Before:** the test fails, because the library is missing. **After:** it passes. Quote both.
- **Break-it-once,** four times. Each is a break that a faithful stub reveals (GLM r10 I1: a real gh
  fails for an unknown workflow, so "drop `workflow_exists`" would show nothing):
  1. **In `quiet`, drop the "at least one run listed" requirement.** The case "an empty run list for
     one workflow", a faithful `[]` exit 0, then returns 0 instead of 2, and the test goes red.
  2. **In `gated`, drop the marker-literal requirement.** In the case where `origin/main` holds a
     non-empty `release-gate.sh` without the marker that exits 0 for any input, `gated` returns 0
     instead of 2, and the test goes red.
  3. **In `tag_next_patch`, create and push the tag before calling `gated`** (GLM r13 I1). The
     "not gated" case then leaves a tag on the bare origin, and the test goes red on the
     no-tag rule.
  4. **In `wait_quiet`, return after the first 0** (GLM r13 I2). The 0/0 case then shows 1 cycle and
     no sleep, and the test goes red.
  - Revert all four; the test passes. Quote all of it.
- **Name the commit whose library the test ran on.** The owner loads exactly that file (see "The
  helpers (item 5)" under "Owner actions"; MiMo r10 M8).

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

### When

All of these first:
- H8 has reported;
- the PR is mergeable: `ci` is green on the merge ref, and both reviews are ready;
- the evidence is accepted;
- main has not changed `.github/workflows/`, `.github/scripts/` or `k8s/` since H7's base:
  after `git fetch origin`,
  `git diff --stat "$(git merge-base <H7 sha> origin/main)" origin/main -- .github/workflows .github/scripts k8s`
  prints nothing (GLM r7 Minor 8, MiMo r7 M6). If it prints anything, merge main in and repeat H7
  and H7b first (GLM r6 M7).

Steps 0-6 run back to back, by the owner or by the orchestrator with the owner's yes.

### What still needs the freeze, and what code now guards

- **Before the merge,** both workflows on main are the old ones, and the base follows the newest
  `v*` tag by semver until step 4.
- **After the merge,** every new `auto-release.yml` run is item 4's copy and refuses ungated
  commits (step 6 draws the consequence).
- **What code can't guard** is the ungated-commit rule in item 3. During the cut-over, step 2.3
  enforces most of it by disabling `release.yml`, and the optional tag ruleset in step 2.4 enforces
  the tag part. Afterwards it is a rule.

### The helpers (item 5)

The owner runs the cut-over from **item 5's tested file**, never from text pasted out of this brief.
- Open a fresh sub-shell (`bash` 4.4 or later) at the root of a croft clone.
- Load exactly the commit whose test run is quoted in the evidence. `S` is its full 40-character
  sha:
  ```bash
  set -euo pipefail; shopt -s inherit_errexit
  S=<full sha of the evidence's library commit>
  git fetch origin "$S"
  d="$(git rev-parse --absolute-git-dir)/croft-cutover"
  mkdir -p "$d"
  git show "$S:.github/scripts/cutover-helpers.sh" > "$d/helpers.sh.tmp"
  want=$(git rev-parse --verify "$S:.github/scripts/cutover-helpers.sh")
  got=$(git hash-object "$d/helpers.sh.tmp")
  [[ "$got" == "$want" ]]
  bash -n "$d/helpers.sh.tmp"
  mv "$d/helpers.sh.tmp" "$d/helpers.sh"
  source "$d/helpers.sh"
  ```
  - Each line is a bare command or a plain assignment, so any failure ends the sub-shell
    (MiMo r12 M6).
  - The library is written beside its target, compared with the blob at `S`, syntax-checked, and
    only then renamed and sourced (MiMo r11 F7).
- **How failures behave** (MiMo r10 I3, MiMo r11 F1). A helper is used in exactly three forms:
  - **bare** (`helper`): a non-zero return ends the sub-shell. That is intended for checks: the
    cut-over stops there;
  - **a plain assignment on its own line** (`V=$(helper)`): its status is the helper's, so a
    failure also ends the sub-shell. Never `local V=…`, and never `$(helper)` inside a larger
    command, where a failure is silent and the empty output compares as anything;
  - **`helper || echo "returned $?"`** where a "no" is an expected answer: the sub-shell survives,
    and the owner reads the message.
- **Pause, resume and clean-up** (MiMo r11 F2):
  - **What survives a stop:** `.git/croft-cutover/` holds `helpers.sh`, the noted `T` and `L`, and
    `gated`'s temporary copy (rewritten on every call). It survives the sub-shell.
  - **To resume after a stop,** open a new sub-shell, run the loading block again, and continue at
    the step that stopped. **Never run `cutover_done` to resume:** it deletes `T` and `L`.
  - **`cutover_done` runs at exactly two points:** step 8, at the end of a completed cut-over, and
    step 5 of "Abort and resume". Nothing after step 8 needs the state. Re-running
    `tag_next_patch` later needs only the loading block, because it uses no noted value.
  - **If `cutover_done` ran by mistake before step 6,** the helpers that need `T` or `L` return 2
    ("do step 2.3 first"). Repeat 2.3.3 (`fix_T`, which requires the freeze to still hold), and
    compare its `L` with the old one from the stop's output: a newer `L` is a 2.5 breach to record.

### The steps

0. **Preflight**, read-only: `preflight`. It checks what its contract (5b) lists and prints the `T`
   the cut-over would pick. Fix anything it reports before step 1.
1. **The `released` ruleset**, named **"croft: released branch"**. Create it only if no ruleset of
   that name exists. Target `refs/heads/released`, with `deletion` and `non_fast_forward` only.
   Read it back afterwards (MiMo r11 F7, GLM r12 M11):
   - `gh api repos/stevedcc/croft/rulesets --jq '.[] | select(.name == "croft: released branch") | .id'`
     gives its id;
   - `gh api repos/stevedcc/croft/rulesets/<id>` shows:
     - `target` `branch`;
     - `conditions.ref_name.include` exactly `["refs/heads/released"]`;
     - `rules` of the types `deletion` and `non_fast_forward` only;
     - `enforcement` `active`;
     - an empty `bypass_actors`

     (GLM r13 Minor 6: in GitHub's OpenAPI description, `target` is the kind and the ref is in the
     conditions).
   - It blocks neither the creation nor a fast-forward.
   - With no `update`, `pull_request` or `required_status_checks` rule, the workflow can still move
     the branch (GLM F10).
2. **Freeze, race-free** (MiMo r6 C1 and I1):
   1. `gh workflow disable auto-release.yml -R stevedcc/croft`, then
      `assert_workflow_state auto-release.yml disabled_manually` (GLM r10 M10).
      - "Disabling a workflow allows you to stop a workflow from being triggered" ("Disabling and
        enabling a workflow").
      - Whether a `workflow_run` event that arrives meanwhile is dropped or delivered later is not
        documented. Either way is safe: a later delivery would come after step 6, so it is judged
        by item 4's copy.
   2. `wait_quiet`. Unfinished runs are waited out, never cancelled. "Disabling a workflow doesn't
      cancel its existing runs" ("Disabling and enabling a workflow"), which is why this wait
      exists.
   3. **Disable `release.yml` and fix `T`:**
      1. `gh workflow disable release.yml -R stevedcc/croft`, then
         `assert_workflow_state release.yml disabled_manually`.
         - Disabled, it can't be dispatched or re-run, and no tag push triggers it: "You can't
           re-run a workflow run, or any of its jobs, while the workflow is disabled"
           ("Re-running workflows and jobs").
      2. `wait_quiet` again: a tag created between 2.2 and the disable started a run, which must
         finish.
         - Its `quiet` lists the now-disabled `release.yml` by file and requires a non-empty list.
           That is the live check that listing still works after the disable (MiMo r10 I5).
      3. `fix_T`. It notes `T`, the newest stable tag whose two images exist, and `L`, the newest
         stable tag of all.
      - **A tag newer than `T` has no images.** That is either because its run failed before the
        image push, or because it was created after the disable. It is **unreleased**: the
        cut-over leaves it alone. After step 6 it may be dispatched only if `gated`; otherwise its
        changes ship with step 7's tag. (This is the one statement of that rule.)
      - Production's images are `T`'s, because the ImagePolicy picks the highest semver tag that
        has images. The seed puts the base on `T` too.
      - **If `fix_T` returns 3,** a tag has only one of its two images: a half-failed run. Look
        before anything is seeded.
      - **If it returns 1,** either a workflow is not disabled, or no tag among the 10 newest has
        both images. Read the message (GLM r12 M8, MiMo r12 M5).
      - **If it returns 2,** fix the error and repeat 2.3.3.
   4. **Optional, the owner's call: enforce "no new tags".** If no ruleset named **"cut-over: no new
      release tags"** exists, create one on `refs/tags/v*` with a `creation` rule and no bypass,
      and read it back the same way: `target` `tag`, `conditions.ref_name.include`
      `["refs/tags/v*"]`, a `creation` rule only, `active`, and no `bypass_actors`.
      - It comes only now, after both waits: earlier, it could fail an in-flight auto-release run's
        tag push.
      - A wrong `v*` tag can't be undone, because "protect release tags" has `non_fast_forward`,
        `deletion` and `update` with no bypass.
   5. Create no `v*` tag until step 6.
3. **Seed:**
   - `quiet` (one more check, for a run created late from a `ci` that finished just before 2.1).
   - Then `sync_released`.
   - **The Flux check.** Until the repoint, the semver ref governs.
     - Compute the expectation on its own line, `E=$(expected_flux_revision)`, which is `L`'s
       revision.
     - Then compare `flux get sources git croft -n flux-system` with `$E`.
     - Flux may lag a reconcile behind, so wait for its next one before calling a mismatch
       (MiMo r10 M1).
     - With `L` = `T`, nothing changed.
     - With `L` newer than `T`, the cluster runs base `L` on images `T`, as it has since `L` was
       created. Step 4 ends that.
4. **Repoint Flux:**
   - In `~/sites/flux/bootstrap/apps/crawford-dev.yaml`, GitRepository `croft`: replace
     `ref: semver: ">=0.6.8"` with `ref: branch: released`, and update its comments (the header's
     "the base follows the tag by semver"; "To hold a version, replace this with `tag: vX.Y.Z`"
     stays true).
   - Commit and push the flux repo.
   - `R=$(released_at)` on its own line, then `[[ -n "$R" ]]`. Wait until
     `flux get sources git croft -n flux-system` is Ready at `released@sha1:$R`. That is base `T`
     on images `T`: the matched pair.
   - **Then check, never sync:** `X=$(new_tag)` on its own line, then
     `if [[ -n "$X" ]]; then echo "new tag: $X"; fi`.
   - **If it prints a tag,** someone broke 2.5 after 2.3. `X` has no images, because `release.yml` is
     disabled. Leave `released` alone: the repoint has just restored the matched pair. `X` is
     unreleased (2.3).
5. **Merge:**
   - Repeat the "When" diff after `git fetch origin`. If it prints anything, don't merge: abort,
     merge main into the branch, repeat H7 and H7b, and restart at "When".
   - Merge the PR with a merge commit.
   - Then `X=$(new_tag)`, with the same reading as in step 4.
6. **Unfreeze**, in this order:
   1. Delete "cut-over: no new release tags" if it exists, and check that
      `gh api repos/stevedcc/croft/rulesets --jq '.[].name'` no longer lists it.
   2. `gh workflow enable release.yml -R stevedcc/croft`.
   3. `gh workflow enable auto-release.yml -R stevedcc/croft`.
   4. `assert_workflow_state release.yml active` and `assert_workflow_state auto-release.yml active`.
      - **A resume after a crash inside step 6** checks both states first with
        `assert_workflow_state <file> active || echo "returned $?"`, then continues at the first
        sub-step whose effect is missing (GLM r11 Minor 4).
   - **No `ci` wait:** item 4 refuses ungated commits.
   - From here on, a gated stable release moves `released` when green, and a red one moves nothing.
   - A new tag from now on can be a legitimate gated release, for example a Renovate commit merged
     after the merge. Judge it with `gated <tag> || echo "returned $?"`.
7. **Recommended:** `tag_next_patch || echo "returned $?"`. Its contract is in 5b.
   - **"Taken, run again":** run it again.
   - **Any other non-zero:** read the message before going on. "Not gated" after the merge means
     stop and look.
8. **At the end of the cut-over, whether or not you did step 7:** `cutover_done` (see "Pause,
   resume and clean-up").
9. **The ungated-commit rule** (item 3) is in force; its scope is stated there (MiMo r11 F4).
   - **Optional, the owner's call:** delete the pre-merge runs of **both** workflows
     (`gh run delete <id>`), so they can't be re-run at all. This loses their logs, including the
     record of the #135 incident, so keep the red runs' URLs and failing lines in #135 first.
10. **If item 2's evidence shows GitHub refusing the fast-forward** (no `workflows` permission for
    `GITHUB_TOKEN`), there is no merge until the owner decides between:
    - a GitHub App or fine-grained token with `contents` and `workflows` write, as a secret for the
      `base` job only;
    - a moving non-`v` tag `released` with Flux `ref.tag`, if tags are not refused (bot tags at
      workflow-changing commits have worked);
    - moving tag creation to the end of a green release run, which redesigns `auto-release.yml`.
11. **`~/sites/crawford.dev`:**
    - its README ("A Croft release deploys itself") and `kustomization.yaml`'s comment on `croft`
      describe the base ref;
    - `fetch-croft-base.sh` takes a tag. For a local diff, the `released` base is
      `https://github.com/stevedcc/croft/archive/refs/heads/released.tar.gz`.

### Abort and resume

**What an abort leaves:** with auto-release and `release.yml` enabled again, releases run exactly
as before 20b, tagging before smoke, until a restarted cut-over freezes them again (GLM r9 I1).

It applies at any step before the merge (MiMo r7 M4, GLM r7 Minor 7). Undo only what was done:
1. If step 4's flux commit exists, revert it, so the base follows `semver: ">=0.6.8"` again, and
   wait until Ready.
2. Delete "cut-over: no new release tags" if it exists, and check that it is gone. This comes
   **before** the enables (GLM r8 M4).
3. Enable whatever step 2 disabled: `release.yml` first, then `auto-release.yml`. Then
   `assert_workflow_state` on both, for `active`.
4. Leave `released` where it is. Nothing follows it, and the next attempt's `sync_released`
   fast-forwards it.
5. `cutover_done`: the next attempt fixes `T` and `L` afresh at its own step 2.3.

After the merge there is nothing to abort: finish steps 6 to 8.

To resume, fix the cause (for example, merge main in and repeat H7 and H7b; a test-path dispatch
needs `release.yml` enabled, which it now is), then restart at "When". Steps 0 and 1 are
repeat-safe.

**Every order of events** (redone for round 10):

| Order | Base | Images | Safe? |
|---|---|---|---|
| The procedure as written, then a gated release | Moves only on a green stable release (`base` job) | Tagged only after smoke | **Yes** |
| A release run in flight at the freeze | `wait_quiet` waits it out; its tag becomes `T` if both images exist | As the old workflow did, before 20b | **Yes, nothing new** |
| A tag newer than `T` with no images (its run failed, or created after the disable; MiMo r9 M3, GLM r9 M8) | Semver follows it until the repoint, which restores `T` | `T` | **Transient** (as since that tag was created); the tag is unreleased (2.3) |
| A tag with only one of its two images | — | — | `fix_T` returns 3 (propagated from `has_images`): look before seeding |
| A tag created after 2.3, before the repoint is Ready (breaks 2.5; the optional ruleset prevents it) | Semver follows it until Ready, then `released` (`T`); step 4 checks and does not sync | None | **Transient;** unreleased |
| A tag created after the repoint (breaks 2.5) | Stays on `released` | None | **Yes;** unreleased |
| A Renovate commit merged before step 5, with `ci` finishing after step 6 | Stays | Nothing: item 4 refuses it | **Yes;** it ships with step 7's tag |
| A Renovate commit whose `ci` finishes during the freeze | Stays | Nothing: the event is dropped, or delivered after step 6 and refused by item 4 (not documented which) | **Yes;** it ships with step 7's tag |
| A re-run or dispatch of `release.yml` during the freeze | Stays | Nothing: disabled, so GitHub refuses it | **Yes** |
| A red release on a gated commit, after step 6 | Stays | Nothing tagged | **Yes** |
| A Renovate commit merged after the merge, released by auto-release between steps 6 and 7 | Moves on green (`base` job) | Tagged after smoke | **Yes;** `tag_next_patch` recomputes `N` and may find nothing to tag |
| A re-run of a pre-merge `auto-release.yml` run, after step 6 | Old auto-release: tags its commit | Old `release.yml`: tags before smoke | **No:** the ungated-commit rule (item 3); optional deletion of the old runs (step 9) |
| A tag, re-run or dispatch on an ungated commit, after step 6 | Stays | The old workflow tags before smoke | **No:** the ungated-commit rule (item 3); code can't guard it |
| The merge before steps 3-4 (procedure skipped) | Still follows git tags: a red release rolls the base onto old images | Gated | **No:** do steps 3-4 at once |
| The cut-over aborted before the merge | Back on semver | As before 20b | **As before 20b** until the restart (see "Abort and resume") |

## Review dispositions

Every round-1 finding gets one line here, including those folded in without a citation (MiMo r2 I3).
Older lines keep the owner-action numbers of their round; the current procedure is "The steps" 0-11
under "Owner actions".

MiMo r1:
- **F1:** smoke markers (1c, 1d), the guard in `base`, and break-it-once A and B. Declined for
  `release` (1e).
- **F2:** the dry-run pre-check (1d).
- **F3:** item 3 wording.
- **F4:** the cut-over (owner actions 1-6), and the README.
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
- **F3:** owner actions 3-4.
- **F4:** the markers, the README re-run guidance, and the never-dispatch-or-re-run rule (extended
  by r2 I2).
- **F5:** item 3.
- **F6:** documented.
- **F7:** the single `tag` job (1d).
- **F8:** `base` runs on the test path (H5-H7).
- **F9:** the loop.
- **F10:** owner action 1.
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
- **I2:** the ungated-commit rule (item 3) and owner action 8.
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
- **M4:** H2's rule for when the `--failed` attempt doesn't re-run the legs. Superseded in round 6
  by a defined fallback (a second dispatch, then `--failed`), which is in H2.
- **M5:**
  - (a) amendment history fixed;
  - (b) **rejected.** GLM r2 M5(b) claimed: "Disposition 'MiMo r2 I2: … owner action 5' points at
    the workaround-register item; the rule is owner action 6". At 8e5aa7b the disposition read "the
    never-re-run rule and owner action 6", and action 6 was that rule. The finding misquoted it
    (MiMo r5 confirmed). Since round 7, the rule is the ungated-commit rule (item 3) and owner action 8;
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
- **Upgrade path:** owner actions 1-2 are now preconditions of the merge. Superseded by round 6:
  the cut-over procedure, owner actions 1-6.

GLM r5 and MiMo r5 (reviewed d6078a8):
- **MiMo F1 / GLM I1, a hard-coded v0.7.18:** owner action 3 (`sync_released`) computes `T` with auto-release's
  expression and never names a version. The facts now mention v0.8.0.
- **MiMo F2 / GLM I2, the cut-over window:**
  - a release freeze (auto-release disabled, no hand tags, no run in flight);
  - step 3 rechecks `T` before the repoint;
  - every order of events is in the table under the owner actions.
- **MiMo F3 / GLM Minor 4:** the cut-over starts after H8; `released` stays absent through H1-H8.
- **MiMo M-1, the rerun lost the run id:** rejected. `gh run rerun --help` gives
  `gh run rerun [<run-id>] [flags]` with `--job` "Rerun a specific job ID from a run", so the run id
  is optional, as GLM r5 also found. The command now carries `-R stevedcc/croft`.
- **MiMo M-2 / GLM Minor 5:** the stop rule names the smoke legs and `Tag`, counts attempts when a
  lone re-run is refused, and defines the fallback (dispatch the same head again, then `--failed`).
- **MiMo M-3 / GLM Minor 3:** the final tree is the one H7 dispatched only while nothing changes the
  workflows after H7; the repeat-H7 rule is stated.
- **MiMo M-4:** the never-re-run rule (now the ungated-commit rule) is stated once (item 3; owner action 8 points
  to it), and the `digest_of` caller rule once (1d; `base` points to it).
- **MiMo M-5:** (a) M5(b)'s claim is quoted above; (b) the controller list now names H5's leftover
  deletion.
- **MiMo M-6:** messages say "does not exist or could not be read"; the dry-run call site prints its
  own `::error::`.
- **MiMo M-7:** the evidence commit checks that nothing is staged, and its message file lives
  outside the tree.
- **MiMo M-8:** step 2 is repeat-safe.
- **GLM Minor 6:**
  - `databaseId` is in the common table (item 1's evidence uses that table);
  - one versions listing, defined in the hand-offs;
  - the `ci-test-released` deletion times listed once (the controller list);
  - the implementer runs H7's `git diff --stat`.
- **GLM Minor 7:** a late re-run moving `X.Y`/`latest` back is in the README bullet.
- **GLM Minor 8:** the comment cites `printers.go:67` (no newline added).
- **GLM Minor 9:** the amendment history is by commit sha and subject.

GLM r6 and MiMo r6 (reviewed 2d395bb):
- **GLM C1, a pre-merge Renovate commit tagged after the unfreeze:** fixed in code, item 4.
  `auto-release.yml` runs on `workflow_run`, whose commit is the default branch's last commit (docs
  cited in item 4), so its post-merge copy refuses any commit without the gate. Step 6 needs no
  `ci` wait. The hand-only remainder is the ungated-commit rule (item 3).
- **MiMo C1, two separately-run waits race:** one listing of both workflows, empty twice at least
  2 minutes apart (step 2.2, with the reasoning); `release.yml` is disabled only after it.
- **MiMo I1, re-runs and dispatches during the freeze:** `release.yml` is disabled for the freeze
  (step 2.3), and the rule applies from now on, not only from the merge (owner action 8).
- **MiMo I2 / GLM I1, no detection after the recheck:**
  - `sync_released` again after the repoint is Ready;
  - check-only after the merge and the unfreeze;
  - what to do when `T` moved, by phase.
- **MiMo I3 / GLM I2, false statements about main:** corrected (amendment history). The branch now
  merges main before H1, and the final-tree claim is limited to `.github/workflows/`,
  `.github/scripts/` and `k8s/`.
- **MiMo I4 / GLM M4:** item 2's rationale is reworded; images first is a gate, not an ordering.
- **MiMo I5 / GLM M3:** item 1's evidence covers each branch (lone re-run accepted or refused;
  `--failed`, or the fallback).
- **MiMo I6 / GLM M6:** "When" requires a mergeable PR; abort and resume paths are added.
- **MiMo M1 / GLM M1:** `sync_released` is one rule for steps 3 and 4: create, fast-forward if
  behind, otherwise stop, with `set -euo pipefail`.
- **MiMo M2:** the amendment history explains the missing round 5.
- **MiMo M3:** "Item order" is its own line.
- **MiMo M4:** merge-never-rebase is stated once (Precondition).
- **MiMo M5:** the docs sentence on re-run dependants is quoted in H2.
- **MiMo M6:** a lone re-run goes through `gh api … /actions/jobs/<id>/rerun`, so GitHub's reason
  is kept.
- **MiMo checklist nit:** the evidence message file lives in `/tmp`.
- **GLM M2:** `T` comes from `git ls-remote --tags`, not local tags.
- **GLM M5:** owner action 7 hand-tags the frozen-window updates.
- **GLM M7:** "When" checks main against H7 before step 1.
- **GLM M8:** the ruleset is step 1.

GLM r7 and MiMo r7 (reviewed 78c30da):
- **MiMo I1 / GLM I3:** H7b (c) expects `Decide`'s allow-list decision. Item 4's commit touches
  `.github/scripts/*` and `README.md`, which are off the allow-list, and the allow-list is checked
  before the author.
- **MiMo I2 / GLM I2:** the rule names re-runs of pre-merge `auto-release.yml` runs, quoting the docs
  ("the same `GITHUB_SHA` … of the original event"), and states which re-runs are safe (the run's
  commit is gated). Owner action 8's deletion covers both workflows.
- **MiMo I3:** the helper reads tags and branches through `ls-remote`, `gated` fetches main first,
  and step 7 fetches and recomputes `N`.
- **GLM I1:** step 4 checks with `new_tag` and does not sync; the repoint itself restores the
  matched pair. There is an optional temporary tag ruleset that enforces step 2.4.
- **GLM I4:** item 4's test builds its synthetic commits in a `mktemp -d` repository it removes
  itself, and never touches worktrees or branches. There are two structural cases, so the
  break-it-once needs no test edit.
- **MiMo M1:** a table row and step 6's note for a gated release between steps 6 and 7.
- **MiMo M2:** the textual-check note; `    needs: [tag]` replaces the non-discriminating
  `    needs: [image, smoke]`.
- **MiMo M3 / GLM Minor 1:** docs attribution fixed. "Dropped, not queued" is replaced by "not
  documented; safe either way", with both sentences cited.
- **MiMo M4 / GLM Minor 7:** abort at any step before the merge; step 1 is repeat-safe.
- **MiMo M5:** `busy` lists 200 runs, with the assumption stated.
- **MiMo M6 / GLM Minor 8, 11:** the "When" diff uses the merge base; H7's wording is fixed.
- **GLM Minor 2:** `busy` once more before the seed.
- **GLM Minor 3:** "step 2.3", not "step 1".
- **GLM Minor 4:** 5e4846d is in v0.8.1 now; H7b (b) still shows the refusal.
- **GLM Minor 5:** the H7b dry runs go one at a time.
- **GLM Minor 6:** `T` is persisted, `new_tag`/`gated` replace the bare comparison, and step 7
  fetches.
- **GLM Minor 9:** step 7's collision with auto-release is handled.
- **GLM Minor 10:** the test says to fetch tags, and exits 2 with a hint.

GLM r8 and MiMo r8 (reviewed 62fa6b5):
- **GLM I1, `gated` failing open:** fixed, and every helper audited.
  - `shopt -s inherit_errexit`.
  - Every step has an explicit `|| return 1`.
  - Return values are validated (semver tag, 40-hex commit).
  - `gated` writes main's script to a temporary file, checks that it is non-empty and contains
    `croft-release-gate: 1`, and only then runs it. Any failure means "not gated".
  - `quiet` and `wait_quiet` replace `busy`, returning 0, 1 or 2, so the waits are mechanical
    (GLM r8 M10).
- **MiMo I1 / GLM M2, a hand tag before the seed:** `T` is fixed at step 2.3, right after
  `release.yml` is disabled and a second `wait_quiet`, and `has_images` confirms it.
  `sync_released` seeds at the noted `T`. It refuses a newer tag unless told
  `--seed-at-noted-T`, which is the defined recovery: the repoint then restores the matched pair.
  The table rows are split by window.
- **GLM M1:** step 3's Flux check uses `$(noted_T)` and `$(released_at)`.
- **GLM M3:** step 7 lists, checks and tags one pinned `$H`; "not gated" after the merge means stop.
- **GLM M4 / MiMo M4:**
  - the tag ruleset is created at 2.4 (after both waits), under a distinct name;
  - it is deleted first at step 6 and in the abort path, with a check that it is gone;
  - "from step 6" means step 1, which is now gone.
- **GLM M5 / MiMo M2:** the table's freeze-time row matches the body ("not documented which").
- **GLM M6 / MiMo M6:**
  - the rule says "created from main before the merge";
  - the worst case is qualified by the old `Decide`;
  - dispatches of any `auto-release.yml` copy are safe because they are dry runs or refused;
  - the four paths are listed as complete.
- **GLM M7:** H7b (c) judges item 4's commit and gives the exact expected line. That commit also
  touches both workflow files, which are on the allow-list.
  - **H7's wording:** rejected as stale. Round 8 already reads "so that the range `base`
    fast-forwards over changes", with no "then".
- **GLM M8 / MiMo M3:**
  - the script path is absolute;
  - `git add`, the target path and `commit.gpgsign=false` are given;
  - there are five failing variants, one per required string.
- **GLM M9:** `rm -rf "$STATE"` at the end of step 7 and in the abort path.
- **GLM M10:** `wait_quiet` is mechanical, and the "When" diff is repeated before the merge.
- **MiMo M5:** the rule's time scope: it binds from the freeze; earlier hand tags (v0.8.1) were
  fine.
- **MiMo M7:** `noted_T` refuses loudly when the file is missing; `note_T` writes atomically.
- **MiMo observation:** "protect release tags" includes `deletion`, verified through the API by
  GLM r8.

GLM r9 and MiMo r9 (reviewed e996616):
- **MiMo I2 / GLM I1, the `T` deadlock and the rule's scope versus abort:** `T` is now the newest
  stable tag whose two images exist (`newest_with_images`). Newer image-less tags are unreleased.
  There is no forced abort, and "Abort and resume" states in one sentence what an abort leaves.
- **MiMo I3, `--seed-at-noted-T` versus step 3's Flux check:**
  - the flag is **removed**: with `T` chosen by images, a newer tag is no longer a refusal case,
    so nothing remains to override;
  - step 3's Flux check expects `L`, which the semver ref follows until the repoint;
  - `new_tag` compares against `L`, so known unreleased tags aren't reported again.
- **MiMo I1, `quiet` passing vacuously:** it selects by workflow file (`--workflow`), after
  `workflow_exists` checks both through the API. The API call works for disabled workflows, which
  `gh workflow view` may not. auto-release is listed first, and the reasoning is in the comment.
- **GLM I2 / Q4:** item 5 makes the helpers a sourced file with an offline stub test covering every
  helper's failure branches (GLM's minimum), a break-it-once on two traps, and cross-file
  assertions. The owner sources the tested commit.
- **MiMo M1 / GLM M5:** the marker is one literal in `release-gate.sh`, and item 5's test asserts it.
- **MiMo M2 / GLM M9:** `cutover_done` always runs (step 8) and is in the abort path.
- **MiMo M3 / GLM M8:** the table rows are rewritten for `T` chosen by images.
- **MiMo M4:** messages sit on the arms that fire; `latest_tag`'s no-tag case is reachable now
  (`grep || true`).
- **MiMo M5:** the bash version is checked when the file is sourced; `preflight` checks
  `sort -V` and `origin`; git ≥ 2.13 is implied by `--absolute-git-dir`, which fails loudly when it
  is missing.
- **MiMo M6:** "create a `v*` tag (push or API)"; the tag ruleset is created only if missing.
- **MiMo M7:** step 5's diff fetches first and says what to do when it prints anything.
- **MiMo M8 / GLM M4:**
  - `has_images` validates its argument;
  - it returns 2 for an API failure, distinct from 1 (absent) and 3 (one image);
  - the `--tags --force` side effect is noted.
- **GLM M1, M2:** `tag_next_patch` checks every step, including `tag_commit`, and returns instead
  of ending the sub-shell when the tag already exists.
- **GLM M3:** `released_at` validates 40-hex or empty.
- **GLM M6:** `new_tag` compares against `L`; "has no images" is now checked (`newest_with_images`).
- **GLM M7:** `quiet` makes two listings by file, each `--limit 100`. The comment no longer claims
  one listing.
- **GLM M10:**
  - `preflight` (step 0) is read-only;
  - the `released` ruleset has a name;
  - `workflow_states` reads back after step 6 and after an abort.
- **GLM M11:** `mkdir -p` in item 4's test.
- **GLM M12:** the dispatch claim is limited to copies on main; "one of the four" holds after the
  merge.
- **GLM M13:** the unreleased-tag rule is stated once (2.3), and the time scope once (item 3).
- **GLM, outside the diff:** the README bullets no longer point at brief-internal helpers or
  steps.

GLM r10 and MiMo r10 (reviewed af6f3b5). The controller's process decision: item 5 is rewritten as
contracts, required test cases and stub fidelity rules. The findings against the bash-in-prose are
dispositioned against the contracts.
- **MiMo I1 / GLM M1:** 3 is propagated through `newest_with_images` and `fix_T`; the cases are
  required.
- **MiMo I2 / GLM M2, M10:** `assert_workflow_state` asserts the state, and is called after each
  disable, after the unfreeze and in the abort. `preflight` requires both workflows `active`.
- **MiMo I3:** the procedure states that a bare non-zero ends the sub-shell. Steps 6 (`gated`) and 7
  use `|| echo "returned $?"`, and step 8 runs after any stop.
- **MiMo I4 / GLM I2:** the required cases cover every helper, including `fix_T`, `preflight`,
  `assert_workflow_state`, `expected_flux_revision`, `cutover_done`, `tag_next_patch`'s success, the
  local-tag case, `sync_released`'s read-back and API failures, pagination, the 11th tag and
  disabled workflows. Exact codes are asserted.
- **MiMo I5 / GLM I3:**
  - the stub fidelity rules (unknown workflow exits 1, disabled lists, `[]` for no runs, per-page
    `--jq`, ref writes applied to the bare origin, compare from the repository);
  - a `git` wrapper only for the malformed `ls-remote` case;
  - the residual that no stub proves is stated;
  - the live check that a disabled workflow still lists comes from `quiet`'s non-empty
    requirement at 2.3.2.
- **GLM I1:** the break-it-once checks are ones a faithful stub reveals: `quiet`'s non-empty
  requirement and `gated`'s marker requirement. "Drop `workflow_exists`" is withdrawn, because a
  real gh fails for an unknown workflow.
- **MiMo M1:** the Flux lag caveat is back.
- **MiMo M2:** the 100-run window assumption is required as a comment in `quiet`.
- **MiMo M3:** the break-it-once fixtures are named in 5d, and run lists are keyed by `--workflow`.
- **MiMo M4:** `tag_next_patch` separates "taken on origin" (1) from "leftover local tag" (2).
- **MiMo M5:** the item 5 test is not wired into `ci.yml`, stated.
- **MiMo M6:** argument rules (G2) and the `T`/`L` key check in both `note` and `noted`. Invalid
  input is 2 under G3, so `note` refusing a bad value returns 2 by definition. **MiMo's "should be
  1" is rejected:** 1 is reserved for a valid "no".
- **MiMo M7:** `sync_released` requires both workflows disabled.
- **MiMo M8 / GLM M9:**
  - "the owner loads exactly that file" points at the loading block;
  - "steps 0-8, of which 0-6 run back to back" is named consistently;
  - the facts line no longer says "computes the newest tag".
- **MiMo M9:** G1 (sourced only).
- **GLM M3:** `gated`'s 2 passes through `tag_next_patch`.
- **GLM M4:** `preflight`'s origin check is anchored.
- **GLM M5:** `expected_flux_revision` fails with empty stdout.
- **GLM M6:** `tag_next_patch` requires a green `ci` on `H`.
- **GLM M7:** the stub fidelity rules are pinned in 5c; `preflight` prints `gh --version`.
- **GLM M8:** the test prerequisites are listed; the test asserts its origin is the temporary bare
  repository.
- **GLM M11:** `released_at` returns 2 when a non-empty listing doesn't parse.
- **GLM M12:** no `gated` comment is prescribed any more; the contract states what it does.
- **GLM M13:** `preflight` requires `.permissions.admin`.
- **GLM rule-once:** "no `ci` wait" is stated only in step 6, and step 9 points to item 3 for the
  scope.

GLM r11 and MiMo r11 (reviewed 5d23fe4):
- **GLM I1:** `newest_with_images` returns 3 for any half-imaged tag it walks before the first fully
  imaged one, wherever it sits. The required case `v0.8.3` none / `v0.8.2` one / `v0.8.1` both
  runs through `fix_T` too.
- **GLM I2:** every case of every helper runs bare and inside `if`, and `gated`'s and
  `tag_next_patch`'s also under `||`.
- **GLM I3:** the stub is a table of gh's real behaviour per invocation, including selector
  resolution by file versus by name. Unknown invocations fail and are asserted absent. The push
  target is `origin`.
- **GLM I4 / MiMo F3:** `tag_next_patch` returns 2 for an empty `ci` listing; the case is required.
- **MiMo F1 / GLM Minor 2:** no `$(helper)` inside a larger command. The three allowed forms are
  defined, and steps 3 and 4 use separate assignment lines.
- **MiMo F2 / GLM Minor 3:** "Pause, resume and clean-up" defines what survives, how to resume
  (never with `cutover_done`), and the two points where `cutover_done` runs.
- **MiMo F4:** step 9 is a pointer; "0-6 back to back" is stated only under "When".
- **MiMo F5 / GLM Minor 1:** the dangling "snippet" sentence is replaced.
- **MiMo F6:** the codes are pinned:
  - `preflight`: 1 for a false condition, 2 for a check that could not run, helpers' codes passed
    through;
  - `fix_T` propagates 1;
  - `released_at` "present" checks the commit;
  - `new_tag` returns 2 when there is no stable tag;
  - `note` has a write-failure case;
  - stdout is empty on any failure.
- **MiMo F7:** the loading block writes atomically, checks the blob and the syntax, then sources;
  the two ruleset creations are read back.
- **MiMo F8:** `.gitattributes` gets `*.sh text eol=lf` (G5).
- **GLM Minor 4:** a resume inside step 6 checks with `|| echo`.
- **GLM Minor 5:** `quiet`'s comment keeps the listing-lag reason.
- **GLM Minor 6:** the four missing cases are added, and "git fails" is produced through
  `remote set-url`.
- **GLM Minor 7:** "step 2.3.2"; "`v` exists nowhere".
- **GLM nit:** temporary files live in `$STATE` (G4).

GLM r12 and MiMo r12 (reviewed a608c1d; MiMo: ready):
- **GLM I1:** `wait_quiet`'s recorded sleeps are asserted (at least 120 between two 0 passes, 30
  after a 1).
- **GLM I2 / MiMo M2:** the stub applies `jq -r` and turns a line that is exactly `null` into an
  empty line, as go-gh's `jsonScalarToString` does. Missing-field cases are required for
  `workflow_state` and `preflight`.
- **GLM M1 / MiMo M1:** the Output column is stdout on success only; `gated`'s reason,
  `preflight`'s `gh --version` and `tag_next_patch`'s prompt and messages go to stderr.
- **GLM M2:** a fresh fixture and an empty stub log per context.
- **GLM M3 / MiMo M4:** the codes the contracts give are now required cases:
  - `sync_released`: no `T`, inner failure, half-imaged;
  - `tag_next_patch`: `ci` unfinished, no stable tag, a non-refusal push failure, read-back
    mismatch;
  - `preflight`: 3 and 2 passed through, `gh --version`;
  - `newest_with_images`: both error sources;
  - `note`: invalid content;
  - `cutover_done`: failure.
- **GLM M4:** `ci.yml` is in the cross-file assertions.
- **GLM M5:** `quiet`'s row carries `-R stevedcc/croft`; the `ci` listing is newest first.
- **GLM M6:** `gated`'s copy is rewritten on every call.
- **GLM M7:** G5 says "created"; it is a deliverable; no renormalisation is needed.
- **GLM M8 / MiMo M5:** step 2.3.3 explains `fix_T`'s 1.
- **GLM M9:** a paginated failure may print earlier pages; harmless, as stated.
- **GLM M10:** a push failure is 1 when origin has `v` meanwhile, else 2.
- **GLM M11:** the ruleset read-backs check target, rules, enforcement and bypass.
- **GLM M12:**
  - step 7's and step 8's restatements are removed;
  - the live check is stated only at 2.3.2;
  - the history line is reworded.
- **GLM M13:** G1 refuses outside a clone; the owner host is Linux or macOS.
- **MiMo M3:** the `fix_T` case is named.
- **MiMo M6:**
  - the read-only-`$STATE` case restores permissions in its teardown;
  - the loading block uses `git rev-parse --verify` through plain assignments.

GLM r13 and MiMo r13 (reviewed 49fd4cd; both "Ready to implement: yes"). This is the final fold,
with no further review round.
- **MiMo I-1:** the stub reproduces go-gh's output exactly: strings raw, `null` empty, arrays and
  objects as compact JSON on one line, and a jq expression to get that. `has_images` streams
  scalars, with a long-list case and an exact-element case (`0.8.10` versus `0.8.1`).
- **GLM I1:** every `tag_next_patch` refusal asserts the origin's and the clone's tags are
  unchanged. Break-it-once 3 tags before `gated`.
- **GLM I2 / MiMo M1:** `wait_quiet`'s cases pin cycles, sleeps, the code and full consumption.
  Break-it-once 4 returns after the first 0.
- **GLM Minor 1 / MiMo M2:** the newest `ci` run is the greatest `databaseId`, with a two-run
  case in reversed order.
- **GLM Minor 2:** `has_images` fails on page 2 with a match on page 1.
- **GLM Minor 3:** a stale `gated` copy case.
- **GLM Minor 4:** `sync_released` lists the 3 it passes through.
- **GLM Minor 5:** the stub prints gh's error body for `gh api` failures, unfiltered; helpers
  judge by exit status.
- **GLM Minor 6:** the ruleset read-backs use the API's real shape.
- **MiMo M3:** the empty-line rule is scoped (required fields 2; `.tags` absent); the
  missing-`tags` case is added.
- **MiMo M4:** `note`'s read-back failure case.
- **MiMo M5:** `pre-receive` and `post-receive` hooks stage the races; the failed "origin has `v`"
  query is 2.
- **MiMo M6:** `new_tag` with no `L`.
- **MiMo M7:** `gh auth status`'s non-login failure is a stated residual.
- **Nits:**
  - "POSIX systems", with no GNU-only options;
  - the loading block's `mkdir` is on its own line;
  - `gated`'s copy is renamed into place;
  - the `.gitattributes` cross-file check;
  - the hooks' mechanism;
  - "as an element".

## Out of scope

- `auto-release.yml` beyond item 4's gate check: it still tags first and dispatches. The gate is
  in release.yml and the `released` branch.
- Cleaning up untagged GHCR versions. GHCR has no retention by default and storage for public
  packages is free; a clean-up is a separate decision.
- Ordering `latest`/`X.Y` across concurrent releases: documented in item 3, not fixed.
- Pinning buildx (`setup-buildx-action` `version:`). The dry-run pre-check makes a changed buildx
  fail before any tag exists; a pin would add a Renovate-maintained version without adding safety.
- Dockerfiles, `src/`, cosign/attestation changes, and any repository setting or ruleset.
