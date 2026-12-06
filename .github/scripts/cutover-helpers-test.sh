#!/usr/bin/env bash
# Tests .github/scripts/cutover-helpers.sh (brief 20b item 5), offline. Run from the repository
# root:
#
#   bash .github/scripts/cutover-helpers-test.sh
#
# It never contacts GitHub or the real origin and never touches this worktree, its index or its
# branches: every case runs in a fresh copy of a fixture under a mktemp directory (a bare
# repository as `origin`, a clone of it as the working repository, a stub `gh` and a stub `sleep`
# first on PATH). Git may only use local paths (GIT_ALLOW_PROTOCOL=file). Every case runs in two
# contexts, bare under `set -euo pipefail; shopt -s inherit_errexit` and inside `if`; `gated` and
# `tag_next_patch` also under `||`. Needs bash 4.4 or later and jq. Not wired into ci.yml.
set -euo pipefail

root=$(git rev-parse --show-toplevel)
LIB="$root/.github/scripts/cutover-helpers.sh"
GATE_SCRIPT="$root/.github/scripts/release-gate.sh"
RELEASE_YML="$root/.github/workflows/release.yml"
command -v jq > /dev/null || { echo "jq is required" >&2; exit 2; }
REAL_GIT=$(command -v git)
REAL_SORT=$(command -v sort)
export LIB REAL_GIT REAL_SORT

tmp=$(mktemp -d "${TMPDIR:-/tmp}/croft20b.XXXXXX")
cleanup() {
  chmod -R u+w "$tmp" 2> /dev/null || true
  rm -rf "$tmp"
}
trap cleanup EXIT

# Isolation from the user's git configuration and from the network.
export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null GIT_ALLOW_PROTOCOL=file
export GIT_TERMINAL_PROMPT=0 GIT_CEILING_DIRECTORIES="$tmp"
unset GIT_DIR GIT_WORK_TREE CROFT_CUTOVER_TEST_ORIGIN

passes=0
failures=0
CASE=''
CTX=''
bad() {
  echo "FAIL [$CASE/$CTX] $*"
  failures=$((failures + 1))
}
good() { passes=$((passes + 1)); }
check() { # check <description> <command...>
  local what="$1"
  shift
  if "$@"; then good; else bad "$what"; fi
}

# ---------------------------------------------------------------------------------------------
# The template fixture, built once and copied for every case and context.
# ---------------------------------------------------------------------------------------------
TMPL="$tmp/template"
mkdir -p "$TMPL"
gitc() { "$REAL_GIT" -c user.name=test -c user.email=test@invalid -c commit.gpgsign=false -c tag.gpgSign=false "$@"; }

build_template() {
  local seed="$TMPL/seed" n=0 t
  "$REAL_GIT" init -q --bare "$TMPL/origin.git"
  "$REAL_GIT" -C "$TMPL/origin.git" symbolic-ref HEAD refs/heads/main
  "$REAL_GIT" init -q "$seed"
  "$REAL_GIT" -C "$seed" checkout -q -b main
  mkdir -p "$seed/.github/scripts" "$seed/.github/workflows"
  cp "$GATE_SCRIPT" "$seed/.github/scripts/release-gate.sh"
  # Before v0.8.1 the commits carry the old release.yml (no marker): not gated.
  grep -vxF '# croft-release-gate: 1' "$RELEASE_YML" > "$seed/.github/workflows/release.yml"
  for t in v0.7.0 v0.7.1 v0.7.2 v0.7.3 v0.7.4 v0.7.5 v0.7.6 v0.7.7 v0.7.8 v0.7.9 v0.7.10 v0.8.0; do
    n=$((n + 1))
    echo "$t" > "$seed/version"
    gitc -C "$seed" add -A
    gitc -C "$seed" commit -q -m "release $t"
    gitc -C "$seed" tag "$t" # lightweight
  done
  cp "$RELEASE_YML" "$seed/.github/workflows/release.yml"
  echo v0.8.1 > "$seed/version"
  gitc -C "$seed" add -A
  gitc -C "$seed" commit -q -m "release v0.8.1 (gated)"
  gitc -C "$seed" tag -a v0.8.1 -m "Croft 0.8.1" # annotated
  echo next > "$seed/version"
  gitc -C "$seed" add -A
  gitc -C "$seed" commit -q -m "after v0.8.1"
  gitc -C "$seed" tag -a v0.8.2-rc.1 -m "prerelease" # pre-release, ignored
  gitc -C "$seed" push -q "$TMPL/origin.git" main --tags
  rm -rf "$seed"
  "$REAL_GIT" clone -q "$TMPL/origin.git" "$TMPL/work"
  "$REAL_GIT" -C "$TMPL/work" config user.name test
  "$REAL_GIT" -C "$TMPL/work" config user.email test@invalid
  "$REAL_GIT" -C "$TMPL/work" config commit.gpgsign false
  "$REAL_GIT" -C "$TMPL/work" config tag.gpgSign false

  mkdir -p "$TMPL/bin" "$TMPL/gh/workflows" "$TMPL/gh/runs" "$TMPL/gh/ci" "$TMPL/gh/fail" \
    "$TMPL/gh/packages/croft-api" "$TMPL/gh/packages/croft-web"
  write_gh_stub > "$TMPL/bin/gh"
  cat > "$TMPL/bin/sleep" << 'EOF'
#!/usr/bin/env bash
printf '%s\n' "$*" >> "$GH_STUB_DIR/sleep.log"
EOF
  chmod +x "$TMPL/bin/gh" "$TMPL/bin/sleep"
  : > "$TMPL/gh/log"
  : > "$TMPL/gh/sleep.log"
  echo '{"full_name":"stevedcc/croft","permissions":{"admin":true,"push":true}}' > "$TMPL/gh/repo.json"
  echo '{"id":101,"name":"auto-release","path":".github/workflows/auto-release.yml","state":"active"}' > "$TMPL/gh/workflows/auto-release.yml.json"
  echo '{"id":102,"name":"Release","path":".github/workflows/release.yml","state":"active"}' > "$TMPL/gh/workflows/release.yml.json"
  echo '{"id":103,"name":"ci","path":".github/workflows/ci.yml","state":"active"}' > "$TMPL/gh/workflows/ci.yml.json"
  echo '[{"databaseId":11,"status":"completed","conclusion":"success","name":"auto-release"},{"databaseId":10,"status":"completed","conclusion":"success","name":"auto-release"}]' > "$TMPL/gh/runs/auto-release.yml.json"
  echo '[{"databaseId":21,"status":"completed","conclusion":"success","name":"Release"}]' > "$TMPL/gh/runs/release.yml.json"
  echo '{"message":"Server Error","documentation_url":"https://docs.github.com/rest","status":"500"}' > "$TMPL/gh/error.json"
  local h
  h=$("$REAL_GIT" -C "$TMPL/work" rev-parse HEAD)
  echo '[{"databaseId":300,"status":"completed","conclusion":"success"}]' > "$TMPL/gh/ci/$h.json"
  set_images_in "$TMPL" '0.8.1 0.8 latest' '0.8.0'
}

