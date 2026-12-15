//go:build !windows

package main

import (
	"os"
	"os/exec"
)

func setNewConsole(cmd *exec.Cmd) {}

// sendCtrlC: on Linux/Android ciadpi gets SIGINT (what Ctrl+C or rah-outline's cmd.Cancel sends).
func sendCtrlC(cmd *exec.Cmd) error { return cmd.Process.Signal(os.Interrupt) }

func ctrlCHelper(string) int { return 5 }
