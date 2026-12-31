// The Activity serializes open and close. A waiter for an old Activity must
// never finish a new one, even if Android recreates it during startup.
package main

import "C"

import (
	"strings"
	"sync"

	"ime.eevee/link"
)

var panels sync.Map // int64 Activity ID -> *link.Panel

//export OpenPanel
func OpenPanel(id C.longlong, addresses *C.char, guest C.int) *C.char {
	var panel *link.Panel
	var err error
	if guest != 0 {
		panel, err = link.OpenGuest(C.GoString(addresses))
	} else {
		panel, err = link.Open(strings.Fields(C.GoString(addresses)))
	}
	if err != nil {
		return nil
	}
	panels.Store(int64(id), panel)
	return C.CString(panel.URL())
}

//export WaitPanel
func WaitPanel(id C.longlong) {
	if panel, ok := panels.Load(int64(id)); ok {
		<-panel.(*link.Panel).Done()
	}
}

//export ClosePanel
func ClosePanel(id C.longlong) {
	if panel, ok := panels.LoadAndDelete(int64(id)); ok {
		panel.(*link.Panel).Close()
	}
}

func main() {}
