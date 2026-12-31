// Command eevee-link is an independent preview. Closing it stops all rooms.
package main

import (
	"flag"
	"fmt"
	"ime.eevee/link"
	"os"
	"os/signal"
)

func main() {
	manual := flag.Bool("no-browser", false, "print the local operator URL instead of opening a browser")
	offline := flag.Bool("loopback", false, "only allow a room on this computer")
	flag.Parse()
	var ips []string
	if *offline {
		ips = []string{}
	}
	p, err := link.Open(ips)
	if err != nil {
		fmt.Fprintln(os.Stderr, "无法启动伊布互联，请检查本机网络。", err)
		os.Exit(1)
	}
	defer p.Close()
	quit := make(chan os.Signal, 1)
	signal.Notify(quit, os.Interrupt)
	fmt.Println("EEVEE Link  /  伊布互联 · 联机预览")
	fmt.Println("保持此窗口打开。按 Ctrl+C 退出并解散房间。")
	if *manual || !launch(p.URL()) {
		fmt.Println("请在本机浏览器打开以下管理地址。请勿转发，只分享房间二维码。")
		fmt.Println(p.URL())
	}
	select {
	case <-quit:
	case <-p.Done():
	}
}
