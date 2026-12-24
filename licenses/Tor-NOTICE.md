# Tor (engines/tor)

`tor.exe`, `pluggable_transports/lyrebird.exe`, `pluggable_transports/pt_config.json`, `data/geoip`, `data/geoip6` are copied unmodified
from the Tor Expert Bundle 16.0.4 for Windows x86_64 (tor 0.4.9.18):
https://dist.torproject.org/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz
sha256 a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9 (as listed in sha256sums-signed-build.txt).

Licences: `docs/tor.txt` (tor, BSD-3-Clause), `docs/lyrebird.txt`, `docs/libevent.txt`, `docs/openssl.txt`, `docs/zlib.txt`, `docs/conjure.txt`.
The built-in bridges RahVPN offers (Snowflake / obfs4 / meek) are the ones in that bundle's `pt_config.json`.
"Tor" is a trademark of The Tor Project, Inc.; RahVPN is not affiliated with The Tor Project.

# «VPN فایرفاکس»

The Firefox VPN (IP Protection) client logic follows Mozilla's Firefox source (toolkit/components/ipprotection, MPL-2.0):
Guardian endpoints, status codes and the Remote Settings server list. No Mozilla code is copied into RahVPN. The service, its
servers (Fastly) and the Mozilla account are Mozilla's, under Mozilla's terms. RahVPN is not affiliated with Mozilla.
