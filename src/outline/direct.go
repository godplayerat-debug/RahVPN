// RahVPN engine — "اتصال مستقیم" (Direct, serverless) mode built on ByeDPI (ciadpi, https://github.com/hufrea/byedpi,
// MIT, vendored in src/byedpi). rah-outline starts ciadpi as a child process and sits in front of it:
//
//	app / sing-box / Psiphon ──SOCKS5──▶ rah-outline (DoH DNS, NAT64 synthesis) ──SOCKS5 (IP literal)──▶ ciadpi (desync) ──▶ network
//
// rah-outline resolves every name over DNS-over-HTTPS (raced, several operators) so ciadpi never needs the poisoned
// system resolver (it runs with --no-domain), and with NAT64 it hands ciadpi the synthesized IPv6 address
// <gateway prefix>::a.b.c.d, so ciadpi's desync (TLS record split, TCP split, disorder, OOB…) is applied to the real
// IPv6 connection that leaves the device and the destination sees the gateway's foreign IPv4.
// The DNS-only strategy runs no ciadpi: only encrypted DNS (and NAT64 when active).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"bufio"
	"context"
	"crypto/tls"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"os"
	"os/exec"
	"runtime"
	"strconv"
	"strings"
	"time"

	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
)

// directStrategy is one ByeDPI desync preset (ciadpi arguments). The app shows the same ids with Persian labels.
type directStrategy struct {
	id   string
	args []string
}

// disorderArgs: on Linux/Android the TTL=1 segment is retransmitted alone (--disorder 1 is enough); on Windows the
// retransmission restarts from the lost position, so ByeDPI recommends split + disorder (README "--disorder").
func disorderArgs() []string {
	if runtime.GOOS == "windows" {
		return []string{"--split", "1+s", "--disorder", "3+s"}
	}
	return []string{"--disorder", "1"}
}

// directStrategies: ids are the app's option ids (settings), in the order the Auto mode tries them.
func directStrategies() []directStrategy {
	return []directStrategy{
		{"tlsrec", []string{"--tlsrec", "-1+se"}},                                                         // two TLS records, cut just before the last SNI byte
		{"split1", []string{"--split", "1+s"}},                                                            // TCP split right after the first SNI byte
		{"splitrec", []string{"--split", "1+s", "--tlsrec", "3+s"}},                                       // TCP split + TLS record split inside the SNI
		{"disorder", disorderArgs()},                                                                      // first part sent with TTL 1, arrives after the rest
		{"oob", []string{"--oob", "3+s"}},                                                                 // one out-of-band (URG) byte inside the SNI
		{"snisplit", []string{"--split", "0+sm"}},                                                         // TCP split in the middle of the SNI
		{"multisplit", []string{"--split", "1+s", "--split", "3+s", "--split", "5+s", "--split", "0+se"}}, // several splits across the SNI
	}
}

// ciadpiArgs builds the ciadpi command line for a strategy id ("auto", one of directStrategies, or "dns" = none).
// auto: every preset becomes an --auto group; ciadpi moves a destination to the next group when the connection is
// reset/times out or the TLS handshake breaks (torst,ssl_err), and remembers the working group per IP:port.
func ciadpiArgs(strategy, listen, cache string) ([]string, error) {
	host, port, err := net.SplitHostPort(listen)
	if err != nil {
		return nil, err
	}
	base := []string{"--ip", host, "--port", port, "--no-domain", "--no-udp"}
	if strategy == "auto" {
		// Blackhole (no TLS answer, no reset) never triggers torst/ssl_err, so the destination would hang in
		// group 0 forever. byedpi --tls-timeout <s:c>: timer starts at ClientHello; on_timeout fires torst when
		// ++to_count >= c, i.e. c=1 advances to the next auto group after one bounded 5s wait. Auto only:
		// a single fixed strategy has no next group, there the timeout would just kill slow handshakes.
		base = append(base, "--tls-timeout", "5:1")
		var groups [][]string
		for _, s := range directStrategies() {
			groups = append(groups, s.args)
		}
		// last resort: no desync at all (unfiltered destination that broke under desync)
		groups = append(groups, []string{"--split", "0+n"})
		return autoGroupArgs(base, groups, cache), nil
	}
	for _, s := range directStrategies() {
		if s.id == strategy {
			return append(base, s.args...), nil
		}
	}
	return nil, fmt.Errorf("unknown direct strategy %q", strategy)
}

