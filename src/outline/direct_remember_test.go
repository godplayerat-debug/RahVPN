package main

// Direct (ByeDPI) per-site memory: ciadpi must write "what worked" for a site when it exits on Ctrl+C, and load it on
// the next start so that site goes straight to the working strategy.
//
// A local fake "DPI'd" TLS server resets every connection whose first TLS record carries the whole ClientHello and
// answers a ServerHello header only when the ClientHello arrives split over several TLS records (what --tlsrec does).
// So group 0 (no desync) always fails and group 1 (--tlsrec) works:
//   run 1: first try blocked (reset) → ciadpi moves the site to group 1 → passes; Ctrl+C → <cache>.1 holds the site
//   run 2: the site starts in group 1 → no reset at all.
//
// Needs a ciadpi binary: RAH_CIADPI=/path/to/ciadpi(.exe). CI builds ciadpi after `go test ./...`, so this test is
// skipped there and run again by the "Direct per-site memory test" step with RAH_CIADPI set.

import (
	"bufio"
	"crypto/tls"
	"encoding/binary"
	"fmt"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

func TestMain(m *testing.M) {
	if pid := os.Getenv("RAH_CTRLC_PID"); pid != "" { // helper mode (Windows): send Ctrl+C to that console
		os.Exit(ctrlCHelper(pid))
	}
	os.Exit(m.Run())
}

func TestAutoGroupArgsCachePerGroup(t *testing.T) {
	args, err := ciadpiArgs("auto", "127.0.0.1:10853", `C:\x\strategy.ciadpi`)
	if err != nil {
		t.Fatal(err)
	}
	groups := len(directStrategies()) + 1
	line := strings.Join(args, " ")
	if got := strings.Count(line, "--cache-file"); got != groups {
		t.Fatalf("--cache-file %d times, want one per group (%d): %s", got, groups, line)
	}
	if got := strings.Count(line, "--auto torst,ssl_err"); got != groups-1 {
		t.Fatalf("--auto %d times, want %d", got, groups-1)
	}
	// group N's file must come after the N-th --auto (ciadpi binds --cache-file to the group being defined)
	parts := strings.Split(line, "--auto torst,ssl_err")
	for i, p := range parts {
		if !strings.Contains(p, "--cache-file "+groupCacheFile(`C:\x\strategy.ciadpi`, i)) {
			t.Fatalf("group %d has no own cache file: %q", i, p)
		}
	}
	if a, _ := ciadpiArgs("tlsrec", "127.0.0.1:10853", "c"); strings.Contains(strings.Join(a, " "), "--cache-file") {
		t.Fatal("pinned strategy should not use the per-site memory")
	}
	// blackhole advance: auto carries one bounded --tls-timeout 5:1 (first timeout -> torst -> next group);
	// a pinned strategy must not (no next group: it would only kill slow handshakes)
	if got := strings.Count(line, "--tls-timeout 5:1"); got != 1 {
		t.Fatalf("--tls-timeout 5:1 %d times in auto, want 1: %s", got, line)
	}
	if a, _ := ciadpiArgs("tlsrec", "127.0.0.1:10853", "c"); strings.Contains(strings.Join(a, " "), "--tls-timeout") {
		t.Fatal("pinned strategy should not carry --tls-timeout")
	}
}

func TestPrepareGroupCache(t *testing.T) {
	c := filepath.Join(t.TempDir(), "strategy.ciadpi")
	os.WriteFile(c, []byte("0 1.2.3.4 32 443 1 -\n"), 0o644) // legacy single file
	os.WriteFile(groupCacheFile(c, 2), []byte("0 5.6.7.8 32 443 1 -\n0 9.9.9.9 32 443 1 -\n"), 0o644)
	prepareGroupCache(c, 4)
	if _, err := os.Stat(c); err == nil {
		t.Fatal("legacy cache file not removed")
	}
	for i := 0; i < 4; i++ {
		if _, err := os.Stat(groupCacheFile(c, i)); err != nil {
			t.Fatalf("group %d file: %v", i, err)
		}
	}
	if n := rememberedSites(c, 4); n != 2 {
		t.Fatalf("remembered %d, want 2", n)
	}
}

// fakeDPIServer: see the file comment. blocked/passed count connections.
type fakeDPIServer struct {
	ln              net.Listener
	blocked, passed atomic.Int32
}

func newFakeDPIServer(t *testing.T) *fakeDPIServer {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	s := &fakeDPIServer{ln: ln}
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go s.serve(c)
		}
	}()
	t.Cleanup(func() { ln.Close() })
	return s
}

