//go:build windows

package main

import "os"

// interruptCiadpi on Windows: the app's Ctrl+C already reached ciadpi (shared console, it writes
// its cache); just make sure it is gone. See ciadpi_signal_unix.go for why Signal is not used.
func interruptCiadpi(p *os.Process) error {
	return p.Kill()
}

func killCiadpi(p *os.Process) error {
	return p.Kill()
}
