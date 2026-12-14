package main

import (
	"context"
	"net/netip"
	"os"
	"sync/atomic"
	"testing"
	"time"

	"golang.getoutline.org/sdk/transport"
	"golang.getoutline.org/sdk/x/configurl"

	"github.com/godplayerat-debug/RahVPN/src/outline/third_party/smart"
)

func TestSynth(t *testing.T) {
	gws, err := parseGateways("de=2a01:4f8:c2c:123f:64::,uk=2a00:1098:2b::")
	if err != nil {
		t.Fatal(err)
	}
	if got := gws[0].synth(netip.MustParseAddr("162.159.192.1")).String(); got != "2a01:4f8:c2c:123f:64:0:a29f:c001" {
		t.Fatalf("synth = %s", got)
	}
	if got := gws[1].synth(netip.MustParseAddr("1.1.1.1")).String(); got != "2a00:1098:2b::101:101" {
		t.Fatalf("uk synth = %s", got)
	}
	if _, err := parseGateways("x=1.2.3.4"); err == nil {
		t.Fatal("IPv4 prefix accepted")
	}
}

func TestNativeIPv6Refused(t *testing.T) {
	d := &nat64Dialer{gws: []gateway{{Name: "t", Prefix: netip.MustParseAddr("64:ff9b::")}}}
	if _, err := d.DialStream(context.Background(), "[2606:4700::1]:443"); err != errNativeIPv6 {
		t.Fatalf("err = %v", err)
	}
	if _, err := d.DialStream(context.Background(), "10.0.0.1:443"); err == nil {
		t.Fatal("private IPv4 accepted")
	}
	if _, err := d.DialStream(context.Background(), "example.com:443"); err == nil {
		t.Fatal("host name accepted")
	}
}

func TestStrategiesParse(t *testing.T) {
	r := configurl.NewDefaultRegistry()
	for _, s := range []string{"tlsfrag:1", "split:1", "split:2,20*5", "split:200|disorder:1", "split:1|disorder:1", "split:3|disorder:1", "tlsfrag:3", "tlsfrag:1|split:2"} {
		if _, err := configurl.New[transport.StreamDialer](context.Background(), r, s); err != nil {
			t.Errorf("%s: %v", s, err)
		}
	}
	if string(dropSystemDNS(defaultStrategy)) == string(defaultStrategy) {
		t.Fatal("system entry not dropped")
	}
}

// countingDialer proves that every connection the smart dialer makes (DoH resolvers and destinations)
// goes through the custom base dialer, which is how NAT64 is composed with the Outline strategies.
type countingDialer struct {
	inner transport.StreamDialer
	n     atomic.Int32
}

func (c *countingDialer) DialStream(ctx context.Context, a string) (transport.StreamConn, error) {
	c.n.Add(1)
	return c.inner.DialStream(ctx, a)
}

// RAH_NET_TEST=1: the NAT64 dialer with the IPv4-mapped prefix ::ffff:0:0/96 (a dual-stack tcp6 socket
// reaches IPv4 through it, standing in for a real NAT64 gateway) under the real smart finder. Needs internet.
func TestComposeNet(t *testing.T) {
	if os.Getenv("RAH_NET_TEST") == "" {
		t.Skip("RAH_NET_TEST not set")
	}
	base := &countingDialer{inner: &nat64Dialer{gws: []gateway{{Name: "mapped", Prefix: netip.MustParseAddr("::ffff:0:0")}}, network: "tcp"}}
	r := configurl.NewDefaultRegistry()
	configurl.RegisterBase(r, func(context.Context, configurl.Registry, *configurl.Config) (transport.StreamDialer, error) {
		return base, nil
	})
	f, _ := smart.NewFinderConfig().SetConfigURLRegistry(r).New()
	ctx, cancel := context.WithTimeout(context.Background(), 60*time.Second)
	defer cancel()
	d, err := f.NewDialer(ctx, []string{"www.youtube.com"}, dropSystemDNS(defaultStrategy))
	if err != nil {
		t.Fatal(err)
	}
	before := base.n.Load()
	c, err := d.DialStream(ctx, "www.cloudflare.com:443")
	if err != nil {
		t.Fatal(err)
	}
	c.Close()
	if before == 0 || base.n.Load() <= before {
		t.Fatalf("base dialer not used: before=%d after=%d", before, base.n.Load())
	}
	t.Logf("base (NAT64) dialer calls: during search=%d, after one more dial=%d", before, base.n.Load())
}
