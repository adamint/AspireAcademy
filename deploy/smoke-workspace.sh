#!/usr/bin/env bash
# Builds the learner workspace and runs it the way a learner does: cold compile, start, check a solution, MCP.
# Usage: deploy/smoke-workspace.sh <out-dir>
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
ws=${1:?usage: smoke-workspace.sh <out-dir>}
"$repo/deploy/build-workspace.sh" "$ws"
cd "$ws"

timed() { local start=$SECONDS; "$@"; echo "::notice::$* took $((SECONDS - start))s"; }

timed dotnet .academy/academy.cs start basics-add-apphost
cp -R "$repo/curriculum/tracks/01-basics/challenges/01-add-apphost/solution/." basics/
timed dotnet .academy/academy.cs check
(cd basics && dotnet ../.academy/academy.cs status)

python=$(command -v python3 || command -v python)
"$python" "$repo/deploy/mcp-smoke.py" "$ws/.academy/academy.cs"
