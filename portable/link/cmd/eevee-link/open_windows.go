package main

import "os/exec"

// The argument is always a locally generated http://127.0.0.1 URL. Don't
// invoke a command interpreter or inherit any guest-supplied parameters.
func launch(url string) bool {
	return exec.Command("rundll32.exe", "url.dll,FileProtocolHandler", url).Run() == nil
}
