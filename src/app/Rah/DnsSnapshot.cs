using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// Field cleanup (owner 2027-01-01): other VPNs left manual Wi-Fi DNS (10.64.240.99), a stuck
/// 127.0.0.1 proxy and stale Wintun behind. RahVPN snapshots every physical interface's DNS
/// (DHCP vs manual + servers) before the TUN rises and restores exactly that on every
/// disconnect path (Done, forced, crash via the snapshot file at startup) — only interfaces
/// it recorded, never anyone else's settings. Pure parse/script logic; NetFix runs it.
/// </summary>
internal static class DnsSnapshot
{
	internal sealed class Entry
	{
		internal string Alias; internal bool Dhcp; internal string[] Servers = new string[0];
	}

	/// <summary>PowerShell one-liner printing alias|dhcp|server,server per physical interface.</summary>
	internal const string SnapshotPs =
		"Get-NetIPInterface -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceAlias -notlike 'RahVPN*' -and $_.InterfaceAlias -ne 'Loopback Pseudo-Interface 1' } | ForEach-Object { $d = Get-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue; \"$($_.InterfaceAlias)|$($_.Dhcp)|$($d.ServerAddresses -join ',')\" }";

	internal static List<Entry> Parse(string text)
	{
		var list = new List<Entry>();
		foreach (var raw in (text ?? "").Split('\n'))
		{
			var f = raw.Trim().TrimEnd('\r').Split('|');
			if (f.Length < 3 || f[0].Trim().Length == 0) continue;
			if (f[0].Trim().StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase)) continue;
			list.Add(new Entry
			{
				Alias = f[0].Trim(),
				Dhcp = string.Equals(f[1].Trim(), "Enabled", StringComparison.OrdinalIgnoreCase),
				Servers = f[2].Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray(),
			});
		}
		return list;
	}

	internal static string Serialize(List<Entry> entries) =>
		string.Join("\n", entries.Select(e => e.Alias + "|" + (e.Dhcp ? "Enabled" : "Disabled") + "|" + string.Join(",", e.Servers)));

	static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

	/// <summary>Restore script: DHCP interfaces back to automatic, manual ones to their exact servers.</summary>
	internal static string RestorePs(List<Entry> entries)
	{
		var parts = new List<string>();
		foreach (var e in entries)
		{
			if (e.Dhcp || e.Servers.Length == 0)
				parts.Add("Set-DnsClientServerAddress -InterfaceAlias " + Q(e.Alias) + " -ResetServerAddresses -ErrorAction SilentlyContinue");
			else
				parts.Add("Set-DnsClientServerAddress -InterfaceAlias " + Q(e.Alias) + " -ServerAddresses @(" +
					string.Join(",", e.Servers.Select(Q)) + ") -ErrorAction SilentlyContinue");
		}
		return string.Join("; ", parts);
	}

	/// <summary>Uplink DNS in CGNAT space (100.64.0.0/10, e.g. a dead VPN's 10.64.x claim) is not a
	/// real resolver: reject it and say so, instead of silently using it.</summary>
	internal static bool IsCgnat(string ip)
	{
		var f = (ip ?? "").Split('.');
		return f.Length == 4 && int.TryParse(f[0], out int a) && int.TryParse(f[1], out int b)
			&& a == 100 && b >= 64 && b <= 127;
	}
	internal static List<string> UsableUplinkDns(List<string> dns, Action<string> log = null)
	{
		var ok = new List<string>();
		foreach (var d in dns ?? new List<string>())
		{
			if (IsCgnat(d)) log?.Invoke("DNS بالادست " + d + " در فضای CGNAT است (احتمالاً جاماندهٔ VPN دیگر)؛ استفاده نمی‌شود");
			else ok.Add(d);
		}
		return ok;
	}
}

/// <summary>System proxy snapshot/restore + stale-proxy detection (field: stuck 127.0.0.1:20809
/// from another VPN broke everything). RahVPN never sets a system proxy; it snapshots the
/// user's WinINET proxy before connect and restores it exactly, and only clears a dead
/// localhost proxy during explicit repair — never another app's live proxy.</summary>
internal static class ProxySnapshot
{
	internal sealed class State
	{
		internal bool Enabled; internal string Server = "", Pac = "";
	}
	internal static string Serialize(State s) =>
		"proxy|" + (s.Enabled ? "1" : "0") + "|" + (s.Server ?? "") + "|" + (s.Pac ?? "");
	internal static State Parse(string line)
	{
		var f = (line ?? "").Trim().Split('|');
		if (f.Length < 4 || f[0] != "proxy") return null;
		return new State { Enabled = f[1] == "1", Server = f[2], Pac = f[3] };
	}
	/// <summary>host:port of a proxy server string ("127.0.0.1:20809", "socks=127.0.0.1:1080"), else null.</summary>
	internal static (string Host, int Port)? Endpoint(string server)
	{
		string s = (server ?? "").Trim();
		int eq = s.LastIndexOf('='); if (eq >= 0) s = s.Substring(eq + 1);
		int colon = s.LastIndexOf(':');
		if (colon <= 0 || !int.TryParse(s.Substring(colon + 1), out int port) || port < 1 || port > 65535) return null;
		return (s.Substring(0, colon).Trim(), port);
	}
	internal static bool IsLocalhost(string host) =>
		string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
		|| host == "::1";
	/// <summary>Stale = enabled localhost proxy whose port nobody listens on anymore.</summary>
	internal static bool IsStale(State s, Func<int, bool> portListening)
	{
		if (s == null || !s.Enabled) return false;
		var ep = Endpoint(s.Server);
		return ep != null && IsLocalhost(ep.Value.Host) && !portListening(ep.Value.Port);
	}
}
