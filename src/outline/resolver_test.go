package main

import (
	"context"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"golang.org/x/net/dns/dnsmessage"
)

type slowA struct{ n atomic.Int64 }

func (f *slowA) Query(ctx context.Context, q dnsmessage.Question) (*dnsmessage.Message, error) {
	f.n.Add(1)
	time.Sleep(150 * time.Millisecond)
	return &dnsmessage.Message{Header: dnsmessage.Header{Response: true}, Questions: []dnsmessage.Question{q},
		Answers: []dnsmessage.Resource{{Header: dnsmessage.ResourceHeader{Name: q.Name, Type: dnsmessage.TypeA, Class: dnsmessage.ClassINET, TTL: 60},
			Body: &dnsmessage.AResource{A: [4]byte{203, 0, 113, 9}}}}}, nil
}

// 0.11.2: ten simultaneous connections to one site share one DoH race instead of ten
func TestHostCacheOneLookupPerName(t *testing.T) {
	r := &slowA{}
	hc := newHostCache(r)
	var wg sync.WaitGroup
	for i := 0; i < 10; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			ips, err := hc.lookup4(context.Background(), "www.example.com")
			if err != nil || len(ips) != 1 {
				t.Errorf("lookup: %v %v", ips, err)
			}
		}()
	}
	wg.Wait()
	if n := r.n.Load(); n != 1 {
		t.Fatalf("%d DoH races for one name asked 10 times at once, want 1", n)
	}
}
