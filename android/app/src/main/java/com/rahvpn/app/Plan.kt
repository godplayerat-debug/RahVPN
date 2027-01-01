package com.rahvpn.app

/**
 * حالت‌های اتصال. ترتیب ثابت است (اندیس در تنظیمات و تست CI ذخیره می‌شود)؛ حالت تازه فقط به آخر اضافه شود.
 * Gool (WARP در WARP) فقط در اندروید حالت جدا دارد؛ در ویندوز فقط عضو «خودکار» است.
 */
enum class Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Gool, Direct, Hybrid, Tor, Fenix, Ghost, Windscribe, Proton, FreeConfig, Veilora, SmartAi, VpnGate, TunnelBear }

/**
 * Veilora is deferred to a later version (owner, 2026-12-30): the code stays, but while [ENABLED] is
 * false the method is hidden everywhere (chips, mode list, settings rows/section) and cannot connect
 * (gate closed, no spec in direct or Auto/Foreign race, saved Veilora mode falls back to Auto).
 * Re-enable by flipping this one flag (Windows: VeiloraFeature.Enabled in Mode.cs).
 */
object VeiloraFeature { const val ENABLED = true } // owner 2027-01-01: Veilora enabled

/** یک گزینهٔ قابل انتخاب: شناسهٔ ثابت (برای موتور و تنظیمات)، عنوان فارسی و توضیح یک‌خطی (هم‌منطق Methods.cs). */
class Opt(val id: String, val title: String, val desc: String)

/** تنظیمات اتصال مستقیم (ByeDPI) — همان شناسه‌ها و متن‌های Methods.cs ویندوز. */
object Methods {
    const val KEY_SCAN_SECONDS = "scan.seconds"; const val KEY_CONNECT_SECONDS = "connect.seconds"; const val KEY_SCAN_KIND = "scan.kind"
    fun scanSeconds(ctx: android.content.Context) = App.prefs(ctx).getString(KEY_SCAN_SECONDS, "30")?.toIntOrNull() ?: 30
    fun connectSeconds(ctx: android.content.Context) = App.prefs(ctx).getString(KEY_CONNECT_SECONDS, "30")?.toIntOrNull() ?: 30
    fun scanKind(ctx: android.content.Context) = App.prefs(ctx).getString(KEY_SCAN_KIND, "full") ?: "full"
    // Windows Methods.DirectModeBranches parity (ids/titles): «direct» (pure) and the free/ghost exits were
    // missing here, so App.methodOpts validated a saved "direct" against this list and silently reverted it
    // to "race" on every return; the service log title had the same hole. Routes.EXIT is this same list.
    val BRANCHES = arrayOf(
        Opt("race", "خودکار (پیشنهادی)", "مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد"),
        Opt("direct", "مستقیم (بدون سرور)", "فقط اینترنت خود شما با همین راهبرد عبور؛ بدون NAT64 و بدون Psiphon (خروجی ایران)"),
        Opt("psiphon", "از راه Psiphon (با سرور)", "عبور با همین راهبرد و خروج از سرورهای Psiphon (مستقیم نیست)؛ کشور خروج را پایین‌تر انتخاب کنید"),
        Opt("nat64", "از راه NAT64 (دروازهٔ عمومی)", "خروج از دروازهٔ عمومی NAT64 (سرور عمومی دیگران؛ مستقیم نیست) — فقط با اینترنت IPv6"),
        Opt("free", "از راه کانفیگ رایگان (با سرور)", "خروج از سرورهای عمومی «کانفیگ رایگان» که از داخل ByeDPI وصل می‌شوند (مستقیم نیست)؛ کشور در حالت «کانفیگ رایگان»"),
        Opt("ghost", "از راه Ghostunnel (با سرور)", "خروج از Ghostunnel که از داخل ByeDPI وصل می‌شود (مستقیم نیست)؛ کشور و پروتکل در حالت «Ghostunnel»"))

    val DIRECT_STRATEGIES = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "برای هر سایت ترکیب‌ها را یکی‌یکی امتحان می‌کند و راهِ جواب‌داده را به خاطر می‌سپارد"),
        Opt("tlsrec", "دو رکورد TLS پیش از حرف آخر SNI", "ClientHello در دو رکورد TLS فرستاده می‌شود؛ برش درست قبل از آخرین حرف نام سایت"),
        Opt("split1", "برش بعد از حرف اول SNI", "بستهٔ TCP درست بعد از اولین حرف نام سایت دو تکه می‌شود"),
        Opt("splitrec", "برش بسته + رکورد TLS", "برش TCP بعد از حرف اول به‌علاوهٔ برش رکورد TLS داخل نام سایت"),
        Opt("disorder", "جابه‌جایی ترتیب (disorder)", "تکهٔ اول با TTL کوتاه می‌رود و بعد از بقیه می‌رسد؛ فیلتر ترتیب را گم می‌کند"),
        Opt("oob", "بایت خارج از باند (OOB)", "یک بایت اضافی با پرچم URG وسط نام سایت؛ سرور آن را دور می‌اندازد، فیلتر نه"),
        Opt("snisplit", "برش بسته وسط SNI", "بستهٔ TCP درست وسط نام سایت دو تکه می‌شود"),
        Opt("multisplit", "چندبرشی", "نام سایت در چند بستهٔ TCP کوچک پخش می‌شود"),
        Opt("dns", "فقط DNS رمزشده (DoH)", "بدون دستکاری بسته؛ فقط DNS رمزشده تا جواب جعلی فیلتر دور زده شود"))

    /** دفتر دروازه‌های عمومی NAT64 برای rah-outline (همان Nat64Book ویندوز). */
    val NAT64_BOOK = arrayOf(
        "level66-de" to "2001:67c:2960:6464::", "trex-fi" to "2001:67c:2b0:db32:0:1::", "nat64net-uk" to "2a00:1098:2b::",
        "nat64net-uk2" to "2a00:1098:2c:1::", "nat64net-de" to "2a01:4f8:c2c:123f:64::", "nat64net-fi" to "2a01:4f9:c010:3f02:64::",
        "ztvi-us" to "2602:fc59:b0:64::")
    val nat64Arg get() = NAT64_BOOK.joinToString(",") { "${it.first}=${it.second}" }

    /** پیشوندهای /96 سرویس عمومی NAT64 برای روش‌های WARP روی NAT64 (Candidate.Nat64Prefixes ویندوز). */
    val NAT64_PREFIXES = arrayOf("de" to "2a01:4f8:c2c:123f:64::", "fi" to "2a01:4f9:c010:3f02:64::", "uk" to "2a00:1098:2b::")

    fun find(l: Array<Opt>, id: String?) = l.firstOrNull { it.id == id } ?: l[0]
}

/**
 * v0.11.0: «راه خروج» دستی هر حالت. هر بخش یک کلید ثابت (همان کلید تنظیمات)، عنوان، گزینه‌ها و — اگر گزینهٔ Psiphon دارد —
 * کلید کشور Psiphon. بخش تازه (مثلاً بخش سوم Hybrid برای گوگل) فقط یک سطر به [sections] اضافه می‌کند.
 */
class RouteSection(val key: String, val title: String, val options: Array<Opt>, val regionKey: String? = null)

