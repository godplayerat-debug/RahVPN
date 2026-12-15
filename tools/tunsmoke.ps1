# v0.11.0: end-to-end smoke test of the tunnel config the app writes when an Outline/Direct NAT64 branch wins
# (sb-nat64.json from tools/cfgtest): real sing-box TUN (strict_route + route_exclude_address) → SOCKS of a real
# rah-outline engine. The runner has no IPv6, so the engine runs Direct mode without NAT64 (DNS-only strategy); what is
# tested is the TUN path itself: system DNS answered by the engine over SOCKS UDP, a real HTTP request through the TUN
# that the engine relays (its connection counter rises), and the excluded /96 routes. Fails hard.
$ErrorActionPreference = 'Continue'
$log = 'tun-smoke.log'
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function Conns {
  try {
    $c = New-Object System.Net.Sockets.TcpClient; $c.Connect('127.0.0.1', 10850); $s = $c.GetStream(); $s.ReadTimeout = 3000
    $s.Write([byte[]](5,1,0), 0, 3); $b = New-Object byte[] 512; [void]$s.Read($b, 0, 2)
    $h = [Text.Encoding]::ASCII.GetBytes('rah-stats.invalid'); $req = [byte[]](@(5,1,0,3,$h.Length) + $h + @(0,1)); $s.Write($req, 0, $req.Length)
    $txt = ''; while (($n = $s.Read($b, 0, $b.Length)) -gt 0) { $txt += [Text.Encoding]::ASCII.GetString($b, 0, $n) }
    $c.Close()
    if ($txt -match 'conns=(\d+)') { return [int64]$Matches[1] }
  } catch { }
  return -1
}
$fail = 0
$eng = Start-Process engines/rah-outline.exe -ArgumentList '-mode','direct','-direct-strategy','dns','-listen','127.0.0.1:10850','-test','www.bbc.com,www.google.com','-find-timeout','40s' -PassThru -NoNewWindow -RedirectStandardError tun-smoke-engine.log -RedirectStandardOutput tun-smoke-engine.out.log
$ready = $false
for ($i = 0; $i -lt 90 -and -not $ready; $i++) { Start-Sleep 0.5; $ready = (Get-Content tun-smoke-engine.out.log -Raw -ErrorAction SilentlyContinue) -match 'RAH_READY' }
Log "engine ready=$ready"
if (-not $ready) { Get-Content tun-smoke-engine.out.log, tun-smoke-engine.log -ErrorAction SilentlyContinue | Tee-Object -Append $log; Stop-Process -Id $eng.Id -Force -ErrorAction SilentlyContinue; exit 1 }
$c0 = Conns; Log "engine conns before TUN: $c0"
$sb = Start-Process engines/sing-box.exe -ArgumentList 'run','-c','sb-nat64.json' -PassThru -NoNewWindow -RedirectStandardError tun-smoke-singbox.log -RedirectStandardOutput tun-smoke-singbox.out.log
$up = $false
for ($i = 0; $i -lt 40 -and -not $up; $i++) { Start-Sleep 0.5; $up = [bool](Get-NetAdapter -Name RahVPN -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up') }
Log "TUN up=$up sing-box exited=$($sb.HasExited)"
if (-not $up) { $fail++ }
else {
  Start-Sleep 2
  # sing-box excludes a prefix by splitting the TUN routes around it: no RahVPN route may contain a synthesized gateway
  # address (the engine's IPv6 to the gateway stays outside), while ordinary IPv6 still enters the TUN (and is rejected there)
  $tunRoutes = Get-NetRoute -AddressFamily IPv6 -InterfaceAlias RahVPN -ErrorAction SilentlyContinue
  function Covered($a) { $ip = [System.Net.IPAddress]::Parse($a); @($tunRoutes | Where-Object { [System.Net.IPNetwork]::Parse($_.DestinationPrefix).Contains($ip) }).Count }
  foreach ($a in '2001:67c:2960:6464::808:808', '2a01:4f8:c2c:123f:64:0:a29f:c001') { $n = Covered $a; Log "gateway address $a in TUN routes: $n (want 0)"; if ($n -ne 0) { $fail++ } }
  $n = Covered '2001:4860:4860::8888'; Log "ordinary IPv6 2001:4860:4860::8888 in TUN routes: $n (want >0)"; if ($n -eq 0) { $fail++ }
  Clear-DnsClientCache
  $dns = $null; try { $dns = Resolve-DnsName www.wikipedia.org -Type A -DnsOnly -QuickTimeout -ErrorAction Stop | Where-Object Type -eq 'A' | Select-Object -First 1 } catch { Log "DNS error: $($_.Exception.Message)" }
  Log "system DNS through the TUN (answered by the engine over SOCKS UDP): $($dns.IPAddress)"
  if (-not $dns) { $fail++ }
  $trace = ''
  for ($k = 0; $k -lt 3 -and -not ($trace -match 'ip='); $k++) { $trace = (curl.exe -4 -s -m 12 "http://www.cloudflare.com/cdn-cgi/trace?r=$k") -join "`n" }
  $c1 = Conns
  Log "trace through the TUN: $((($trace -split "`n") | Select-String 'ip=|loc=|warp=') -join ' ') | engine conns $c0 -> $c1"
  if (-not ($trace -match 'ip=')) { $fail++ }
  if ($c1 -le $c0) { Log "engine relayed nothing: traffic did not go through the TUN"; $fail++ }
}
Stop-Process -Id $sb.Id -ErrorAction SilentlyContinue; Start-Sleep 3; if (-not $sb.HasExited) { Stop-Process -Id $sb.Id -Force -ErrorAction SilentlyContinue }
Stop-Process -Id $eng.Id -Force -ErrorAction SilentlyContinue
Get-Content tun-smoke-singbox.log -Tail 15 -ErrorAction SilentlyContinue | Tee-Object -Append $log
Start-Sleep 2
$left = Get-NetAdapter -Name RahVPN -ErrorAction SilentlyContinue
Log "after stop: RahVPN adapter present=$([bool]$left); direct internet: $((curl.exe -4 -s -m 10 -o NUL -w '%{http_code}' https://www.cloudflare.com/cdn-cgi/trace))"
if ($fail -gt 0) { Log "TUN SMOKE FAILED ($fail)"; exit 1 }
Log "TUN SMOKE OK"
