#!/usr/bin/env bash
set -euo pipefail

: "${TAG:?TAG is required}"
[[ "$TAG" =~ ^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]
VERSION=${TAG#v}
test "$VERSION" = "$(sed -n 's/^version=//p' fnos/manifest | tr -d '\r')"
SHA=$(git rev-parse HEAD)
test "$SHA" = "$(git rev-parse "refs/tags/$TAG^{commit}")"
git merge-base --is-ancestor "$SHA" origin/main

# An API or permission failure must not be mistaken for a missing release.
RELEASES=$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases?per_page=100" --jq '.[] | {tag_name, draft}')
if jq -s -e --arg tag "$TAG" 'any(.[]; .tag_name == $tag and .draft == false)' <<< "$RELEASES" >/dev/null; then
  echo "Release $TAG is already public; published versions are immutable." >&2
  exit 1
fi
printf 'tag=%s\nversion=%s\nsha=%s\n' "$TAG" "$VERSION" "$SHA" >> "$GITHUB_OUTPUT"
