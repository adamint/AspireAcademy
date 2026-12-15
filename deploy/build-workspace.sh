#!/usr/bin/env bash
# Builds the learner workspace (published as the `workspace` branch) from this checkout.
# Usage: deploy/build-workspace.sh <out-dir> [version]
set -euo pipefail

out=${1:?usage: build-workspace.sh <out-dir> [version]}
repo=$(cd "$(dirname "$0")/.." && pwd)
version=${2:-$(git -C "$repo" rev-parse HEAD)}

rm -rf "$out"
mkdir -p "$out/.academy"
cp -R "$repo/workspace/." "$out/"

# Tracked and new files only, so bin/, obj/ and node_modules/ never ship.
(cd "$repo" && git ls-files -z --cached --others --exclude-standard -- AspireAcademy.Tool AspireAcademy.Grader.Runner curriculum \
  | while IFS= read -r -d '' file; do [ -f "$file" ] && printf '%s\0' "$file"; done \
  | tar --null -T - -cf -) | (cd "$out/.academy" && tar -xf -)

printf '%s\n' "$version" > "$out/.academy/version"
echo "Built workspace $version in $out"