object Routes {
    /** اتصال مستقیم: شناسه‌ها همان شاخه‌های قدیمی (race/psiphon/nat64) تا تنظیمات ذخیره‌شده بماند. */
    val EXIT = Methods.BRANCHES   // one list only: UI options == persisted-value validation (Windows DirectModeBranches)
    /** WireGuard / MASQUE / بخش WARP حالت Hybrid: WARP از چه راهی وصل شود. */
    val WARP = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "WARP مستقیم، WARP روی NAT64 (با IPv6) و WARP از داخل Psiphon هم‌زمان؛ اولی که وصل شد می‌ماند"),
        Opt("direct", "WARP مستقیم", "اتصال معمولی به دروازه‌های WARP کلادفلر روی IPv4"),
        Opt("nat64", "WARP روی NAT64", "دروازهٔ WARP از راه IPv6 و دروازهٔ عمومی NAT64 (فقط با اینترنت IPv6)"),
        Opt("psiphon", "WARP از داخل Psiphon", "اول Psiphon وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است"))
    /** بخش «اتصال مستقیم» حالت Hybrid. */
    val HYBRID_DIRECT = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "مثل قبل: اتصال مستقیم واقعی با ByeDPI، بدون هیچ سروری"),
        Opt("direct", "مستقیم (ByeDPI)", "فقط اتصال مستقیم خود شما با شکستن TLS؛ بدون سرور"),
        Opt("nat64", "روی NAT64", "سهم «مستقیم» از دروازهٔ عمومی NAT64 خارج می‌شود (فقط با اینترنت IPv6)"),
        Opt("psiphon", "از داخل Psiphon", "سهم «مستقیم» از Psiphon می‌رود؛ کشور خروج را پایین‌تر انتخاب کنید"))

    fun sections(m: Mode): List<RouteSection> = when (m) {
        Mode.Direct -> listOf(RouteSection("direct.branch", "راه خروج", EXIT, "direct.region"))
        Mode.WireGuard -> listOf(RouteSection("wg.route", "اتصال WARP", WARP, "wg.region"))
        Mode.Masque -> listOf(RouteSection("masque.route", "اتصال WARP", WARP, "masque.region"))
        Mode.Hybrid -> listOf(RouteSection("hybrid.warp", "اتصال WARP", WARP, "hybrid.warpRegion"),
            RouteSection("hybrid.direct", "بخش اتصال مستقیم", HYBRID_DIRECT, "hybrid.directRegion"))
        else -> emptyList()
    }
    /** همهٔ کلیدها (برای خواندن از تنظیمات). */
    val ALL: List<RouteSection> get() = Mode.values().flatMap { sections(it) }
}

/** انتخاب‌های کاربر برای اتصال مستقیم و راه خروج دستی هر حالت (route: کلید بخش → شناسه، کلید کشور → کد کشور). */
data class MethodOpts(val directBranch: String = "race", val directStrategy: String = "auto", val route: Map<String, String> = emptyMap(),
                      val smartAiPriority: String = SmartAiPlan.PRIORITY_AI,
                      val autoStyle: String = "current" /* Plan.AUTO_CURRENT */) {
    /** گزینهٔ یک بخش (پیش‌فرض: اولی = خودکار). */
    fun pick(key: String): String = when (key) { "direct.branch" -> directBranch
        else -> Routes.ALL.firstOrNull { it.key == key }?.let { s -> Methods.find(s.options, route[key]).id } ?: "auto" }
    /** کشور Psiphon یک بخش؛ null = خودکار (هر کشوری). */
    fun region(key: String?): String? = key?.let { route[it] }?.takeIf { it.isNotEmpty() }
    fun with(key: String, id: String): MethodOpts = when (key) { "direct.branch" -> copy(directBranch = id)
        else -> copy(route = route + (key to id)) }
}

/**
 * یک روش در مسابقه (بدون وابستگی به اندروید تا آزمون واحد داشته باشد).
 * kind: aether (یک پروسهٔ aether)، rah (موتور کمکی rah-outline در حالت direct با شاخهٔ nat64 یا psiphon)، hybrid،
 * و روش‌های ۰٫۱۳ منتقل‌شده از ویندوز: tor (TorRunner، SOCKS روی TorPlan.PORT)، fenix و ghost و wg و veilora (xray).
 * [source] فقط برای kind=Wg است: شناسهٔ WgConfigPlan.Source ("windscribe" / "proton" / "free").
 */
data class Spec(val kind: Kind, val name: String, val args: String, val port: Int, val delay: Int = 0,
                val helperPort: Int = 0, val engineArgs: String = "", val region: String? = null,
                val warps: List<Spec> = emptyList(), val upstream: Spec? = null, val source: String = "") {
    enum class Kind { Aether, Rah, Hybrid, Tor, Fenix, Ghost, Wg, Veilora, SmartAi, VpnGate }
    val psiphon get() = name.contains("psiphon")
    /** WARP از داخل Psiphon (aether --psiphon-reverse): خروجی WARP است، نه Psiphon. */
    val reverse get() = "--psiphon-reverse" in args.split(" ")
    val pure get() = name.endsWith("-pure")
    val freeBranch get() = name == "direct-free"
    val ghostBranch get() = name == "direct-ghost"
    // Windows Candidate: Nat64 = !Psiphon && !Pure && !FreeBranch && !GhostBranch (free/ghost exits are not NAT64)
    val nat64 get() = kind == Kind.Rah && !psiphon && !pure && !freeBranch && !ghostBranch || kind == Kind.Aether && name.contains("nat64")
    /** خروجی غیرایرانی؟ (ویندوز: Psiphon || Nat64؛ روش‌های بدون سرور همیشه؛ gool/mim «WARP روی WARP» خروجی ایران دارند؛ روش‌های ۰٫۱۳ همه خروجی خارجی‌اند) */
    val foreign get() = when (kind) { Kind.Aether -> psiphon || nat64; Kind.Rah -> !pure; Kind.Hybrid -> false
        Kind.Tor, Kind.Fenix, Kind.Ghost, Kind.Wg, Kind.Veilora, Kind.SmartAi, Kind.VpnGate -> true }
    /** روش ۰٫۱۳ با موتور xray/tor (نه aether/rah-outline). */
    val ported get() = kind == Kind.Tor || kind == Kind.Fenix || kind == Kind.Ghost || kind == Kind.Wg || kind == Kind.Veilora || kind == Kind.SmartAi || kind == Kind.VpnGate
    /**
     * حکم تأیید TUN اندروید. روش‌های ۰٫۱۳ (Tor/Fenix/Ghost/Wg) خروجی چرخان دارند:
     * IP trace تونل با IP برندهٔ مسابقه یکی نیست (تست میدانی 37767bc: Tor خروجی T1/TXL
     * با IP متفاوت از برنده E203 گرفت)؛ پس خروجی غیرایرانی کافی است و IP ایران رد است.
     * بقیه: همان قانون قبلی (IP یکی یا warp=on برای غیر Psiphon/Direct، و خروجی خارجیِ ایران رد).
     */
    fun tunAccepted(traceIp: String, loc: String, isWarp: Boolean, winnerIp: String?, foreignExitIp: String? = null,
                    allowIran: Boolean = false): Boolean = when {
        // 0.13.0 foreign VPN: the exit is exactly the pre-connect exit of a VPN that was already up (ExpressVPN/Firefox VPN…)
        // → the race/TUN traffic rode that VPN, not this method; never proof, and never the user's real IP. Own-exit methods
        // (Hybrid, gool/mim: foreign=false) are exempt — their expected exit is the existing route.
        foreign && !foreignExitIp.isNullOrEmpty() && traceIp == foreignExitIp -> false
        kind == Kind.Hybrid -> true
        ported -> loc.isNotEmpty() && (allowIran || !loc.equals("IR", true))   // allowIran: explicit free.list=iran only
        // WARP از داخل Psiphon: خروجی WARP چرخان است؛ warp=on و کشور غیرایران کافی است، IP دقیق لازم نیست
        reverse -> isWarp && loc.isNotEmpty() && loc.uppercase() != "IR"
        // روش‌های Psiphon (warp-psiphon/wg-psiphon/direct-psiphon/…): IP خروجی هر بار عوض می‌شود؛
        // کشور غیرایران شناخته‌شده کافی است و IP دقیق برنده لازم نیست (تست میدانی: رد اشتباه E203)
        psiphon -> loc.isNotEmpty() && loc.uppercase() != "IR"
        else -> (traceIp == winnerIp || (kind != Kind.Rah && isWarp)) && !(foreign && loc.equals("IR", true))
    }
}

