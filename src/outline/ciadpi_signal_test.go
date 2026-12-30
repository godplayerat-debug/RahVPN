package main

import (
	"context"
	"os"
	"os/exec"
	"testing"
	"time"
)

// The child half of TestInterruptCiadpiStopsChild: sleeps until interrupted/killed.
func TestCiadpiSignalHelper(t *testing.T) {
	if os.Getenv("RAH_TEST_SLEEP") != "1" {
		t.Skip("helper process only")
	}
	time.Sleep(30 * time.Second)
}

// Regression (Android run 52766541749): cancelling ciadpi must not go through
// (*os.Process).Signal (pidfd_send_signal, trapped by Android seccomp with SIGSYS);
// interruptCiadpi must stop the child on every platform.
func TestInterruptCiadpiStopsChild(t *testing.T) {
	cmd := exec.Command(os.Args[0], "-test.run=^TestCiadpiSignalHelper$")
	cmd.Env = append(os.Environ(), "RAH_TEST_SLEEP=1")
	if err := cmd.Start(); err != nil {
		t.Fatal(err)
	}
	done := make(chan error, 1)
	go func() { done <- cmd.Wait() }()
	// give the child a moment to reach the sleep, then interrupt it
	time.Sleep(300 * time.Millisecond)
	if err := interruptCiadpi(cmd.Process); err != nil {
		t.Fatalf("interruptCiadpi: %v", err)
	}
	select {
	case <-done:
	case <-time.After(10 * time.Second):
		cmd.Process.Kill()
		t.Fatal("child still running 10s after interruptCiadpi")
	}
}

// The real cancel path: ctx done -> startCiadpi interrupts the child (kill(2), no pidfd) and
// the done channel closes.
func TestStartCiadpiCancelStopsChild(t *testing.T) {
	t.Setenv("RAH_TEST_SLEEP", "1")
	ctx, cancel := context.WithCancel(context.Background())
	done, err := startCiadpi(ctx, os.Args[0], []string{"-test.run=^TestCiadpiSignalHelper$"})
	if err != nil {
		t.Fatal(err)
	}
	time.Sleep(300 * time.Millisecond)
	cancel()
	select {
	case <-done:
	case <-time.After(10 * time.Second):
		t.Fatal("ciadpi child still running 10s after ctx cancel")
	}
}