// autoGroupArgs chains desync groups with --auto torst,ssl_err. The per-site memory ("what worked") lives in ciadpi's
// --cache-file, which is a per-GROUP option: the file given inside group N is loaded into group N at start (every
// IP:port in it starts directly with group N) and, at exit, receives only the destinations whose working group is N.
// So every group gets its own file <cache>.<N>; one file in group 0 (as before 0.11.0) remembered nothing, because a
// destination is only cached when it moves away from group 0.
func autoGroupArgs(base []string, groups [][]string, cache string) []string {
	args := append([]string{}, base...)
	for i, g := range groups {
		if i > 0 {
			args = append(args, "--auto", "torst,ssl_err")
		}
		args = append(args, g...)
		if cache != "" {
			args = append(args, "--cache-file", groupCacheFile(cache, i))
		}
	}
	return args
}

// groupCacheFile is the per-site memory file of desync group i.
func groupCacheFile(cache string, i int) string { return cache + "." + strconv.Itoa(i) }

// prepareGroupCache makes sure every group's file exists (ciadpi only logs an fopen error for a missing one) and drops
// the single-file cache of earlier builds, which was only ever filled for group 0.
func prepareGroupCache(cache string, groups int) {
	if cache == "" {
		return
	}
	_ = os.Remove(cache)
	for i := 0; i < groups; i++ {
		f := groupCacheFile(cache, i)
		if _, err := os.Stat(f); errors.Is(err, os.ErrNotExist) {
			if w, err := os.Create(f); err == nil {
				w.Close()
			}
		}
	}
}

// rememberedSites counts the IP:port entries in the per-group memory files (for the log).
func rememberedSites(cache string, groups int) int {
	n := 0
	for i := 0; i < groups; i++ {
		b, err := os.ReadFile(groupCacheFile(cache, i))
		if err != nil {
			continue
		}
		for _, l := range strings.Split(string(b), "\n") {
			if strings.HasPrefix(l, "0 ") {
				n++
			}
		}
	}
	return n
}

// startCiadpi runs ciadpi as a child; its output goes to our stdout with a "ciadpi:" prefix. The returned channel is
// closed when it exits. On Ctrl+C both processes (same console) stop; ciadpi gets 3 s to write its cache.
func startCiadpi(ctx context.Context, exe string, args []string) (<-chan struct{}, error) {
	// Not exec.CommandContext: its Cancel/WaitDelay path signals via os.Process.Signal/Kill, i.e.
	// pidfd_send_signal, which Android's seccomp traps with SIGSYS (see ciadpi_signal_unix.go).
	// Cancel by hand below with kill(2): SIGINT (ciadpi writes its cache), SIGKILL after 2 s.
	cmd := exec.Command(exe, args...)
	out, err := cmd.StdoutPipe()
	if err != nil {
		return nil, err
	}
	cmd.Stderr = cmd.Stdout
	if err := cmd.Start(); err != nil {
		return nil, err
	}
	logf("ciadpi started: %s %s", exe, strings.Join(args, " "))
	done := make(chan struct{})
	go func() {
		sc := bufio.NewScanner(out)
		for sc.Scan() {
			logf("ciadpi: %s", sc.Text())
		}
	}()
	go func() {
		err := cmd.Wait()
		logf("ciadpi exited: %v", err)
		close(done)
	}()
	go func() {
		select {
		case <-ctx.Done():
			interruptCiadpi(cmd.Process)
			select {
			case <-done:
			case <-time.After(2 * time.Second):
				killCiadpi(cmd.Process)
			}
		case <-done:
		}
	}()
	return done, nil
}

// waitListening waits until addr accepts TCP connections.
func waitListening(ctx context.Context, addr string, d time.Duration) error {
	end := time.Now().Add(d)
	for time.Now().Before(end) {
		c, err := net.DialTimeout("tcp", addr, 300*time.Millisecond)
		if err == nil {
			c.Close()
			return nil
		}
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-time.After(150 * time.Millisecond):
		}
	}
	return fmt.Errorf("%s not listening after %v", addr, d)
}

