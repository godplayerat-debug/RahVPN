using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>
/// In-app OpenVPN engine (owner 2027-01-01): sing-box ≥1.14 ships a native openvpn-client
/// endpoint, so Proton/Windscribe/VPN Gate .ovpn configs connect inside RahVPN (SOCKS inbound
/// → openvpn-client endpoint) with no extra binary, no admin driver and the same fail-closed
/// trace proof as every other method. Pure: .ovpn text → sing-box JSON. Secrets (client key,
/// auth-user-pass) go only into the engine config file, never a log (Redact covers it).
/// </summary>
internal static class OvpnPlan
{
	internal sealed class Ovpn
	{
		internal string Host, Proto = "udp", Ca, Cert, Key, TlsAuth, TlsCrypt, TlsCryptV2, User, Pass;
		internal string Cipher, Auth, VerifyName, DataCiphers;
		internal int Port = 1194, KeyDirection = -1;
		internal bool Ok => !string.IsNullOrEmpty(Host) && !string.IsNullOrEmpty(Ca);
	}

	internal static Ovpn Parse(string text)
	{
		if (!WgConfig.LooksOpenVpn(text)) return null;
		var o = new Ovpn();
		string block = null; var sb = new StringBuilder();
		foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
		{
			string line = raw.Trim();
			if (block != null)
			{
				if (line == "</" + block + ">")
				{
					string v = sb.ToString().Trim();
					switch (block)
					{
						case "ca": o.Ca = v; break;
						case "cert": o.Cert = v; break;
						case "key": o.Key = v; break;
						case "tls-auth": o.TlsAuth = v; break;
						case "tls-crypt": o.TlsCrypt = v; break;
						case "tls-crypt-v2": o.TlsCryptV2 = v; break;
						case "auth-user-pass":
							var parts = v.Split('\n'); o.User = parts[0].Trim();
							o.Pass = parts.Length > 1 ? parts[1].Trim() : ""; break;
					}
					block = null; sb.Clear();
				}
				else sb.Append(line).Append('\n');
				continue;
			}
			if (line.StartsWith("<") && line.EndsWith(">") && !line.StartsWith("</"))
			{ block = line.Substring(1, line.Length - 2).ToLowerInvariant(); continue; }
			var f = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
			if (f.Length == 0) continue;
			switch (f[0].ToLowerInvariant())
			{
				case "remote":
					if (f.Length >= 2 && o.Host == null) o.Host = f[1];
					if (f.Length >= 3 && int.TryParse(f[2], out int rp) && rp >= 1 && rp <= 65535) o.Port = rp;
					if (f.Length >= 4) o.Proto = f[3].ToLowerInvariant().StartsWith("tcp") ? "tcp" : "udp";
					break;
				case "proto": if (f.Length >= 2) o.Proto = f[1].ToLowerInvariant().StartsWith("tcp") ? "tcp" : "udp"; break;
				case "cipher": if (f.Length >= 2) o.Cipher = f[1]; break;
				case "data-ciphers": if (f.Length >= 2) o.DataCiphers = f[1]; break;
				case "auth": if (f.Length >= 2) o.Auth = f[1]; break;
				case "key-direction": if (f.Length >= 2 && int.TryParse(f[1], out int kd)) o.KeyDirection = kd; break;
				case "verify-x509-name": if (f.Length >= 2) o.VerifyName = f[1]; break;
			}
		}
		return o.Ok ? o : null;
	}

	static string J(string s) => WgConfig.J(s ?? "");
	static string Lines(string pem) => "[" + string.Join(",", (pem ?? "").Split('\n').Select(l => J(l.TrimEnd('\r')))) + "]";

	/// <summary>sing-box config: SOCKS inbound on socksPort → openvpn-client endpoint (final route).</summary>
	internal static string SingBoxConfig(Ovpn o, int socksPort)
	{
		if (o == null || !o.Ok || socksPort < 1 || socksPort > 65535) return null;
		var ep = new StringBuilder();
		ep.Append("{\"type\":\"openvpn-client\",\"tag\":\"ovpn\",\"mode\":\"tls\"");
		ep.Append(",\"server\":").Append(J(o.Host)).Append(",\"server_port\":").Append(o.Port);
		ep.Append(",\"network\":").Append(J(o.Proto));
		if (!string.IsNullOrEmpty(o.User))
			ep.Append(",\"username\":").Append(J(o.User)).Append(",\"password\":").Append(J(o.Pass));
		ep.Append(",\"tls\":{\"certificate\":").Append(Lines(o.Ca));
		if (!string.IsNullOrEmpty(o.Cert) && !string.IsNullOrEmpty(o.Key))
			ep.Append(",\"client_certificate\":").Append(Lines(o.Cert)).Append(",\"client_key\":").Append(Lines(o.Key));
		if (!string.IsNullOrEmpty(o.VerifyName))
			ep.Append(",\"server_name\":").Append(J(o.VerifyName)).Append(",\"server_name_type\":\"name\"");
		string wrapType = o.TlsCryptV2 != null ? "tls_crypt_v2" : o.TlsCrypt != null ? "tls_crypt" : o.TlsAuth != null ? "tls_auth" : null;
		string wrapKey = o.TlsCryptV2 ?? o.TlsCrypt ?? o.TlsAuth;
		if (wrapType != null)
		{
			ep.Append(",\"control_wrap\":{\"type\":").Append(J(wrapType)).Append(",\"key\":").Append(Lines(wrapKey));
			if (wrapType == "tls_auth" && o.KeyDirection >= 0)
				ep.Append(",\"direction\":").Append(J(o.KeyDirection == 0 ? "server" : "client"));
			ep.Append('}');
		}
		ep.Append('}'); // tls
		var ciphers = new List<string>();
		if (!string.IsNullOrEmpty(o.DataCiphers)) ciphers.AddRange(o.DataCiphers.Split(':'));
		if (!string.IsNullOrEmpty(o.Cipher) && !ciphers.Contains(o.Cipher)) ciphers.Add(o.Cipher);
		if (ciphers.Count > 0)
			ep.Append(",\"data_ciphers\":[").Append(string.Join(",", ciphers.Select(J))).Append(']');
		if (!string.IsNullOrEmpty(o.Auth)) ep.Append(",\"auth\":").Append(J(o.Auth));
		ep.Append(",\"redirect_gateway\":true}");
		return "{\"log\":{\"level\":\"warn\"},\"dns\":{\"servers\":[{\"type\":\"udp\",\"tag\":\"dns-remote\",\"server\":\"1.1.1.1\",\"detour\":\"ovpn\"}],\"final\":\"dns-remote\"},"
			+ "\"inbounds\":[{\"type\":\"socks\",\"tag\":\"socks-in\",\"listen\":\"127.0.0.1\",\"listen_port\":" + socksPort + "}],"
			+ "\"endpoints\":[" + ep + "],"
			+ "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\"}],"
			+ "\"route\":{\"final\":\"ovpn\",\"auto_detect_interface\":true}}";
	}
}
