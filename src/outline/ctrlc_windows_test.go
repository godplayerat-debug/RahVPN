//go:build windows

package main

import (
	"os"
	"os/exec"
	"strconv"
	"syscall"
	"time"
)

var (
	kernel32                     = syscall.NewLazyDLL("kernel32.dll")
	procFreeConsole              = kernel32.NewProc("FreeConsole")
	procAttachConsole            = kernel32.NewProc("AttachConsole")
	procSetConsoleCtrlHandler    = kernel32.NewProc("SetConsoleCtrlHandler")
	procGenerateConsoleCtrlEvent = kernel32.NewProc("GenerateConsoleCtrlEvent")
)

const createNewConsole = 0x00000010

// setNewConsole gives ciadpi its own hidden console (the app starts rah-outline with CreateNoWindow, ciadpi shares it).
func setNewConsole(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: createNewConsole, HideWindow: true}
}

// sendCtrlC does what the app does on disconnect (Proc.SendCtrlC): a separate short-lived process attaches to the
// target's console and raises CTRL_C_EVENT there, so this test process's console state never changes.
func sendCtrlC(cmd *exec.Cmd) error {
	self, err := os.Executable()
	if err != nil {
		return err
	}
	h := exec.Command(self, "-test.run=^$")
	h.Env = append(os.Environ(), "RAH_CTRLC_PID="+strconv.Itoa(cmd.Process.Pid))
	h.SysProcAttr = &syscall.SysProcAttr{CreationFlags: createNewConsole, HideWindow: true}
	if err := h.Start(); err != nil {
		return err
	}
	ch := make(chan error, 1)
	go func() { ch <- h.Wait() }()
	select {
	case <-ch:
	case <-time.After(5 * time.Second):
		h.Process.Kill()
	}
	return nil
}

func ctrlCHelper(pid string) int {
	n, err := strconv.Atoi(pid)
	if err != nil {
		return 5
	}
	procFreeConsole.Call()
	if r, _, _ := procAttachConsole.Call(uintptr(n)); r == 0 {
		return 1
	}
	procSetConsoleCtrlHandler.Call(0, 1) // this helper ignores the Ctrl+C it raises
	if r, _, _ := procGenerateConsoleCtrlEvent.Call(0, 0); r == 0 {
		return 2
	}
	return 0
}
