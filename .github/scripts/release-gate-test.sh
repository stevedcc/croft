#!/usr/bin/env bash
# Tests .github/scripts/release-gate.sh (brief 20b item 4). Run from the repository root after
# `git fetch origin --tags`:
#
#   bash .github/scripts/release-gate-test.sh
#
# Real commits of this repository are only read. Synthetic commits are made in a throwaway
# repository under a temporary directory, so the worktree, the index and the branches are never
# touched. Not wired into ci.yml: ci checks out shallow and without tags.
set -euo pipefail

script="$(git rev-parse --show-toplevel)/.github/scripts/release-gate.sh"
pre_gate_release='v0.8.0'
pre_gate_renovate='5e4846d' # "Update NuGet packages" by renovate[bot], before the gate

for ref in "$pre_gate_release" "$pre_gate_renovate"; do
  if ! git cat-file -e "$ref^{commit}" 2>/dev/null; then
    echo "$ref is missing: run 'git fetch origin --tags' first" >&2
    exit 2
  fi
done

failures=0
# expect <exit code> <description> <command...>: runs the command, compares its exit code.
expect() {
  local want="$1" what="$2"
  shift 2
  local got=0 out
  out=$("$@" 2>&1) || got=$?
  if [[ "$got" == "$want" ]]; then
    echo "ok   $what: exit $got${out:+ ($out)}"
  else
    echo "FAIL $what: exit $got, expected $want${out:+ ($out)}"
    failures=$((failures + 1))
  fi
}

# Real commits.
expect 1 "$pre_gate_release (a pre-gate release)" bash "$script" "$(git rev-parse "$pre_gate_release^{commit}")"
expect 1 "$pre_gate_renovate (a pre-gate Renovate commit)" bash "$script" "$(git rev-parse "$pre_gate_renovate^{commit}")"
expect 0 "HEAD (gated)" bash "$script" "$(git rev-parse HEAD)"
expect 2 "a sha that does not exist" bash "$script" 0123456789abcdef0123456789abcdef01234567

# Synthetic commits: HEAD's release.yml, unchanged and with one required string removed.
tmp=$(mktemp -d "${TMPDIR:-/tmp}/croft-release-gate.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
git init -q "$tmp"
mkdir -p "$tmp/.github/workflows"
original=$(git show HEAD:.github/workflows/release.yml)

# commit_variant <case> <content>: commits the content as release.yml in the throwaway repo.
commit_variant() {
  printf '%s\n' "$2" > "$tmp/.github/workflows/release.yml"
  git -C "$tmp" add .github/workflows/release.yml
  git -C "$tmp" -c user.name=test -c user.email=test@invalid -c commit.gpgsign=false \
    commit -q --allow-empty -m "$1"
}
# judge: runs the script inside the throwaway repo on its HEAD.
judge() {
  (cd "$tmp" && bash "$script" "$(git -C "$tmp" rev-parse HEAD)")
}

commit_variant unchanged "$original"
expect 0 "the unchanged release.yml" judge

required_lines=('# croft-release-gate: 1' '  tag:' '    needs: [tag]' '  base:')
for line in "${required_lines[@]}"; do
  if ! grep -qxF -- "$line" <<< "$original"; then
    echo "FAIL HEAD's release.yml has no line '$line' to remove"
    failures=$((failures + 1))
    continue
  fi
  commit_variant "without the line '$line'" "$(grep -vxF -- "$line" <<< "$original")"
  expect 1 "release.yml without the line '$line'" judge
done

substring='push-by-digest=true'
if [[ "$original" != *"$substring"* ]]; then
  echo "FAIL HEAD's release.yml has no '$substring' to remove"
  failures=$((failures + 1))
else
  commit_variant "without '$substring'" "${original//"$substring"/}"
  expect 1 "release.yml without '$substring'" judge
fi

# A commit with no release.yml at all.
git -C "$tmp" rm -q .github/workflows/release.yml
git -C "$tmp" -c user.name=test -c user.email=test@invalid -c commit.gpgsign=false \
  commit -q -m "no release.yml"
expect 1 "a commit without release.yml" judge

if (( failures > 0 )); then
  echo "$failures failure(s)"
  exit 1
fi
echo "all passed"