// synthDialer turns IPv4 destinations into NAT64 addresses (when gws is set) and dials them with inner. Native IPv6
// destinations are refused with NAT64 (Happy Eyeballs falls back to IPv4; the user's IPv6 never reaches a site).
// Gateways are tried in order of the probe RTT; the one that worked is kept.
type synthDialer struct {
	inner transport.StreamDialer
	nat   *nat64Dialer // nil: no NAT64
}

func (d *synthDialer) DialStream(ctx context.Context, raddr string) (transport.StreamConn, error) {
	if d.nat == nil {
		return d.inner.DialStream(ctx, raddr)
	}
	host, port, err := net.SplitHostPort(raddr)
	if err != nil {
		return nil, err
	}
	ip, err := netip.ParseAddr(host)
	if err != nil {
		return nil, fmt.Errorf("nat64: %q is not an IP address", host)
	}
	ip = ip.Unmap()
	if !ip.Is4() {
		return nil, errNativeIPv6
	}
	if ip.IsPrivate() || ip.IsLoopback() || ip.IsUnspecified() {
		return nil, fmt.Errorf("nat64: refusing non-public %v", ip)
	}
	start := int(d.nat.cur.Load())
	var lastErr error
	for i := 0; i < len(d.nat.gws); i++ {
		k := (start + i) % len(d.nat.gws)
		c, cancel := context.WithTimeout(ctx, 10*time.Second)
		conn, err := d.inner.DialStream(c, net.JoinHostPort(d.nat.gws[k].synth(ip).String(), port))
		cancel()
		if err == nil {
			if k != start {
				d.nat.cur.Store(int32(k))
				logf("nat64: switched to gateway %s", d.nat.gws[k].Name)
			}
			return conn, nil
		}
		lastErr = err
		if ctx.Err() != nil {
			break
		}
	}
	return nil, lastErr
}

// newDirectDialer builds the Direct-mode dialer: names are resolved over DoH (Happy Eyeballs over the A answers)
// and every connection, DoH included, goes through ciadpi (or straight out for DNS-only), with NAT64 synthesis.
func newDirectDialer(dpiAddr string, nat *nat64Dialer) (transport.StreamDialer, *raceResolver, error) {
	var inner transport.StreamDialer
	if dpiAddr != "" {
		inner = &socksClient{addr: dpiAddr}
	} else {
		inner = &transport.TCPDialer{}
	}
	ipDialer := &synthDialer{inner: inner, nat: nat}
	res := newDoHResolver(ipDialer)
	hc := newHostCache(res)
	d := transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		host, port, err := net.SplitHostPort(raddr)
		if err != nil {
			return nil, err
		}
		if _, err := netip.ParseAddr(host); err == nil {
			return ipDialer.DialStream(ctx, raddr)
		}
		ips, err := hc.lookup4(ctx, host)
		if err != nil {
			return nil, err
		}
		var lastErr error
		for i, ip := range ips {
			if i >= 3 {
				break
			}
			conn, err := ipDialer.DialStream(ctx, net.JoinHostPort(ip.String(), port))
			if err == nil {
				return conn, nil
			}
			lastErr = err
			if ctx.Err() != nil {
				break
			}
		}
		return nil, lastErr
	})
	return d, res, nil
}

// testTLS opens a verified TLS connection to domain:443 through d (a real handshake with certificate check, so a
// blocked or hijacked path fails) and sends a HEAD request.
func testTLS(ctx context.Context, d transport.StreamDialer, domain string, timeout time.Duration) error {
	ctx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	conn, err := d.DialStream(ctx, net.JoinHostPort(domain, "443"))
	if err != nil {
		return err
	}
	defer conn.Close()
	if dl, ok := ctx.Deadline(); ok {
		conn.SetDeadline(dl)
	}
	tc := tls.Client(conn, &tls.Config{ServerName: domain, NextProtos: []string{"http/1.1"}})
	if err := tc.HandshakeContext(ctx); err != nil {
		return fmt.Errorf("tls: %w", err)
	}
	if _, err := io.WriteString(tc, "HEAD / HTTP/1.1\r\nHost: "+domain+"\r\nConnection: close\r\n\r\n"); err != nil {
		return err
	}
	line, err := bufio.NewReader(tc).ReadString('\n')
	if err != nil {
		return fmt.Errorf("http: %w", err)
	}
	if !strings.HasPrefix(line, "HTTP/") {
		return errors.New("not an HTTP answer")
	}
	return nil
}

