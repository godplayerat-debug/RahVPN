# RahVPN 0.11.0 — engine functional tests for the serverless methods (Windows x64 CI runner, unfiltered network).
# Outline (auto search, pinned DNS/TLS, Shadowsocks key), Direct/ByeDPI (every strategy), Psiphon chained through
# each method (aether --psiphon-only --upstream), NAT64 branch behaviour. Writes enginetest.log; exit 1 on failure.
$ErrorActionPreference = 'Continue'
$E = (Resolve-Path engines).Path
$script:fail = 0
function Log($m) { $m | Tee-Object -Append -FilePath enginetest.log }
function Bad($m) { Log "FAIL: $m"; $script:fail++ }

function Stats([int]$port) {
  try {
    $c = New-Object Net.Sockets.TcpClient('127.0.0.1', $port); $s = $c.GetStream(); $s.ReadTimeout = 3000
    $s.Write([byte[]](5, 1, 0), 0, 3); $b = New-Object byte[] 512; [void]$s.Read($b, 0, 2)
    $h = [Text.Encoding]::ASCII.GetBytes('rah-stats.invalid')
    $req = [byte[]](@(5, 1, 0, 3, $h.Length) + $h + @(0, 1)); $s.Write($req, 0, $req.Length)
    $ms = New-Object IO.MemoryStream
    while (($n = $s.Read($b, 0, 512)) -gt 0) { $ms.Write($b, 0, $n) }
    $c.Close(); $all = $ms.ToArray()
    if ($all.Length -gt 10) { return [Text.Encoding]::ASCII.GetString($all, 10, $all.Length - 10).Trim() }
  } catch { }
  return ''
}
function Start-Engine([string]$name, [string]$a) {
  Remove-Item "eng-$name.log", "eng-$name.err.log" -ErrorAction SilentlyContinue
  $p = Start-Process "$E\rah-outline.exe" -ArgumentList $a -PassThru -NoNewWindow -RedirectStandardOutput "eng-$name.log" -RedirectStandardError "eng-$name.err.log"
  $null = $p.Handle  # keep the handle so ExitCode is readable after exit
  return $p
}
function Wait-Ready([string]$name, $p, [int]$sec) {
  for ($i = 0; $i -lt $sec; $i++) {
    Start-Sleep 1
    if (Select-String -Path "eng-$name.log" -Pattern 'RAH_READY' -Quiet) { return $true }
    if ($p.HasExited) { return $false }
  }
  return $false
}
function Check([string]$label, [int]$port) {
  $t = (curl.exe -s -m 20 --socks5-hostname "127.0.0.1:$port" https://www.cloudflare.com/cdn-cgi/trace) -join "`n"
  $y = curl.exe -s -m 20 --socks5-hostname "127.0.0.1:$port" https://www.youtube.com/ -o NUL -w '%{http_code}'
  $ip = ([regex]'ip=(\S+)').Match($t).Groups[1].Value; $loc = ([regex]'loc=(\S+)').Match($t).Groups[1].Value
  Log "  $label trace ip=$ip loc=$loc youtube=$y stats: $(Stats $port)"
  return ($t -match 'ip=') -and ($y -match '^[23]')
}
function Stop-All($p) {
  if ($p) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  Get-Process ciadpi, aether, psiphon-tunnel-core -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep 1
}
function Tail([string]$name) { Get-Content "eng-$name.log" -ErrorAction SilentlyContinue | Select-String 'RAH_|selected|ciadpi (started|exited)|direct test' | Select-Object -Last 6 | ForEach-Object { Log "    $_" } }

Log "rah-outline: $(& "$E\rah-outline.exe" -version)"
Log "IPv6 on runner: $([bool](Get-NetIPAddress -AddressFamily IPv6 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -match '^[23]' }))"

# ── Outline: automatic search ──
$p = Start-Engine 'outline-auto' '-listen 127.0.0.1:10849'
if (Wait-Ready 'outline-auto' $p 75) { if (Check 'outline auto' 10849) { Log 'OK outline auto' } else { Bad 'outline auto: no traffic' } } else { Bad 'outline auto: not ready' }
Tail 'outline-auto'; Stop-All $p

# ── Outline: pinned DNS + TLS (manual choice in the UI) ──
foreach ($pin in @('-tls "disorder:0|split:1" -dns https:9.9.9.9', '-tls tlsfrag:1 -dns "https:dns.adguard-dns.com@94.140.14.14:443"', '-tls none -dns tls:8.8.8.8')) {
  $p = Start-Engine 'outline-pin' "-listen 127.0.0.1:10849 $pin"
  if ((Wait-Ready 'outline-pin' $p 45) -and (Check "outline $pin" 10849)) { Log "OK outline $pin" } else { Bad "outline $pin" }
  Tail 'outline-pin'; Stop-All $p
}

# ── Outline: Shadowsocks key (local go-shadowsocks2 server as the Outline server) ──
go install github.com/shadowsocks/go-shadowsocks2@v0.1.5 2>&1 | Out-Null
$ssExe = Join-Path (go env GOPATH) 'bin\go-shadowsocks2.exe'
if (Test-Path $ssExe) {
  $ss = Start-Process $ssExe -ArgumentList '-s ss://CHACHA20-IETF-POLY1305:rahtest@127.0.0.1:8488' -PassThru -NoNewWindow -RedirectStandardOutput ss-server.log -RedirectStandardError ss-server.err.log
  Start-Sleep 2
  $key = 'ss://' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes('chacha20-ietf-poly1305:rahtest')).TrimEnd('=') + '@127.0.0.1:8488/?outline=1#rah-test'
  $p = Start-Engine 'outline-ss' "-listen 127.0.0.1:10849 -tls split:1 -ss `"$key`""
  if ((Wait-Ready 'outline-ss' $p 40) -and (Check 'outline shadowsocks' 10849)) { Log 'OK outline shadowsocks key' } else { Bad 'outline shadowsocks key' }
  Tail 'outline-ss'; Stop-All $p; Stop-Process -Id $ss.Id -Force -ErrorAction SilentlyContinue
} else { Bad 'go-shadowsocks2 test server not built' }

# ── Direct (ByeDPI): every strategy ──
$ok = @()
foreach ($s in 'auto', 'tlsrec', 'split1', 'splitrec', 'disorder', 'oob', 'snisplit', 'multisplit', 'dns') {
  $p = Start-Engine "direct-$s" "-mode direct -listen 127.0.0.1:10859 -ciadpi `"$E\ciadpi.exe`" -direct-strategy $s -cache `"$PWD\direct-cache`" -find-timeout 45s"
  if ((Wait-Ready "direct-$s" $p 60) -and (Check "direct $s" 10859)) { Log "OK direct $s"; $ok += $s } else { Log "NOT OK direct $s" }
  Tail "direct-$s"; Stop-All $p
}
Log "direct strategies passing: $($ok -join ', ') ($($ok.Count)/9)"
if (-not ($ok -contains 'auto')) { Bad 'direct auto' }
if (-not ($ok -contains 'dns')) { Bad 'direct dns-only' }
if ($ok.Count -lt 6) { Bad "only $($ok.Count)/9 direct strategies work on an unfiltered network" }

