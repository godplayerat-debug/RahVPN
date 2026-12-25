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

## Sign-in to the free Firefox VPN (0.13.0-test4)

RahVPN's Mozilla-account sign-in (OAuth 2.0 authorization code + PKCE in the user's own browser with Firefox for Android's public
client and Mozilla's success-page redirect, token exchange at oauth.accounts.firefox.com, the VPN scope, the control-plane
User-Agent, and the Guardian `/api/v1/fpn` endpoints) is written from the protocol, following how these clients use it:

- firefox-vpn-proxy — https://github.com/tututu-patch/firefox-vpn-proxy (`vpnclient/auth_browser.go`: client id, redirect, scope,
  PKCE; its repository carries no licence, so only these protocol facts were taken, no code)

- FoxyVPN — https://github.com/vauth/foxyvpn (MIT License, Copyright (c) 2026 Vauth)
- firefox-vpn-client — https://github.com/UjuiUjuMandan/firefox-vpn-client (the project FoxyVPN was ported from; its repository
  carries no separate licence file)

No source code from them is copied into RahVPN. FoxyVPN's licence notice, as its terms ask:

> MIT License
>
> Copyright (c) 2026 Vauth
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
> (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
> publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
> subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
> MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
> ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
> THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

Test vector used by tools/fenixtortest: RFC 7636 appendix B (PKCE S256).