// findDirect retries the test domains until one round passes or the time is up. In Auto every failure moves the
// destination to ciadpi's next desync group, so a later round may pass where the first one failed.
func findDirect(ctx context.Context, d transport.StreamDialer, domains []string, dead <-chan struct{}) error {
	var lastErr error = errors.New("no test ran")
	for round := 1; ; round++ {
		ok := 0
		for _, dom := range domains {
			select {
			case <-dead:
				return errors.New("ciadpi exited")
			default:
			}
			start := time.Now()
			err := testTLS(ctx, d, dom, 12*time.Second)
			if err != nil {
				lastErr = err
				logf("direct test %d %s: ✗ %v", round, dom, err)
			} else {
				ok++
				logf("direct test %d %s: ✓ %dms", round, dom, time.Since(start).Milliseconds())
			}
		}
		if ok == len(domains) {
			return nil
		}
		if ctx.Err() != nil {
			return lastErr
		}
		select {
		case <-ctx.Done():
			return lastErr
		case <-time.After(time.Second):
		}
	}
}

// socksClient is a minimal SOCKS5 CONNECT client for ciadpi. It waits for each server reply before sending the next
// message: ciadpi does not accept a pipelined greeting+request (connection reset).
type socksClient struct{ addr string }

func (c *socksClient) DialStream(ctx context.Context, raddr string) (transport.StreamConn, error) {
	host, port, err := net.SplitHostPort(raddr)
	if err != nil {
		return nil, err
	}
	ip, err := netip.ParseAddr(host)
	if err != nil {
		return nil, fmt.Errorf("socks: %q is not an IP address", host)
	}
	pn, err := strconv.Atoi(port)
	if err != nil {
		return nil, err
	}
	var nd net.Dialer
	conn, err := nd.DialContext(ctx, "tcp", c.addr)
	if err != nil {
		return nil, err
	}
	tc := conn.(*net.TCPConn)
	if dl, ok := ctx.Deadline(); ok {
		tc.SetDeadline(dl)
	}
	fail := func(e error) (transport.StreamConn, error) { tc.Close(); return nil, e }
	if _, err := tc.Write([]byte{5, 1, 0}); err != nil {
		return fail(err)
	}
	b := make([]byte, 262)
	if _, err := io.ReadFull(tc, b[:2]); err != nil || b[0] != 5 || b[1] != 0 {
		return fail(fmt.Errorf("socks greeting: %v %v", err, b[:2]))
	}
	ip = ip.Unmap()
	req := []byte{5, 1, 0}
	if ip.Is4() {
		a := ip.As4()
		req = append(append(req, 1), a[:]...)
	} else {
		a := ip.As16()
		req = append(append(req, 4), a[:]...)
	}
	req = append(req, byte(pn>>8), byte(pn))
	if _, err := tc.Write(req); err != nil {
		return fail(err)
	}
	if _, err := io.ReadFull(tc, b[:4]); err != nil {
		return fail(err)
	}
	if b[1] != 0 {
		return fail(fmt.Errorf("socks connect %s: reply %d", raddr, b[1]))
	}
	n := 0
	switch b[3] {
	case 1:
		n = 4 + 2
	case 4:
		n = 16 + 2
	case 3:
		if _, err := io.ReadFull(tc, b[:1]); err != nil {
			return fail(err)
		}
		n = int(b[0]) + 2
	default:
		return fail(errors.New("socks: bad reply address"))
	}
	if _, err := io.ReadFull(tc, b[:n]); err != nil {
		return fail(err)
	}
	tc.SetDeadline(time.Time{})
	return tc, nil
}

// parsePortFromAddr returns the port of host:port (0 on error).
func parsePortFromAddr(a string) int {
	_, p, err := net.SplitHostPort(a)
	if err != nil {
		return 0
	}
	n, _ := strconv.Atoi(p)
	return n
}

var _ dns.Resolver = (*raceResolver)(nil)
