#!/usr/bin/env bash
# 0.13.0 version bump: VersionTest must fail if versionName or versionCode in build.gradle.kts drifts.
# Usage (repo root, gradle on PATH): bash android/ci/vermutants.sh
set -u
F=android/app/build.gradle.kts
cp "$F" /tmp/build.gradle.kts.bak
bad=0
mut() { # $1=name $2=sed-expr
  cp /tmp/build.gradle.kts.bak "$F"; sed -i "$2" "$F"
  if ! grep -qE 'version(Name = "0\.11\.6"|Code = 1106)' "$F"; then echo "MUTANT $1: pattern not found"; bad=$((bad+1)); return; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.VersionTest > /tmp/vermut.log 2>&1; then
    echo "MUTANT $1 SURVIVED"; bad=$((bad+1)); else echo "mutant $1 killed"; fi
}
mut version-name-drift 's/versionName = "0.13.0"/versionName = "0.11.6"/'
mut version-code-drift 's/versionCode = 1300/versionCode = 1106/'
cp /tmp/build.gradle.kts.bak "$F"
echo "2 mutants, $bad problems"
[ "$bad" -eq 0 ]
