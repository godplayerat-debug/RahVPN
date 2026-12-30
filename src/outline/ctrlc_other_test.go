//go:build !windows

package main

import "os/exec"

func setNewConsole(cmd *exec.Cmd) {}

// sendCtrlC: on Linux/Android ciadpi gets SIGINT (what Ctrl+C or rah-outline's cmd.Cancel sends;
// interruptCiadpi, not Process.Signal — pidfd_send_signal is seccomp-trapped on Android).
func sendCtrlC(cmd *exec.Cmd) error { return interruptCiadpi(cmd.Process) }

func ctrlCHelper(string) int { return 5 }
