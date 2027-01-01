using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>
/// VPN Gate (owner 2027-01-01): public volunteer relays from https://www.vpngate.net/api/iphone/
/// (CSV, OpenVPN config base64 in the last column). Volunteer relays may log traffic — never for
/// sensitive accounts. Pure logic: parse, equal country sampling, settings options. The OpenVPN
/// configs connect through the in-app OpenVPN engine (OvpnEngine) like Proton/Windscribe .ovpn.
/// </summary>
internal static class VpnGatePlan
{
	internal const string ApiUrl = "https://www.vpngate.net/api/iphone/";
	internal const string Warning = "سرورهای VPN Gate داوطلبانه‌اند و ممکن است ترافیک را ثبت کنند؛ برای حساب‌های حساس استفاده نکنید.";
	internal const string CountryKey = "vpngate.country", ProtoKey = "vpngate.proto", SortKey = "vpngate.sort";
	internal static readonly Opt[] Protos =
	{
		new("", "پروتکل: خودکار", "UDP و TCP هر دو؛ سریع‌ترین جواب‌دهنده می‌ماند", "UDP/TCP"),
		new("udp", "فقط UDP", "معمولاً سریع‌تر؛ در بعضی شبکه‌ها بسته است", "فقط UDP"),
		new("tcp", "فقط TCP", "کندتر ولی از فیلتر سخت‌تر رد می‌شود", "فقط TCP"),
	};
	internal static readonly Opt[] Sorts =
	{
		new("speed", "مرتب‌سازی: سرعت", "سرورهای سریع‌تر اول امتحان می‌شوند", "سرعت"),
		new("ping", "مرتب‌سازی: پینگ", "کم‌پینگ‌ترین سرورها اول امتحان می‌شوند", "پینگ"),
		new("sessions", "مرتب‌سازی: خلوت‌تر", "سرورهای کم‌کاربرتر اول امتحان می‌شوند", "خلوت‌تر"),
	};

	internal sealed class Relay
	{
		internal string Host, Ip, Country, CountryName, OvpnText;
		internal long Score, Ping, Speed, Sessions, Uptime, Users;
		internal string Proto => OvpnText != null && OvpnText.ToLowerInvariant().Contains("proto tcp") ? "tcp" : "udp";
	}

	/// <summary>Parse the iPhone API CSV: header line starts #HostName, then rows; last column is
	/// the base64 OpenVPN config (no commas inside base64, but earlier fields may be quoted).</summary>
	internal static List<Relay> Parse(string csv)
	{
		var list = new List<Relay>();
		if (string.IsNullOrWhiteSpace(csv)) return list;
		foreach (var raw in csv.Split('\n'))
		{
			string line = raw.Trim().TrimEnd('\r');
			if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("*")) continue;
			var f = SplitCsv(line);
			if (f.Count < 15) continue;
			string ovpn;
			try { ovpn = Encoding.UTF8.GetString(Convert.FromBase64String(f[f.Count - 1].Trim())); }
			catch { continue; }
			if (!WgConfig.LooksOpenVpn(ovpn)) continue;
			long Num(int i) => long.TryParse(f[i].Trim(), out long v) ? v : 0;
			var r = new Relay
			{
				Host = f[0].Trim(), Ip = f[1].Trim(), Score = Num(2), Ping = Num(3), Speed = Num(4),
				CountryName = f[5].Trim(), Country = f[6].Trim().ToUpperInvariant(),
				Sessions = Num(7), Uptime = Num(8), Users = Num(9), OvpnText = ovpn,
			};
			if (r.Country.Length != 2 || r.Country == "IR") continue; // non-Iran exit only
			list.Add(r);
		}
		return list;
	}

	static List<string> SplitCsv(string line)
	{
		var fields = new List<string>(); var sb = new StringBuilder(); bool quoted = false;
		foreach (char ch in line)
		{
			if (ch == '"') quoted = !quoted;
			else if (ch == ',' && !quoted) { fields.Add(sb.ToString()); sb.Clear(); }
			else sb.Append(ch);
		}
		fields.Add(sb.ToString());
		return fields;
	}

	/// <summary>Equal sampling: round-robin across countries (best of each country first), filtered
	/// by country/proto, ordered inside each country by the chosen sort. Cap = max relays tried.</summary>
	internal static List<Relay> Picks(List<Relay> relays, string country, string proto, string sort, int cap = 24)
	{
		IEnumerable<Relay> q = relays ?? new List<Relay>();
		if (!string.IsNullOrEmpty(country)) q = q.Where(r => r.Country == country.ToUpperInvariant());
		if (!string.IsNullOrEmpty(proto)) q = q.Where(r => r.Proto == proto);
		var byCountry = q.GroupBy(r => r.Country)
			.Select(g => g.OrderByDescending(r => sort == "ping" ? -r.Ping : sort == "sessions" ? -r.Sessions : r.Speed).ToList())
			.OrderByDescending(g => g[0].Speed).ToList();
		var picks = new List<Relay>();
		for (int round = 0; picks.Count < cap; round++)
		{
			bool added = false;
			foreach (var g in byCountry)
			{
				if (round < g.Count && picks.Count < cap) { picks.Add(g[round]); added = true; }
			}
			if (!added) break;
		}
		return picks;
	}

	internal static string RelayLine(Relay r) =>
		r.Country + " " + r.Host + " " + r.Proto.ToUpperInvariant() + " سرعت " +
		(r.Speed / 1000000) + "Mbps پینگ " + r.Ping + "ms کاربر " + r.Sessions;
}
