#!/usr/bin/env bash
# Measure the corpus at the commits pinned in data/phase6-corpus-shas.json (SyntaxOnly)
# with the current unilyze. Build it first: dotnet build src/Unilyze -c Release -f net10.0
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
DATA_DIR="$ROOT/tasks/cross-validation/data"
REPO_ROOT="/tmp/cross-validation-repos"
UNILYZE=(dotnet run --project "$ROOT/src/Unilyze" -c Release --framework net10.0 --no-build --)

measure() {
  local key="$1" clone_dir="$REPO_ROOT/$2" subdir="$3" repo sha
  local output="$DATA_DIR/unilyze-${key}-mv2.json"
  repo="$(jq -r ".${key}.repo" "$DATA_DIR/phase6-corpus-shas.json")"
  sha="$(jq -r ".${key}.sha" "$DATA_DIR/phase6-corpus-shas.json")"

  if [[ ! -d "$clone_dir/.git" ]]; then
    git clone --depth 1 "https://github.com/$repo" "$clone_dir"
  fi
  git -C "$clone_dir" cat-file -e "$sha^{commit}" 2>/dev/null \
    || git -C "$clone_dir" fetch --depth 1 origin "$sha"
  git -C "$clone_dir" checkout -q "$sha"

  echo "Measuring $key at $sha -> $output"
  "${UNILYZE[@]}" -p "$clone_dir/$subdir" -f json --level syntax -o "$output"
  jq -r '.metricsVersion, .analysisLevel, (.typeMetrics | length)' "$output"
}

mkdir -p "$REPO_ROOT"
measure bossroom bossroom .
measure hmf HelloMarioFramework .
measure unitask UniTask src/UniTask
measure vcontainer VContainer VContainer
measure self unilyze src/Unilyze
