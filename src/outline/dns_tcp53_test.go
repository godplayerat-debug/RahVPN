package main

// 0.11.6 fix: DNS over TCP 53 when every DoH endpoint is blocked (field test 2026-12-18: Direct E110 and Hybrid E118,
// both "dns www.youtube.com: … context deadline exceeded"; TCP 53 to 8.8.8.8/1.1.1.1/9.9.9.9 answered with the real
// addresses). Each test fails without the tcpDNSServers part of newDoHResolver / newDoHResolverMulti.

import (
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"golang.getoutline.org/sdk/transport"
	"golang.org/x/net/dns/dnsmessage"
)

// tcpDNSServer answers every A question over DNS-over-TCP with ip; it counts the queries it saw.
func tcpDNSServer(t *testing.T, ip [4]byte) (string, *atomic.Int64) {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { ln.Close() })
	n := &atomic.Int64{}
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				for {
					var l [2]byte
					if _, err := io.ReadFull(c, l[:]); err != nil {
						return
					}
					buf := make([]byte, binary.BigEndian.Uint16(l[:]))
					if _, err := io.ReadFull(c, buf); err != nil {
						return
					}
					var q dnsmessage.Message
					if err := q.Unpack(buf); err != nil || len(q.Questions) == 0 {
						return
					}
					n.Add(1)
					a := dnsmessage.Message{Header: dnsmessage.Header{ID: q.ID, Response: true, RecursionAvailable: true}, Questions: q.Questions,
						Answers: []dnsmessage.Resource{{Header: dnsmessage.ResourceHeader{Name: q.Questions[0].Name, Type: dnsmessage.TypeA, Class: dnsmessage.ClassINET, TTL: 120},
							Body: &dnsmessage.AResource{A: ip}}}}
					out, _ := a.Pack()
					binary.BigEndian.PutUint16(l[:], uint16(len(out)))
					c.Write(append(l[:], out...))
				}
			}(c)
		}
	}()
	return ln.Addr().String(), n
}

// blockedDoHLine: every :443 connection hangs like a DoH handshake cut by the filter (until the caller gives up), every
// :53 connection reaches the local DNS-over-TCP server. dialed443/dialed53 count what the resolver tried.
type blockedDoHLine struct {
	dns53               string
	dialed443, dialed53 atomic.Int64
}

func (b *blockedDoHLine) DialStream(ctx context.Context, raddr string) (transport.StreamConn, error) {
	_, port, _ := net.SplitHostPort(raddr)
	switch port {
	case "53":
		b.dialed53.Add(1)
		c, err := (&net.Dialer{}).DialContext(ctx, "tcp", b.dns53)
		if err != nil {
			return nil, err
		}
		return c.(*net.TCPConn), nil
	case "443":
		b.dialed443.Add(1)
		<-ctx.Done()
		return nil, ctx.Err()
	}
	return nil, errors.New("unexpected port " + port)
}

func TestDNSFallbackTCP53WhenDoHBlocked(t *testing.T) {
	addr, n := tcpDNSServer(t, [4]byte{142, 251, 151, 4})
	line := &blockedDoHLine{dns53: addr}
	hc := newHostCache(newDoHResolver(line))
	start := time.Now()
	ips, err := hc.lookup4(context.Background(), "www.youtube.com")
	if err != nil {
		t.Fatalf("Direct: DoH blocked, DNS over TCP 53 works → the name must resolve, got %v (DoH dials %d, TCP 53 dials %d)", err, line.dialed443.Load(), line.dialed53.Load())
	}
	if len(ips) != 1 || ips[0].String() != "142.251.151.4" || n.Load() == 0 {
		t.Fatalf("answer %v (TCP 53 queries %d)", ips, n.Load())
	}
	if line.dialed443.Load() == 0 {
		t.Fatalf("DoH must still be tried first")
	}
	if d := time.Since(start); d > 3*time.Second {
		t.Fatalf("fallback took %v, want < 3 s (the 8 s lookup budget made Direct give up after 2 test rounds)", d)
	}
}

func TestDNSFallbackTCP53HybridMulti(t *testing.T) {
	addr, _ := tcpDNSServer(t, [4]byte{151, 101, 0, 81})
	direct, warp := &blockedDoHLine{dns53: addr}, &blockedDoHLine{dns53: "127.0.0.1:1"} // WARP side down too
	hc := newHostCache(newDoHResolverMulti(direct, warp))
	ips, err := hc.lookup4(context.Background(), "www.bbc.com")
	if err != nil || len(ips) != 1 || ips[0].String() != "151.101.0.81" {
		t.Fatalf("Hybrid: DoH blocked on both routes, DNS over TCP 53 on the direct route works → must resolve, got %v %v", ips, err)
	}
}

func TestDNSFallbackTCP53PoisonedAnswerRejected(t *testing.T) {
	addr, n := tcpDNSServer(t, [4]byte{10, 10, 34, 35}) // the ISP's injected block-page address
	line := &blockedDoHLine{dns53: addr}
	hc := newHostCache(newDoHResolver(line))
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	ips, err := hc.lookup4(ctx, "www.youtube.com")
	if err == nil {
		t.Fatalf("hijacked TCP 53 answer 10.10.34.35 accepted: %v", ips)
	}
	if n.Load() == 0 || !strings.Contains(err.Error(), "dns www.youtube.com") {
		t.Fatalf("TCP 53 not asked (%d) or wrong error: %v", n.Load(), err)
	}
}
