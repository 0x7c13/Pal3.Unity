#!/usr/bin/env bash
set -euo pipefail

version=$1
directory=$2
tag="v$version"
marker="<!-- Pal3.Unity release workflow: $GITHUB_SHA -->"

tag_refs=$(git ls-remote origin "refs/tags/$tag" "refs/tags/$tag^{}")
if [[ -n "$tag_refs" ]]; then
  # ls-remote lists the peeled commit last for an annotated tag.
  tag_commit=$(awk 'END {print $1}' <<< "$tag_refs")
  if [[ "$tag_commit" != "$GITHUB_SHA" ]]; then
    echo "Tag $tag already points to $tag_commit, expected $GITHUB_SHA." >&2
    exit 1
  fi
fi

if release=$(gh release view "$tag" --json isDraft,targetCommitish,body,url 2>&1); then
  if ! jq -e --arg sha "$GITHUB_SHA" --arg marker "$marker" \
    '.isDraft and .targetCommitish == $sha and (.body | contains($marker))' <<< "$release" >/dev/null; then
    echo "Release $tag already exists outside this build's draft." >&2
    exit 1
  fi
elif [[ "$release" == 'release not found' ]]; then
  gh release create "$tag" --draft --target "$GITHUB_SHA" --title "$tag" --generate-notes --notes "$marker"
else
  printf '%s\n' "$release" >&2
  exit 1
fi

gh release upload "$tag" --clobber "$directory"/*.zip "$directory/SHA256SUMS.txt"
expected=$(printf '%s\n' "$directory"/*.zip "$directory/SHA256SUMS.txt" | sed 's|.*/||' | LC_ALL=C sort)
actual=$(gh release view "$tag" --json assets --jq '.assets[].name' | LC_ALL=C sort)
if [[ "$actual" != "$expected" ]]; then
  echo "The draft assets do not match the verified release files." >&2
  exit 1
fi

gh release edit "$tag" --draft=false
gh release view "$tag" --json url --jq .url >> "$GITHUB_STEP_SUMMARY"
