# CI speed-up (owner decision 2026-12-29): which mutants an android/ci/*mutants.sh script runs. Sourced; same rules as
# tools/suite/mutsel.ps1: RAH_MUT_MODE=changed → only mutants of files in RAH_MUT_CHANGED (';'-separated; every mutant of the suite
# when one of its own test / mutant / build files changed); unset or anything else = all. RAH_MUT_SHARD=k/n → every n-th selected
# mutant from k. Unit tests (gradle testReleaseUnitTest in the build job) always run in full.
mut_init() { # $1=suite, then path globs that make the whole suite run when changed
  MUT_SUITE=$1; shift; MUT_SEEN=0; MUT_SEL=0; MUT_RUN=0; MUT_FULL=1; MUT_K=0; MUT_N=1; MUT_CHANGED=()
  IFS=';' read -r -a MUT_CHANGED <<< "${RAH_MUT_CHANGED:-}" || true
  local why="full mode" g c
  if [ "${RAH_MUT_MODE:-}" = changed ]; then
    MUT_FULL=0; why="changed files only (${#MUT_CHANGED[@]} changed)"
    for g in "$@" android/ci/mutsel.sh android/app/build.gradle.kts android/build.gradle.kts android/settings.gradle.kts android/gradle.properties; do
      for c in "${MUT_CHANGED[@]}"; do if [[ "$c" == $g ]]; then MUT_FULL=1; why="all: $c changed"; break 2; fi; done
    done
  fi
  if [[ "${RAH_MUT_SHARD:-}" =~ ^([0-9]+)/([0-9]+)$ ]] && [ "${BASH_REMATCH[2]}" -gt 1 ]; then MUT_K=${BASH_REMATCH[1]}; MUT_N=${BASH_REMATCH[2]}; why="$why, shard $MUT_K/$MUT_N"; fi
  echo "mutant selection $MUT_SUITE: $why"
}
mut_want() { # $1 = repo-relative file the mutant changes; status 0 = run it here
  MUT_SEEN=$((MUT_SEEN+1))
  if [ "$MUT_FULL" = 0 ]; then
    local hit=0 c; for c in "${MUT_CHANGED[@]}"; do [ "$c" = "$1" ] && hit=1; done
    [ "$hit" = 1 ] || return 1
  fi
  local i=$MUT_SEL; MUT_SEL=$((MUT_SEL+1))
  [ $((i % MUT_N)) -eq "$MUT_K" ] || return 1
  MUT_RUN=$((MUT_RUN+1)); return 0
}
mut_summary() { echo "mutant selection $MUT_SUITE: $MUT_RUN run here, $MUT_SEL selected of $MUT_SEEN"; }
