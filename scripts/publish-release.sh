#!/usr/bin/env bash
set -euo pipefail

: "${VERSION:?VERSION is required}" "${TAG:?TAG is required}" "${IMAGE:?IMAGE is required}"
test "$TAG" = "v$VERSION"
test "$(git rev-parse HEAD)" = "$(gh api "repos/$GITHUB_REPOSITORY/commits/$TAG" --jq .sha)"
SOURCE_SHA=$(git rev-parse HEAD)
SOURCE_MARKER="<!-- source-commit: $SOURCE_SHA -->"
FPK="liverecorder-$VERSION-x86_64.fpk"
REMOTE_DIR="/yidongpan/构建产物/${GITHUB_REPOSITORY#*/}/$VERSION"
(cd artifacts && sha256sum --check "$FPK.sha256")
bash scripts/verify-fnos-package.sh "artifacts/$FPK" "$VERSION"

# Verify both reused and freshly built candidates belong to the selected tag.
candidate="$IMAGE:candidate-${CANDIDATE_RUN_ID:-$GITHUB_RUN_ID}"
for arch in amd64 arm64; do
  docker buildx imagetools inspect "$candidate-$arch" --format '{{json .Image}}' > "$RUNNER_TEMP/image-$arch.json"
  jq -e --arg sha "$SOURCE_SHA" --arg arch "$arch" --arg version "$VERSION" \
    '.architecture == $arch and .config.Labels["org.opencontainers.image.revision"] == $sha and .config.Labels["org.opencontainers.image.version"] == $version' \
    "$RUNNER_TEMP/image-$arch.json"
done

releases=$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases?per_page=100" --jq '.[] | {tag_name, draft, target_commitish, body}')
release=$(jq -s -c --arg tag "$TAG" '.[] | select(.tag_name == $tag)' <<< "$releases")
if [ -n "$release" ]; then
  test "$(jq -r .draft <<< "$release")" = true || {
    echo "Release $TAG is already public; refusing to overwrite it." >&2; exit 1;
  }
  jq -e --arg marker "$SOURCE_MARKER" '(.body // "") | split("\n") | index($marker) != null' <<< "$release" >/dev/null || {
    echo 'Existing draft belongs to another commit; refusing to overwrite it.' >&2; exit 1;
  }
else
  # The tag already exists and is verified above. target_commitish is only a
  # creation hint, not the tag's identity. Using the default branch avoids
  # requesting workflow-modification permission for historical tagged commits.
  default_branch=$(gh api "repos/$GITHUB_REPOSITORY" --jq .default_branch)
  gh release create "$TAG" --verify-tag --target "$default_branch" --draft \
    --title "Live Recorder $VERSION" --notes "$SOURCE_MARKER" --generate-notes
fi

# Candidate tags survive failed attempts, allowing failed jobs to be rerun.
docker buildx imagetools create --tag "$candidate" \
  "$candidate-amd64" "$candidate-arm64"
docker buildx imagetools inspect --raw "$candidate" > "$RUNNER_TEMP/manifest.json"
jq -e '([.manifests[].platform | select(.os == "linux") | .architecture] | sort | unique) == ["amd64", "arm64"]' \
  "$RUNNER_TEMP/manifest.json"

for artifact in "$FPK" "$FPK.sha256"; do
  bash scripts/upload-openlist-artifact.sh "artifacts/$artifact" "$REMOTE_DIR"
done
gh release upload "$TAG" "artifacts/$FPK" "artifacts/$FPK.sha256" --clobber

# Promote stable tags only after all builds, smoke tests and uploads succeeded.
docker buildx imagetools create --tag "$IMAGE:$VERSION" --tag "$IMAGE:latest" "$candidate"
docker buildx imagetools inspect --raw "$IMAGE:$VERSION" > "$RUNNER_TEMP/published-manifest.json"
jq -e '([.manifests[].platform | select(.os == "linux") | .architecture] | sort | unique) == ["amd64", "arm64"]' \
  "$RUNNER_TEMP/published-manifest.json"
gh release edit "$TAG" --draft=false --latest

{
  printf '### Live Recorder %s\n\n' "$VERSION"
  printf -- '- Docker: `%s:%s` (amd64 + arm64), `latest`\n' "$IMAGE" "$VERSION"
  printf -- '- Release: https://github.com/%s/releases/tag/%s\n' "$GITHUB_REPOSITORY" "$TAG"
  printf -- '- OpenList: https://openlist.nxsir.cn%s/%s\n' "$REMOTE_DIR" "$FPK"
  cat "artifacts/$FPK.sha256"
} >> "$GITHUB_STEP_SUMMARY"