/**
 * 0.13.0: a foreign VPN already up before RahVPN connects (ExpressVPN / Firefox VPN on the phone, undetected before).
 * Android allows one VpnService at a time, so RahVPN's establish() revokes it — but the race before that dials through it
 * (when this app is not excluded from it), and its exit was indistinguishable from a method exit / the real IP. Pure part:
 * detection from network capabilities (NetWatch.foreignVpn feeds it, only while our own TUN is down) and the baseline
 * split — a measured exit is the real IP only with no foreign VPN up, else it is that VPN's exit and the real IP is unknown.
 */
object ForeignVpnPlan {
    class Net(val isVpn: Boolean, val isInternet: Boolean, val iface: String?)

    /** Interface name of the first active foreign VPN network, or null (physical networks and non-internet VPNs never count). */
    fun detect(nets: List<Net>): String? =
        nets.firstOrNull { it.isVpn && it.isInternet }?.let { it.iface?.takeIf { n -> n.isNotEmpty() } ?: "VPN" }

    /** (real IP, foreign exit): exactly one of them is the measured IP; both null when the measurement failed. */
    fun splitBaseline(measuredIp: String?, detected: String?): Pair<String?, String?> =
        if (detected == null) measuredIp to null else null to measuredIp
}

/**
 * 0.13.0 kill switch holder (owner 2026-12-30; Windows mirror: EngineRecovery.KillSwitchPlan). Before: engine death /
 * a dead tunnel tore the VpnService TUN down and raced with no TUN, so foreign traffic went direct with the real IP for
 * the whole race. Now, once a TUN is up and the user still wants the connection, the TUN is HELD fail-closed through
 * engine death, the reconnect race and a failed race: hev/SplitProxy keep forwarding to the dead engine (foreign =
 * refused), Iran stays direct (IranRoutes exclusions + SplitProxy direct decisions need no upstream), and the race
 * itself runs outside the TUN because this app (and its engine processes, same UID) is disallowed from the VPN.
 * The new winner's establish() replaces the held TUN; only a user stop (or system revoke) opens traffic.
 */
/**
 * field1 stability escalation ladder (Windows mirror: EngineRecovery.EscalationPlan): stage 1 restart the same
 * engine once (skipped when credentials already expired), stage 2 fresh race under the held TUN, then repeat
 * with growing backoff for ever while the user wants the connection. Budget caps speed, never existence.
 */
object Escalation {
    enum class Stage { RestartOnce, FreshRace }
    fun next(failures: Int, credsExpired: Boolean): Stage =
        if (failures <= 0 && !credsExpired) Stage.RestartOnce else Stage.FreshRace
    fun backoffMs(attempt: Int): Long {
        val steps = longArrayOf(2000, 4000, 8000, 15000, 30000, 60000)
        return steps[minOf(maxOf(attempt, 0), steps.size - 1)]
    }
    fun keepTrying(userWanted: Boolean, cancelled: Boolean): Boolean = userWanted && !cancelled
    /** Watchdog TUN proof: SOCKS trace alone is green while TUN/hev/SplitProxy are dead. Data counts only when
     *  the split proxy (if any) is alive and TUN traffic moved, or fewer than 2 triggered proofs failed in a row. */
    fun watchdogDataOk(socksOk: Boolean, splitAlive: Boolean, proofFails: Int): Boolean =
        socksOk && splitAlive && proofFails < 2
    /** speed S2 (Windows LinkHealth.TrafficProvesAlive parity): >=128 KB received through the TUN in the
     *  window already proves the tunnel — skip the fresh SOCKS trace that only competes with user traffic.
     *  Capped at 6 skips in a row and never while dead>0, so direct traffic cannot hide a dead tunnel. */
    const val TRAFFIC_ALIVE_BYTES = 128L * 1024
    const val MAX_TRAFFIC_SKIPS = 6
    fun trafficProvesAlive(before: LongArray?, after: LongArray?, dead: Int, skips: Int): Boolean =
        dead == 0 && skips < MAX_TRAFFIC_SKIPS && before != null && after != null &&
            before.size >= 4 && after.size >= 4 && after[3] - before[3] >= TRAFFIC_ALIVE_BYTES
    /** speed S2: 15 s watchdog base while traffic moves (was a flat 5 s probe+latency burst), else 5 s. */
    fun watchdogIntervalMs(trafficMoved: Boolean, dead: Int): Int = if (trafficMoved && dead == 0) 15000 else 5000
    const val PROOF_IDLE_CYCLES = 6   // ~30 s of zero TUN traffic -> trigger a system probe through the TUN
    /** axis4: a flapping tunnel (one lucky probe resets the streak) never reached the 6-fail
     *  reconnect threshold while the user had no usable data. 9 fails in the last 12 watchdog
     *  cycles (~1.5-2 min) counts as the same sustained death as 6 in a row. */
    const val WINDOW_CYCLES = 12
    const val WINDOW_FAILS = 9
    fun reconnectStreak(streak: Int, recentOk: List<Boolean>): Int =
        if (recentOk.takeLast(WINDOW_CYCLES).count { !it } >= WINDOW_FAILS) maxOf(streak, 6) else streak
    /** axis4 (Windows LinkHealth parity): a fresh trace is several round trips; on a high-RTT
     *  exit the fixed 4 s probe failed a working tunnel and the watchdog reconnected it to death.
     *  Timeout scales with the measured in-tunnel RTT, floored/capped. rttMs<=0 = unmeasured. */
    fun probeTimeoutMs(rttMs: Int): Int =
        if (rttMs <= 0) 4000 else minOf(15000, maxOf(4000, 5 * rttMs + 1000))
}

object KillSwitchPlan {
    /** Hold the TUN blocking: only while one is up and the user still wants the connection. */
    fun hold(hasTun: Boolean, userWanted: Boolean): Boolean = hasTun && userWanted

    enum class AfterFail { KeepHolding, Teardown }
    /** A failed race / establish under the hold stays fail-closed (NoData + slow retry); without a held TUN the old
     *  teardown-to-Off path is the only honest state (nothing was ever protected). */
    fun afterFail(holding: Boolean): AfterFail = if (holding) AfterFail.KeepHolding else AfterFail.Teardown

