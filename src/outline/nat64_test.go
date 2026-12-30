package main

import (
	"context"
	"net/netip"
	"testing"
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
