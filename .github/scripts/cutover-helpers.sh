# shellcheck shell=bash
# Helpers without parameters still refuse arguments ("usage: …"), so they read $#:
# shellcheck disable=SC2119,SC2120
# Helpers for the release-gate cut-over (brief 20b, issue #135; the owner procedure is in
# docs/briefs/20b-release-gate.md, "Owner actions"). A library: SOURCE it, never execute it, in a
# sub-shell with `set -euo pipefail; shopt -s inherit_errexit`, at the root of a croft clone.
#
# Rules every helper keeps:
# - Return codes: 0 yes/done; 1 a valid "no" or a refusal for a stated reason; 2 could not check
#   (an error or invalid input); 3 only where stated (a tag with exactly one of its two images).
# - No helper returns 0 unless it performed its check and the check passed. No helper relies on
#   `set -e` (bash ignores it inside functions called from if, while, &&, || or !): every step
#   checks its own status.
# - Messages go to stderr; stdout carries only the documented output, and nothing on a non-zero
#   return. Every write (GitHub, $STATE, a tag) is preceded by its checks and followed by a
#   read-back.
# - Use a helper bare (`helper`), as a plain assignment on its own line (`V=$(helper)`), or as
#   `helper || echo "returned $?"`; never inside a larger command.
#
# The library sets no shell options. Its only test hook is CROFT_CUTOVER_TEST_ORIGIN, read by
# preflight alone, which replaces the expected origin URL. Tested by cutover-helpers-test.sh.

if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
  echo "cutover-helpers.sh is a library: source it, don't execute it" >&2
  exit 2
fi
if ((BASH_VERSINFO[0] < 4 || (BASH_VERSINFO[0] == 4 && BASH_VERSINFO[1] < 4))); then
  echo "cutover-helpers.sh needs bash 4.4 or later (this is $BASH_VERSION)" >&2
  return 2
fi
if ! git rev-parse --absolute-git-dir > /dev/null 2>&1; then
  echo "cutover-helpers.sh: not inside a git clone; source it at the root of a croft clone" >&2
  return 2
fi
if [[ "$(git rev-parse --absolute-git-dir 2> /dev/null)" != /?* ]]; then
  echo "cutover-helpers.sh: could not resolve the clone's git directory" >&2
  return 2
fi

STATE="$(git rev-parse --absolute-git-dir)/croft-cutover"
REPO=stevedcc/croft

