# 0.12.0-cf stage 2: each «مسیر کلادفلر» check (tools/cftest) must fail without the part it covers. CfPlan.cs / Methods.cs / SingBoxConfig.cs
# are compiled into cftest from a mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs wiring is read as text (RAH_CF_SRC=<rel>=<copy>, no rebuild).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ plan = 'src/app/Rah/CfPlan.cs'; methods = 'src/app/Rah/Methods.cs'; sb = 'src/app/Rah/SingBoxConfig.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs' }
$props = @{ plan = 'CfPlanSrc'; methods = 'MethodsSrc'; sb = 'SingBoxSrc' }
$mutants = [ordered]@{
  'cf-offered-in-auto' = @('plan', 'Offered(Mode m) => m is Mode.Foreign or', 'Offered(Mode m) => m is Mode.Auto or Mode.Foreign or')
  'cf-offered-in-hybrid' = @('plan', 'Offered(Mode m) => m is Mode.Foreign or', 'Offered(Mode m) => m is Mode.Hybrid or Mode.Foreign or')
  'cf-psiphon-not-offered' = @('plan', ' or Mode.Psiphon or Mode.Outline', ' or Mode.Outline')
  'cf-combined-ignores-choice' = @('plan', 'Offered(m) && choice == On && !hybrid && !pureDirect', 'Offered(m) && !hybrid && !pureDirect')
  'cf-combined-with-hybrid' = @('plan', 'Offered(m) && choice == On && !hybrid && !pureDirect', 'Offered(m) && choice == On && !pureDirect')
  'cf-combined-with-pure-direct' = @('plan', 'Offered(m) && choice == On && !hybrid && !pureDirect', 'Offered(m) && choice == On && !hybrid')
  'cf-runs-in-only-mode' = @('plan', 'Combined(m, choice, hybrid, pureDirect) && !onlySplit;', 'Combined(m, choice, hybrid, pureDirect);')
  'cf-built-in-any-branch' = @('plan', 'm == Mode.Direct && directBranch == "direct";', 'm == Mode.Direct;')
  'cf-front-kept-for-other-method' = @('plan', 'alive && runningFor == fallbackPort ? Step.Keep', 'alive ? Step.Keep')
  'cf-dead-front-kept' = @('plan', 'alive && runningFor == fallbackPort ? Step.Keep', 'runningFor == fallbackPort ? Step.Keep')
  'cf-front-not-stopped' = @('plan', '!want ? (running ? Step.Stop : Step.None)', '!want ? Step.None')
  'cf-front-always-restarted' = @('plan', '? Step.Keep : Step.Restart;', '? Step.Restart : Step.Restart;')
  'cf-config-port-without-front' = @('plan', 'ConfigPort(bool frontUp) => frontUp ? FrontPort : 0;', 'ConfigPort(bool frontUp) => FrontPort;')
  'cf-dead-front-ignored' = @('plan', 'FrontDead(bool running, bool exited) => running && exited;', 'FrontDead(bool running, bool exited) => false;')
  'cf-title-says-direct' = @('plan', '		methodTitle = (methodTitle ?? "").Replace("اتصال مستقیم", "ByeDPI").Replace("مستقیم", "ByeDPI");' + "`n", '')
  'cf-title-no-suffix' = @('plan', '		return methodTitle + " + مسیر کلادفلر";', '		return methodTitle;')
  'cf-args-fallback-not-method' = @('plan', '-cf-fallback 127.0.0.1:{fallbackPort}', '-cf-fallback 127.0.0.1:{FrontPort}')
  'cf-args-cache-not-per-network' = @('plan', '\\cf-{netKey}.txt', '\\cf.txt')
  'cf-range-missing' = @('plan', '"162.158.0.0/15", "104.16.0.0/13",', '"162.158.0.0/15",')
  'cf-port-clash' = @('plan', 'internal const int FrontPort = 10880;', 'internal const int FrontPort = 10856;')
  'cf-default-on' = @('methods', 'new(CfPlan.Off, "خاموش",', 'new(CfPlan.On, "خاموش",')
  'cf-choice-not-saved' = @('methods', '			.Concat(CfPlan.Keys.Select(k => (k, CfRoutes))).ToArray();', '			.ToArray();')
  'cf-sb-no-rule' = @('sb', 'string cfRoute = cf ?', 'string cfRoute = false ?')
  'cf-sb-rule-in-only-mode' = @('sb', 'bool cf = cfPort > 0 && !only;', 'bool cf = cfPort > 0;')
  'cf-sb-rule-udp-too' = @('sb', '{J(CfPlan.Ranges)}, \"network\": \"tcp\", ', '{J(CfPlan.Ranges)}, ')
  'cf-sb-rule-all-ports' = @('sb', '\"port\": [{string.Join(", ", CfPlan.Ports)}], \"outbound\": \"cf\"', '\"outbound\": \"cf\"')
  'cf-sb-rule-before-iran' = @('sb', '{{foreignRoute}}{{splitRoute}}{{irRoute}}{{googleRoute}}{{cfRoute}}', '{{foreignRoute}}{{cfRoute}}{{splitRoute}}{{irRoute}}{{googleRoute}}')
  'cf-eng-no-front' = @('eng', 'bool cfUp = CfPlan.Touches(cfWant, cfFront != null) && await EnsureFrontAsync(cfWant, c, CfPlan.FrontWaitMs(cfWant, recovery), log, ct);', 'bool cfUp = false;')
  # fix (CI 50738275278, engine-kill gate): off → front never touched/waited for; on → bounded wait in a recovery
  'cf-off-waits' = @('plan', 'FrontWaitMs(bool want, bool recovery) => !want ? 0 :', 'FrontWaitMs(bool want, bool recovery) => !want ? ReadyWaitMs :')
  'cf-recovery-wait-unbounded' = @('plan', 'recovery ? RecoveryReadyWaitMs : ReadyWaitMs;', 'ReadyWaitMs;')
  'cf-recovery-wait-too-long' = @('plan', 'internal const int RecoveryReadyWaitMs = 1000;', 'internal const int RecoveryReadyWaitMs = 4000;')
  'cf-off-touches-front' = @('plan', 'Touches(bool want, bool running) => want || running;', 'Touches(bool want, bool running) => true;')
  'cf-running-front-not-stopped-when-off' = @('plan', 'Touches(bool want, bool running) => want || running;', 'Touches(bool want, bool running) => want;')
  'cf-eng-off-touches-front' = @('eng', 'bool cfUp = CfPlan.Touches(cfWant, cfFront != null) && await', 'bool cfUp = await')
  'cf-eng-recovery-not-flagged' = @('eng', 'return StartTunAsync(a, connIrDirect, log, ct, recovery: true);', 'return StartTunAsync(a, connIrDirect, log, ct);')
  'cf-eng-port-wait-unbounded' = @('eng', 'WaitPortFree(CfPlan.FrontPort, waitMs);', 'WaitPortFree(CfPlan.FrontPort, 3000);')
  'cf-eng-ready-wait-unbounded' = @('eng', 'while (sw.ElapsedMilliseconds < waitMs)', 'while (sw.ElapsedMilliseconds < CfPlan.ReadyWaitMs)')
  'cf-eng-singbox-without-front' = @('eng', 'cfPort: CfPlan.ConfigPort(cfUp))', 'cfPort: 0)')
  'cf-eng-not-marked-combined' = @('eng', '		c.CfFront = cfUp;' + "`n", '')
  'cf-eng-dead-front-ignored' = @('eng', '		if (CfPlan.FrontDead(fr != null, fr != null && fr.Exited)) return Err.EngineDied;' + "`n", '')
  'cf-eng-front-left-running' = @('eng', '		if (fr != null) jobs.Add(Task.Run(() => fr.StopGracefully(TunTeardown.StopWaitMs)));' + "`n", '')
  'cf-eng-only-mode-ignored' = @('eng', 'bool onlySplit = Split.OnlyMode && Split.Active;', 'bool onlySplit = false;')
  'cf-eng-front-wrong-port' = @('eng', 'CfPlan.FrontArgs(c.Port, dpi, dir,', 'CfPlan.FrontArgs(c.HelperPort, dpi, dir,')
  'cf-eng-mode-not-kept' = @('eng', 'connIrDirect = irDirect; connMode = mode;', 'connIrDirect = irDirect;')
  'cf-eng-title-plain' = @('eng', 'internal string Title => CfPlan.Title(BaseTitle, CfFront);', 'internal string Title => BaseTitle;')
  'cf-eng-dead-front-counts-as-up' = @('eng', "		StopFront();`n		return false;`n	}", "		return true;`n	}")
  'cf-eng-front-step-ignores-port' = @('eng', 'f != null && !f.Exited, cfFrontFor, c.Port))', 'f != null && !f.Exited, c.Port, c.Port))')
  'cf-ui-row-hidden' = @('mf', 'cfShown = cfCombo != null && CfPlan.Offered(m);', 'cfShown = false;')
  'cf-ui-row-not-laid-out' = @('mf', '		if (cfCombo != null && cfShown) Row(cfLbl, cfCombo, cfDesc);', '')
  'cf-ui-choice-not-saved' = @('mf', '		Methods.SetRoute(key, (cfCombo.SelectedItem as Opt)?.Id ?? CfPlan.Off);' + "`n", '')
  'cf-ui-shows-other-choice' = @('mf', 'var cs = Methods.Find(Methods.CfRoutes, Methods.Route(CfPlan.Key(m)));', 'var cs = Methods.CfRoutes[0];')
  'cf-ui-not-locked' = @('mf', 'new Control[] { optBranch, optStrat, optDns, cfCombo }', 'new Control[] { optBranch, optStrat, optDns }')
  'cf-ui-no-log' = @('mf', '				if (CfPlan.Offered((Mode)mi)) Log("مسیر کلادفلر: "', '				if (false) Log("مسیر کلادفلر: "')
}
$proj = 'tools/cftest/cftest.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null   # real sources: the wiring mutants run this build (--no-build)
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS cftest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-cfmut'; New-Item -ItemType Directory $tmp -Force | Out-Null
# wiring mutants first (no rebuild), then compiled ones (each rebuilds cftest; the build is restored at the end)
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "Cf-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_CF_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_CF_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_CF_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { "$bad CF MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done CF MUTANTS KILLED"
exit 0
