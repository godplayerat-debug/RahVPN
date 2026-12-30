//go:build !windows

package main

import (
	"os"
	"syscall"
)

// interruptCiadpi sends SIGINT (ciadpi writes its per-site cache) with kill(2) directly, never
// (*os.Process).Signal: since Go 1.23 Signal goes through pidfd_send_signal on Linux/Android, and
// Android's app seccomp filter traps that syscall with SIGSYS on API 30 (emulator run 52766541749:
// syscall 424 from startCiadpi's Cancel, killing rah-outline on Direct disconnect; Go's pidfd probe
// only sends signal 0, which the filter lets through, so GOOS=android does not avoid it). kill(2)
// is allowlisted. The child is not yet reaped (cmd.Wait runs in startCiadpi's goroutine), so its
// pid cannot have been recycled.
func interruptCiadpi(p *os.Process) error {
	return syscall.Kill(p.Pid, syscall.SIGINT)
}

// killCiadpi is the SIGKILL fallback if ciadpi ignores SIGINT; kill(2) for the same reason.
func killCiadpi(p *os.Process) error {
	return syscall.Kill(p.Pid, syscall.SIGKILL)
}
