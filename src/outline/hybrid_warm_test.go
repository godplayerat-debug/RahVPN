// 0.11.2: hybrid warm-up — the WARP warm check needs no DNS, and the engine becomes ready with whatever works at the warm
// deadline instead of waiting (Iran log 0.11.1: «WARP inside Psiphon», country GB, stuck at «گرم کردن مسیرها» until cancel).
package main

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"strconv"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"golang.org/x/net/dns/dnsmessage"
)

// recSocks is a SOCKS5 server that records every CONNECT destination, answers success and closes (TLS then fails).
type recSocks struct {
	ln   net.Listener
	mu   sync.Mutex
	dsts []string
}

func newRecSocks(t *testing.T) *recSocks {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	r := &recSocks{ln: ln}
	t.Cleanup(func() { ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				b := make([]byte, 262)
				if _, err := io.ReadFull(c, b[:3]); err != nil {
					return
				}
				c.Write([]byte{5, 0})
				if _, err := io.ReadFull(c, b[:4]); err != nil || b[3] != 1 {
					return
				}
				if _, err := io.ReadFull(c, b[:6]); err != nil {
					return
				}
				dst := net.JoinHostPort(net.IP(b[:4]).String(), strconv.Itoa(int(b[4])<<8|int(b[5])))
				r.mu.Lock()
				r.dsts = append(r.dsts, dst)
				r.mu.Unlock()
				c.Write([]byte{5, 0, 0, 1, 0, 0, 0, 0, 0, 0})
			}(c)
		}
	}()
	return r
}

func (r *recSocks) got() []string {
	r.mu.Lock()
	defer r.mu.Unlock()
	return append([]string(nil), r.dsts...)
}

type failResolver struct{}

func (failResolver) Query(ctx context.Context, q dnsmessage.Question) (*dnsmessage.Message, error) {
	return nil, errors.New("DoH unreachable (Direct blocked, WARP not up yet)")
}

// the WARP warm check reaches Cloudflare through the WARP upstream even when no DoH resolver answers
func TestHybridWarpWarmWithoutDNS(t *testing.T) {
	up := newRecSocks(t)
	hc := newHostCache(failResolver{})
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	_ = testTLS(ctx, warpCheckDialer(up.ln.Addr().String(), hc), warpCheckHost, 3*time.Second) // fake closes: TLS fails, fine
	got := up.got()
	if len(got) == 0 {
		t.Fatal("the WARP warm check never reached the WARP upstream without DNS (it waits for a DoH answer that cannot come)")
	}
	if got[0] != "104.16.123.96:443" {
		t.Fatalf("first dial %s, want Cloudflare's fixed address 104.16.123.96:443", got[0])
	}
}

func upSet(m map[routeKind]bool) func(routeKind) bool {
	var mu sync.Mutex
	return func(k routeKind) bool { mu.Lock(); defer mu.Unlock(); return m[k] }
}

// only the Google route works (WARP still warming, Direct blocked): ready at the warm deadline, not stuck until timeout
func TestHybridReadyAtWarmDeadline(t *testing.T) {
	gd := make(chan struct{})
	close(gd)
	start := time.Now()
	ok := waitHybridReady(context.Background(), nil, upSet(map[routeKind]bool{routeGoogle: true}), make(chan routeKind), gd, 5*time.Second, 200*time.Millisecond, 20*time.Second)
	if !ok {
		t.Fatal("not ready although the Google route works")
	}
	if d := time.Since(start); d > 2*time.Second {
		t.Fatalf("ready only after %v; the warm deadline (200ms) must make it ready with whatever works", d)
	}
}

// WARP up but the second route never comes: ready at the warm deadline even if the Google scan is still running
func TestHybridReadyAtWarmDeadlineGoogleScanRunning(t *testing.T) {
	upCh := make(chan routeKind, 1)
	upCh <- routeWarp
	start := time.Now()
	ok := waitHybridReady(context.Background(), nil, upSet(map[routeKind]bool{routeWarp: true}), upCh, make(chan struct{}), 5*time.Second, 200*time.Millisecond, 20*time.Second)
	if !ok || time.Since(start) > 2*time.Second {
		t.Fatalf("ok=%v after %v; want ready at the warm deadline", ok, time.Since(start))
	}
}

// nothing works at all: the engine gives up at the timeout (no endless warm-up)
func TestHybridWarmGivesUpWhenNothingWorks(t *testing.T) {
	res := make(chan bool, 1)
	go func() {
		res <- waitHybridReady(context.Background(), nil, upSet(map[routeKind]bool{}), make(chan routeKind), make(chan struct{}), 400*time.Millisecond, 100*time.Millisecond, time.Second)
	}()
	select {
	case ok := <-res:
		if ok {
			t.Fatal("ready although no route works")
		}
	case <-time.After(3 * time.Second):
		t.Fatal("warm-up did not end at the timeout (hangs forever)")
	}
}

// normal case: both routes up and the Google scan done → ready at once
func TestHybridReadyWhenAllWarm(t *testing.T) {
	gd := make(chan struct{})
	close(gd)
	upCh := make(chan routeKind, 2)
	upCh <- routeDirect
	upCh <- routeWarp
	start := time.Now()
	ok := waitHybridReady(context.Background(), nil, upSet(map[routeKind]bool{routeDirect: true, routeWarp: true, routeGoogle: true}), upCh, gd, 5*time.Second, 3*time.Second, 20*time.Second)
	if !ok || time.Since(start) > time.Second {
		t.Fatalf("ok=%v after %v", ok, time.Since(start))
	}
}

// cancel (app disconnect / user cancel) ends the wait at once
func TestHybridWarmCancelled(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	go func() { time.Sleep(100 * time.Millisecond); cancel() }()
	start := time.Now()
	if waitHybridReady(ctx, nil, upSet(map[routeKind]bool{}), make(chan routeKind), make(chan struct{}), 10*time.Second, 5*time.Second, time.Second) {
		t.Fatal("ready after cancel")
	}
	if time.Since(start) > 2*time.Second {
		t.Fatal("cancel did not end the warm-up")
	}
}

// at most probeMax services are measured at once (each measurement = 2 routes × 3 rounds of connections)
func TestHybridProbeConcurrencyCapped(t *testing.T) {
	var cur, peak atomic.Int64
	release := make(chan struct{})
	slow := func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
		v := cur.Add(1)
		defer cur.Add(-1)
		for {
			p := peak.Load()
			if v <= p || peak.CompareAndSwap(p, v) {
				break
			}
		}
		select {
		case <-release:
		case <-ctx.Done():
		}
		return nil, errors.New("down")
	}
	h := newHybrid(map[routeKind]routeDialer{routeDirect: slow, routeWarp: slow}, nil)
	h.log = func(string, ...any) {}
	h.probeMax = 1
	defer h.close()
	ip := netip.MustParseAddr("203.0.113.7")
	for i := 0; i < 5; i++ {
		h.probeService(fmt.Sprintf("svc%d.example", i), fmt.Sprintf("svc%d.example", i), ip, "443", []byte("GET / HTTP/1.1\r\n\r\n"))
	}
	time.Sleep(300 * time.Millisecond)
	if p := peak.Load(); p > 2 {
		t.Fatalf("%d probe connections at once for 5 new services; the cap (1 measurement = 2 routes) is not applied", p)
	}
	close(release)
}
