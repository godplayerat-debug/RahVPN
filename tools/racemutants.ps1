# 0.11.4-test: each race test must fail without the part it covers. Builds tools/racetest against mutated copies of RaceJudge.cs.
$ErrorActionPreference = 'Stop'
$src = Get-Content src/app/Rah/RaceJudge.cs -Raw
$mutants = [ordered]@{
  'first-connected-wins' = @('if (finalists == null || finalists.Count == 0) return null;', 'if (finalists == null || finalists.Count == 0) return null; return finalists.OrderBy(e => e.ConnectedAt).First();')
  'phase1-ends-at-first-connect' = @('return late > Phase1 ? late : Phase1;', 'return first;')
  'no-family-grouping' = @('.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())', '.SelectMany(g => g)')
  'no-stability-check' = @('if (good.Count == 0 || success < MinSuccess)', 'if (good.Count == 0)')
  'no-jitter-penalty' = @('return median + 0.5 * sd +', 'return median + 0 * sd +')
  'no-foreign-preference' = @('if (preferForeign && !best.Foreign)', 'if (false)')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if (-not $src.Contains($m.Value[0])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "RaceJudge-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[0], $m.Value[1]) -NoNewline
  $out = dotnet run --project tools/racetest/racetest.csproj --configfile NuGet.Config -f net8.0 -p:RaceJudgeSrc=$f 2>&1
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL RACE MUTANTS KILLED"
