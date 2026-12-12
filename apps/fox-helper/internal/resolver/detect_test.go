package resolver

import (
	"bufio"
	"context"
	"errors"
	"net"
	"testing"
	"time"
)

// notAProxy answers anything with a line of its own and closes.
func notAProxy(t *testing.T) string {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			_, _ = c.Write([]byte("hello\n"))
			_ = c.Close()
		}
	}()
	return ln.Addr().String()
}

// Which kind a proxy speaks is found out, and the proxy of no kind given
// is used as what it speaks.
func TestDetectProxy(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()
	socks := fakeSOCKS5(t, "u", "p")
	httpProxy := fakeHTTPProxy(t, "u", "p")
	for _, c := range []struct {
		name          string
		address       string
		socks5, http_ bool
	}{
		{"SOCKS5", socks, true, false},
		{"HTTP", httpProxy, false, true},
	} {
		s, h, err := DetectProxy(ctx, c.address, "u", "p")
		if err != nil || s != c.socks5 || h != c.http_ {
			t.Errorf("%s: socks5=%t http=%t err=%v", c.name, s, h, err)
			continue
		}
		dial, err := NewProxyDialer("", c.address, "u", "p")
		if err != nil {
			t.Fatal(err)
		}
		conn, err := dial.DialContext(ctx, "tcp", "server.invalid:2499")
		if err != nil {
			t.Errorf("%s: %v", c.name, err)
			continue
		}
		line, err := bufio.NewReader(conn).ReadString('\n')
		_ = conn.Close()
		if err != nil || line != "server.invalid:2499\n" {
			t.Errorf("%s: the proxy got %q (%v)", c.name, line, err)
		}
	}
	if _, _, err := DetectProxy(ctx, notAProxy(t), "", ""); !errors.Is(err, ErrNotAProxy) {
		t.Errorf("not a proxy: %v", err)
	}
	ln, _ := net.Listen("tcp", "127.0.0.1:0")
	gone := ln.Addr().String()
	_ = ln.Close()
	if _, _, err := DetectProxy(ctx, gone, "", ""); err == nil || errors.Is(err, ErrNotAProxy) {
		t.Errorf("nothing there: %v", err)
	}
}
