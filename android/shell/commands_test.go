package main

import (
	"context"
	"io"
	"strings"
	"testing"
	"time"
)

func TestTools(t *testing.T) {
	for _, test := range []struct {
		cmd, input, want string
		code             int
	}{
		{"cat", "伊布\n你好", "伊布\n你好", 0},
		{"sort -nru", "3\n10\n-5\n3\n", "10\n3\n-5\n", 0},
		{"sort -nu", "1 a\n02 b\n1 c\n", "1 a\n02 b\n", 0},
		{"sort -u", "b\na\nb\na", "a\nb\n", 0},
		{"uniq -c", "a\na\nb\na", "      2 a\n      1 b\n      1 a\n", 0},
		{"wc", "你 好\n", "1 2 8\n", 0},
		{"wc -lwmc", "你 好\n", "1 2 4 8\n", 0},
		{"wc -m", "🌸", "1\n", 0},
		{"grep -in ^a", "Aa\nB\naa\n", "1:Aa\n3:aa\n", 0},
		{"grep -vc abc", "abc\nb\n", "1\n", 0},
		{"grep -c abc", "", "0\n", 1},
		{"grep abc", "a", "", 1},
		{"head -n2", "a\nb\nc", "a\nb\n", 0},
		{"head -n 0", "a\nb\nc", "", 0},
		{"tail -n 2", "a\nb\nc", "b\nc", 0},
		{"tail -n1", "a\nb\nc\n", "c\n", 0},
		{"tr [:lower:] [:upper:]", "aaBBc", "AABBC", 0},
		{"tr -d 0-9", "你好42", "你好", 0},
		{"tr , \\n", "1,2", "1\n2", 0},
		{"cut -d , -f 2", "a,b,c\none", "b\none\n", 0},
		{"cut -d： -f1,3-", "一：二：三：四\n", "一：三：四\n", 0},
		{"cut -f 2", "a\tb\tc\n", "b\n", 0},
		{"seq 3", "", "1\n2\n3\n", 0},
		{"seq 3 -2 -1", "", "3\n1\n-1\n", 0},
		{"seq 9223372036854775807 9223372036854775807", "", "9223372036854775807\n", 0},
		{"sleep 0", "", "", 0},
		{"date -u +%z", "", "+0000\n", 0},
		{"help", "", toolHelp, 0},
	} {
		t.Run(test.cmd, func(t *testing.T) {
			var out, diagnostic strings.Builder
			code := runTool(context.Background(), strings.Fields(test.cmd), strings.NewReader(test.input), &out, &diagnostic)
			if code != test.code || out.String() != test.want || diagnostic.Len() != 0 {
				t.Errorf("got %d, %q, %q; want %d, %q", code, out.String(), diagnostic.String(), test.code, test.want)
			}
		})
	}
}

func TestToolRejectsInvalidArgs(t *testing.T) {
	for _, cmd := range []string{"cat /etc/foo", "cat -- /tmp/file", "grep x filename", "tr -d", "tr z-a a", "grep (", "wc -x", "seq 1 0 3", "sleep -1", "head -n", "cut -f 2-1", "date +%q", "/system/bin/sh"} {
		var msg strings.Builder
		expected := 2
		if cmd == "/system/bin/sh" {
			expected = 127
		}
		if code := runTool(context.Background(), strings.Fields(cmd), strings.NewReader(""), io.Discard, &msg); code != expected || msg.Len() == 0 {
			t.Errorf("invalid %q returned %d, %q", cmd, code, msg.String())
		}
	}
}

func TestToolBounds(t *testing.T) {
	for _, test := range []struct{ cmd, input string }{
		{"cat", strings.Repeat("a", toolLimit+1)},
		{"seq 9999999999", ""},
		{"tr a 界", strings.Repeat("a", toolLimit/2)},
	} {
		var out, msg strings.Builder
		code := runTool(context.Background(), strings.Fields(test.cmd), strings.NewReader(test.input), &out, &msg)
		if code != 2 || !strings.Contains(msg.String(), "1 MiB") || out.Len() > toolLimit {
			t.Errorf("limits for %q: %d bytes, %d, %q", test.cmd, out.Len(), code, msg.String())
		}
	}
}

func TestToolCancellation(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Millisecond)
	defer cancel()
	if status := runTool(ctx, []string{"sleep", "1"}, strings.NewReader(""), io.Discard, io.Discard); status != 130 {
		t.Fatalf("got %d, want 130 on cancellation", status)
	}
}
