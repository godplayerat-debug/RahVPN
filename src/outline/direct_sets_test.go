package main

// Direct (ByeDPI) test sets: runDirect must walk the -test set and then the -test2 fallback like
// runOutline (field E110: the first set found nothing and the fallback was never tried), and the
// first set must not starve the fallback of time.

import (
	"context"
	"errors"
	"strings"
	"testing"
	"time"
)

func TestHybridDirectSetBudget(t *testing.T) {
	cases := []struct {
		remaining  time.Duration
		idx, total int
		want       time.Duration
	}{
		{90 * time.Second, 0, 2, 70 * time.Second},  // reserve 20 s for the fallback
		{90 * time.Second, 1, 2, 90 * time.Second},  // last set: everything left
		{30 * time.Second, 0, 2, 15 * time.Second},  // reserve capped at half the remaining time
		{10 * time.Second, 0, 3, 5 * time.Second},   // two later sets: still half at most
		{90 * time.Second, 0, 3, 50 * time.Second},  // 20 s reserved per later set
		{90 * time.Second, 0, 1, 90 * time.Second},  // single set: no reserve
		{0, 0, 2, 0},                                // nothing left
		{-time.Second, 0, 2, -time.Second},          // already expired stays expired
	}
	for _, c := range cases {
		if got := directSetBudget(c.remaining, c.idx, c.total); got != c.want {
			t.Errorf("directSetBudget(%v, %d, %d) = %v, want %v", c.remaining, c.idx, c.total, got, c.want)
		}
	}
	// the context form really bounds the first set inside the parent deadline
	parent, cancel := context.WithTimeout(context.Background(), 90*time.Second)
	defer cancel()
	sctx, scancel := directSetContext(parent, 0, 2)
	defer scancel()
	dl, ok := sctx.Deadline()
	if !ok {
		t.Fatal("directSetContext: no deadline")
	}
	if left := time.Until(dl); left > 71*time.Second || left < 69*time.Second {
		t.Errorf("directSetContext first-set budget = %v, want ~70s of the 90s parent", left)
	}
}

func TestHybridDirectSetsWalkFallback(t *testing.T) {
	boom := errors.New("no strategy")
	var tried []string
	err := walkDirectSets(context.Background(),
		[]string{"www.youtube.com,www.bbc.com", "", "www.youtube.com"},
		func(ctx context.Context, domains []string) error {
			tried = append(tried, strings.Join(domains, ","))
			if len(tried) == 1 {
				return boom // first set finds nothing: the -test2 fallback must still run
			}
			return nil
		})
	if err != nil {
		t.Fatalf("walkDirectSets = %v, want nil from the fallback set", err)
	}
	if len(tried) != 2 || tried[1] != "www.youtube.com" {
		t.Errorf("tried %v, want [first set, fallback set] with the empty set skipped", tried)
	}

	// first set passes: the fallback never runs
	tried = nil
	err = walkDirectSets(context.Background(), []string{"a.example", "b.example"},
		func(ctx context.Context, domains []string) error {
			tried = append(tried, domains[0])
			return nil
		})
	if err != nil || len(tried) != 1 {
		t.Errorf("first-set success: err=%v tried=%v, want nil and one set", err, tried)
	}

	// every set fails: the last error surfaces, both sets were tried
	tried = nil
	err = walkDirectSets(context.Background(), []string{"a.example", "b.example"},
		func(ctx context.Context, domains []string) error {
			tried = append(tried, domains[0])
			return boom
		})
	if !errors.Is(err, boom) || len(tried) != 2 {
		t.Errorf("all sets fail: err=%v tried=%v, want boom and both sets", err, tried)
	}

	// parent cancelled: no further set starts
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	tried = nil
	_ = walkDirectSets(ctx, []string{"a.example", "b.example"},
		func(ctx context.Context, domains []string) error {
			tried = append(tried, domains[0])
			return ctx.Err()
		})
	if len(tried) != 1 {
		t.Errorf("cancelled parent: tried=%v, want only the first set", tried)
	}
}
