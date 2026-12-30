// RahVPN engine (rah-outline) — minimal local SOCKS5 server (RFC 1928): CONNECT through the mode's dialer, and
// UDP ASSOCIATE for DNS only (answered over DNS-over-HTTPS through the same dialer, so it also goes through
// NAT64 and the desync strategy). Other UDP is dropped: apps fall back to TCP (QUIC is mostly blocked in Iran anyway).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"net"
	"strconv"
	"sync"
	"time"

	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
	"golang.org/x/net/dns/dnsmessage"
)

const statsHost = "rah-stats.invalid"

type socksServer struct {
	ln  net.Listener
	st  *state
	mu  sync.Mutex
	dns dns.Resolver
	// hybrid mode (v0.12.0): every CONNECT goes to the per-connection race; forceGoogle = the Google listener
	// (sing-box routes Google domains there), whose connections only use the Google route.
	hy          *hybrid
	forceGoogle bool
	// cf (0.12.0-cf, Direct mode): the Cloudflare route; Cloudflare-hosted connections go to it, everything else keeps the dialer
	cf *hybrid
}

func newSocksServer(addr string, st *state) (*socksServer, error) {
	ln, err := net.Listen("tcp", addr)
	if err != nil {
		return nil, err
	}
	return &socksServer{ln: ln, st: st}, nil
}

func (s *socksServer) close() { s.ln.Close() }

// initDNS sets the resolver for DNS that arrives over UDP ASSOCIATE (sing-box / Psiphon / tun2socks clients):
// DoH raced over several operators, through the engine's own dialer (strategy, ByeDPI, NAT64).
func (s *socksServer) initDNS(r dns.Resolver) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.dns = r
}

func (s *socksServer) serve(ctx context.Context) {
	for {
		c, err := s.ln.Accept()
		if err != nil {
			if ctx.Err() != nil || errors.Is(err, net.ErrClosed) {
				return
			}
			time.Sleep(50 * time.Millisecond)
			continue
		}
		go s.handle(ctx, c)
	}
}

func readAddr(r io.Reader, atyp byte) (string, error) {
	var host string
	switch atyp {
	case 1:
		b := make([]byte, 4)
		if _, err := io.ReadFull(r, b); err != nil {
			return "", err
		}
		host = net.IP(b).String()
	case 4:
		b := make([]byte, 16)
		if _, err := io.ReadFull(r, b); err != nil {
			return "", err
		}
		host = net.IP(b).String()
	case 3:
		l := make([]byte, 1)
		if _, err := io.ReadFull(r, l); err != nil {
			return "", err
		}
		b := make([]byte, int(l[0]))
		if _, err := io.ReadFull(r, b); err != nil {
			return "", err
		}
		host = string(b)
	default:
		return "", fmt.Errorf("bad atyp %d", atyp)
	}
	p := make([]byte, 2)
	if _, err := io.ReadFull(r, p); err != nil {
		return "", err
	}
	return net.JoinHostPort(host, strconv.Itoa(int(binary.BigEndian.Uint16(p)))), nil
}

func reply(c net.Conn, rep byte, bind *net.UDPAddr) {
	b := []byte{5, rep, 0, 1, 0, 0, 0, 0, 0, 0}
	if bind != nil {
		if ip4 := bind.IP.To4(); ip4 != nil {
			copy(b[4:8], ip4)
		}
		binary.BigEndian.PutUint16(b[8:], uint16(bind.Port))
	}
	c.Write(b)
}

func (s *socksServer) handle(ctx context.Context, c net.Conn) {
	defer c.Close()
	c.SetDeadline(time.Now().Add(15 * time.Second))
	h := make([]byte, 2)
	if _, err := io.ReadFull(c, h); err != nil || h[0] != 5 {
		return
	}
	m := make([]byte, int(h[1]))
	if _, err := io.ReadFull(c, m); err != nil {
		return
	}
	c.Write([]byte{5, 0}) // no authentication (loopback only)
	req := make([]byte, 4)
	if _, err := io.ReadFull(c, req); err != nil || req[0] != 5 {
		return
	}
	addr, err := readAddr(c, req[3])
	if err != nil {
		return
	}
	switch req[1] {
	case 1: // CONNECT
		host, _, _ := net.SplitHostPort(addr)
		if host == statsHost {
			reply(c, 0, nil)
			io.WriteString(c, s.st.line())
			return
		}
		if s.hy != nil {
			if !s.st.ready.Load() {
				reply(c, 1, nil) // routes still warming up
				return
			}
			s.hy.serve(ctx, c, addr, s.forceGoogle, &s.st.conns, &s.st.open)
			return
		}
		if s.cf != nil && s.st.ready.Load() && s.cf.wantsCloudflare(ctx, addr) {
			s.cf.serve(ctx, c, addr, false, &s.st.conns, &s.st.open)
			return
		}
		d, _ := s.st.dialer.Load().(transport.StreamDialer)
		if d == nil || !s.st.ready.Load() {
			reply(c, 1, nil) // general failure: still searching for a strategy
			return
		}
		dctx, cancel := context.WithTimeout(ctx, 20*time.Second)
		up, err := d.DialStream(dctx, addr)
		cancel()
		if err != nil {
			reply(c, 5, nil)
			return
		}
		defer up.Close()
		s.st.conns.Add(1)
		s.st.open.Add(1)
		defer s.st.open.Add(-1)
		c.SetDeadline(time.Time{})
		reply(c, 0, nil)
		relay(c, up)
	case 3: // UDP ASSOCIATE
		s.udpAssociate(ctx, c)
	default:
		reply(c, 7, nil)
	}
}

