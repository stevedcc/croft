#!/usr/bin/env bash
# Does a commit carry the release gate (brief 20b, issue #135)? Usage:
#
#   bash .github/scripts/release-gate.sh <sha>
#
# Exit 0: the commit's release.yml has the gate (images tagged only after smoke, the `base` job).
# Exit 1: it doesn't; one reason line is printed. Releasing such a commit runs the old release.yml,
#         which tags before smoke: see README "Releases", the ungated-commit rule.
# Exit 2: <sha> is missing or not a commit.
#
# Run in a clone of the repository; it reads the commit with git only. It is a textual check
# (line matches): it refuses old files, which is its job, and does not defend against a crafted
# file, which would need a reviewed commit on main.
set -euo pipefail

sha="${1:-}"
if [[ -z "$sha" ]]; then
  echo "usage: release-gate.sh <sha>" >&2
  exit 2
fi
if ! git cat-file -e "$sha^{commit}" 2>/dev/null; then
  echo "$sha is not a commit" >&2
  exit 2
fi

file='.github/workflows/release.yml'
if ! git cat-file -e "$sha:$file" 2>/dev/null; then
  echo "$file is missing"
  exit 1
fi
content=$(git show "$sha:$file")

# The marker, one literal string (cutover-helpers.sh's `gated` checks main's copy of this script
# for it).
marker='# croft-release-gate: 1'
if ! grep -qxF -- "$marker" <<< "$content"; then
  echo "$file has no marker line '$marker'"
  exit 1
fi
# The structure: the tag job, the base job and its needs (the old release job has
# `needs: [image, smoke]` too, so that would not discriminate), and the push by digest.
for line in '  tag:' '    needs: [tag]' '  base:'; do
  if ! grep -qxF -- "$line" <<< "$content"; then
    echo "$file has no line '$line'"
    exit 1
  fi
done
if ! grep -qF -- 'push-by-digest=true' <<< "$content"; then
  echo "$file has no 'push-by-digest=true'"
  exit 1
fi
exit 0
