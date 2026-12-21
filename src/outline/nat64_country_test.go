package main

// 0.12.0-nat64gw: «دروازهٔ NAT64» — the app passes -nat64-country; the engine puts that country's working gateways first, falls back to
// Auto (the fastest other gateway) when none answers, and says so (RAH_NAT64_COUNTRY_DOWN, a plain switch line, stats n64fb=1).
// Named «Hybrid…» so the unit-go job (-run 'Hybrid|Google|DNSFallback') and tools/hybridmutants.ps1 run them (Hybrid's NAT64 upstream
// is this same rah-outline path).

import (
	"net/netip"
	"os"
	"strings"
	"testing"
	"time"
)

func n64gws(names ...string) []gateway {
	var l []gateway
	for i, n := range names {
		l = append(l, gateway{Name: n, Prefix: netip.MustParseAddr("64:ff9b::"), RTT: time.Duration(i+1) * time.Millisecond})
	}
	return l
}

func gwNames(l []gateway) string {
	var s []string
	for _, g := range l {
		s = append(s, g.Name)
	}
	return strings.Join(s, ",")
}

func TestHybridNat64GatewayCountry(t *testing.T) {
	for in, want := range map[string]string{"level66-de": "de", "trex-fi": "fi", "nat64net-uk2": "uk", "ztvi-us": "us", "de2": "de", "fi": "fi", "NAT64NET-DE": "de"} {
		if got := gwCountry(in); got != want {
			t.Fatalf("gwCountry(%q) = %q, want %q", in, got, want)
		}
	}
	// probed fastest first: Finland answers fastest from Iran
	ok := n64gws("trex-fi", "nat64net-fi", "level66-de", "nat64net-uk2", "nat64net-de")
	// Auto: unchanged order (fastest first)
	if got, h := preferCountry(ok, ""); gwNames(got) != gwNames(ok) || !h {
		t.Fatalf("auto: %s honoured=%v", gwNames(got), h)
	}
	// Germany chosen: its gateways first (fastest first among them), the rest after as the Auto fallback
	got, h := preferCountry(ok, "de")
	if gwNames(got) != "level66-de,nat64net-de,trex-fi,nat64net-fi,nat64net-uk2" || !h {
		t.Fatalf("de: %s honoured=%v", gwNames(got), h)
	}
	// UK: «nat64net-uk2» is UK too
	if got, h := preferCountry(ok, "uk"); gwNames(got)[:12] != "nat64net-uk2" || !h {
		t.Fatalf("uk: %s honoured=%v", gwNames(got), h)
	}
	// US chosen but no US gateway answered: Auto (fastest), not honoured (the engine logs it)
	if got, h := preferCountry(ok, "us"); gwNames(got) != gwNames(ok) || h {
		t.Fatalf("us down: %s honoured=%v", gwNames(got), h)
	}
}

func TestHybridNat64GatewayFallbackIsSaid(t *testing.T) {
	d := &nat64Dialer{gws: n64gws("level66-de", "trex-fi"), country: "de"}
	if d.fellBack() || nat64Stats(d) != " n64c=de n64fb=0" {
		t.Fatalf("on de: fellBack=%v stats=%q", d.fellBack(), nat64Stats(d))
	}
	if n := d.switchNote(d.gws[0]); strings.Contains(n, "fallback") {
		t.Fatalf("switch within the country called a fallback: %s", n)
	}
	d.cur.Store(1) // de failed at dial time → trex-fi
	if !d.fellBack() || nat64Stats(d) != " n64c=de n64fb=1" {
		t.Fatalf("on fi: fellBack=%v stats=%q", d.fellBack(), nat64Stats(d))
	}
	if n := d.switchNote(d.gws[1]); !strings.Contains(n, "trex-fi") || !strings.Contains(n, "chosen country de failed, Auto fallback") {
		t.Fatalf("switch away from the chosen country not said plainly: %s", n)
	}
	auto := &nat64Dialer{gws: n64gws("trex-fi", "level66-de")}
	auto.cur.Store(1)
	if auto.fellBack() || strings.Contains(auto.switchNote(auto.gws[1]), "fallback") {
		t.Fatal("Auto (no country) reported as a fallback")
	}
	// the state line carries it only when a country was chosen
	st := &state{}
	st.mode.Store("nat64")
	st.n64 = func() string { return nat64Stats(d) }
	if l := st.line(); !strings.Contains(l, " n64c=de n64fb=1") {
		t.Fatalf("stats line: %q", l)
	}
}

func TestHybridNat64GatewayWiring(t *testing.T) {
	b, err := os.ReadFile("main.go")
	if err != nil {
		t.Fatal(err)
	}
	m := strings.ReplaceAll(string(b), "\r\n", "\n")
	for _, w := range []string{
		`nat64Country := flag.String("nat64-country", "",`,
		"ok, honoured := preferCountry(ok, country)",
		`logf("RAH_NAT64_COUNTRY_DOWN no %s gateway answered; Auto fallback (fastest other gateway): %s", country, ok[0].Name)`,
		"nat = &nat64Dialer{gws: ok, country: country}",
		"st.n64 = func() string { return nat64Stats(nat) }",
		"		ex += s.n64()",
	} {
		if !strings.Contains(m, w) {
			t.Fatalf("main.go: missing %q", w)
		}
	}
	for _, f := range []string{"nat64.go", "direct.go"} {
		b, err := os.ReadFile(f)
		if err != nil {
			t.Fatal(err)
		}
		if strings.Contains(string(b), `logf("nat64: switched to gateway %s"`) {
			t.Fatalf("%s: gateway switch logged without saying it left the chosen country", f)
		}
	}
}