# set_images_in <fixture> <tags of version 1> [<tags of version 2>...]: page 1 of both packages.
set_images_in() {
  local dir="$1" x
  shift
  for x in api web; do
    version_list "$@" > "$dir/gh/packages/croft-$x/page1.json"
  done
}
# version_list <tags...>: a versions page; each argument is one version's space-separated tags.
version_list() {
  local i=0 arg out='['
  for arg in "$@"; do
    i=$((i + 1))
    [[ $i -gt 1 ]] && out+=','
    out+="{\"id\":$i,\"name\":\"sha256:$(printf '%064d' "$i")\",\"metadata\":{\"package_type\":\"container\",\"container\":{\"tags\":$(tags_json "$arg")}}}"
  done
  out+=",{\"id\":99,\"name\":\"sha256:$(printf '%064d' 99)\",\"metadata\":{\"package_type\":\"container\",\"container\":{\"tags\":[]}}}]"
  printf '%s\n' "$out"
}
tags_json() {
  local t out='[' first=1
  for t in $1; do
    if [[ $first -eq 0 ]]; then out+=','; fi
    first=0
    out+="\"$t\""
  done
  printf '%s]' "$out"
}

# The stub gh. Behaviour follows gh's (see the brief's stub table); anything else is "unknown".
write_gh_stub() {
  cat << 'STUB'
#!/usr/bin/env bash
set -uo pipefail
D="$GH_STUB_DIR"
O="$ORIGIN_REPO"
printf -v call '%q ' "$@"
call=${call% }
printf 'CALL %s\n' "$call" >> "$D/log"
unknown() {
  printf 'UNKNOWN %s%s\n' "$call" "${1:+ ($1)}" >> "$D/log"
  exit 1
}
# gh's --jq output (go-gh pkg/jq): strings raw, null as an empty line, other scalars as JSON,
# arrays and objects as compact JSON on one line.
emit() { # emit <filter>  (JSON on stdin)
  jq -r "($1) | if type == \"null\" then \"\" elif type == \"array\" or type == \"object\" then tojson else . end"
}
api_error() { # api_error <body file>: the error body unfiltered on stdout, gh's message on stderr
  cat "$1"
  local msg status
  msg=$(jq -r '.message // "error"' "$1")
  status=$(jq -r '.status // "500"' "$1")
  echo "gh: $msg (HTTP $status)" >&2
  exit 1
}
api_fail_check() { if [[ -e "$D/fail/$1" ]]; then api_error "$D/error.json"; fi; }
plain_fail_check() {
  if [[ -e "$D/fail/$1" ]]; then
    echo "stub failure: $1" >&2
    exit 1
  fi
}
resolve_workflow() { # a file name or id resolves whatever the state; a name only among active
  local sel="$1" f base
  for f in "$D"/workflows/*.json; do
    [[ -e "$f" ]] || continue
    base=$(basename "$f" .json)
    if [[ "$sel" == "$base" || "$sel" == "$(jq -r .id "$f")" ]]; then
      echo "$base"
      return 0
    fi
  done
  for f in "$D"/workflows/*.json; do
    [[ -e "$f" ]] || continue
    if [[ "$sel" == "$(jq -r .name "$f")" && "$(jq -r .state "$f")" == active ]]; then
      basename "$f" .json
      return 0
    fi
  done
  echo "could not find any workflows named $sel" >&2
  return 1
}
project() { # project <comma-separated fields>: gh's --json field selection
  jq -c --arg f "$1" '[.[] | with_entries(select(.key as $k | ($f | split(",")) | index($k)))]'
}

if [[ $# -eq 1 && "$1" == --version ]]; then
  plain_fail_check version
  echo "gh version 2.83.0 (stub)"
  exit 0
fi
if [[ $# -eq 2 && "$1" == auth && "$2" == status ]]; then
  if [[ -e "$D/loggedout" ]]; then
    echo "You are not logged into any GitHub hosts. To log in, run: gh auth login" >&2
    exit 1
  fi
  echo "github.com: Logged in to github.com account test (stub)" >&2
  exit 0
fi

if [[ "${1:-}" == api ]]; then
  shift
  method=GET paginate=0 jqf='' has_jq=0 endpoint='' fields=()
  while [[ $# -gt 0 ]]; do
    case "$1" in
      -X) method="${2:-}"; shift 2 || unknown ;;
      --paginate) paginate=1; shift ;;
      --jq) jqf="${2:-}"; has_jq=1; shift 2 || unknown ;;
      -f|-F) fields+=("$1 ${2:-}"); shift 2 || unknown ;;
      -*) unknown "flag $1" ;;
      *) if [[ -n "$endpoint" ]]; then unknown "second endpoint"; fi; endpoint="$1"; shift ;;
    esac
  done
  if [[ "$method" == GET && "$endpoint" == repos/stevedcc/croft && $paginate -eq 0 && ${#fields[@]} -eq 0 ]]; then
    api_fail_check repo
    if [[ $has_jq -eq 1 ]]; then emit "$jqf" < "$D/repo.json" || exit 1; else cat "$D/repo.json"; fi
    exit 0
  fi
  if [[ "$method" == GET && "$endpoint" =~ ^repos/stevedcc/croft/actions/workflows/([^/]+)$ && $paginate -eq 0 && ${#fields[@]} -eq 0 ]]; then
    wf="${BASH_REMATCH[1]}"
    api_fail_check "workflow-$wf"
    if [[ ! -e "$D/workflows/$wf.json" ]]; then
      echo "gh: Not Found (HTTP 404)" >&2
      exit 1
    fi
    if [[ $has_jq -eq 1 ]]; then emit "$jqf" < "$D/workflows/$wf.json" || exit 1; else cat "$D/workflows/$wf.json"; fi
    exit 0
  fi
  if [[ "$method" == GET && "$endpoint" =~ ^/users/stevedcc/packages/container/(croft-(api|web))/versions$ && $paginate -eq 1 && $has_jq -eq 1 && ${#fields[@]} -eq 0 ]]; then
    pkg="${BASH_REMATCH[1]}"
    n=1
    while :; do
      page="$D/packages/$pkg/page$n.json"
      if [[ -e "$D/packages/$pkg/page$n.fail" ]]; then api_error "$D/error.json"; fi
      if [[ ! -e "$page" ]]; then
        if [[ $n -eq 1 ]]; then echo '[]' | emit "$jqf" || exit 1; fi
        break
      fi
      emit "$jqf" < "$page" || exit 1
      n=$((n + 1))
    done
    exit 0
  fi
  if [[ "$method" == GET && "$endpoint" =~ ^repos/stevedcc/croft/compare/([^.]+)\.\.\.([^.]+)$ && $paginate -eq 0 && "$jqf" == .status && ${#fields[@]} -eq 0 ]]; then
    a="${BASH_REMATCH[1]}" b="${BASH_REMATCH[2]}"
    api_fail_check compare
    ca=$(git -C "$O" rev-parse -q --verify "$a^{commit}") || { echo '{"message":"Not Found","status":"404"}'; echo "gh: Not Found (HTTP 404)" >&2; exit 1; }
    cb=$(git -C "$O" rev-parse -q --verify "$b^{commit}") || { echo '{"message":"Not Found","status":"404"}'; echo "gh: Not Found (HTTP 404)" >&2; exit 1; }
    if [[ "$ca" == "$cb" ]]; then echo identical
    elif git -C "$O" merge-base --is-ancestor "$ca" "$cb"; then echo ahead
    elif git -C "$O" merge-base --is-ancestor "$cb" "$ca"; then echo behind
    else echo diverged
    fi
    exit 0
  fi
  if [[ "$method" == POST && "$endpoint" == repos/stevedcc/croft/git/refs && $paginate -eq 0 && $has_jq -eq 0 && ${#fields[@]} -eq 2 && "${fields[0]}" == "-f ref=refs/heads/released" && "${fields[1]}" =~ ^-f\ sha=([0-9a-f]{40})$ ]]; then
    c="${BASH_REMATCH[1]}"
    api_fail_check post
    if ! git -C "$O" update-ref refs/heads/released "$c" '' 2> /dev/null; then
      echo '{"message":"Reference already exists","status":"422"}'
      echo "gh: Reference already exists (HTTP 422)" >&2
      exit 1
    fi
    echo "{\"ref\":\"refs/heads/released\",\"object\":{\"sha\":\"$c\"}}"
    exit 0
  fi
  if [[ "$method" == PATCH && "$endpoint" == repos/stevedcc/croft/git/refs/heads/released && $paginate -eq 0 && $has_jq -eq 0 && ${#fields[@]} -eq 2 && "${fields[0]}" =~ ^-f\ sha=([0-9a-f]{40})$ && "${fields[1]}" == "-F force=false" ]]; then
    c="${BASH_REMATCH[1]}"
    api_fail_check patch
    old=$(git -C "$O" rev-parse -q --verify refs/heads/released) || { echo '{"message":"Reference does not exist","status":"422"}'; echo "gh: Reference does not exist (HTTP 422)" >&2; exit 1; }
    if ! git -C "$O" merge-base --is-ancestor "$old" "$c" 2> /dev/null || ! git -C "$O" update-ref refs/heads/released "$c" "$old"; then
      echo '{"message":"Update is not a fast forward","status":"422"}'
      echo "gh: Update is not a fast forward (HTTP 422)" >&2
      exit 1
    fi
    if [[ -e "$D/after_patch" ]]; then git -C "$O" update-ref refs/heads/released "$(cat "$D/after_patch")"; fi
    echo "{\"ref\":\"refs/heads/released\",\"object\":{\"sha\":\"$c\"}}"
    exit 0
  fi
  unknown "api"
fi

if [[ "${1:-}" == run && "${2:-}" == list ]]; then
  shift 2
  repo='' wfsel='' limit='' json='' jqf='' has_jq=0 commit='' event='' branch=''
  while [[ $# -gt 0 ]]; do
    case "$1" in
      -R) repo="${2:-}"; shift 2 || unknown ;;
      --workflow) wfsel="${2:-}"; shift 2 || unknown ;;
      --limit) limit="${2:-}"; shift 2 || unknown ;;
      --json) json="${2:-}"; shift 2 || unknown ;;
      --jq) jqf="${2:-}"; has_jq=1; shift 2 || unknown ;;
      --commit) commit="${2:-}"; shift 2 || unknown ;;
      --event) event="${2:-}"; shift 2 || unknown ;;
      --branch) branch="${2:-}"; shift 2 || unknown ;;
      *) unknown "flag $1" ;;
    esac
  done
  [[ "$repo" == stevedcc/croft && -n "$wfsel" && -n "$json" ]] || unknown "run list"
  wf=$(resolve_workflow "$wfsel") || exit 1
  if [[ -z "$commit$event$branch" && "$limit" =~ ^[0-9]+$ ]]; then
    plain_fail_check "runlist-$wf"
    if [[ -d "$D/runs/$wf.queue" ]]; then
      count=0
      [[ -e "$D/runs/$wf.count" ]] && count=$(cat "$D/runs/$wf.count")
      count=$((count + 1))
      echo "$count" > "$D/runs/$wf.count"
      entry="$D/runs/$wf.queue/$count"
      [[ -e "$entry" ]] || unknown "queue for $wf exhausted"
      if [[ "$(cat "$entry")" == FAIL ]]; then echo "stub failure: runlist $wf" >&2; exit 1; fi
      data=$(cat "$entry")
    elif [[ -e "$D/runs/$wf.json" ]]; then
      data=$(cat "$D/runs/$wf.json")
    else
      data='[]'
    fi
    data=$(jq -c --argjson n "$limit" '.[:$n]' <<< "$data" | project "$json") || exit 1
  elif [[ "$wf" == ci.yml && "$commit" =~ ^[0-9a-f]{40}$ && "$event" == push && "$branch" == main && -z "$limit" ]]; then
    plain_fail_check runlist-ci
    if [[ -e "$D/ci/$commit.json" ]]; then data=$(project "$json" < "$D/ci/$commit.json") || exit 1; else data='[]'; fi
  else
    unknown "run list shape"
  fi
  if [[ $has_jq -eq 1 ]]; then emit "$jqf" <<< "$data" || exit 1; else printf '%s\n' "$data"; fi
  exit 0
fi

unknown
STUB
}

build_template

# ---------------------------------------------------------------------------------------------
# Per-case fixture and runner.
# ---------------------------------------------------------------------------------------------
fresh() {
  F="$tmp/case"
  chmod -R u+w "$F" 2> /dev/null || true
  rm -rf "$F"
  cp -a "$TMPL" "$F"
  "$REAL_GIT" -C "$F/work" remote set-url origin "$F/origin.git"
  export GH_STUB_DIR="$F/gh" ORIGIN_REPO="$F/origin.git"
  unset CROFT_CUTOVER_TEST_ORIGIN
  STDIN=/dev/null
  STATE_DIR="$F/work/.git/croft-cutover"
  H=$("$REAL_GIT" -C "$F/work" rev-parse HEAD)
  # The first assertion, before any helper runs: origin is the temporary bare repository.
  if [[ "$("$REAL_GIT" -C "$F/work" remote get-url origin)" != "$F/origin.git" ]]; then
    echo "ABORT: the fixture clone's origin is not the temporary bare repository" >&2
    exit 2
  fi
}
og() { "$REAL_GIT" -C "$F/origin.git" "$@"; }
wg() { gitc -C "$F/work" "$@"; }
commit_of() { og rev-parse "$1^{commit}"; }
tag_snapshot() { { og for-each-ref --format='%(refname) %(objectname)' refs/tags; echo ---; wg for-each-ref --format='%(refname) %(objectname)' refs/tags; } }

# run <expected rc> <expected stdout> <helper> [args...]
# Expected stdout '*' skips the stdout comparison (it is still required empty on a non-zero rc).
run() {
  local want_rc="$1" want_out="$2" script
  shift 2
  # The snippets run in the child bash, which expands $LIB and "$@" itself.
  # shellcheck disable=SC2016
  case "$CTX" in
    bare) script='set -euo pipefail; shopt -s inherit_errexit; source "$LIB"; "$@"' ;;
    if) script='set -euo pipefail; shopt -s inherit_errexit; source "$LIB"; if "$@"; then exit 0; else exit $?; fi' ;;
    or) script='set -euo pipefail; shopt -s inherit_errexit; source "$LIB"; "$@" || exit $?' ;;
  esac
  RC=0
  (cd "$F/work" && PATH="$F/bin:$PATH" bash -c "$script" helper "$@" < "$STDIN" > "$F/out" 2> "$F/err") || RC=$?
  OUT=$(cat "$F/out")
  ERR=$(cat "$F/err")
  if [[ "$RC" != "$want_rc" ]]; then
    bad "$* returned $RC, expected $want_rc; stderr: $(tr '\n' '|' <<< "$ERR")"
  else
    good
  fi
  if [[ "$RC" != 0 && -s "$F/out" ]]; then
    bad "$* returned $RC with stdout: $OUT"
  fi
  if [[ "$want_out" != '*' && "$RC" == 0 && "$OUT" != "$want_out" ]]; then
    bad "$* printed '$OUT', expected '$want_out'"
  fi
  if grep -q '^UNKNOWN' "$GH_STUB_DIR/log"; then
    bad "unknown gh call: $(grep '^UNKNOWN' "$GH_STUB_DIR/log" | head -n 3 | tr '\n' '|')"
  fi
}
writes() { grep -c -e '^CALL api -X POST' -e '^CALL api -X PATCH' "$GH_STUB_DIR/log" || true; }
err_has() { grep -qF -- "$1" <<< "$ERR"; }

# cases <contexts> <case function...>
cases() {
  local ctxs="$1" c
  shift
  for c in "$@"; do
    for CTX in $ctxs; do
      CASE="$c"
      fresh
      "$c"
    done
  done
}

origin_missing() { wg remote set-url origin /nonexistent; }
add_tag() { # add_tag <tag> [<commit>]: annotated tag on origin, fetched into the clone
  gitc -C "$F/origin.git" tag -a "$1" -m "$1" "${2:-$H}"
  wg fetch -q origin --tags
}
disable() { jq -c '.state = "disabled_manually"' "$GH_STUB_DIR/workflows/$1.json" > "$F/wf.tmp" && mv "$F/wf.tmp" "$GH_STUB_DIR/workflows/$1.json"; }
note_file() { mkdir -p "$STATE_DIR"; printf '%s\n' "$2" > "$STATE_DIR/$1"; }
images() { set_images_in "$F" "$@"; }
pkg_page() { version_list "${@:3}" > "$GH_STUB_DIR/packages/croft-$1/page$2.json"; }
main_commit() { # main_commit <message> <file> <content>: a new commit on origin's main
  local w="$F/side"
  rm -rf "$w"
  "$REAL_GIT" clone -q "$F/origin.git" "$w"
  mkdir -p "$(dirname "$w/$2")"
  printf '%s' "$3" > "$w/$2" # no added newline: '' gives an empty file
  gitc -C "$w" add -A
  gitc -C "$w" commit -q -m "$1"
  gitc -C "$w" push -q origin main
  rm -rf "$w"
  og rev-parse main
}
main_remove() { # main_remove <message> <file>
  local w="$F/side"
  rm -rf "$w"
  "$REAL_GIT" clone -q "$F/origin.git" "$w"
  gitc -C "$w" rm -q "$2"
  gitc -C "$w" commit -q -m "$1"
  gitc -C "$w" push -q origin main
  rm -rf "$w"
  og rev-parse main
}
ci_runs() { printf '%s\n' "$2" > "$GH_STUB_DIR/ci/$1.json"; }

# ---------------------------------------------------------------------------------------------
# Cases
# ---------------------------------------------------------------------------------------------

# stable_tags / latest_tag
c_tags_none() {
  og for-each-ref --format='delete %(refname)' refs/tags | og update-ref --stdin
  run 0 '' stable_tags
  run 1 '' latest_tag
}
c_tags_prerelease_only() {
  og for-each-ref --format='delete %(refname)' refs/tags | og update-ref --stdin
  gitc -C "$F/origin.git" tag v0.9.0-rc.1 "$H"
  run 0 '' stable_tags
  run 1 '' latest_tag
}
c_tags_order() {
  add_tag v0.9.0
  add_tag v0.10.0
  run 0 '*' stable_tags
  check "v0.10.0 then v0.9.0 then v0.8.1 first" [ "$(head -n 3 <<< "$OUT" | tr '\n' ' ')" == 'v0.10.0 v0.9.0 v0.8.1 ' ]
  check "15 stable tags, no pre-release" [ "$(wc -l <<< "$OUT" | tr -d ' ')" == 15 ]
  run 0 v0.10.0 latest_tag
}
c_tags_lsremote_fails() {
  origin_missing
  run 2 '' stable_tags
  run 2 '' latest_tag
}

# tag_commit
c_tag_commit() {
  run 0 "$(commit_of v0.8.1)" tag_commit v0.8.1
  check "annotated tag is peeled" [ "$OUT" != "$(og rev-parse v0.8.1)" ]
  run 0 "$(commit_of v0.8.0)" tag_commit v0.8.0
  run 1 '' tag_commit v0.6.0
  run 2 '' tag_commit v0.8.2-rc.1
  run 2 '' tag_commit 'v0.8.1 x'
  run 2 '' tag_commit
  check "a missing argument gets a message, not set -u" err_has 'tag_commit'
  if grep -q 'unbound variable' <<< "$ERR"; then bad "set -u fired"; fi
}

# released_at
c_released_absent() { run 0 '' released_at; }
c_released_present() {
  og update-ref refs/heads/released "$(commit_of v0.8.0)"
  run 0 "$(commit_of v0.8.0)" released_at
}
c_released_lsremote_fails() { origin_missing; run 2 '' released_at; }
c_released_malformed() {
  cat > "$F/bin/git" << 'EOF'
#!/usr/bin/env bash
if [[ "$*" == "ls-remote origin refs/heads/released" ]]; then
  printf 'not-a-sha\trefs/heads/released\n'
  exit 0
fi
exec "$REAL_GIT" "$@"
EOF
  chmod +x "$F/bin/git"
  run 2 '' released_at
}

# note / noted
c_note_roundtrip() {
  run 0 '' note T v0.8.1
  run 0 v0.8.1 noted T
  run 0 '' note L v0.10.0
  run 0 v0.10.0 noted L
}
c_note_bad_key() { run 2 '' note X v0.8.1; run 2 '' noted X; run 2 '' note; run 2 '' noted; }
c_note_bad_value() {
  run 2 '' note T v0.8.1-rc.1
  run 2 '' note T 0.8.1
  run 2 '' note T
  check "nothing written" [ ! -e "$STATE_DIR/T" ]
}
c_noted_invalid_content() { note_file T garbage; run 2 '' noted T; }
c_noted_two_lines() { note_file T $'v0.8.1\nv0.8.0'; run 2 '' noted T; }
c_note_target_is_dir() { mkdir -p "$STATE_DIR/T"; run 2 '' note T v0.8.1; }
c_note_readonly() {
  mkdir -p "$STATE_DIR"
  chmod 555 "$STATE_DIR"
  run 2 '' note T v0.8.1
  chmod 755 "$STATE_DIR"
}
c_noted_missing() {
  run 2 '' noted T
  check "the message says to do step 2.3 first" err_has 'do step 2.3 first'
}

# has_images
c_has_both() { run 0 '' has_images v0.8.1; }
c_has_one() { pkg_page web 1 '0.8.0'; run 3 '' has_images v0.8.1; }
c_has_none() { run 1 '' has_images v0.7.5; }
c_has_bad_args() { run 2 '' has_images 0.8.1; run 2 '' has_images; run 2 '' has_images v0.8.1-rc.1; }
c_has_page2() {
  for x in api web; do
    pkg_page "$x" 1 '0.7.9' '0.7.8'
    pkg_page "$x" 2 '0.8.1 0.8 latest'
  done
  run 0 '' has_images v0.8.1
}
c_has_long_tags() {
  local long='' i
  for i in $(seq 1 40); do long+="t$i "; done
  images "$long 0.8.1 x y z"
  run 0 '' has_images v0.8.1
}
c_has_prefix_only() { images '0.8.10'; run 1 '' has_images v0.8.1; }
c_has_tags_missing_key() {
  for x in api web; do
    echo '[{"id":1,"name":"sha256:1","metadata":{"package_type":"container","container":{}}},{"id":2,"name":"sha256:2","metadata":{}}]' > "$GH_STUB_DIR/packages/croft-$x/page1.json"
  done
  run 1 '' has_images v0.8.1
}
c_has_tags_null_empty() {
  for x in api web; do
    echo '[{"id":1,"name":"sha256:1","metadata":{"container":{"tags":null}}},{"id":2,"name":"sha256:2","metadata":{"container":{"tags":[]}}}]' > "$GH_STUB_DIR/packages/croft-$x/page1.json"
  done
  run 1 '' has_images v0.8.1
}
c_has_index0() { images '0.8.1'; run 0 '' has_images v0.8.1; }
c_has_listing_fails() { touch "$GH_STUB_DIR/packages/croft-api/page1.fail"; run 2 '' has_images v0.8.1; }
c_has_fails_page2() {
  for x in api web; do pkg_page "$x" 1 '0.8.1 0.8 latest'; done
  touch "$GH_STUB_DIR/packages/croft-api/page2.fail"
  run 2 '' has_images v0.8.1
}

# newest_with_images
c_nwi_picks() {
  add_tag v0.8.2
  run 0 v0.8.1 newest_with_images
  check "the newer image-less tag is reported as unreleased" err_has 'v0.8.2'
}
c_nwi_half_first() { pkg_page web 1 '0.8.0'; run 3 '' newest_with_images; }
c_nwi_half_behind_none() {
  add_tag v0.8.2
  add_tag v0.8.3
  pkg_page api 1 '0.8.2' '0.8.1'
  pkg_page web 1 '0.8.1'
  run 3 '' newest_with_images
}
c_nwi_none_within_10() {
  images '0.7.2'
  run 1 '' newest_with_images
}
c_nwi_stable_tags_fails() { origin_missing; run 2 '' newest_with_images; }
c_nwi_has_images_fails() { touch "$GH_STUB_DIR/packages/croft-web/page1.fail"; run 2 '' newest_with_images; }

# fix_T
c_fixT_writes() {
  disable auto-release.yml
  disable release.yml
  add_tag v0.8.2
  run 0 'T=v0.8.1 L=v0.8.2' fix_T
  check "T noted" [ "$(cat "$STATE_DIR/T" 2> /dev/null)" == v0.8.1 ]
  check "L noted" [ "$(cat "$STATE_DIR/L" 2> /dev/null)" == v0.8.2 ]
}
c_fixT_active() {
  disable auto-release.yml
  run 1 '' fix_T
  check "nothing noted" [ ! -e "$STATE_DIR/T" ]
}
c_fixT_prop1() { disable auto-release.yml; disable release.yml; images '0.7.2'; run 1 '' fix_T; check "nothing noted" [ ! -e "$STATE_DIR/T" ]; }
c_fixT_prop2() { disable auto-release.yml; disable release.yml; touch "$GH_STUB_DIR/packages/croft-api/page1.fail"; run 2 '' fix_T; check "nothing noted" [ ! -e "$STATE_DIR/T" ]; }
c_fixT_prop3() {
  disable auto-release.yml
  disable release.yml
  add_tag v0.8.2
  add_tag v0.8.3
  pkg_page api 1 '0.8.2' '0.8.1'
  pkg_page web 1 '0.8.1'
  run 3 '' fix_T
  check "nothing noted" [ ! -e "$STATE_DIR/T" ]
}

# sync_released
sync_setup() { disable auto-release.yml; disable release.yml; note_file T v0.8.1; C=$(commit_of v0.8.1); }
released() { og rev-parse -q --verify refs/heads/released || true; }
c_sync_create() {
  sync_setup
  run 0 "released at $C = v0.8.1" sync_released
  check "origin released = C" [ "$(released)" == "$C" ]
  check "one POST with exact arguments" [ "$(grep -c "^CALL api -X POST repos/stevedcc/croft/git/refs -f ref=refs/heads/released -f sha=$C\$" "$GH_STUB_DIR/log")" == 1 ]
  check "one write" [ "$(writes)" == 1 ]
}
c_sync_identical() {
  sync_setup
  og update-ref refs/heads/released "$C"
  run 0 "released at $C = v0.8.1" sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released unchanged" [ "$(released)" == "$C" ]
}
c_sync_ff() {
  sync_setup
  og update-ref refs/heads/released "$(commit_of v0.8.0)"
  run 0 "released at $C = v0.8.1" sync_released
  check "origin released = C" [ "$(released)" == "$C" ]
  check "one PATCH with exact arguments" [ "$(grep -c "^CALL api -X PATCH repos/stevedcc/croft/git/refs/heads/released -f sha=$C -F force=false\$" "$GH_STUB_DIR/log")" == 1 ]
  check "one write" [ "$(writes)" == 1 ]
}
c_sync_behind() {
  sync_setup
  og update-ref refs/heads/released "$H"
  run 1 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released unchanged" [ "$(released)" == "$H" ]
}
c_sync_diverged() {
  sync_setup
  local side
  side=$(gitc -C "$F/origin.git" commit-tree -p "$(commit_of v0.8.0)" -m side "$(og rev-parse "v0.8.0^{tree}")")
  og update-ref refs/heads/released "$side"
  run 1 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released unchanged" [ "$(released)" == "$side" ]
}
c_sync_newer_images() {
  sync_setup
  add_tag v0.8.2
  images '0.8.2' '0.8.1'
  run 1 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released absent" [ -z "$(released)" ]
}
c_sync_not_disabled() {
  disable auto-release.yml
  note_file T v0.8.1
  run 1 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released absent" [ -z "$(released)" ]
}
c_sync_no_T() {
  disable auto-release.yml
  disable release.yml
  run 2 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released absent" [ -z "$(released)" ]
}
c_sync_nwi_fails() {
  sync_setup
  touch "$GH_STUB_DIR/packages/croft-api/page1.fail"
  run 2 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released absent" [ -z "$(released)" ]
}
c_sync_nwi_half() {
  sync_setup
  add_tag v0.8.2
  pkg_page api 1 '0.8.2' '0.8.1'
  pkg_page web 1 '0.8.1'
  run 3 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released absent" [ -z "$(released)" ]
}
c_sync_compare_fails() {
  sync_setup
  og update-ref refs/heads/released "$(commit_of v0.8.0)"
  touch "$GH_STUB_DIR/fail/compare"
  run 2 '' sync_released
  check "no write" [ "$(writes)" == 0 ]
  check "released unchanged" [ "$(released)" == "$(commit_of v0.8.0)" ]
}
c_sync_post_fails() {
  sync_setup
  touch "$GH_STUB_DIR/fail/post"
  run 2 '' sync_released
  check "released absent" [ -z "$(released)" ]
}
c_sync_patch_fails() {
  sync_setup
  og update-ref refs/heads/released "$(commit_of v0.8.0)"
  touch "$GH_STUB_DIR/fail/patch"
  run 2 '' sync_released
  check "released unchanged" [ "$(released)" == "$(commit_of v0.8.0)" ]
}
c_sync_readback_mismatch() {
  sync_setup
  og update-ref refs/heads/released "$(commit_of v0.8.0)"
  commit_of v0.7.9 > "$GH_STUB_DIR/after_patch"
  run 2 '' sync_released
  check "read-back mismatch" err_has 'reads back as'
  check "the PATCH was accepted" [ "$(writes)" == 1 ]
}

# new_tag
c_new_tag_none() { note_file L v0.8.1; run 0 '' new_tag; }
c_new_tag_newer() { note_file L v0.8.1; add_tag v0.8.2; run 0 v0.8.2 new_tag; }
c_new_tag_no_stable() {
  note_file L v0.8.1
  og for-each-ref --format='delete %(refname)' refs/tags | og update-ref --stdin
  run 2 '' new_tag
}
c_new_tag_no_L() { run 2 '' new_tag; }

# expected_flux_revision
c_efr_value() { note_file L v0.8.1; run 0 "v0.8.1@sha1:$(commit_of v0.8.1)" expected_flux_revision; }
c_efr_no_L() { run 2 '' expected_flux_revision; }

# gated
c_gated_fetch_fails() { origin_missing; run 2 '' gated "$H"; }
c_gated_show_fails() { main_remove "no gate script" .github/scripts/release-gate.sh > /dev/null; run 2 '' gated "$H"; }
c_gated_empty() { main_commit "empty gate script" .github/scripts/release-gate.sh '' > /dev/null; run 2 '' gated "$H"; }
c_gated_no_marker() {
  main_commit "gate script without the marker" .github/scripts/release-gate.sh $'#!/usr/bin/env bash\nexit 0' > /dev/null
  run 2 '' gated "$H"
}
c_gated_pass_0() { run 0 '' gated "$H"; }
c_gated_pass_1() {
  run 1 '' gated v0.8.0
  check "the script's reason goes to stderr" err_has 'croft-release-gate'
}
c_gated_pass_2() { run 2 '' gated 0123456789abcdef0123456789abcdef01234567; }
c_gated_other_code() {
  main_commit "gate script exiting 7" .github/scripts/release-gate.sh $'#!/usr/bin/env bash\n# croft-release-gate: 1\nexit 7' > /dev/null
  run 2 '' gated "$H"
}
c_gated_stale_copy() {
  mkdir -p "$STATE_DIR"
  printf '#!/usr/bin/env bash\n# croft-release-gate: 1\nexit 0\n' > "$STATE_DIR/release-gate.sh"
  run 1 '' gated v0.8.0
}
c_gated_missing_arg() { run 2 '' gated; }

# workflow_state / assert_workflow_state
c_ws_bad_state_arg() { run 2 '' assert_workflow_state release.yml enabled; run 2 '' assert_workflow_state release.yml; run 2 '' workflow_state; }
c_ws_active() { run 0 active workflow_state release.yml; run 0 '' assert_workflow_state release.yml active; run 1 '' assert_workflow_state release.yml disabled_manually; }
c_ws_disabled() {
  disable release.yml
  run 0 disabled_manually workflow_state release.yml
  run 0 '' assert_workflow_state release.yml disabled_manually
  run 1 '' assert_workflow_state release.yml active
}
c_ws_unknown() { run 2 '' workflow_state nosuch.yml; run 2 '' assert_workflow_state nosuch.yml active; }
c_ws_path_mismatch() {
  echo '{"id":102,"name":"Release","path":".github/workflows/other.yml","state":"active"}' > "$GH_STUB_DIR/workflows/release.yml.json"
  run 2 '' workflow_state release.yml
  run 2 '' assert_workflow_state release.yml active
}
c_ws_state_missing() {
  echo '{"id":102,"name":"Release","path":".github/workflows/release.yml"}' > "$GH_STUB_DIR/workflows/release.yml.json"
  run 2 '' workflow_state release.yml
}

# quiet
busy='[{"databaseId":12,"status":"in_progress","conclusion":""},{"databaseId":11,"status":"completed","conclusion":"success"}]'
c_quiet_disabled_ok() {
  disable release.yml
  run 0 '' quiet
  local order
  order=$({ grep -o '^CALL run list .*--workflow [a-z.-]*' "$GH_STUB_DIR/log" || true; } | sed 's/.*--workflow //' | tr '\n' ' ')
  check "auto-release.yml listed before release.yml" [ "$order" == 'auto-release.yml release.yml ' ]
}
c_quiet_busy_auto() { echo "$busy" > "$GH_STUB_DIR/runs/auto-release.yml.json"; run 1 '' quiet; check "the unfinished run is on stderr" err_has 12; }
c_quiet_busy_release() { echo "$busy" > "$GH_STUB_DIR/runs/release.yml.json"; run 1 '' quiet; }
c_quiet_unknown() { rm "$GH_STUB_DIR/workflows/auto-release.yml.json"; run 2 '' quiet; }
c_quiet_list_fails() { touch "$GH_STUB_DIR/fail/runlist-release.yml"; run 2 '' quiet; }
c_quiet_empty() { echo '[]' > "$GH_STUB_DIR/runs/release.yml.json"; run 2 '' quiet; }

# wait_quiet: one queued auto-release listing per quiet cycle: 0 quiet, 1 busy, 2 failing.
queue() {
  local q="$GH_STUB_DIR/runs/auto-release.yml.queue" i=0 r
  mkdir -p "$q"
  for r in "$@"; do
    i=$((i + 1))
    case "$r" in
      0) echo '[{"databaseId":11,"status":"completed","conclusion":"success"}]' > "$q/$i" ;;
      1) echo "$busy" > "$q/$i" ;;
      2) echo FAIL > "$q/$i" ;;
    esac
  done
  QLEN=$i
}
trace() { # trace <expected rc> <expected cycles> <expected sleeps, space-separated, '' for none>
  run "$1" '' wait_quiet
  local cycles sleeps consumed
  cycles=$(grep -c '^CALL run list .*--workflow auto-release.yml' "$GH_STUB_DIR/log" || true)
  sleeps=$(tr '\n' ' ' < "$GH_STUB_DIR/sleep.log")
  consumed=$(cat "$GH_STUB_DIR/runs/auto-release.yml.count" 2> /dev/null || echo 0)
  check "cycles $cycles, expected $2" [ "$cycles" == "$2" ]
  check "sleeps '$sleeps', expected '$3'" [ "$sleeps" == "$3" ]
  check "queue consumed ($consumed of $QLEN)" [ "$consumed" == "$QLEN" ]
}
c_wq_00() { queue 0 0; trace 0 2 '120 '; }
c_wq_1100() { queue 1 1 0 0; trace 0 4 '30 30 120 '; }
c_wq_0100() { queue 0 1 0 0; trace 0 4 '120 30 120 '; }
c_wq_2() { queue 2; trace 2 1 ''; }
c_wq_02() { queue 0 2; trace 2 2 '120 '; }

# preflight
pf() { export CROFT_CUTOVER_TEST_ORIGIN="$F/origin.git"; }
c_pf_pass() { pf; run 0 v0.8.1 preflight; check "gh --version on stderr" err_has 'gh version'; }
c_pf_origin_wrong() {
  run 1 '' preflight
  check "refused for origin" err_has 'not github.com/stevedcc/croft'
  local url
  for url in 'https://notgithub.com/stevedcc/croft' 'git@notgithub.com:stevedcc/croft.git' \
    'https://github.com/stevedcc/croftx' 'git@github.com:stevedcc/croft.git.evil' \
    'xgit@github.com:stevedcc/croft' 'https://github.com/stevedcc/croft/' 'ssh://git@github.com/stevedcc/croft'; do
    wg remote set-url origin "$url"
    run 1 '' preflight
  done
  wg remote set-url origin "$F/origin.git"
}
c_pf_origin_accepted() {
  # The real expected origin, checked by the origin step alone: preflight would go on to list
  # tags from it, and the test never contacts GitHub (GIT_ALLOW_PROTOCOL=file).
  local url
  for url in 'git@github.com:stevedcc/croft' 'git@github.com:stevedcc/croft.git' \
    'https://github.com/stevedcc/croft' 'https://github.com/stevedcc/croft.git'; do
    wg remote set-url origin "$url"
    run 0 '' _croft_origin_ok
  done
  wg remote set-url origin "$F/origin.git"
}
c_pf_sort() {
  pf
  STDIN=/dev/null
  cat > "$F/bin/sort" << 'EOF'
#!/usr/bin/env bash
args=()
for a in "$@"; do [[ "$a" == -V ]] || args+=("$a"); done
LC_ALL=C exec "$REAL_SORT" "${args[@]}"
EOF
  chmod +x "$F/bin/sort"
  run 1 '' preflight
  check "refused for sort -V" err_has 'sort -V'
}
c_pf_logged_out() { pf; touch "$GH_STUB_DIR/loggedout"; run 1 '' preflight; check "not logged in" err_has 'not logged in'; }
c_pf_not_admin() { pf; echo '{"permissions":{"admin":false}}' > "$GH_STUB_DIR/repo.json"; run 1 '' preflight; check "no admin" err_has 'no admin'; }
c_pf_admin_missing() { pf; echo '{"permissions":{"push":true}}' > "$GH_STUB_DIR/repo.json"; run 2 '' preflight; }
c_pf_disabled() { pf; disable auto-release.yml; run 1 '' preflight; check "workflow not active" err_has 'not active'; }
c_pf_busy() { pf; echo "$busy" > "$GH_STUB_DIR/runs/release.yml.json"; run 1 '' preflight; check "busy" err_has 'unfinished runs'; }
c_pf_no_images() { pf; images '0.6.0'; run 1 '' preflight; }
c_pf_half() { pf; pkg_page web 1 '0.8.0'; run 3 '' preflight; }
c_pf_quiet_error() { pf; touch "$GH_STUB_DIR/fail/runlist-auto-release.yml"; run 2 '' preflight; }
c_pf_version_fails() { pf; touch "$GH_STUB_DIR/fail/version"; run 2 '' preflight; }

# tag_next_patch. After every case that does not end in "tagged", the tags are unchanged.
tnp() { # tnp <expected rc> <expected stdout> [stdin]
  printf '%s\n' "${3:-y}" > "$F/answer"
  STDIN="$F/answer"
  local before
  before=$(tag_snapshot)
  run "$1" "$2" tag_next_patch
  if [[ "$1" != 0 || -z "$2" ]]; then
    check "tags unchanged" [ "$(tag_snapshot)" == "$before" ]
  fi
}
c_tnp_nothing() { add_tag v0.8.2 "$H"; tnp 0 ''; check "nothing to tag" err_has 'nothing to tag'; }
c_tnp_fetch_fails() { origin_missing; tnp 2 ''; wg remote set-url origin "$F/origin.git"; }
c_tnp_no_stable() {
  og for-each-ref --format='delete %(refname)' refs/tags | og update-ref --stdin
  wg for-each-ref --format='delete %(refname)' refs/tags | wg update-ref --stdin
  tnp 2 ''
}
c_tnp_ci_unfinished() { ci_runs "$H" '[{"databaseId":300,"status":"in_progress","conclusion":""}]'; tnp 1 ''; check "refused for ci" err_has 'in_progress'; }
c_tnp_ci_none() { ci_runs "$H" '[]'; tnp 2 ''; check "no ci run, could not check" err_has 'no ci run'; }
c_tnp_ci_red() { ci_runs "$H" '[{"databaseId":300,"status":"completed","conclusion":"failure"}]'; tnp 1 ''; check "refused for red ci" err_has 'completed/failure'; }
c_tnp_ci_newest_red() {
  ci_runs "$H" '[{"databaseId":300,"status":"completed","conclusion":"success"},{"databaseId":301,"status":"completed","conclusion":"failure"}]'
  tnp 1 ''
  check "judged the newest run, 301" err_has 'ci run 301'
}
c_tnp_not_gated() {
  local h2
  h2=$(main_commit "drop the marker" .github/workflows/release.yml "$(grep -vxF '# croft-release-gate: 1' "$RELEASE_YML")")
  wg fetch -q origin
  ci_runs "$h2" '[{"databaseId":310,"status":"completed","conclusion":"success"}]'
  tnp 1 ''
  check "refused as not gated" err_has 'is not gated'
}
c_tnp_gated_error() {
  local h2
  h2=$(main_commit "empty gate script" .github/scripts/release-gate.sh '')
  wg fetch -q origin
  ci_runs "$h2" '[{"databaseId":310,"status":"completed","conclusion":"success"}]'
  tnp 2 ''
}
c_tnp_answer_n() { tnp 1 '' n; check "asked, then not tagged" err_has 'not tagged'; }
c_tnp_taken() {
  # Staged race: v0.8.2 appears on origin after the tag listing that picked N = v0.8.1.
  gitc -C "$F/origin.git" tag v0.8.2 "$(commit_of v0.8.0)"
  cat > "$F/bin/git" << 'EOF'
#!/usr/bin/env bash
if [[ "$*" == "ls-remote --tags --refs origin" ]]; then
  "$REAL_GIT" "$@" | grep -v 'refs/tags/v0\.8\.2$'
  exit "${PIPESTATUS[0]}"
fi
if [[ "$1" == fetch ]]; then
  "$REAL_GIT" "$@" && "$REAL_GIT" tag -d v0.8.2 > /dev/null 2>&1
  exit 0
fi
exec "$REAL_GIT" "$@"
EOF
  chmod +x "$F/bin/git"
  tnp 1 ''
  check "taken on origin: run again" err_has 'is taken on origin'
}
c_tnp_leftover_local() { wg tag v0.8.2 "$(commit_of v0.8.0)"; tnp 2 ''; check "leftover local tag" err_has 'leftover local tag'; }
hook() { # hook <name> <body>
  printf '#!/usr/bin/env bash\n%s\n' "$2" > "$F/origin.git/hooks/$1"
  chmod +x "$F/origin.git/hooks/$1"
}
c_tnp_push_taken_meanwhile() {
  local other
  other=$(commit_of v0.8.0)
  hook pre-receive "unset GIT_QUARANTINE_PATH GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES
git update-ref refs/tags/v0.8.2 $other
echo 'stub: taken meanwhile' >&2
exit 1"
  printf 'y\n' > "$F/answer"
  STDIN="$F/answer"
  run 1 '' tag_next_patch
  check "taken meanwhile" err_has 'taken on origin meanwhile'
  check "origin's v0.8.2 is the other one" [ "$(og rev-parse -q --verify refs/tags/v0.8.2)" == "$other" ]
  check "the local tag was removed" [ -z "$(wg tag --list v0.8.2)" ]
}
c_tnp_push_query_fails() {
  hook pre-receive "touch '$F/pushed'; exit 1"
  cat > "$F/bin/git" << EOF
#!/usr/bin/env bash
if [[ -e '$F/pushed' && "\$1" == ls-remote ]]; then echo 'stub: origin unreachable' >&2; exit 128; fi
exec "\$REAL_GIT" "\$@"
EOF
  chmod +x "$F/bin/git"
  printf 'y\n' > "$F/answer"
  STDIN="$F/answer"
  run 2 '' tag_next_patch
  check "the query after the refused push failed" err_has 'checking origin for v0.8.2 failed'
  check "the local tag was removed" [ -z "$(wg tag --list v0.8.2)" ]
}
c_tnp_push_fails() {
  hook pre-receive "echo 'stub: refused' >&2; exit 1"
  tnp 2 ''
  check "pushing failed" err_has 'pushing v0.8.2 failed'
  check "the local tag was removed" [ -z "$(wg tag --list v0.8.2)" ]
}
c_tnp_readback_mismatch() {
  hook post-receive "git update-ref refs/tags/v0.8.2 $(commit_of v0.8.0)"
  printf 'y\n' > "$F/answer"
  STDIN="$F/answer"
  run 2 '' tag_next_patch
  check "read-back mismatch" err_has 'reads back as'
}
c_tnp_success() {
  tnp 0 "tagged v0.8.2 on $H"
  check "origin's v0.8.2 points at H" [ "$(og rev-parse -q --verify 'refs/tags/v0.8.2^{commit}')" == "$H" ]
  check "exactly one tag added on origin" [ "$(og tag --list 'v*' | wc -l | tr -d ' ')" == 15 ]
}

# cutover_done
c_done() {
  mkdir -p "$STATE_DIR"
  echo v0.8.1 > "$STATE_DIR/T"
  run 0 '' cutover_done
  check "STATE removed" [ ! -e "$STATE_DIR" ]
}
c_done_fails() {
  mkdir -p "$STATE_DIR/locked"
  echo x > "$STATE_DIR/locked/file"
  chmod 555 "$STATE_DIR/locked"
  run 2 '' cutover_done
  chmod 755 "$STATE_DIR/locked"
}

# ---------------------------------------------------------------------------------------------
# Library-level checks
# ---------------------------------------------------------------------------------------------
CTX=lib
CASE=sourcing
fresh
mkdir -p "$tmp/norepo"
rc=0
out=$(cd "$tmp/norepo" && bash -c 'source "$LIB" || r=$?; echo "rc=${r:-0}"; if declare -p STATE > /dev/null 2>&1; then echo STATE-defined; fi' 2> /dev/null) || rc=$?
check "sourcing outside a clone returns 2" [ "$(head -n 1 <<< "$out")" == 'rc=2' ]
check "sourcing outside a clone defines no STATE" [ "$(grep -c STATE-defined <<< "$out" || true)" == 0 ]
rc=0
bash "$LIB" > /dev/null 2>&1 || rc=$?
check "executing the library directly exits 2" [ "$rc" == 2 ]
out=$(cd "$F/work" && bash -c 'source "$LIB"; echo "$STATE|$REPO|$-"; shopt -q inherit_errexit && echo inherit || echo no-inherit')
check "STATE is the clone's absolute git dir plus croft-cutover" [ "${out%%|*}" == "$F/work/.git/croft-cutover" ]
check "REPO is stevedcc/croft" [ "$(head -n 1 <<< "$out" | cut -d'|' -f2)" == stevedcc/croft ]
check "sourcing sets no shell options" [ "$(head -n 1 <<< "$out" | cut -d'|' -f3)" == "$(bash -c 'echo $-')" ]
check "sourcing sets no shopt" [ "$(tail -n 1 <<< "$out")" == no-inherit ]

CASE=cross-file
check "release-gate.sh contains the marker literal" grep -qF '# croft-release-gate: 1' "$GATE_SCRIPT"
check "release.yml exists under the name quiet uses" [ -f "$root/.github/workflows/release.yml" ]
check "auto-release.yml exists under the name quiet uses" [ -f "$root/.github/workflows/auto-release.yml" ]
check "ci.yml exists under the name tag_next_patch selects" [ -f "$root/.github/workflows/ci.yml" ]
check ".gitattributes has '*.sh text eol=lf'" grep -qxF '*.sh text eol=lf' "$root/.gitattributes"
check "the library names these file names" grep -qF 'auto-release.yml release.yml' "$LIB"
check "the library selects ci.yml" grep -qF -- '--workflow ci.yml' "$LIB"

# ---------------------------------------------------------------------------------------------
# All cases, each context from a fresh fixture.
# ---------------------------------------------------------------------------------------------
both='bare if'
cases "$both" c_tags_none c_tags_prerelease_only c_tags_order c_tags_lsremote_fails \
  c_tag_commit \
  c_released_absent c_released_present c_released_lsremote_fails c_released_malformed \
  c_note_roundtrip c_note_bad_key c_note_bad_value c_noted_invalid_content c_noted_two_lines \
  c_note_target_is_dir c_note_readonly c_noted_missing \
  c_has_both c_has_one c_has_none c_has_bad_args c_has_page2 c_has_long_tags c_has_prefix_only \
  c_has_tags_missing_key c_has_tags_null_empty c_has_index0 c_has_listing_fails c_has_fails_page2 \
  c_nwi_picks c_nwi_half_first c_nwi_half_behind_none c_nwi_none_within_10 \
  c_nwi_stable_tags_fails c_nwi_has_images_fails \
  c_fixT_writes c_fixT_active c_fixT_prop1 c_fixT_prop2 c_fixT_prop3 \
  c_sync_create c_sync_identical c_sync_ff c_sync_behind c_sync_diverged c_sync_newer_images \
  c_sync_not_disabled c_sync_no_T c_sync_nwi_fails c_sync_nwi_half c_sync_compare_fails \
  c_sync_post_fails c_sync_patch_fails c_sync_readback_mismatch \
  c_new_tag_none c_new_tag_newer c_new_tag_no_stable c_new_tag_no_L \
  c_efr_value c_efr_no_L \
  c_ws_bad_state_arg c_ws_active c_ws_disabled c_ws_unknown c_ws_path_mismatch c_ws_state_missing \
  c_quiet_disabled_ok c_quiet_busy_auto c_quiet_busy_release c_quiet_unknown c_quiet_list_fails \
  c_quiet_empty \
  c_wq_00 c_wq_1100 c_wq_0100 c_wq_2 c_wq_02 \
  c_pf_pass c_pf_origin_wrong c_pf_origin_accepted c_pf_sort c_pf_logged_out c_pf_not_admin \
  c_pf_admin_missing c_pf_disabled c_pf_busy c_pf_no_images c_pf_half c_pf_quiet_error \
  c_pf_version_fails \
  c_done c_done_fails
cases 'bare if or' c_gated_fetch_fails c_gated_show_fails c_gated_empty c_gated_no_marker \
  c_gated_pass_0 c_gated_pass_1 c_gated_pass_2 c_gated_other_code c_gated_stale_copy \
  c_gated_missing_arg \
  c_tnp_nothing c_tnp_fetch_fails c_tnp_no_stable c_tnp_ci_unfinished c_tnp_ci_none c_tnp_ci_red \
  c_tnp_ci_newest_red c_tnp_not_gated c_tnp_gated_error c_tnp_answer_n c_tnp_taken \
  c_tnp_leftover_local c_tnp_push_taken_meanwhile c_tnp_push_query_fails c_tnp_push_fails \
  c_tnp_readback_mismatch c_tnp_success

echo "bash $BASH_VERSION; $passes checks passed, $failures failed"
if [[ $failures -gt 0 ]]; then exit 1; fi