# ── Psiphon branch: Psiphon's own connection goes through each method's engine ──
foreach ($m in @(@{n = 'direct'; a = "-mode direct -listen 127.0.0.1:10852 -ciadpi `"$E\ciadpi.exe`" -direct-strategy auto"; hp = 10852; ap = 10854 },
                 @{n = 'outline'; a = '-listen 127.0.0.1:10842'; hp = 10842; ap = 10844 })) {
  $name = "$($m.n)-psiphon"
  $p = Start-Engine $name $m.a
  if (-not (Wait-Ready $name $p 75)) { Bad "$name engine not ready"; Tail $name; Stop-All $p; continue }
  $c0 = Stats $m.hp
  $d = "$PWD\id-$name"; New-Item -ItemType Directory $d -Force | Out-Null
  $ae = Start-Process "$E\aether.exe" -ArgumentList "--psiphon-only --psiphon-bin `"$E\psiphon-tunnel-core.exe`" --upstream socks5://127.0.0.1:$($m.hp) --psiphon-dir `"$d\psiphon`" --bind 127.0.0.1:$($m.ap) --config `"$d\aether.toml`" --masque-config `"$d\aether-masque.toml`"" -PassThru -NoNewWindow -RedirectStandardOutput "aether-$name.log" -RedirectStandardError "aether-$name.err.log"
  $good = $false; $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt 150 -and -not $ae.HasExited) {
    Start-Sleep 3
    $t = (curl.exe -s -m 10 --socks5-hostname "127.0.0.1:$($m.ap)" https://www.cloudflare.com/cdn-cgi/trace) -join "`n"
    if ($t -match 'ip=') { $good = $true; break }
  }
  $c1 = Stats $m.hp
  Log "  $name after $([int]$sw.Elapsed.TotalSeconds)s: psiphon trace $(([regex]'ip=\S+').Match($t).Value) $(([regex]'loc=\S+').Match($t).Value); engine before: $c0; after: $c1"
  $n0 = [int](([regex]'conns=(\d+)').Match($c0).Groups[1].Value); $n1 = [int](([regex]'conns=(\d+)').Match($c1).Groups[1].Value)
  Get-Content "aether-$name.log", "aether-$name.err.log" -ErrorAction SilentlyContinue | Select-String 'upstream|psiphon is ready|exit' | Select-Object -First 5 | ForEach-Object { Log "    $_" }
  if ($good -and $n1 -gt $n0) { Log "OK $name (Psiphon dialled through the $($m.n) engine: $($n1 - $n0) connections)" } else { Bad "$name (trace=$good, engine conns $n0 -> $n1)" }
  Stop-Process -Id $ae.Id -Force -ErrorAction SilentlyContinue; Stop-All $p
}

# ── NAT64 branch: public gateways; without IPv6 the engine must refuse (exit 3), never fall back silently ──
$book = 'level66-de=2001:67c:2960:6464::,trex-fi=2001:67c:2b0:db32:0:1::,nat64net-uk=2a00:1098:2b::,nat64net-uk2=2a00:1098:2c:1::,nat64net-de=2a01:4f8:c2c:123f:64::,nat64net-fi=2a01:4f9:c010:3f02:64::,ztvi-us=2602:fc59:b0:64::'
foreach ($m in @(@{n = 'outline-nat64'; a = "-listen 127.0.0.1:10840 -nat64 $book -nat64-fallback-direct=false" },
                 @{n = 'direct-nat64'; a = "-mode direct -listen 127.0.0.1:10850 -ciadpi `"$E\ciadpi.exe`" -direct-strategy auto -nat64 $book -nat64-fallback-direct=false" })) {
  $p = Start-Engine $m.n $m.a
  $r = Wait-Ready $m.n $p 75
  $port = if ($m.n -like 'outline*') { 10840 } else { 10850 }
  if ($r) { if (Check $m.n $port) { Log "OK $($m.n) (runner has IPv6; NAT64 path works)" } else { Bad "$($m.n) ready but no traffic" } }
  else { $p.WaitForExit(10000) | Out-Null; if ($p.ExitCode -eq 3) { Log "OK $($m.n): no IPv6/NAT64 on runner -> refused with exit 3 (branch skipped, no silent direct fallback)" } else { Bad "$($m.n) exit $($p.ExitCode)" } }
  Get-Content "eng-$($m.n).log" -ErrorAction SilentlyContinue | Select-String 'nat64 probe|RAH_' | Select-Object -First 9 | ForEach-Object { Log "    $_" }
  Stop-All $p
}

Log "ENGINE TESTS DONE fail=$script:fail"
if ($script:fail -gt 0) { exit 1 }
