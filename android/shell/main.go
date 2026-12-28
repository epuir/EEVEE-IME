package main

/*
#include <stdlib.h>
*/
import "C"

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"io/fs"
	"strings"
	"sync"
	"time"
	"unsafe"

	"mvdan.cc/sh/v3/expand"
	"mvdan.cc/sh/v3/interp"
	"mvdan.cc/sh/v3/syntax"
)

// The interpreter and its builtins stay inside the Android isolated UID.
// No fallback to os/exec or a host directory when a tool is missing.
type transcript struct {
	sync.Mutex
	data      bytes.Buffer
	truncated bool
}

func (t *transcript) Write(data []byte) (int, error) {
	t.Lock()
	defer t.Unlock()
	room := 65536 - t.data.Len()
	if len(data) > room {
		t.truncated = true
		n, _ := t.data.Write(data[:room])
		return n, io.ErrShortWrite
	}
	return t.data.Write(data)
}

func (t *transcript) WriteString(s string) (int, error) { return t.Write([]byte(s)) }

func command(ctx context.Context, args []string) error {
	streams := interp.HandlerCtx(ctx)
	if code := runTool(ctx, args, streams.Stdin, streams.Stdout, streams.Stderr); code != 0 {
		return interp.ExitStatus(code)
	}
	return nil
}

func evaluate(script, input string) (int, string) {
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	tree, err := syntax.NewParser().Parse(strings.NewReader(script), "shell")
	if err != nil {
		return 2, err.Error()
	}
	output := &transcript{}
	runner, err := interp.New(
		interp.Env(expand.ListEnviron("HOME=/", "PATH=/", "LANG=C.UTF-8", "USER=eevee")),
		interp.Dir("/"), interp.StdIO(strings.NewReader(input), output, output),
		interp.CallHandler(func(ctx context.Context, args []string) ([]string, error) {
			if len(args) == 1 && args[0] == "help" {
				return []string{"printf", "%s", toolHelp}, nil
			}
			return args, nil
		}),
		interp.ExecHandler(command),
		interp.OpenHandler(func(context.Context, string, int, fs.FileMode) (io.ReadWriteCloser, error) {
			return nil, fs.ErrPermission
		}),
		interp.StatHandler(func(context.Context, string, bool) (fs.FileInfo, error) {
			return nil, fs.ErrPermission
		}),
		interp.AccessHandler(func(context.Context, string, interp.AccessMode) error { return fs.ErrPermission }),
		interp.ReadDirHandler2(func(context.Context, string) ([]fs.DirEntry, error) { return nil, fs.ErrPermission }),
		interp.ProcSubstHandler(func(context.Context, syntax.ProcOperator) (*interp.ProcSubstFile, error) {
			return nil, fs.ErrPermission
		}),
	)
	if err != nil {
		return 1, err.Error()
	}
	err = runner.Run(ctx, tree)
	output.Lock()
	defer output.Unlock()
	if output.truncated {
		return 1, output.data.String() + "\n… 输出已截断"
	}
	var status interp.ExitStatus
	if err != nil && !errors.As(err, &status) {
		return 1, output.data.String() + "\n" + err.Error()
	}
	return int(status), output.data.String()
}

//export RunScript
func RunScript(src unsafe.Pointer, n C.int, in unsafe.Pointer, m C.int, size *C.int) unsafe.Pointer {
	status, text := evaluate(C.GoStringN((*C.char)(src), n), C.GoStringN((*C.char)(in), m))
	b := []byte(fmt.Sprintf("%d\n%s", status, text))
	*size = C.int(len(b))
	return C.CBytes(b)
}

func main() {}