func relay(c net.Conn, up transport.StreamConn) {
	relayPair(c, up, func() { up.CloseWrite() })
}

// relayPair copies both ways. A clean end (EOF) of one direction is passed on as a half-close and the other direction
// keeps going; an error (reset, timeout) closes both connections at once. 0.11.2: before, an error was only passed on
// as a half-close, so when the client reset its connection and the server side never closed (a dead WARP/Psiphon
// tunnel keeps the local SOCKS connection open), the second copy blocked forever: one leaked socket pair and two
// goroutines per such connection for the rest of the session.
func relayPair(c, up net.Conn, upCloseWrite func()) {
	errc := make(chan error, 2)
	go func() {
		_, err := io.Copy(up, c)
		upCloseWrite()
		errc <- err
	}()
	go func() {
		_, err := io.Copy(c, up)
		if tc, ok := c.(interface{ CloseWrite() error }); ok {
			tc.CloseWrite()
		}
		errc <- err
	}()
	if err := <-errc; err != nil {
		c.Close()
		up.Close()
	}
	<-errc
}

func (s *socksServer) udpAssociate(ctx context.Context, c net.Conn) {
	pc, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		reply(c, 1, nil)
		return
	}
	defer pc.Close()
	reply(c, 0, pc.LocalAddr().(*net.UDPAddr))
	c.SetDeadline(time.Time{})
	go func() { io.Copy(io.Discard, c); pc.Close() }() // association lives as long as the TCP control connection
	buf := make([]byte, 65535)
	for {
		n, from, err := pc.ReadFromUDP(buf)
		if err != nil {
			return
		}
		pkt := append([]byte(nil), buf[:n]...)
		go s.udpPacket(ctx, pc, from, pkt)
	}
}

func (s *socksServer) udpPacket(ctx context.Context, pc *net.UDPConn, from *net.UDPAddr, pkt []byte) {
	if len(pkt) < 4 || pkt[2] != 0 { // fragments not supported
		return
	}
	r := &byteReader{b: pkt[4:]}
	addr, err := readAddr(r, pkt[3])
	if err != nil {
		return
	}
	hdr := pkt[:len(pkt)-len(r.b)]
	_, port, _ := net.SplitHostPort(addr)
	if port != "53" {
		return // non-DNS UDP is not proxied
	}
	resp := s.answerDNS(ctx, r.b)
	if resp == nil {
		return
	}
	pc.WriteToUDP(append(append([]byte(nil), hdr...), resp...), from)
}

// answerDNS resolves one wire-format query over DoH. With NAT64, AAAA queries get an empty answer so apps
// use IPv4 (reached through the gateway) instead of their real IPv6.
func (s *socksServer) answerDNS(ctx context.Context, q []byte) []byte {
	var p dnsmessage.Parser
	h, err := p.Start(q)
	if err != nil {
		return nil
	}
	qs, err := p.AllQuestions()
	if err != nil || len(qs) != 1 {
		return nil
	}
	out := dnsmessage.Message{Header: dnsmessage.Header{ID: h.ID, Response: true, RecursionDesired: h.RecursionDesired, RecursionAvailable: true}, Questions: qs}
	if s.st.nat64 && qs[0].Type == dnsmessage.TypeAAAA {
		b, _ := out.Pack()
		return b
	}
	s.mu.Lock()
	res := s.dns
	s.mu.Unlock()
	if res != nil {
		qctx, cancel := context.WithTimeout(ctx, 8*time.Second)
		m, err := res.Query(qctx, qs[0])
		cancel()
		if err == nil {
			if s.hy != nil {
				s.hy.recordDNS(qs[0], m)
			}
			m.Header.ID = h.ID
			m.Header.Response = true
			if b, err := m.Pack(); err == nil {
				return b
			}
		} else {
			logf("dns %s: %v", qs[0].Name, err)
		}
	}
	out.Header.RCode = dnsmessage.RCodeServerFailure
	b, _ := out.Pack()
	return b
}

type byteReader struct{ b []byte }

func (r *byteReader) Read(p []byte) (int, error) {
	if len(r.b) == 0 {
		return 0, io.EOF
	}
	n := copy(p, r.b)
	r.b = r.b[n:]
	return n, nil
}
