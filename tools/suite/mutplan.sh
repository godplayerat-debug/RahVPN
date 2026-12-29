#!/usr/bin/env bash
# CI speed-up (owner decision 2026-12-29): mutant plan for one workflow run. Writes mode / changed / base to $GITHUB_OUTPUT.
#   full    = workflow_dispatch with full_mutants=true, or «[full]» in the head commit message (the final check before a version)
#   changed = default on push: only the mutants of the files changed since the last green run of this workflow on this branch
#             (falls back to the merge-base with origin/dev, and to full when neither is known)
# Usage (repo root, full history checkout): bash tools/suite/mutplan.sh <workflow file name, e.g. rahvpn.yml>
# Env: GH_TOKEN (actions: read), GITHUB_REPOSITORY, GITHUB_SHA, BRANCH, FULL_INPUT ('true' from the dispatch input)
set -euo pipefail
WF=$1
mode=changed; why=""; base=""
if [ "${FULL_INPUT:-}" = "true" ]; then mode=full; why="workflow_dispatch full_mutants=true"; fi
if git log -1 --format=%B HEAD | grep -qiF '[full]'; then mode=full; why="[full] in the commit message"; fi
if [ "$mode" = changed ]; then
  green=$(curl -fsSL -H "Authorization: Bearer $GH_TOKEN" -H "Accept: application/vnd.github+json" \
    "https://api.github.com/repos/$GITHUB_REPOSITORY/actions/workflows/$WF/runs?branch=${BRANCH}&status=success&per_page=1" \
    | jq -r '.workflow_runs[0].head_sha // empty') || green=""
  if [ -n "$green" ] && git cat-file -e "$green^{commit}" 2>/dev/null; then
    if git merge-base --is-ancestor "$green" HEAD; then base=$green; why="last green run $green"
    else base=$(git merge-base "$green" HEAD || true); why="merge-base with last green run $green (history rewritten)"; fi
  fi
  if [ -z "$base" ] && git rev-parse -q --verify origin/dev >/dev/null; then base=$(git merge-base origin/dev HEAD || true); why="merge-base with origin/dev (no green run on ${BRANCH})"; fi
  if [ -z "$base" ]; then mode=full; why="no green run and no merge-base: full"; fi
fi
changed=""
if [ "$mode" = changed ]; then changed=$(git diff --name-only "$base" HEAD | paste -sd';' -); fi
n=$(printf '%s' "$changed" | tr ';' '\n' | grep -c . || true)
echo "mutant plan: mode=$mode ($why), base=${base:-none}, $n changed file(s)"
printf '%s' "$changed" | tr ';' '\n' | sed 's/^/  changed: /'
{ echo "mode=$mode"; echo "base=$base"; echo "changed=$changed"; } >> "${GITHUB_OUTPUT:-/dev/null}"
{ echo "### Mutant plan: **$mode**"; echo "$why; base \`${base:-none}\`; $n changed file(s). Full run: Actions → Run workflow → full_mutants, or \`[full]\` in the commit message."; } >> "${GITHUB_STEP_SUMMARY:-/dev/null}"
