package resolver

import (
	"bufio"
	"context"
	"encoding/base64"
	"fmt"
	"net"
	"net/http"
	"strings"
	"testing"
	"time"
)

// fakeHTTPProxy serves CONNECT with a login: it refuses a wrong one with
// 407, a target of refuse.invalid with 403, and answers each tunnel with the
// target it asked for, in the same write as its 200, as a fast server's
// first bytes may come.
func fakeHTTPProxy(t *testing.T, user, password string) string {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = ln.Close() })
	want := "Basic " + base64.StdEncoding.EncodeToString([]byte(user+":"+password))
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func() {
				defer c.Close()
				req, err := http.ReadRequest(bufio.NewReader(c))
				if err != nil || req.Method != http.MethodConnect {
					return
				}
				switch {
				case req.Header.Get("Proxy-Authorization") != want:
					_, _ = fmt.Fprint(c, "HTTP/1.1 407 Proxy Authentication Required\r\nContent-Length: 0\r\n\r\n")
				case strings.HasPrefix(req.Host, "refuse.invalid:"):
					_, _ = fmt.Fprint(c, "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n")
				default:
					_, _ = fmt.Fprintf(c, "HTTP/1.1 200 Connection established\r\n\r\n%s\n", req.Host)
				}
			}()
		}
	}()
	return ln.Addr().String()
}

// Through an HTTP proxy the name goes to the proxy, unresolved, with the
// login; what the destination sent with the proxy's answer is not lost.
func TestHTTPConnect(t *testing.T) {
	t.Cleanup(func() { _ = SetUpstreamProxy("socks5", "", "", "") })
	addr := fakeHTTPProxy(t, "u", "p")
	if err := SetUpstreamProxy("http", addr, "u", "p"); err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	c, err := Dial(ctx, "tcp", "server.invalid:2499")
	if err != nil {
		t.Fatal(err)
	}
	line, err := bufio.NewReader(c).ReadString('\n')
	_ = c.Close()
	if err != nil || line != "server.invalid:2499\n" {
		t.Fatalf("the proxy got %q (%v)", line, err)
	}

	if _, err := Dial(ctx, "tcp", "refuse.invalid:443"); err == nil || !strings.Contains(err.Error(), "403") {
		t.Fatalf("a refused tunnel: %v", err)
	}
	if _, err := Dial(ctx, "udp", "server.invalid:443"); err == nil {
		t.Fatal("UDP through an HTTP proxy")
	}
	wrong, err := NewProxyDialer("http", addr, "u", "wrong")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := wrong.DialContext(ctx, "tcp", "server.invalid:2499"); err == nil || !strings.Contains(err.Error(), "username and password") {
		t.Fatalf("a wrong login: %v", err)
	}
	if _, err := NewProxyDialer("ftp", addr, "", ""); err == nil {
		t.Fatal("an unknown kind")
	}
}
