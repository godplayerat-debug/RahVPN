package com.rahvpn.app

import java.util.Base64

/**
 * VPN Gate (owner 2027-01-01): public volunteer relays, https://www.vpngate.net/api/iphone/
 * CSV with base64 OpenVPN config. Volunteer relays may log — never for sensitive accounts.
 * Pure logic mirror of Windows VpnGatePlan.cs.
 */
object VpnGatePlan {
    const val API_URL = "https://www.vpngate.net/api/iphone/"
    const val WARNING = "سرورهای VPN Gate داوطلبانه‌اند و ممکن است ترافیک را ثبت کنند؛ برای حساب‌های حساس استفاده نکنید."
    const val COUNTRY_KEY = "vpngate.country"; const val PROTO_KEY = "vpngate.proto"; const val SORT_KEY = "vpngate.sort"
    val PROTOS = arrayOf(
        Opt("", "پروتکل: خودکار", "UDP و TCP هر دو؛ سریع‌ترین جواب‌دهنده می‌ماند"),
        Opt("udp", "فقط UDP", "معمولاً سریع‌تر؛ در بعضی شبکه‌ها بسته است"),
        Opt("tcp", "فقط TCP", "کندتر ولی از فیلتر سخت‌تر رد می‌شود"))
    val SORTS = arrayOf(
        Opt("speed", "مرتب‌سازی: سرعت", "سرورهای سریع‌تر اول امتحان می‌شوند"),
        Opt("ping", "مرتب‌سازی: پینگ", "کم‌پینگ‌ترین سرورها اول امتحان می‌شوند"),
        Opt("sessions", "مرتب‌سازی: خلوت‌تر", "سرورهای کم‌کاربرتر اول امتحان می‌شوند"))

    class Relay(val host: String, val ip: String, val country: String, val countryName: String,
                val score: Long, val ping: Long, val speed: Long, val sessions: Long,
                val ovpnText: String) {
        val proto: String get() = if (ovpnText.lowercase().contains("proto tcp")) "tcp" else "udp"
    }

    fun parse(csv: String?): List<Relay> {
        val list = ArrayList<Relay>()
        if (csv.isNullOrBlank()) return list
        for (raw in csv.split('\n')) {
            val line = raw.trim().trimEnd('\r')
            if (line.isEmpty() || line.startsWith("#") || line.startsWith("*")) continue
            val f = splitCsv(line)
            if (f.size < 15) continue
            val ovpn = try { String(Base64.getDecoder().decode(f.last().trim()), Charsets.UTF_8) }
                catch (_: Exception) { continue }
            if (!WgConfigPlan.looksOpenVpn(ovpn)) continue
            fun num(i: Int) = f[i].trim().toLongOrNull() ?: 0L
            val country = f[6].trim().uppercase()
            if (country.length != 2 || country == "IR") continue
            list.add(Relay(f[0].trim(), f[1].trim(), country, f[5].trim(),
                num(2), num(3), num(4), num(7), ovpn))
        }
        return list
    }

    private fun splitCsv(line: String): List<String> {
        val fields = ArrayList<String>(); val sb = StringBuilder(); var quoted = false
        for (ch in line) when {
            ch == '"' -> quoted = !quoted
            ch == ',' && !quoted -> { fields.add(sb.toString()); sb.clear() }
            else -> sb.append(ch)
        }
        fields.add(sb.toString()); return fields
    }

    /** Equal sampling: round-robin across countries, best of each country first. */
    fun picks(relays: List<Relay>, country: String?, proto: String?, sort: String?, cap: Int = 24): List<Relay> {
        var q = relays
        if (!country.isNullOrEmpty()) q = q.filter { it.country == country.uppercase() }
        if (!proto.isNullOrEmpty()) q = q.filter { it.proto == proto }
        val byCountry = q.groupBy { it.country }.values.map { g ->
            g.sortedByDescending { when (sort) { "ping" -> -it.ping; "sessions" -> -it.sessions; else -> it.speed } }
        }.sortedByDescending { it[0].speed }
        val picks = ArrayList<Relay>(); var round = 0
        while (picks.size < cap) {
            var added = false
            for (g in byCountry) if (round < g.size && picks.size < cap) { picks.add(g[round]); added = true }
            if (!added) break
            round++
        }
        return picks
    }

    fun relayLine(r: Relay): String =
        "${r.country} ${r.host} ${r.proto.uppercase()} سرعت ${r.speed / 1000000}Mbps پینگ ${r.ping}ms کاربر ${r.sessions}"
}
