# 0.13.0-test2: Tor live bootstrap on the runner with the app's own torrc (TorPlan.Torrc via tools/fenixtortest RAH_FT_CFGOUT).
# REPRO field log (Windows, Iran): Snowflake and obfs4 both stayed at «Tor: بوت 0٪» for 46–83 s — ClientTransportPlugin had
# exec "C:/…/lyrebird.exe" in quotes; tor splits that line on whitespace and keeps the quotes, so lyrebird never launched.
# `tor --verify-config` does not launch pluggable transports, so it passed. Here tor.exe really runs, started like the app starts it
# (WorkingDirectory = the tor folder, Proc in Engines.cs), from a folder WITH A SPACE (like C:\Users\Ali Reza\…), for up to ~90 s per transport.
# Hard: the managed proxy launched (lyrebird.exe running from our folder, or «Bootstrapped 2% (conn_done_pt)») and no «Managed proxy at '…' failed».
# Soft: bootstrap % (runner network, bridges, snowflake brokers) — a transport below 10% is a ::warning:: with its max %. REPRO (old quoted absolute path) is informational only.
param([int]$Secs = 90)
$ErrorActionPreference = 'Stop'
$repo = (Get-Location).Path
$base = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$root = Join-Path $base 'Rah Tor Live'   # a space on purpose
if (Test-Path $root) { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory $root -Force | Out-Null
Copy-Item (Join-Path $repo 'engines/tor') (Join-Path $root 'tor') -Recurse -Force
$tordir = Join-Path $root 'tor'; $torexe = Join-Path $tordir 'tor.exe'
$out = Join-Path $repo 'torlive.log'
function Say($s) { Add-Content -Path $out -Value $s -Encoding utf8; Write-Host $s }   # never into the pipeline (Run-Tor returns one object)
Set-Content -Path $out -Value "tor live bootstrap — $(Get-Date -Format o)" -Encoding utf8
Say "tor folder: $tordir"

# the app's torrc for each transport (same code path as RunTorAsync: TorPlan.Torrc(bridges, data, geo))
$cfg = Join-Path $root 'cfg'   # kept in a variable: the env vars are cleared after generation
$env:RAH_FT_CFGOUT = $cfg; $env:RAH_FT_ENGINES = $root
$gen = dotnet run --project tools/fenixtortest/fenixtortest.csproj --configfile NuGet.Config 2>&1
$genOk = $LASTEXITCODE -eq 0
$env:RAH_FT_CFGOUT = ''; $env:RAH_FT_ENGINES = ''
if (-not $genOk) { $gen | Select-String 'FAIL' | ForEach-Object { Say "$_" }; Say '::error::fenixtortest (torrc generation) failed'; exit 1 }

function Stop-Ours {
  Get-Process tor, lyrebird -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($tordir, [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { try { Stop-Process -Id $_.Id -Force } catch { } }
  Start-Sleep -Milliseconds 800
}
function Read-Shared($p) {
  if (-not (Test-Path $p)) { return '' }
  try { $fs = [IO.File]::Open($p, 'Open', 'Read', 'ReadWrite'); try { (New-Object IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() } } catch { '' }
}
function Run-Tor($name, $rc, $limit, [switch]$StopOnFail) {
  Stop-Ours
  $log = Join-Path $root "tor-$name.out"
  Say "---- ${name}: torrc plugin lines"
  Get-Content $rc | Where-Object { $_ -like 'ClientTransportPlugin*' -or $_ -like 'DataDirectory*' -or $_ -like 'GeoIPFile*' } | ForEach-Object { Say "  $_" }
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $p = Start-Process -FilePath $torexe -ArgumentList "-f `"$rc`"" -WorkingDirectory $tordir -RedirectStandardOutput $log -RedirectStandardError "$log.err" -NoNewWindow -PassThru
  $max = -1; $ly = $false; $fail = $null; $t10 = $null
  while ($sw.Elapsed.TotalSeconds -lt $limit) {
    Start-Sleep -Seconds 2
    $txt = Read-Shared $log
    foreach ($m in [regex]::Matches($txt, 'Bootstrapped (\d+)%')) { $v = [int]$m.Groups[1].Value; if ($v -gt $max) { $max = $v } }
    if ($max -ge 10 -and -not $t10) { $t10 = [math]::Round($sw.Elapsed.TotalSeconds) }
    if (-not $ly) { $ly = [bool](Get-Process lyrebird -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($tordir, [StringComparison]::OrdinalIgnoreCase) }) }
    $f = [regex]::Match($txt, "Managed proxy at '[^\r\n]*' failed (at launch|the configuration protocol)[^\r\n]*|Could not launch[^\r\n]*")
    if ($f.Success) { $fail = $f.Value; if ($StopOnFail) { break } }
    if ($max -ge 100 -or $p.HasExited) { break }
  }
  $secs = [math]::Round($sw.Elapsed.TotalSeconds); $exited = $p.HasExited
  Stop-Ours
  $txt = Read-Shared $log
  $connPt = $txt -match 'conn_done_pt'
  Copy-Item $log (Join-Path $repo "torlive-$name.log") -Force -ErrorAction SilentlyContinue
  Say "  last lines:"; ($txt -split "`r?`n" | Where-Object { $_ } | Select-Object -Last 14) | ForEach-Object { Say "    $_" }
  [pscustomobject]@{ Name = $name; Max = [math]::Max(0, $max); Pt = ($ly -or $connPt -or $max -ge 2); Lyrebird = $ly; ConnDonePt = $connPt; Fail = $fail; Secs = $secs; T10 = $t10; Exited = $exited }
}

$res = @()
foreach ($t in 'obfs4', 'snowflake') {
  $r = Run-Tor $t (Join-Path $cfg "torrc-$t") $Secs
  $res += $r
  Say ("TORLIVE {0}: pt_launched={1} (lyrebird running={2}, conn_done_pt={3}) max={4}% {5}in {6} s{7}{8}" -f $r.Name, $r.Pt, $r.Lyrebird, $r.ConnDonePt, $r.Max, $(if ($r.T10) { "(10% at $($r.T10) s) " } else { '' }), $r.Secs, $(if ($r.Exited) { ' tor EXITED' } else { '' }), $(if ($r.Fail) { " PT FAILED: $($r.Fail)" } else { '' }))
}

# REPRO (informational): the 0.13.0-test torrc line — quoted absolute exec path (with a space in it here)
$rp = Join-Path $cfg 'torrc-repro-quoted'
$abs = (Join-Path $tordir 'pluggable_transports\lyrebird.exe').Replace('\', '/')
(Get-Content (Join-Path $cfg 'torrc-obfs4')) | ForEach-Object { if ($_ -like 'ClientTransportPlugin*') { "ClientTransportPlugin obfs4 exec `"$abs`"" } elseif ($_ -like 'DataDirectory*') { "DataDirectory `"$(($root + '/cfg/data-repro').Replace('\', '/'))`"" } else { $_ } } | Set-Content $rp -Encoding ascii
$q = Run-Tor 'repro-quoted' $rp 25 -StopOnFail
Say ("REPRO old quoted exec path: PT failed={0} max={1}% lyrebird running={2}{3}" -f [bool]$q.Fail, $q.Max, $q.Lyrebird, $(if ($q.Fail) { " — $($q.Fail)" } else { '' }))

$bad = 0
foreach ($r in $res) {
  if ($r.Fail) { Say "::error::tor $($r.Name): managed proxy failed — $($r.Fail)"; $bad++ }
  elseif (-not $r.Pt) { Say "::error::tor $($r.Name): lyrebird never launched (no lyrebird.exe process, no conn_done_pt), max $($r.Max)%"; $bad++ }
  elseif ($r.Max -lt 10) { Say "::warning::tor $($r.Name): PT launched but bootstrap only reached $($r.Max)% in $($r.Secs) s on the runner" }
}
# bootstrap % depends on the runner's network (bridges / snowflake brokers): reported softly, never a failure
if (-not ($res | Where-Object { $_.Max -ge 10 })) { Say "::warning::neither obfs4 nor snowflake reached Bootstrapped 10% on the runner (obfs4 $($res[0].Max)%, snowflake $($res[1].Max)%) — PT launch is the hard check" }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { Say "TOR LIVE FAILED ($bad)"; exit 1 }
Say "TOR LIVE OK — obfs4 $($res[0].Max)%, snowflake $($res[1].Max)%"
exit 0