_croft_err() { printf '%s\n' "$*" >&2; }
_croft_is_stable() { [[ "${1:-}" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; }
_croft_is_sha() { [[ "${1:-}" =~ ^[0-9a-f]{40}$ ]]; }
_croft_state_ok() { [[ "$STATE" == /?*/croft-cutover ]]; }

# The stable vX.Y.Z tags on origin, newest first (sort -V), one per line; none is fine.
stable_tags() {
  local out line ref tags=() sorted
  if [[ $# -ne 0 ]]; then _croft_err "usage: stable_tags"; return 2; fi
  if ! out=$(git ls-remote --tags --refs origin); then
    _croft_err "stable_tags: git ls-remote origin failed"
    return 2
  fi
  while IFS= read -r line; do
    if [[ -z "$line" ]]; then continue; fi
    if [[ ! "$line" =~ ^([0-9a-f]{40})$'\t'(refs/tags/.+)$ ]]; then
      _croft_err "stable_tags: unparsable ls-remote line: $line"
      return 2
    fi
    ref="${BASH_REMATCH[2]#refs/tags/}"
    if _croft_is_stable "$ref"; then tags+=("$ref"); fi
  done <<< "$out"
  if [[ ${#tags[@]} -eq 0 ]]; then return 0; fi
  if ! sorted=$(printf '%s\n' "${tags[@]}" | sort -r -V); then
    _croft_err "stable_tags: sort failed"
    return 2
  fi
  printf '%s\n' "$sorted"
}

# The newest stable tag on origin.
latest_tag() {
  local tags
  if [[ $# -ne 0 ]]; then _croft_err "usage: latest_tag"; return 2; fi
  if ! tags=$(stable_tags); then return 2; fi
  if [[ -z "$tags" ]]; then
    _croft_err "latest_tag: origin has no stable vX.Y.Z tag"
    return 1
  fi
  printf '%s\n' "${tags%%$'\n'*}"
}

# tag_commit TAG: the commit a stable tag on origin points at (peeled for an annotated tag).
tag_commit() {
  local tag="${1:-}" out line direct='' peeled='' sha ref
  if [[ $# -ne 1 || -z "$tag" ]]; then _croft_err "usage: tag_commit vX.Y.Z"; return 2; fi
  if ! _croft_is_stable "$tag"; then _croft_err "tag_commit: '$tag' is not a stable vX.Y.Z tag"; return 2; fi
  # All tags: a pattern would leave out the peeled "^{}" line of an annotated tag.
  if ! out=$(git ls-remote --tags origin); then
    _croft_err "tag_commit: git ls-remote origin failed"
    return 2
  fi
  while IFS= read -r line; do
    if [[ -z "$line" ]]; then continue; fi
    if [[ ! "$line" =~ ^([0-9a-f]{40})$'\t'(refs/tags/.+)$ ]]; then
      _croft_err "tag_commit: unparsable ls-remote line: $line"
      return 2
    fi
    sha="${BASH_REMATCH[1]}"
    ref="${BASH_REMATCH[2]}"
    if [[ "$ref" == "refs/tags/$tag" ]]; then direct="$sha"; fi
    if [[ "$ref" == "refs/tags/$tag^{}" ]]; then peeled="$sha"; fi
  done <<< "$out"
  if [[ -n "$peeled" ]]; then
    printf '%s\n' "$peeled"
  elif [[ -n "$direct" ]]; then
    printf '%s\n' "$direct"
  else
    _croft_err "tag_commit: $tag is not on origin"
    return 1
  fi
}

# The commit origin's `released` branch points at, or nothing when the branch is absent.
released_at() {
  local out line found=''
  if [[ $# -ne 0 ]]; then _croft_err "usage: released_at"; return 2; fi
  if ! out=$(git ls-remote origin refs/heads/released); then
    _croft_err "released_at: git ls-remote origin failed"
    return 2
  fi
  while IFS= read -r line; do
    if [[ -z "$line" ]]; then continue; fi
    if [[ ! "$line" =~ ^([0-9a-f]{40})$'\t'(refs/.+)$ ]]; then
      _croft_err "released_at: unparsable ls-remote line: $line"
      return 2
    fi
    if [[ "${BASH_REMATCH[2]}" == refs/heads/released ]]; then
      if [[ -n "$found" ]]; then _croft_err "released_at: refs/heads/released listed twice"; return 2; fi
      found="${BASH_REMATCH[1]}"
    fi
  done <<< "$out"
  if [[ -n "$found" ]]; then printf '%s\n' "$found"; fi
  return 0
}

# noted KEY: the stable tag noted under T or L (by note, at step 2.3).
noted() {
  local key="${1:-}" value
  if [[ $# -ne 1 || ( "$key" != T && "$key" != L ) ]]; then _croft_err "usage: noted T|L"; return 2; fi
  if ! _croft_state_ok; then _croft_err "noted: STATE '$STATE' is not a cut-over directory"; return 2; fi
  if [[ ! -e "$STATE/$key" ]]; then
    _croft_err "noted: no $key noted: do step 2.3 first, in this clone"
    return 2
  fi
  if [[ ! -f "$STATE/$key" ]] || ! value=$(cat -- "$STATE/$key"); then
    _croft_err "noted: $STATE/$key could not be read"
    return 2
  fi
  if ! _croft_is_stable "$value"; then
    _croft_err "noted: $STATE/$key holds '$value', not a stable vX.Y.Z tag"
    return 2
  fi
  printf '%s\n' "$value"
}

# note KEY VALUE: notes a stable tag under T or L, atomically, and reads it back.
note() {
  local key="${1:-}" value="${2:-}" tmpfile back
  if [[ $# -ne 2 || ( "$key" != T && "$key" != L ) ]]; then _croft_err "usage: note T|L vX.Y.Z"; return 2; fi
  if ! _croft_is_stable "$value"; then _croft_err "note: '$value' is not a stable vX.Y.Z tag"; return 2; fi
  if ! _croft_state_ok; then _croft_err "note: STATE '$STATE' is not a cut-over directory"; return 2; fi
  tmpfile="$STATE/.$key.tmp"
  if ! mkdir -p -- "$STATE" || ! printf '%s\n' "$value" > "$tmpfile" || ! mv -f -- "$tmpfile" "$STATE/$key"; then
    _croft_err "note: could not write $STATE/$key"
    return 2
  fi
  if ! back=$(noted "$key"); then return 2; fi
  if [[ "$back" != "$value" ]]; then
    _croft_err "note: read back '$back' from $STATE/$key, not '$value'"
    return 2
  fi
  _croft_err "noted $key=$value"
}

# has_images TAG: do croft-api and croft-web both have a GHCR version tagged X.Y.Z?
# 0 both, 1 neither, 3 exactly one, 2 on error. Every page is listed; gh's status is kept.
has_images() {
  local tag="${1:-}" version x out line count=0 found
  if [[ $# -ne 1 ]] || ! _croft_is_stable "$tag"; then _croft_err "usage: has_images vX.Y.Z"; return 2; fi
  version="${tag#v}"
  for x in api web; do
    # Scalars only: one tag per line; a version whose tags are null, [] or missing yields none.
    if ! out=$(gh api --paginate "/users/stevedcc/packages/container/croft-$x/versions" --jq '.[] | .metadata.container.tags[]?'); then
      _croft_err "has_images: listing the croft-$x versions failed"
      return 2
    fi
    found=0
    while IFS= read -r line; do
      if [[ "$line" == "$version" ]]; then found=1; fi
    done <<< "$out"
    if [[ $found -eq 1 ]]; then count=$((count + 1)); fi
  done
  case "$count" in
    2) return 0 ;;
    0) return 1 ;;
    *)
      _croft_err "has_images: $tag has only one of its two images"
      return 3
      ;;
  esac
}

# The newest of the 10 newest stable tags that has both images. A newer image-less tag is
# reported as unreleased; any tag walked with exactly one image stops it with 3.
newest_with_images() {
  local tags tag n=0 rc
  if [[ $# -ne 0 ]]; then _croft_err "usage: newest_with_images"; return 2; fi
  if ! tags=$(stable_tags); then return 2; fi
  while IFS= read -r tag; do
    if [[ -z "$tag" ]]; then continue; fi
    n=$((n + 1))
    if [[ $n -gt 10 ]]; then break; fi
    rc=0
    has_images "$tag" || rc=$?
    case "$rc" in
      0)
        printf '%s\n' "$tag"
        return 0
        ;;
      1) _croft_err "newest_with_images: $tag has no images: unreleased" ;;
      3)
        _croft_err "newest_with_images: $tag has exactly one image (a half-failed run): look before seeding"
        return 3
        ;;
      *) return 2 ;;
    esac
  done <<< "$tags"
  _croft_err "newest_with_images: no tag among the 10 newest stable tags has both images"
  return 1
}

# workflow_state FILE: the state of .github/workflows/FILE (active, disabled_manually, ...).
workflow_state() {
  local file="${1:-}" out path state
  if [[ $# -ne 1 || ! "$file" =~ ^[A-Za-z0-9._-]+$ ]]; then _croft_err "usage: workflow_state FILE.yml"; return 2; fi
  if ! out=$(gh api "repos/$REPO/actions/workflows/$file" --jq '.path, .state'); then
    _croft_err "workflow_state: reading workflow $file failed"
    return 2
  fi
  local lines=()
  mapfile -t lines <<< "$out"
  path="${lines[0]:-}"
  state="${lines[1]:-}"
  if [[ ${#lines[@]} -ne 2 || "$path" != ".github/workflows/$file" ]]; then
    _croft_err "workflow_state: expected path .github/workflows/$file, got '$path'"
    return 2
  fi
  if [[ ! "$state" =~ ^[a-z_]+$ ]]; then
    _croft_err "workflow_state: unparsable state '$state' for $file"
    return 2
  fi
  printf '%s\n' "$state"
}

# assert_workflow_state FILE STATE: 0 if FILE's state is STATE (active or disabled_manually).
assert_workflow_state() {
  local file="${1:-}" want="${2:-}" got
  if [[ $# -ne 2 || ( "$want" != active && "$want" != disabled_manually ) ]]; then
    _croft_err "usage: assert_workflow_state FILE.yml active|disabled_manually"
    return 2
  fi
  if ! got=$(workflow_state "$file"); then return 2; fi
  if [[ "$got" != "$want" ]]; then
    _croft_err "$file is $got, not $want"
    return 1
  fi
  _croft_err "$file is $want"
}

# Are both release workflows without an unfinished run?
# - Assumption: an unfinished run is among its workflow's 100 newest runs.
# - auto-release.yml is listed first because an auto-release run dispatches release.yml and waits
#   up to 60 s for that run to be listed before it finishes: release.yml listed after it sees the
#   dispatched run. A run created between the two listings is why wait_quiet needs two quiet
#   passes 120 s apart.
# - Both workflows have history, so an empty list means the selection matched nothing: an error.
quiet() {
  local file out line id status unfinished=()
  if [[ $# -ne 0 ]]; then _croft_err "usage: quiet"; return 2; fi
  for file in auto-release.yml release.yml; do
    if ! workflow_state "$file" > /dev/null; then return 2; fi
    if ! out=$(gh run list -R "$REPO" --workflow "$file" --limit 100 --json status,databaseId --jq '.[] | "\(.databaseId) \(.status)"'); then
      _croft_err "quiet: listing the runs of $file failed"
      return 2
    fi
    if [[ -z "$out" ]]; then
      _croft_err "quiet: no runs listed for $file (both workflows have history): the selection matched nothing"
      return 2
    fi
    while IFS= read -r line; do
      if [[ -z "$line" ]]; then continue; fi
      if [[ ! "$line" =~ ^([0-9]+)\ ([a-z_]+)$ ]]; then
        _croft_err "quiet: unparsable run line for $file: '$line'"
        return 2
      fi
      id="${BASH_REMATCH[1]}"
      status="${BASH_REMATCH[2]}"
      if [[ "$status" != completed ]]; then unfinished+=("$file run $id: $status"); fi
    done <<< "$out"
  done
  if [[ ${#unfinished[@]} -gt 0 ]]; then
    _croft_err "unfinished runs:"
    printf '  %s\n' "${unfinished[@]}" >&2
    return 1
  fi
  return 0
}

# quiet until it returns 0 twice in a row at least 120 s apart; after a 1, 30 s and start again.
wait_quiet() {
  local zeros=0 rc
  if [[ $# -ne 0 ]]; then _croft_err "usage: wait_quiet"; return 2; fi
  while :; do
    rc=0
    quiet || rc=$?
    case "$rc" in
      0)
        zeros=$((zeros + 1))
        if [[ $zeros -ge 2 ]]; then
          _croft_err "quiet twice, 120 s apart"
          return 0
        fi
        if ! sleep 120; then return 2; fi
        ;;
      1)
        zeros=0
        if ! sleep 30; then return 2; fi
        ;;
      *) return 2 ;;
    esac
  done
}

# Step 2.3.3: with both workflows disabled, note T (newest tag with both images) and L (newest
# stable tag).
fix_T() {
  local file rc t l back_t back_l
  if [[ $# -ne 0 ]]; then _croft_err "usage: fix_T"; return 2; fi
  for file in auto-release.yml release.yml; do
    rc=0
    assert_workflow_state "$file" disabled_manually || rc=$?
    if [[ $rc -ne 0 ]]; then return "$rc"; fi
  done
  rc=0
  t=$(newest_with_images) || rc=$?
  if [[ $rc -ne 0 ]]; then return "$rc"; fi
  rc=0
  l=$(latest_tag) || rc=$?
  if [[ $rc -ne 0 ]]; then return "$rc"; fi
  if ! note T "$t" || ! note L "$l"; then return 2; fi
  if ! back_t=$(noted T) || ! back_l=$(noted L); then return 2; fi
  if [[ "$back_t" != "$t" || "$back_l" != "$l" ]]; then
    _croft_err "fix_T: read back T=$back_t L=$back_l, not T=$t L=$l"
    return 2
  fi
  printf 'T=%s L=%s\n' "$t" "$l"
}

# Step 3: point `released` at T's commit: create it, or fast-forward it, never anything else.
sync_released() {
  local file rc t newest c r status after
  if [[ $# -ne 0 ]]; then _croft_err "usage: sync_released"; return 2; fi
  for file in auto-release.yml release.yml; do
    rc=0
    assert_workflow_state "$file" disabled_manually || rc=$?
    if [[ $rc -ne 0 ]]; then
      if [[ $rc -eq 1 ]]; then _croft_err "sync_released: the freeze doesn't hold; nothing written"; fi
      return "$rc"
    fi
  done
  if ! t=$(noted T); then return 2; fi
  rc=0
  newest=$(newest_with_images) || rc=$?
  if [[ $rc -eq 2 || $rc -eq 3 ]]; then return "$rc"; fi
  if [[ $rc -ne 0 || "$newest" != "$t" ]]; then
    _croft_err "sync_released: the newest tag with both images is '${newest:-none}', not the noted T=$t; nothing written"
    return 1
  fi
  rc=0
  c=$(tag_commit "$t") || rc=$?
  if [[ $rc -ne 0 ]]; then
    _croft_err "sync_released: could not resolve $t on origin"
    return 2
  fi
  if ! r=$(released_at); then return 2; fi
  if [[ -z "$r" ]]; then
    if ! gh api -X POST "repos/$REPO/git/refs" -f ref=refs/heads/released -f sha="$c" > /dev/null; then
      _croft_err "sync_released: creating released at $c failed"
      return 2
    fi
    _croft_err "created released at $c"
  elif [[ "$r" == "$c" ]]; then
    _croft_err "released is already at $c"
  else
    if ! status=$(gh api "repos/$REPO/compare/$r...$c" --jq .status); then
      _croft_err "sync_released: compare $r...$c failed"
      return 2
    fi
    case "$status" in
      ahead)
        if ! gh api -X PATCH "repos/$REPO/git/refs/heads/released" -f sha="$c" -F force=false > /dev/null; then
          _croft_err "sync_released: fast-forwarding released from $r to $c failed"
          return 2
        fi
        _croft_err "fast-forwarded released from $r to $c"
        ;;
      identical) _croft_err "released ($r) is identical to $c" ;;
      *)
        _croft_err "sync_released: released ($r) is '$status' against $c ($t): refused, nothing written"
        return 1
        ;;
    esac
  fi
  if ! after=$(released_at); then return 2; fi
  if [[ "$after" != "$c" ]]; then
    _croft_err "sync_released: released reads back as '${after:-absent}', not $c"
    return 2
  fi
  printf 'released at %s = %s\n' "$c" "$t"
}

# The newest stable tag, if it is newer than the noted L; nothing otherwise.
new_tag() {
  local l x rc newest
  if [[ $# -ne 0 ]]; then _croft_err "usage: new_tag"; return 2; fi
  if ! l=$(noted L); then return 2; fi
  rc=0
  x=$(latest_tag) || rc=$?
  if [[ $rc -ne 0 ]]; then
    _croft_err "new_tag: could not compare with L=$l"
    return 2
  fi
  if [[ "$x" == "$l" ]]; then return 0; fi
  if ! newest=$(printf '%s\n%s\n' "$l" "$x" | sort -V); then return 2; fi
  if [[ "${newest##*$'\n'}" != "$x" ]]; then
    _croft_err "new_tag: the newest tag $x is older than the noted L=$l"
    return 2
  fi
  printf '%s\n' "$x"
}

# What Flux's `croft` source should show until the repoint: L's revision.
expected_flux_revision() {
  local l c
  if [[ $# -ne 0 ]]; then _croft_err "usage: expected_flux_revision"; return 2; fi
  if ! l=$(noted L); then return 2; fi
  if ! c=$(tag_commit "$l"); then
    _croft_err "expected_flux_revision: could not resolve $l on origin"
    return 2
  fi
  printf '%s@sha1:%s\n' "$l" "$c"
}

# gated REF: runs origin/main's release-gate.sh (fetched afresh, rewritten on every call) on REF.
# Its 0, 1 or 2 is returned; any other code, or a failed requirement, is 2.
gated() {
  local ref="${1:-}" tmpfile target rc
  if [[ $# -ne 1 || -z "$ref" ]]; then _croft_err "usage: gated REF"; return 2; fi
  if ! _croft_state_ok; then _croft_err "gated: STATE '$STATE' is not a cut-over directory"; return 2; fi
  if ! git fetch --quiet --tags origin '+refs/heads/main:refs/remotes/origin/main' >&2; then
    _croft_err "gated: fetching origin main and tags failed"
    return 2
  fi
  tmpfile="$STATE/release-gate.sh.tmp"
  target="$STATE/release-gate.sh"
  if ! mkdir -p -- "$STATE" || ! git show refs/remotes/origin/main:.github/scripts/release-gate.sh > "$tmpfile"; then
    _croft_err "gated: origin/main has no .github/scripts/release-gate.sh"
    return 2
  fi
  if [[ ! -s "$tmpfile" ]]; then
    _croft_err "gated: origin/main's release-gate.sh is empty"
    return 2
  fi
  if ! grep -qF -- '# croft-release-gate: 1' "$tmpfile"; then
    _croft_err "gated: origin/main's release-gate.sh lacks the marker '# croft-release-gate: 1'"
    return 2
  fi
  if ! mv -f -- "$tmpfile" "$target" || [[ ! -s "$target" ]]; then
    _croft_err "gated: could not write $target"
    return 2
  fi
  rc=0
  bash "$target" "$ref" >&2 || rc=$?
  case "$rc" in
    0) _croft_err "gated: $ref carries the release gate" ;;
    1) _croft_err "gated: $ref does NOT carry the release gate" ;;
    2) _croft_err "gated: release-gate.sh could not judge $ref" ;;
    *)
      _croft_err "gated: release-gate.sh exited $rc"
      return 2
      ;;
  esac
  return "$rc"
}

# _croft_origin_ok: is origin exactly github.com/stevedcc/croft (or the test hook's URL)?
_croft_origin_ok() {
  local url
  if ! url=$(git remote get-url origin); then
    _croft_err "preflight: no origin remote"
    return 2
  fi
  if [[ -n "${CROFT_CUTOVER_TEST_ORIGIN:-}" ]]; then
    if [[ "$url" == "$CROFT_CUTOVER_TEST_ORIGIN" ]]; then return 0; fi
  elif [[ "$url" =~ ^(git@github\.com:stevedcc/croft|https://github\.com/stevedcc/croft)(\.git)?$ ]]; then
    return 0
  fi
  _croft_err "preflight: origin is '$url', not github.com/stevedcc/croft"
  return 1
}

# Step 0, read-only: the cut-over can start. Prints the T it would pick.
preflight() {
  local v sorted admin file rc t
  if [[ $# -ne 0 ]]; then _croft_err "usage: preflight"; return 2; fi
  if ! v=$(gh --version); then _croft_err "preflight: gh --version failed"; return 2; fi
  _croft_err "$v"
  if ! sorted=$(printf 'v0.10.0\nv0.9.0\n' | sort -V); then _croft_err "preflight: sort -V failed"; return 2; fi
  if [[ "$sorted" != $'v0.9.0\nv0.10.0' ]]; then
    _croft_err "preflight: sort -V does not order v0.10.0 after v0.9.0"
    return 1
  fi
  rc=0
  _croft_origin_ok || rc=$?
  if [[ $rc -ne 0 ]]; then return "$rc"; fi
  rc=0
  gh auth status >&2 || rc=$?
  if [[ $rc -eq 1 ]]; then _croft_err "preflight: gh is not logged in"; return 1; fi
  if [[ $rc -ne 0 ]]; then _croft_err "preflight: gh auth status failed ($rc)"; return 2; fi
  if ! admin=$(gh api "repos/$REPO" --jq .permissions.admin); then
    _croft_err "preflight: reading the repository failed"
    return 2
  fi
  case "$admin" in
    true) ;;
    false)
      _croft_err "preflight: no admin permission on $REPO (rulesets and workflow toggles need it)"
      return 1
      ;;
    *)
      _croft_err "preflight: unparsable .permissions.admin '$admin'"
      return 2
      ;;
  esac
  for file in auto-release.yml release.yml; do
    rc=0
    assert_workflow_state "$file" active || rc=$?
    if [[ $rc -ne 0 ]]; then return "$rc"; fi
  done
  rc=0
  quiet || rc=$?
  if [[ $rc -ne 0 ]]; then return "$rc"; fi
  rc=0
  t=$(newest_with_images) || rc=$?
  if [[ $rc -ne 0 ]]; then return "$rc"; fi
  printf '%s\n' "$t"
}

# Step 7: tag main's head as the next patch, if its ci is green, it is gated and you say y.
tag_next_patch() {
  local h n nc count rc runs line id status conclusion best_id=-1 best_status='' best_conclusion=''
  local major minor patch v exists answer got
  if [[ $# -ne 0 ]]; then _croft_err "usage: tag_next_patch"; return 2; fi
  if ! git fetch --quiet --tags origin '+refs/heads/main:refs/remotes/origin/main' >&2; then
    _croft_err "tag_next_patch: fetching origin main and tags failed"
    return 2
  fi
  if ! h=$(git rev-parse --verify --quiet 'refs/remotes/origin/main^{commit}') || ! _croft_is_sha "$h"; then
    _croft_err "tag_next_patch: could not resolve origin/main"
    return 2
  fi
  rc=0
  n=$(latest_tag) || rc=$?
  if [[ $rc -ne 0 ]]; then
    _croft_err "tag_next_patch: no stable tag to count from"
    return 2
  fi
  if ! nc=$(tag_commit "$n"); then return 2; fi
  if ! count=$(git rev-list --count "$nc..$h") || [[ ! "$count" =~ ^[0-9]+$ ]]; then
    _croft_err "tag_next_patch: could not count $n..$h"
    return 2
  fi
  if [[ "$count" -eq 0 ]]; then
    _croft_err "tag_next_patch: $n already contains main ($h): nothing to tag"
    return 0
  fi
  # The ci run for H: gh documents no order for the listing, so the newest is the greatest id.
  if ! runs=$(gh run list -R "$REPO" --workflow ci.yml --commit "$h" --event push --branch main --json databaseId,status,conclusion --jq '.[] | "\(.databaseId) \(.status) \(.conclusion)"'); then
    _croft_err "tag_next_patch: listing ci runs for $h failed"
    return 2
  fi
  if [[ -z "$runs" ]]; then
    _croft_err "tag_next_patch: no ci run for $h, could not check"
    return 2
  fi
  while IFS= read -r line; do
    if [[ ! "$line" =~ ^([0-9]+)\ ([a-z_]+)\ ?([a-z_]*)$ ]]; then
      _croft_err "tag_next_patch: unparsable ci run line '$line'"
      return 2
    fi
    id="${BASH_REMATCH[1]}"
    status="${BASH_REMATCH[2]}"
    conclusion="${BASH_REMATCH[3]}"
    if [[ "$id" -gt "$best_id" ]]; then
      best_id="$id"
      best_status="$status"
      best_conclusion="$conclusion"
    fi
  done <<< "$runs"
  if [[ "$best_status" != completed || "$best_conclusion" != success ]]; then
    _croft_err "tag_next_patch: ci run $best_id for $h is $best_status/${best_conclusion:-none}, not completed/success"
    return 1
  fi
  rc=0
  gated "$h" || rc=$?
  if [[ $rc -eq 1 ]]; then _croft_err "tag_next_patch: $h is not gated: no tag"; return 1; fi
  if [[ $rc -ne 0 ]]; then return 2; fi
  IFS=. read -r major minor patch <<< "${n#v}"
  v="v$major.$minor.$((patch + 1))"
  if ! exists=$(git ls-remote --tags origin "refs/tags/$v"); then
    _croft_err "tag_next_patch: git ls-remote origin failed"
    return 2
  fi
  if [[ -n "$exists" ]]; then
    _croft_err "tag_next_patch: $v is taken on origin: run again"
    return 1
  fi
  if git rev-parse --verify --quiet "refs/tags/$v" > /dev/null; then
    _croft_err "tag_next_patch: a leftover local tag $v exists: delete it (git tag -d $v)"
    return 2
  fi
  printf 'Tag %s on %s (main, ci green, gated)? [y/N] ' "$v" "$h" >&2
  answer=''
  if ! IFS= read -r answer; then answer=''; fi
  if [[ "$answer" != y ]]; then
    _croft_err "tag_next_patch: not tagged"
    return 1
  fi
  if ! git tag -a "$v" -m "Croft ${v#v}" "$h" >&2; then
    _croft_err "tag_next_patch: creating the local tag $v failed"
    return 2
  fi
  if ! git push --quiet origin "refs/tags/$v" >&2; then
    if ! git tag -d "$v" > /dev/null; then
      _croft_err "tag_next_patch: the push failed, and deleting the local tag $v failed too"
      return 2
    fi
    if ! exists=$(git ls-remote --tags origin "refs/tags/$v"); then
      _croft_err "tag_next_patch: the push failed, and checking origin for $v failed too"
      return 2
    fi
    if [[ -n "$exists" ]]; then
      _croft_err "tag_next_patch: $v was taken on origin meanwhile: run again"
      return 1
    fi
    _croft_err "tag_next_patch: pushing $v failed"
    return 2
  fi
  rc=0
  got=$(tag_commit "$v") || rc=$?
  if [[ $rc -ne 0 || "$got" != "$h" ]]; then
    _croft_err "tag_next_patch: origin's $v reads back as '${got:-absent}', not $h"
    return 2
  fi
  printf 'tagged %s on %s\n' "$v" "$h"
}

# Steps 8 and abort 5: remove the cut-over state ($STATE).
cutover_done() {
  if [[ $# -ne 0 ]]; then _croft_err "usage: cutover_done"; return 2; fi
  if ! _croft_state_ok; then _croft_err "cutover_done: STATE '$STATE' is not a cut-over directory"; return 2; fi
  if ! rm -rf -- "$STATE" || [[ -e "$STATE" ]]; then
    _croft_err "cutover_done: could not remove $STATE"
    return 2
  fi
  _croft_err "removed $STATE"
}
