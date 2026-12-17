package main

// v0.11.0: the NAT64 winner's sing-box sends the system's DNS over SOCKS5 UDP ASSOCIATE to this engine (instead of its own
// DoH to 1.1.1.1 through the gateway), so this path carries every name lookup of the tunnel and must answer A and keep
// AAAA empty with NAT64 (apps then use IPv4 through the gateway, never the user's own IPv6).

import (
	"context"
	"encoding/binary"
	"io"
	"net"
	"sync/atomic"
	"testing"
	"time"

	"golang.org/x/net/dns/dnsmessage"
)

// n is written by the engine goroutine that answers the packet and read by the test: atomic (go test -race)
type fakeA struct{ n atomic.Int64 }

func (f *fakeA) Query(ctx context.Context, q dnsmessage.Question) (*dnsmessage.Message, error) {
	f.n.Add(1)
	m := &dnsmessage.Message{Header: dnsmessage.Header{Response: true}, Questions: []dnsmessage.Question{q}}
	if q.Type == dnsmessage.TypeA {
		m.Answers = []dnsmessage.Resource{{Header: dnsmessage.ResourceHeader{Name: q.Name, Type: dnsmessage.TypeA, Class: dnsmessage.ClassINET, TTL: 60},
			Body: &dnsmessage.AResource{A: [4]byte{104, 16, 123, 96}}}}
	}
	return m, nil
}

func TestSocksUDPDNS(t *testing.T) {
	st := &state{nat64: true}
	srv, err := newSocksServer("127.0.0.1:0", st)
	if err != nil {
		t.Fatal(err)
	}
	defer srv.close()
	res := &fakeA{}
	srv.initDNS(res)
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go srv.serve(ctx)

	c, err := net.Dial("tcp", srv.ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(10 * time.Second))
	c.Write([]byte{5, 1, 0})
	b := make([]byte, 10)
	if _, err := io.ReadFull(c, b[:2]); err != nil {
		t.Fatal(err)
	}
	c.Write([]byte{5, 3, 0, 1, 0, 0, 0, 0, 0, 0}) // UDP ASSOCIATE
	if _, err := io.ReadFull(c, b); err != nil || b[1] != 0 {
		t.Fatalf("associate: %v %v", err, b)
	}
	relay := &net.UDPAddr{IP: net.IP(b[4:8]), Port: int(binary.BigEndian.Uint16(b[8:]))}
	u, err := net.DialUDP("udp", nil, relay)
	if err != nil {
		t.Fatal(err)
	}
	defer u.Close()
	ask := func(typ dnsmessage.Type) *dnsmessage.Message {
		q := dnsmessage.Message{Header: dnsmessage.Header{ID: 77, RecursionDesired: true},
			Questions: []dnsmessage.Question{{Name: dnsmessage.MustNewName("www.cloudflare.com."), Type: typ, Class: dnsmessage.ClassINET}}}
		p, _ := q.Pack()
		hdr := []byte{0, 0, 0, 1, 1, 1, 1, 1, 0, 53} // to 1.1.1.1:53 (ignored: the engine answers over its own DoH)
		u.SetDeadline(time.Now().Add(5 * time.Second))
		if _, err := u.Write(append(hdr, p...)); err != nil {
			t.Fatal(err)
		}
		buf := make([]byte, 2048)
		n, err := u.Read(buf)
		if err != nil {
			t.Fatalf("no DNS answer over UDP ASSOCIATE (%v)", err)
		}
		var m dnsmessage.Message
		if err := m.Unpack(buf[10:n]); err != nil {
			t.Fatal(err)
		}
		if m.Header.ID != 77 {
			t.Fatalf("id %d", m.Header.ID)
		}
		return &m
	}
	if m := ask(dnsmessage.TypeA); len(m.Answers) != 1 || m.RCode != dnsmessage.RCodeSuccess {
		t.Fatalf("A: rcode %v answers %d", m.RCode, len(m.Answers))
	}
	if m := ask(dnsmessage.TypeAAAA); len(m.Answers) != 0 || m.RCode != dnsmessage.RCodeSuccess {
		t.Fatalf("AAAA with NAT64: rcode %v answers %d (want empty)", m.RCode, len(m.Answers))
	}
	if n := res.n.Load(); n != 1 {
		t.Fatalf("resolver asked %d times, want 1 (AAAA must not leave)", n)
	}
}