    /** Slow retry while holding after the fast auto-reconnect budget (Plan.autoReconnect: 3 tries, 60 s apart) is spent:
     *  one more race every [HOLD_RETRY_MS], for ever, until data returns or the user disconnects. Never opens traffic. */
    const val HOLD_RETRY_MS = 300_000L
    fun retryDue(deadStreak: Int, attempts: Int, msSinceLastAttempt: Long): Boolean =
        Plan.autoReconnect(deadStreak, attempts, msSinceLastAttempt) || (deadStreak >= 6 && msSinceLastAttempt >= HOLD_RETRY_MS)
    /** Attempt counter after a retry starts: a slow (budget-spent) retry restarts the fast budget at 1. */
    fun nextAttempts(attempts: Int, msSinceLastAttempt: Long): Int =
        if (attempts >= 3 && msSinceLastAttempt >= HOLD_RETRY_MS) 1 else attempts + 1
}

/** کاندیداهای هر حالت — ترجمهٔ مستقیم Candidate.For در Engines.cs ویندوز (v0.12.0). */
object Plan {
    /** مهلت مسابقه (ثانیه) برای هر حالت، همان ویندوز. */
    fun deadline(m: Mode) = when (m) { Mode.Direct, Mode.Tor -> 180; Mode.Hybrid, Mode.Fenix, Mode.Ghost, Mode.Veilora, Mode.SmartAi, Mode.Masque, Mode.Psiphon -> 150; else -> 90 }

    /** اندیس حالت ذخیره‌شدهٔ معتبر (SmartAi در آخر است؛ بیرون از بازه = خودکار، Veiloraی پنهان هم خودکار). */
    fun validModeIndex(i: Int): Int =
        if (i in Mode.values().indices && effectiveMode(Mode.values()[i]) == Mode.values()[i]) i else Mode.Foreign.ordinal

    /**
     * Direct/Hybrid helper budgets (s from engine start; Windows OutlineBudget, internal name kept). Bug fixed: the NAT64
     * trace phase stopped at 150 s even for Direct (race deadline 180 s), so an engine ready at ~110 s got only ~40 s of
     * exit checks while the Psiphon branch had until 180 s. Trace now runs to the mode's deadline; nothing is shortened.
     */

    /**
     * Stored mode index from before Outline was removed (old 7 = Outline, 8..14 = Hybrid..FreeConfig): Outline -> Auto,
     * everything after it shifts down one (same shift-down rule as Windows; Android Direct was already before Outline); 0..6 unchanged. Applied once by
     * App.savedMode (flagged in prefs) so a new index is never migrated twice.
     */
    fun migrateModeIndex(old: Int): Int = when { old == 7 -> 0; old > 7 -> old - 1; else -> old }
    fun outlineReadyCapSec(hybrid: Boolean) = if (hybrid) 130 else 110
    fun outlineTraceCapSec(hybrid: Boolean) = if (hybrid) 150 else 180
    const val OUTLINE_PSIPHON_CAP_SEC = 180

