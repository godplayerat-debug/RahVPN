// 0.11.2: relays must end when one side fails, even if the other side never closes (connection/goroutine leak).
package main

import (
	"context"
	"io"
	"net"
	"strings"
	"testing"
	"time"
)

func tcpPair(t *testing.T) (client, server *net.TCPConn) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	ch := make(chan net.Conn, 1)
	go func() { c, _ := ln.Accept(); ch <- c }()
	c, err := net.Dial("tcp", ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	s := <-ch
	t.Cleanup(func() { c.Close(); s.Close() })
	return c.(*net.TCPConn), s.(*net.TCPConn)
}

// the client resets its connection; the upstream server stays silent and never closes (a dead tunnel): the relay must
// end and close the upstream instead of blocking forever on the upstream read
func testRelayEndsOnReset(t *testing.T, run func(c, up net.Conn)) {
	app, cSide := tcpPair(t)     // app ↔ engine (client side)
	upSide, server := tcpPair(t) // engine ↔ upstream
	done := make(chan struct{})
	go func() { run(cSide, upSide); close(done) }()
	app.Write([]byte("GET / HTTP/1.1\r\n\r\n"))
	buf := make([]byte, 64)
	server.SetReadDeadline(time.Now().Add(2 * time.Second))
	if _, err := io.ReadAtLeast(server, buf, 1); err != nil {
		t.Fatal("request not relayed:", err)
	}
	app.SetLinger(0) // close with RST
	app.Close()
	select {
	case <-done:
	case <-time.After(3 * time.Second):
		t.Fatal("relay still blocked 3 s after the client reset (upstream never closes): connection leak")
	}
	server.SetReadDeadline(time.Now().Add(2 * time.Second))
	for {
		if _, err := server.Read(buf); err != nil {
			if ne, ok := err.(net.Error); ok && ne.Timeout() {
				t.Fatal("upstream connection left open after the relay ended")
			}
			return
		}
	}
}

func TestRelayResetClosesBoth(t *testing.T) {
	testRelayEndsOnReset(t, func(c, up net.Conn) { relay(c, up.(*net.TCPConn)) })
}

func TestHybridRelayResetClosesBoth(t *testing.T) {
	testRelayEndsOnReset(t, relayConn)
}

// a clean half-close still keeps the other direction going (HTTP/1.0 style: request, FIN, then the long answer)
func TestRelayHalfCloseKeepsAnswer(t *testing.T) {
	app, cSide := tcpPair(t)
	upSide, server := tcpPair(t)
	go relay(cSide, upSide)
	app.Write([]byte("Q"))
	app.CloseWrite()
	b := make([]byte, 1)
	server.SetReadDeadline(time.Now().Add(2 * time.Second))
	io.ReadFull(server, b)
	if _, err := server.Read(b); err != io.EOF {
		t.Fatalf("half-close not passed on: %v", err)
	}
	time.Sleep(200 * time.Millisecond)
	server.Write([]byte("ANSWER"))
	server.Close()
	app.SetReadDeadline(time.Now().Add(2 * time.Second))
	got, _ := io.ReadAll(app)
	if string(got) != "ANSWER" {
		t.Fatalf("answer after half-close lost: %q", got)
	}
}

// the stats line reports connections relaying right now (open=) next to the cumulative conns=
func TestStatsOpenConnections(t *testing.T) {
	st := &state{}
	st.routing.Store("direct")
	st.open.Add(2)
	st.conns.Add(5)
	l := st.line()
	if !strings.Contains(l, "conns=5 open=2") {
		t.Fatalf("stats line %q lacks open=", l)
	}
	_ = context.Background
}