func (s *fakeDPIServer) serve(c net.Conn) {
	defer c.Close()
	c.SetDeadline(time.Now().Add(10 * time.Second))
	r := bufio.NewReader(c)
	hdr := make([]byte, 5)
	if _, err := io.ReadFull(r, hdr); err != nil || hdr[0] != 0x16 {
		return
	}
	rec := make([]byte, binary.BigEndian.Uint16(hdr[3:5]))
	if _, err := io.ReadFull(r, rec); err != nil || len(rec) < 4 || rec[0] != 0x01 {
		return
	}
	hsLen := int(rec[1])<<16 | int(rec[2])<<8 | int(rec[3])
	if hsLen+4 <= len(rec) { // whole ClientHello in one record: "DPI" sees the SNI → reset
		s.blocked.Add(1)
		if tc, ok := c.(*net.TCPConn); ok {
			tc.SetLinger(0)
		}
		return
	}
	s.passed.Add(1)
	// short ServerHello-looking record (ciadpi's ssl_err check wants 16 03 .. .. .. 02), then hold until the client goes
	c.Write([]byte{0x16, 0x03, 0x03, 0x00, 0x06, 0x02, 0x00, 0x00, 0x02, 0x03, 0x03})
	io.Copy(io.Discard, r)
}

// socksConnect opens a SOCKS5 CONNECT to dst through proxy (no auth).
func socksConnect(proxy, dst string) (net.Conn, error) {
	c, err := net.DialTimeout("tcp", proxy, 5*time.Second)
	if err != nil {
		return nil, err
	}
	c.SetDeadline(time.Now().Add(15 * time.Second))
	host, port, _ := net.SplitHostPort(dst)
	ip := net.ParseIP(host).To4()
	var p uint16
	fmt.Sscan(port, &p)
	greet := make([]byte, 2)
	if _, err := c.Write([]byte{5, 1, 0}); err != nil {
		c.Close()
		return nil, err
	}
	if _, err := io.ReadFull(c, greet); err != nil || greet[0] != 5 || greet[1] != 0 {
		c.Close()
		return nil, fmt.Errorf("socks greeting: %v %x", err, greet)
	}
	req := []byte{5, 1, 0, 1}
	req = append(req, ip...)
	req = binary.BigEndian.AppendUint16(req, p)
	if _, err := c.Write(req); err != nil {
		c.Close()
		return nil, err
	}
	resp := make([]byte, 10)
	if _, err := io.ReadFull(c, resp); err != nil || resp[0] != 5 || resp[1] != 0 {
		c.Close()
		return nil, fmt.Errorf("socks: %v %x", err, resp)
	}
	c.SetDeadline(time.Time{})
	return c, nil
}

// helloThrough sends a real ClientHello (SNI example.com) through ciadpi and reads the first answer bytes.
func helloThrough(proxy, dst string) error {
	c, err := socksConnect(proxy, dst)
	if err != nil {
		return err
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(15 * time.Second))
	tc := tls.Client(c, &tls.Config{ServerName: "example.com", InsecureSkipVerify: true, MinVersion: tls.VersionTLS12})
	tc.Handshake() // fails on the fake ServerHello; only the server-side counters matter
	return nil
}

func startTestCiadpi(t *testing.T, exe string, args []string) (*exec.Cmd, *strings.Builder, chan struct{}) {
	cmd := exec.Command(exe, args...)
	setNewConsole(cmd) // Windows: own (hidden) console, like rah-outline's, so Ctrl+C can be sent to it alone
	out := &strings.Builder{}
	pr, pw := io.Pipe()
	cmd.Stdout, cmd.Stderr = pw, pw
	if err := cmd.Start(); err != nil {
		t.Fatal(err)
	}
	done := make(chan struct{})
	go func() {
		sc := bufio.NewScanner(pr)
		for sc.Scan() {
			out.WriteString(sc.Text() + "\n")
		}
	}()
	go func() { cmd.Wait(); pw.Close(); close(done) }()
	t.Cleanup(func() { cmd.Process.Kill(); <-done })
	return cmd, out, done
}

