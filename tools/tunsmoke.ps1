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
# Pass 5: the app's TUN verification (net48, same code as the app) is built before the TUN comes up (NuGet restore needs the net)
dotnet build tools/tunverify/tunverify.csproj -c Release --configfile NuGet.Config -o tunverify-bin 2>&1 | Out-File -Append tun-smoke-build.log
if ($LASTEXITCODE -ne 0) { Log "tunverify build failed"; Get-Content tun-smoke-build.log -Tail 20 | Tee-Object -Append $log; exit 1 }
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
if ($up) {
  # ── Pass 5: regression for the user's E203 on a working direct-nat64 tunnel (Iran, bc1021d) ──
  # tunverify nat64 = the app's new verification on the direct-nat64 winner path (Engine + NAT64, race exit differs, real IP unknown).
  # tunverify legacy = the bc1021d check (one target by name, system proxy, baseline stats read once). Under each disturbance the
  # legacy check must REJECT the working tunnel (the bug reproduced) and the new one must ACCEPT it.
  function TV($m, $w) { $o = & .\tunverify-bin\tunverify.exe $m $w 2>&1; $rc = $LASTEXITCODE; Log "  tunverify $m ${w}s -> rc=$rc $o" | Out-Host; return [int]$rc }
  $rc = TV 'nat64' 55; if ($rc -ne 0) { Log "FAIL: new verification rejected a working tunnel (clean conditions)"; $fail++ }
  $rc = TV 'legacy' 20; Log "  (legacy, clean conditions: rc=$rc, informational)"
  # a) a dead system proxy left by another program (WinINet, read by .NET Framework's default HttpClient)
  $ik = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
  $saved = Get-ItemProperty $ik -ErrorAction SilentlyContinue
  Set-ItemProperty $ik ProxyEnable 1 -Type DWord; Set-ItemProperty $ik ProxyServer '127.0.0.1:9'; Set-ItemProperty $ik ProxyOverride ''
  Log "disturbance a) dead WinINet system proxy 127.0.0.1:9"
  $rc = TV 'legacy' 20; if ($rc -eq 0) { Log "FAIL: legacy check accepted (repro did not reproduce)"; $fail++ } else { Log "  REPRO OK: legacy check rejects the working tunnel" }
  $rc = TV 'nat64' 55; if ($rc -ne 0) { Log "FAIL: new verification rejected the working tunnel under a dead system proxy"; $fail++ }
  Set-ItemProperty $ik ProxyEnable ([int]$saved.ProxyEnable) -Type DWord
  if ($null -ne $saved.ProxyServer) { Set-ItemProperty $ik ProxyServer $saved.ProxyServer } else { Remove-ItemProperty $ik ProxyServer -ErrorAction SilentlyContinue }
  if ($null -ne $saved.ProxyOverride) { Set-ItemProperty $ik ProxyOverride $saved.ProxyOverride } else { Remove-ItemProperty $ik ProxyOverride -ErrorAction SilentlyContinue }
  # b) the cloudflare-by-name target stuck (as under ByeDPI desync): hosts file points it at a black hole (TEST-NET 192.0.2.1)
  $hosts = "$env:SystemRoot\System32\drivers\etc\hosts"; $hostsBak = Get-Content $hosts -Raw -ErrorAction SilentlyContinue
  Add-Content $hosts "`r`n192.0.2.1 www.cloudflare.com"; Clear-DnsClientCache
  Log "disturbance b) www.cloudflare.com -> 192.0.2.1 (stuck target)"
  $rc = TV 'legacy' 20; if ($rc -eq 0) { Log "FAIL: legacy check accepted (repro did not reproduce)"; $fail++ } else { Log "  REPRO OK: legacy check rejects the working tunnel" }
  $rc = TV 'nat64' 55; if ($rc -ne 0) { Log "FAIL: new verification rejected the working tunnel with one stuck target"; $fail++ }
  Set-Content $hosts $hostsBak -NoNewline; Clear-DnsClientCache
  # c) truly dead tunnel: engine frozen → the new verification must still REJECT
  Add-Type -Namespace TS -Name N -MemberDefinition '[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h); [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr h);'
  $ep = Get-Process -Id $eng.Id; [TS.N]::NtSuspendProcess($ep.Handle) | Out-Null
  Log "disturbance c) engine suspended (dead tunnel)"
  $rc = TV 'nat64' 15; if ($rc -eq 0) { Log "FAIL: new verification accepted a dead tunnel"; $fail++ } else { Log "  OK: dead tunnel rejected" }
  [TS.N]::NtResumeProcess($ep.Handle) | Out-Null
}
Stop-Process -Id $sb.Id -ErrorAction SilentlyContinue; Start-Sleep 3; if (-not $sb.HasExited) { Stop-Process -Id $sb.Id -Force -ErrorAction SilentlyContinue }
Stop-Process -Id $eng.Id -Force -ErrorAction SilentlyContinue
Get-Content tun-smoke-singbox.log -Tail 15 -ErrorAction SilentlyContinue | Tee-Object -Append $log
Start-Sleep 2
$left = Get-NetAdapter -Name RahVPN -ErrorAction SilentlyContinue
Log "after stop: RahVPN adapter present=$([bool]$left); direct internet: $((curl.exe -4 -s -m 10 -o NUL -w '%{http_code}' https://www.cloudflare.com/cdn-cgi/trace))"
if ($fail -gt 0) { Log "TUN SMOKE FAILED ($fail)"; exit 1 }
Log "TUN SMOKE OK"