    /** حالت‌های ۰٫۱۳ منتقل‌شده از ویندوز (موتورشان xray/tor است، نه aether/rah-outline). */
    val PORTED = setOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig, Mode.Veilora, Mode.SmartAi, Mode.VpnGate, Mode.TunnelBear)

    // پورت‌های SOCKS روش‌های ۰٫۱۳ — همان ویندوز (TorPlan.Port / FenixPlan.Port / GhostPlan.Port / FreeConfig.EnginePort)؛
    // Windscribe/Proton در ویندوز حالت جدا ندارند، پس دو پورت آزاد بعدی. هیچ‌کدام با پورت‌های مسابقهٔ خودکار یکی نیست.
    const val GHOST_PORT = 10885
    const val FREE_PORT = 10890
    const val WINDS_PORT = 10891
    const val PROTON_PORT = 10892
    const val VEILORA_PORT = 10893
    const val SMARTAI_PORT = 10894
    const val VPNGATE_PORT = 10895
    /** فنیکس به‌عنوان واسط Ghostunnel روی پورت جدا، تا با فنیکسِ مسابقهٔ خودکار (FenixPlan.PORT) برخورد نکند. */
    const val GHOST_FENIX_PORT = 10889

    fun torSpec() = Spec(Spec.Kind.Tor, "tor", "", TorPlan.PORT)
    fun fenixSpec(port: Int = FenixPlan.PORT) = Spec(Spec.Kind.Fenix, if (port == FenixPlan.PORT) "fenix" else "ghost-up-fenix", "", port)
    fun ghostSpec() = Spec(Spec.Kind.Ghost, "ghost", "", GHOST_PORT)
    fun veiloraSpec() = Spec(Spec.Kind.Veilora, "veilora", "", VEILORA_PORT)
    fun smartAiSpec() = Spec(Spec.Kind.SmartAi, "smartai", "", SMARTAI_PORT)
    fun vpnGateSpec() = Spec(Spec.Kind.VpnGate, "vpngate", "", VPNGATE_PORT)
    fun wgSpec(source: WgConfigPlan.Source, port: Int, name: String = source.id) =
        Spec(Spec.Kind.Wg, name, "", port, source = source.id)

    /** کاندیدای تنها‌ی هر حالت ۰٫۱۳ (حالت مستقیم)؛ null = حالت ۰٫۱۳ نیست. */
    fun portedSpec(m: Mode): Spec? = when (m) {
        Mode.Tor -> torSpec(); Mode.Fenix -> fenixSpec(); Mode.Ghost -> ghostSpec()
        Mode.Veilora -> veiloraSpec()
        Mode.Windscribe -> wgSpec(WgConfigPlan.Source.Windscribe, WINDS_PORT)
        Mode.Proton -> wgSpec(WgConfigPlan.Source.Proton, PROTON_PORT)
        Mode.FreeConfig -> wgSpec(WgConfigPlan.Source.Free, FREE_PORT, "free")
        Mode.SmartAi -> smartAiSpec()
        Mode.VpnGate -> vpnGateSpec()
        Mode.TunnelBear -> wgSpec(WgConfigPlan.Source.TunnelBear, TunnelBearPlan.PORT)
        else -> null
    }

    /**
     * واسط‌های Ghostunnel (همان RunGhostAsync ویندوز): WARP، Psiphon، کانفیگ رایگان و فنیکس هم‌زمان شروع می‌شوند و
     * اولی که trace سالم داد واسط API و تونل Ghostunnel می‌شود؛ واسطِ تنظیم‌نشده (بدون ورود/کانفیگ) زود شکست می‌خورد.
     */
    fun ghostUplinks(hasPsiphon: Boolean = true): List<Spec> =
        ghostUplinks(10886, "ghost-up", hasPsiphon, fenixPort = GHOST_FENIX_PORT)

    /** «مرورگرها»: a browser Ghost engine races its uplinks on its own ports/names, never the main connection's. */
    fun ghostUplinks(basePort: Int, namePrefix: String, hasPsiphon: Boolean = true, fenixPort: Int = basePort + 3): List<Spec> {
        val l = arrayListOf(Spec(Spec.Kind.Aether, "$namePrefix-wg", "--wg", basePort))
        if (hasPsiphon) l.add(Spec(Spec.Kind.Aether, "$namePrefix-psiphon", "--psiphon-only", basePort + 1))
        l.add(wgSpec(WgConfigPlan.Source.Free, basePort + 2, "$namePrefix-free"))
        l.add(Spec(Spec.Kind.Fenix, "$namePrefix-fenix", "", fenixPort))
        return l
    }

    /**
     * «مرورگرها» (owner item 3): one standalone engine spec for one browser profile — its locked method on its
     * own loopback SOCKS port, independent of the system TUN and of the main connection. Null = unknown method.
     * The caller verifies the exit through this port (BrowserPlan.judgeOpen) before any browser exists.
     */
    fun browserSpec(p: BrowserProfile, port: Int): Spec? {
        if (!BrowserPlan.portUsable(port)) return null
        val n = "browser-" + p.id
        return when (p.method) {
            "warp" -> Spec(Spec.Kind.Aether, "$n-wg", "--wg", port)
            "masque" -> Spec(Spec.Kind.Aether, "$n-masque", "--masque --h2", port)
            "psiphon" -> Spec(Spec.Kind.Aether, "$n-psiphon", "--psiphon-only", port,
                region = p.country.takeIf { it.length == 2 })
            "tor" -> Spec(Spec.Kind.Tor, "$n-tor", "", port)
            "fenix" -> Spec(Spec.Kind.Fenix, "$n-fenix", "", port)
            "ghost" -> Spec(Spec.Kind.Ghost, "$n-ghost", "", port)
            "windscribe" -> wgSpec(WgConfigPlan.Source.Windscribe, port, "$n-windscribe")
            "proton" -> wgSpec(WgConfigPlan.Source.Proton, port, "$n-proton")
            "free" -> wgSpec(WgConfigPlan.Source.Free, port, "$n-free")
            "smartai" -> Spec(Spec.Kind.SmartAi, "$n-smartai", "", port,
                region = p.country.takeIf { it.length == 2 })   // کانفیگ رایگان هوشمند identity
            else -> null
        }
    }

    /** سقف اجرای داخلی هر روش ۰٫۱۳ (ثانیه)؛ مسابقه ممکن است زودتر قطعش کند (مهلت حالت). */
    fun runDeadlineSec(s: Spec): Int = when (s.kind) {
        Spec.Kind.Tor -> 175; Spec.Kind.Fenix, Spec.Kind.Ghost -> 210; Spec.Kind.Veilora -> 120; Spec.Kind.SmartAi -> 140; Spec.Kind.Wg -> 85; else -> deadline(Mode.Auto)
    }

    /**
     * فرصت روش‌های خروجی خارجی بعد از وصل‌شدن روش خروجی‌ایران در خودکار (ثانیه).
     * قبلاً ۱۰ تا ۳۰ ثانیه بود و اتصال آماده را مشکوک دیر می‌کرد؛ سقف ۱۰ ثانیه است.
     */
    fun foreignGraceSec(winnerTookMs: Long): Int = (winnerTookMs / 1000.0 * 1.5).coerceIn(5.0, 10.0).toInt()

    /**
     * Windows RaceJudge.PrefersForeign: a foreign exit is preferred in Auto and in Direct with the «خودکار»
     * (race) exit, where pure/NAT64/Psiphon race together. Android's race only waited in Auto, so in Direct
     * race the pure (Iran-exit) branch won the instant it connected even with foreign branches still pending.
     * An explicit single exit (direct/psiphon/nat64/free/ghost) never waits: the user chose that exit.
     */
    /** «خودکار» دو گزینه دارد (auto.style): current پیش‌فرض (خروجی خارجی ترجیح دارد) و best
     *  («بهترین واقعی، بدون تقلب»: اولین/بهترین اندازه‌گیری برنده است، حتی با خروجی ایران؛
     *  هیچ صبر و ترجیحی برای خروجی خارجی نیست). فقط خودکار؛ رفع فیلتر رفتار فعلی را نگه می‌دارد. */
    const val AUTO_STYLE_KEY = "auto.style"
    const val AUTO_CURRENT = "current"; const val AUTO_BEST = "best"
    val AUTO_STYLES = arrayOf(
        Opt(AUTO_CURRENT, "خودکار فعلی (پیش‌فرض)", "خروجی خارجی ترجیح دارد، حتی اگر کمی کندتر باشد"),
        Opt(AUTO_BEST, "بهترین واقعی، بدون تقلب", "بهترین روش اندازه‌گیری‌شده برنده است، حتی با خروجی ایران"))
    fun normalizeAutoStyle(style: String?): String =
        if ((style ?: "").trim().lowercase() == AUTO_BEST) AUTO_BEST else AUTO_CURRENT
    fun trulyBest(style: String?): Boolean = normalizeAutoStyle(style) == AUTO_BEST

    fun prefersForeign(m: Mode, directBranch: String?, autoStyle: String? = AUTO_CURRENT): Boolean =
        (m == Mode.Auto && !trulyBest(autoStyle)) ||
            (m == Mode.Direct && (directBranch.isNullOrEmpty() || directBranch == "race"))

    /** Windows BpbWarpScan.NetKey: per-network cache key from the uplink id (letters/digits/'-', max 64). */
    fun cfNetKey(uplinkId: String?): String =
        (uplinkId ?: "").filter { it.isLetterOrDigit() || it == '-' }.take(64).ifEmpty { "default" }

    /** Windows direct-pure -cf-cache file: this network's clean Cloudflare IPs, in the branch's id dir. */
    fun cfCacheFile(idDir: String, uplinkId: String?): String = "$idDir/cf-${cfNetKey(uplinkId)}.txt"

    /**
     * نگهبان قطعی: یک نمونهٔ «موتور مرده» اتصال را نمی‌بندد (واسط Ghost یا پروسهٔ
     * در حال respawn می‌تواند لحظه‌ای مرده دیده شود)؛ فقط وقتی داده هم رد نمی‌شود
     * و دو بررسی پیاپی (هر ۵ ثانیه) هر دو مرده‌اند، قطع می‌شود.
     * خروجی: شمارندهٔ تازهٔ مرگ پیاپی؛ >=2 یعنی قطع.
     */
    fun deadEngineStreak(prev: Int, engineAlive: Boolean, dataOk: Boolean): Int =
        if (!engineAlive && !dataOk) prev + 1 else 0

    /** وضعیت دادهٔ تونل بعد از «متصل»: دو پروب ناموفق پیاپی = وصل ولی بدون داده؛ یک پروب موفق = برگشت به متصل. */
    enum class Link { On, NoData }
    /** حکم اول بعد از بالا آمدن TUN: «متصل» همان لحظه نشان داده می‌شود؛ اگر آزمون داده رد شد NoData قرمز. */
    fun initialLink(dataOk: Boolean): Link = if (dataOk) Link.On else Link.NoData

    fun linkAfter(prevFailStreak: Int, dataOk: Boolean): Pair<Int, Link> =
        if (dataOk) 0 to Link.On else (prevFailStreak + 1).let { it to if (it >= 2) Link.NoData else Link.On }

    /**
     * اثبات عبور از TUN: وقتی trace باید از شبکهٔ VPN برود، trace از SOCKS موتور به‌تنهایی قبول نیست
     * (برنامه از TUN مستثناست و SOCKS سالم می‌تواند کنار TUN خراب باشد). فقط در جداسازیِ
     * عمدیِ همان میزبان، مسیر SOCKS ملاک است.
     */
    /**
     * 0.13.0 owner (2026-12-29, field log: TUN up 18:10:42, «connected» 13 s later): the TUN data check starts a new probe every
     * [waveMs] while earlier ones are still in flight (at most [maxInFlight]); the first non-null result wins. Each probe keeps its own
     * timeout (slow Iranian networks) and no probe starts after [windowMs]; in-flight probes may still answer after it. Null = none passed.
     */
    const val PROBE_WAVE_MS = 1000L
    const val PROBE_MAX_IN_FLIGHT = 4
    fun <T : Any> firstSuccess(windowMs: Long, waveMs: Long = PROBE_WAVE_MS, maxInFlight: Int = PROBE_MAX_IN_FLIGHT,
                               alive: () -> Boolean = { true }, probe: () -> T?): T? {
        val done = java.util.concurrent.LinkedBlockingQueue<Any>()
        val none = Any()
        val t0 = System.currentTimeMillis()
        var inFlight = 0; var next = 0L
        while (alive()) {
            val now = System.currentTimeMillis() - t0
            if (now < windowMs && now >= next && inFlight < maxOf(1, maxInFlight)) {
                inFlight++; next = now + maxOf(50L, waveMs)
                Thread { val r = try { probe() } catch (_: Exception) { null }; done.put(r ?: none) }.apply { isDaemon = true; start() }
            }
            if (inFlight == 0 && now >= windowMs) return null
            val wait = if (now < windowMs) maxOf(1L, minOf(next - now, 100L)) else 100L
            val r = done.poll(wait, java.util.concurrent.TimeUnit.MILLISECONDS) ?: continue
            inFlight--
            if (r !== none) { @Suppress("UNCHECKED_CAST") return r as T }
        }
        return null
    }

    fun tunProofAccepted(netTrace: Boolean, viaVpnNetwork: Boolean, traceAccepted: Boolean): Boolean =
        traceAccepted && (viaVpnNetwork || !netTrace)

    /**
     * ترافیک واقعاً از TUN گذشته؟ شمارنده‌های hev (پکت/بایت رفت‌وبرگشت) نسبت به نمونهٔ
     * آغاز بررسی بیشتر شده باشند. خود برنامه از TUN مستثناست و bind به شبکهٔ VPN برایش
     * EPERM می‌دهد (CI 52452382540)، پس اثبات TUN همین حرکت شمارنده + trace سالم SOCKS است.
     */
    // stats hev: [tx_packets, tx_bytes, rx_packets, rx_bytes]؛ فقط افزایش بایت دریافتی
    // (تونل ← برنامه‌ها) اثبات عبور داده است، ارسال تنها کافی نیست.
    /**
     * پورت SOCKS برای trace بررسی تونل: همیشه پورت خود موتور، نه پراکسی جلوییِ جداسازی. با «فقط سایت‌های انتخاب‌شده»
     * (یا ایران‌مستقیم) پراکسی جلویی cloudflare را مستقیم می‌فرستد و trace، IP خود شبکه را به‌جای خروجی تونل
     * گزارش می‌کرد (CI 52470650048: winner_ip = IP رانر، SPLIT_SITES_ONLY رد). حرکت شمارندهٔ hev عبور از TUN را می‌سنجد.
     */
    fun verifyTracePort(enginePort: Int, @Suppress("UNUSED_PARAMETER") splitProxyPort: Int?): Int = enginePort

    fun tunTrafficMoved(before: LongArray?, after: LongArray?): Boolean =
        before != null && after != null && before.size >= 4 && after.size >= 4 &&
            after[3] > before[3]

    /**
     * نگهبان قطعی طولانی: بعد از مرگ پایدار داده (۶ نمونهٔ ۵ثانیه‌ای = ۳۰ ثانیه) خودش
     * دوباره مسابقه می‌دهد، نه این‌که کاربر دستی قطع/وصل کند. محدود: حداکثر ۳ تلاش
     * در هر نشست کاربر و دست‌کم ۶۰ ثانیه فاصله بین تلاش‌ها (ضد حلقهٔ قطع/وصل).
     */
    fun autoReconnect(deadStreak: Int, attempts: Int, msSinceLastAttempt: Long): Boolean =
        deadStreak >= 6 && attempts < 3 && msSinceLastAttempt >= 60_000

    /** محیط پروسه‌های موتور: کول‌داون کوتاه پایهٔ WG و خاموش‌کردن sniff مسیر aether (فشار/کندی بی‌دلیل). */
    val ENGINE_ENV = mapOf("AETHER_WG_ENDPOINT_COOLDOWN_SECS" to "20", "AETHER_ROUTE_SNIFF" to "0")

    /** کانفیگ psiphon-tunnel-core: DNS جایگزین (اندروید resolv.conf ندارد) + استخر کارگر اتصال ۳۰. */
    fun psiphonConfigJson(dns: List<String>): String =
        "{\"DNSResolverAlternateServers\": [" + dns.distinct().joinToString(",") { "\"$it\"" } +
            "], \"ConnectionWorkerPoolSize\": 30}"

    /**
     * پوشهٔ دادهٔ Psiphon هر روش: روش‌های Hybrid پوشهٔ روش هم‌خانوادهٔ خودکار را شریک می‌شوند
     * تا فهرست سرور/کلیدهای آموخته‌شده دوباره از صفر گرفته نشود.
     */
    fun psiphonDirKey(name: String): String = when (name) {
        "hybrid-warp-via-psiphon" -> "warp-via-psiphon"
        "hybrid-up-psiphon" -> "psiphon"
        else -> name
    }

    /** بذر psiphon-cdn از پوشهٔ psiphon فقط وقتی پوشهٔ مقصد خالی است (فایل موجود هرگز بازنویسی نمی‌شود). */
    fun shouldSeedPsiphon(name: String, targetEmpty: Boolean): Boolean = name == "psiphon-cdn" && targetEmpty

    /** مهلت کل مسابقه با کاندیداهای واقعی: خودکار/خارجی با فنیکس یا Ghostunnel تنظیم‌شده تا ۱۵۰ ثانیه صبر می‌کند. */
    fun raceDeadline(m: Mode, specs: List<Spec>): Int =
        if (specs.any { it.kind == Spec.Kind.Fenix || it.kind == Spec.Kind.Ghost || it.kind == Spec.Kind.Veilora }) maxOf(deadline(m), 150) else deadline(m)

    /**
     * debug5c: seconds left for a candidate's final stage inside its absolute budget — the stage
     * budgets used to restart (Fenix a fresh 210 s after its API, Free/Wg a fresh 30/22 s per
     * attempt), so one candidate could run far past the race cap. Floor keeps a slow-but-healthy
     * API stage from squeezing the final tunnel test to nothing (Ghost's rule); cap keeps the
     * final stage itself bounded. The race deadline still decides the winner.
     */
    fun finalStageSec(deadlineSec: Int, elapsedSec: Int, floorSec: Int = 10, capSec: Int = Int.MAX_VALUE): Int =
        minOf(capSec, maxOf(floorSec, deadlineSec - maxOf(0, elapsedSec)))

    /**
     * [configured] = حالت‌های ۰٫۱۳ حسابی که واقعاً تنظیم شده‌اند (ورود فنیکس/Ghostunnel/Veilora)؛ کانفیگ رایگان همیشه هست؛
     * فقط همان‌ها به مسابقهٔ «خودکار» و «خروجی غیرایرانی» اضافه می‌شوند تا کاربر بدون حساب، واسط Ghostunnel
     * را بیهوده در هر مسابقه راه نیندازد. Tor و Windscribe/Proton فقط حالت مستقیم دارند.
     */
    /** روش‌هایی که در UI نشان داده می‌شوند (Veilora تا نسخهٔ بعد پنهان است). */
    fun visibleModes(): List<Mode> = Mode.values().filter { it != Mode.Auto && it != Mode.Gool && (VeiloraFeature.ENABLED || it != Mode.Veilora) } // Auto removed + Gool (Iran-exit extra) hidden, owner 2027-01-01

    /** حالت مؤثر برای اتصال: Veiloraی ذخیره‌شده/درخواستی تا وقتی پنهان است «خودکار» می‌شود. */
    fun effectiveMode(m: Mode): Mode = if (m == Mode.Auto || m == Mode.Gool || (m == Mode.Veilora && !VeiloraFeature.ENABLED)) Mode.Foreign else m // Auto removed: fastest real non-Iran race

    fun specs(m: Mode, v6: Boolean, region: String?, o: MethodOpts = MethodOpts(), hasPsiphon: Boolean = true,
              configured: Set<Mode> = emptySet()): List<Spec> {
        val m = effectiveMode(m)
        if (m == Mode.Veilora && !VeiloraFeature.ENABLED) return emptyList()   // deferred: cannot connect, no fall-through
        val l = ArrayList<Spec>()
        portedSpec(m)?.let { l.add(it); return l }
        if (m == Mode.Hybrid) { l.add(hybrid(v6, o, hasPsiphon)); return l }
        // تأخیر موجی فقط در مسابقهٔ خودکار/خارجی است تا روش‌های سنگین به روش‌های سریع فشار نیاورند؛ حالت صریح همیشه بی‌تأخیر شروع می‌شود
        val auto = Mode.Auto; val fo = Mode.Foreign
        fun a(ms: Array<Mode>, n: String, args: String, port: Int, d: Int = 0) { if (m in ms) l.add(Spec(Spec.Kind.Aether, n, args, port, if (m == auto || m == fo) d else 0)) }
        // فقط رفع فیلتر (خروجی معمولاً ایران)؛ در «خروجی غیرایرانی» اجرا نمی‌شوند (v0.10.6 ویندوز). Gool: حالت جدای اندروید.
        var np = 10830
        val n64 = arrayOf(fo)   // در خودکار فقط وقتی IPv6 هست
        for ((cc, pre) in Methods.NAT64_PREFIXES) {
            a(n64, "wg-nat64-$cc", "--wg --peer [${pre}a29f:c001]:2408", np++)          // 162.159.192.1:2408
            a(n64, "masque-nat64-$cc", "--masque --h2 --peer [${pre}a29f:c601]:443", np++) // 162.159.198.1:443
        }
        if (m == Mode.WireGuard || m == Mode.Masque) { warpMode(l, m, v6, o, hasPsiphon); return l }
        a(arrayOf(auto, fo), "wg", "--wg", 10813) // plain WARP: trace proof rejects an Iran exit
        a(arrayOf(auto, fo), "masque", "--masque --h2", 10812)
        a(arrayOf(auto, fo), "masque-h3", "--masque", 10818, 5)
        // اتصال مستقیم (ByeDPI) با دو شاخه: NAT64 (فقط با IPv6) و Psiphon از داخل راهبرد
        if (m == Mode.Direct) {
            // Windows RahBranches parity: explicit Direct race/direct includes pure (own exit, no server);
            // Auto keeps legacy nat64+psiphon only. Pure needs no IPv6, so Direct never has zero branches.
            val sel = o.directBranch.let { if (it in listOf("race","direct","psiphon","nat64","free","ghost")) it else "race" }
            fun r(branch: String, port: Int, helperPort: Int) {
                val ea = "-direct-strategy " + o.directStrategy
                val rg = if (branch == "psiphon" && m != auto && sel == "psiphon") o.region("direct.region") else null
                // Windows RahBranches free/ghost: only that branch — rah-outline (ByeDPI bypass) on helperPort,
                // the free/ghost xray on port dialing through it (upstream spec carries the helper as its uplink).
                val up = when (branch) {
                    "free" -> Spec(Spec.Kind.Wg, "direct-free-xray", "", port, helperPort = helperPort, source = WgConfigPlan.Source.Free.id)
                    "ghost" -> Spec(Spec.Kind.Ghost, "direct-ghost-xray", "", port, helperPort = helperPort)
                    else -> null
                }
                l.add(Spec(Spec.Kind.Rah, "direct-$branch", "", port, 0, helperPort = helperPort, engineArgs = ea, region = rg, upstream = up))
            }
            if (sel == "race" || sel == "direct") r("pure", 10856, 10856) // ciadpi روی 10857
            if (v6 && sel in listOf("race","nat64","legacy")) r("nat64", 10850, 10850)
            if (hasPsiphon && sel in listOf("race","psiphon","legacy")) r("psiphon", 10854, 10852)
            if (sel == "free") r("free", 10858, 10878)   // Windows direct-free ports (xray 10858, rah-outline 10878)
            if (sel == "ghost") r("ghost", 10859, 10897) // Windows direct-ghost ports (xray 10859, rah-outline 10897)
        }
        if (hasPsiphon) {
            val pr = if (m == Mode.Psiphon && !region.isNullOrEmpty()) " --psiphon-region $region" else ""
            // خروجی واقعاً خارجی: aether → warp → psiphon؛ در «خروجی غیرایرانی» هم (اگر NAT64 وصل نشد)
            a(arrayOf(auto, fo, Mode.Psiphon), "warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 8)
            a(arrayOf(auto, fo, Mode.Psiphon), "wg-psiphon", "--wg --psiphon$pr", 10819, 8)
            a(arrayOf(Mode.Psiphon), "psiphon", "--psiphon-only$pr", 10817, 4)
            a(arrayOf(Mode.Psiphon), "psiphon-cdn", "--psiphon-only --psiphon-mode cdn$pr", 10820, 6)
        }
        // روش‌های ۰٫۱۳ تنظیم‌شده هم در «خودکار» و «خروجی غیرایرانی» مسابقه می‌دهند (خروجی همه خارجی است)
        if (m == fo) {
            if (Mode.Fenix in configured) l.add(fenixSpec())
            if (Mode.Ghost in configured) l.add(ghostSpec().copy(delay = 10))
            if (VeiloraFeature.ENABLED && Mode.Veilora in configured) l.add(veiloraSpec().copy(delay = 8))
            // اولویت دستی (smartai.priority): پیش‌فرض «ai» یعنی کانفیگ رایگان هوشمند بی‌تأخیر شروع می‌شود
            // (مزیت هوش مصنوعی) و کانفیگ رایگان موج +۱۲ می‌ماند؛ «free» شروع زودتر را به کانفیگ رایگان
            // می‌دهد و هوشمند به موج +۱۶ برمی‌گردد؛ «none» بدون مزیت: هر دو موج خودشان را نگه می‌دارند.
            val prio = SmartAiPlan.normalizePriority(o.smartAiPriority)
            l.add(wgSpec(WgConfigPlan.Source.Free, FREE_PORT, "free")
                .copy(delay = if (prio == SmartAiPlan.PRIORITY_FREE) 0 else 12))
            l.add(smartAiSpec().copy(delay = if (prio == SmartAiPlan.PRIORITY_AI) 0 else 16))
        }
        return l
    }

    /** پیشوند NAT64 → نشانی دروازهٔ WARP (WireGuard 162.159.192.1:2408، MASQUE 162.159.198.1:443). */
    fun warpNat64Peer(prefix: String, wg: Boolean) = if (wg) "[${prefix}a29f:c001]:2408" else "[${prefix}a29f:c601]:443"

    /**
     * v0.11.0: حالت WireGuard / MASQUE با «اتصال WARP» دستی. قبلاً فقط WARP مستقیم روی IPv4 بود؛ روی گوشی واقعی (اینترنت همراه با IPv6)
     * دروازه‌های IPv4 جواب نمی‌دادند و این حالت‌ها هرگز وصل نمی‌شدند، در حالی که خودکار با wg-nat64 وصل شد. «خودکار» حالا NAT64
     * (با IPv6) و WARP از داخل Psiphon را هم مسابقه می‌دهد.
     */
    private fun warpMode(l: MutableList<Spec>, m: Mode, v6: Boolean, o: MethodOpts, hasPsiphon: Boolean) {
        val wg = m == Mode.WireGuard
        val sel = o.pick(if (wg) "wg.route" else "masque.route")
        val region = o.region(if (wg) "wg.region" else "masque.region")
        if (sel == "auto" || sel == "direct") {
            if (wg) l.add(Spec(Spec.Kind.Aether, "wg", "--wg", 10813))
            else { l.add(Spec(Spec.Kind.Aether, "masque", "--masque --h2", 10812)); l.add(Spec(Spec.Kind.Aether, "masque-h3", "--masque", 10818, 5)) }
        }
        if (sel == "nat64" || sel == "auto" && v6) {
            var np = 10830
            for ((cc, pre) in Methods.NAT64_PREFIXES)
                l.add(if (wg) Spec(Spec.Kind.Aether, "wg-nat64-$cc", "--wg --peer ${warpNat64Peer(pre, true)}", np++)
                      else Spec(Spec.Kind.Aether, "masque-nat64-$cc", "--masque --h2 --peer ${warpNat64Peer(pre, false)}", np++))
            // MASQUE روی NAT64 در تست میدانی هرگز وصل نشد؛ در مسیر صریح NAT64، WireGuard روی همان
            // دروازه‌ها با ۱۵ ثانیه تأخیر پشتیبان است تا حالت MASQUE هم خروجی NAT64 بگیرد
            if (!wg && sel == "nat64") {
                var wp = 10833
                for ((cc, pre) in Methods.NAT64_PREFIXES)
                    l.add(Spec(Spec.Kind.Aether, "wg-nat64-$cc", "--wg --peer ${warpNat64Peer(pre, true)}", wp++, 15))
            }
        }
        // WireGuard روی UDP است و Psiphon فقط TCP می‌برد؛ پس WARP از داخل Psiphon همیشه MASQUE روی HTTP/2 است
        if ((sel == "psiphon" || sel == "auto") && hasPsiphon)
            l.add(Spec(Spec.Kind.Aether, "warp-via-psiphon", "--masque --h2 --psiphon-reverse", 10821, if (sel == "auto") 5 else 0,
                region = if (sel == "psiphon") region else null))   // کشور فقط وقتی کاربر خودش Psiphon را انتخاب کرده (انتخاب‌گر فقط همان‌جا دیده می‌شود)
    }

    /** موتورهای WARP و بالادست «مستقیم» حالت Hybrid بر اساس دو بخش تنظیمات (بخش سوم بعداً همین‌جا). */
    fun hybrid(v6: Boolean, o: MethodOpts, hasPsiphon: Boolean = true): Spec {
        val ports = intArrayOf(10864, 10866, 10868)
        val warps = ArrayList<Spec>()
        when (val w = o.pick("hybrid.warp")) {
            // MASQUE روی NAT64 وصل نمی‌شود؛ هر سه دروازه WireGuard روی NAT64‌اند (de/fi/uk)
            "nat64" -> for ((i, gp) in Methods.NAT64_PREFIXES.withIndex())
                warps.add(Spec(Spec.Kind.Aether, "hybrid-wg-nat64-${gp.first}", "--wg --peer ${warpNat64Peer(gp.second, true)}", ports[i]))
            "psiphon" -> warps.add(Spec(Spec.Kind.Aether, "hybrid-warp-via-psiphon", "--masque --h2 --psiphon-reverse", ports[0], region = o.region("hybrid.warpRegion")))
            else -> {   // auto / direct: دو موتور مثل قبل؛ خودکار با IPv6 یک WireGuard روی NAT64 هم اضافه می‌کند
                warps.add(Spec(Spec.Kind.Aether, "hybrid-wg", "--wg", ports[0])); warps.add(Spec(Spec.Kind.Aether, "hybrid-masque", "--masque --h2", ports[1]))
                if (w == "auto" && v6) warps.add(Spec(Spec.Kind.Aether, "hybrid-wg-nat64", "--wg --peer ${warpNat64Peer(Methods.NAT64_PREFIXES[1].second, true)}", ports[2]))   // fi: سریع‌ترین دروازه در تست میدانی
            }
        }
        val up = when (o.pick("hybrid.direct")) {
            // Outline removed: the Hybrid NAT64 upstream is Direct/ByeDPI through the gateway (ciadpi on 10871), not the smart dialer
            "nat64" -> Spec(Spec.Kind.Rah, "hybrid-up-nat64", "", 10870, helperPort = 10870, engineArgs = "-direct-strategy auto")
            "psiphon" -> if (hasPsiphon) Spec(Spec.Kind.Aether, "hybrid-up-psiphon", "--psiphon-only", 10872, region = o.region("hybrid.directRegion")) else null
            else -> null
        }
        return Spec(Spec.Kind.Hybrid, "hybrid", "", 10860, helperPort = 10860, warps = warps, upstream = up)
    }

    /**
     * چرا یک موتور WARP (aether) در مهلت وصل نشد، از لاگ خودش. aether با دروازهٔ بسته خارج نمی‌شود و هر ۳۰ ثانیه دوباره
     * امتحان می‌کند؛ بدون این، حالت MASQUE روی گوشی فقط «وصل نشد» می‌گفت.
     */
    fun warpDiag(log: List<String>): Pair<String, String>? {
        val t = log.joinToString("\n")
        fun has(vararg k: String) = k.any { t.contains(it) }
        return when {
            has("socks5 server listening") -> Err.WarpNoData to "تونل بالا آمد ولی درخواست آزمون (cdn-cgi/trace) از داخلش جواب نداد"
            has("tunnel startup timed out", "no longer responds", "handshake did not complete", "connect-ip status: 4", "connect-ip status: 5") ->
                Err.WarpTunnelBlocked to (log.lastOrNull { it.contains("[-]") }?.substringAfter("[-]")?.trim()?.take(120) ?: "")
            has("identity ready", "loaded existing") -> Err.WarpNoGateway to (log.lastOrNull { it.contains("scan mode=") }?.substringAfter("[*]")?.trim()?.take(120)
                ?: "scan-line=missing (identity only: fixed peer, quick-reconnect, or truncated log tail)")
            has("enrolling", "provisioning", "registering") -> Err.WarpRegister to (log.lastOrNull { it.contains("[-]") || it.contains("error", true) }?.trim()?.takeLast(120) ?: "")
            else -> null
        }
    }
}