func waitPort(t *testing.T, addr string) {
	for i := 0; i < 100; i++ {
		if c, err := net.DialTimeout("tcp", addr, 200*time.Millisecond); err == nil {
			c.Close()
			return
		}
		time.Sleep(100 * time.Millisecond)
	}
	t.Fatalf("%s never listened", addr)
}

func TestDirectRememberAfterFirstStrategyFails(t *testing.T) {
	exe := os.Getenv("RAH_CIADPI")
	if exe == "" {
		t.Skip("RAH_CIADPI not set (CI runs this after building ciadpi)")
	}
	srv := newFakeDPIServer(t)
	dst := srv.ln.Addr().String()
	cache := filepath.Join(t.TempDir(), "strategy.ciadpi")
	l, _ := net.Listen("tcp", "127.0.0.1:0")
	listen := l.Addr().String()
	l.Close()
	host, port, _ := net.SplitHostPort(listen)
	base := []string{"--ip", host, "--port", port, "--no-domain", "--no-udp"}
	// the same builder the app uses, with two test groups: 0 = no desync (always reset), 1 = TLS record split (passes)
	groups := [][]string{{"--split", "0+n"}, {"--tlsrec", "3+s"}}
	args := autoGroupArgs(base, groups, cache)
	prepareGroupCache(cache, len(groups))

	// run 1: group 0 fails, ciadpi switches to group 1 and must remember it
	cmd, out, done := startTestCiadpi(t, exe, args)
	waitPort(t, listen)
	if err := helloThrough(listen, dst); err != nil {
		t.Fatalf("run 1: %v\n%s", err, out)
	}
	time.Sleep(500 * time.Millisecond)
	if srv.blocked.Load() < 1 || srv.passed.Load() < 1 {
		t.Fatalf("run 1: blocked=%d passed=%d (want first try reset, then success via group 1)\n%s", srv.blocked.Load(), srv.passed.Load(), out)
	}
	t.Logf("run 1: blocked=%d passed=%d", srv.blocked.Load(), srv.passed.Load())
	exited := false
	for attempt := 0; attempt < 3 && !exited; attempt++ {
		if err := sendCtrlC(cmd); err != nil {
			t.Fatalf("Ctrl+C: %v", err)
		}
		select {
		case <-done:
			exited = true
		case <-time.After(5 * time.Second):
		}
	}
	if !exited {
		t.Fatalf("ciadpi did not exit after Ctrl+C retries (the app gives it 3 s, then kills it and the memory is lost)\n%s", out)
	}
	g1, _ := os.ReadFile(groupCacheFile(cache, 1))
	g0, _ := os.ReadFile(groupCacheFile(cache, 0))
	t.Logf("group 0 file: %q\ngroup 1 file: %q", g0, g1)
	if !strings.Contains(string(g1), "0 127.0.0.1 32 "+strings.Split(dst, ":")[1]+" ") {
		t.Fatalf("site not remembered in group 1's file %q\nciadpi output:\n%s", g1, out)
	}
	if rememberedSites(cache, len(groups)) != 1 {
		t.Fatalf("remembered %d sites, want 1", rememberedSites(cache, len(groups)))
	}

	// run 2: the remembered site must go straight to group 1 (no reset)
	b0, p0 := srv.blocked.Load(), srv.passed.Load()
	_, out2, _ := startTestCiadpi(t, exe, args)
	waitPort(t, listen)
	if err := helloThrough(listen, dst); err != nil {
		t.Fatalf("run 2: %v\n%s", err, out2)
	}
	time.Sleep(500 * time.Millisecond)
	if b, p := srv.blocked.Load()-b0, srv.passed.Load()-p0; b != 0 || p != 1 {
		t.Fatalf("run 2: blocked=%d passed=%d, want 0/1 (memory not loaded)\n%s", b, p, out2)
	}
	if !strings.Contains(out2.String(), "cache ip count: 1") {
		t.Logf("note: ciadpi did not log the loaded count:\n%s", out2)
	}
}
