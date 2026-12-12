package resolver

import (
	"bufio"
	"context"
	"encoding/base64"
	"fmt"
	"io"
	"net"
	"net/http"
	"time"
)

// httpConnect dials through an HTTP proxy with CONNECT (RFC 9110, 9.3.6):
// one TCP connection to the proxy per tunnel, the destination named by
// host:port so the proxy resolves it, and Basic authentication when a
// username is set.
type httpConnect struct {
	address  string
	username string
	password string
}

func (h httpConnect) Dial(network, address string) (net.Conn, error) {
	return h.DialContext(context.Background(), network, address)
}

func (h httpConnect) DialContext(ctx context.Context, network, address string) (net.Conn, error) {
	switch network {
	case "tcp", "tcp4", "tcp6":
	default:
		return nil, fmt.Errorf("an HTTP proxy carries TCP only, not %s", network)
	}
	conn, err := proxyForward{}.DialContext(ctx, "tcp", h.address)
	if err != nil {
		return nil, err
	}
	// ctx bounds the exchange with the proxy as well as the connection.
	if deadline, ok := ctx.Deadline(); ok {
		_ = conn.SetDeadline(deadline)
	}
	stop := context.AfterFunc(ctx, func() { _ = conn.SetDeadline(time.Unix(1, 0)) })
	reader, err := h.connect(conn, address)
	if !stop() && err == nil {
		err = ctx.Err()
	}
	if err != nil {
		_ = conn.Close()
		if ctxErr := ctx.Err(); ctxErr != nil {
			return nil, ctxErr
		}
		return nil, fmt.Errorf("HTTP proxy %s: %w", h.address, err)
	}
	_ = conn.SetDeadline(time.Time{})
	if reader.Buffered() > 0 {
		// The destination spoke first, in the same packet as the answer.
		return &bufferedConn{Conn: conn, reader: reader}, nil
	}
	return conn, nil
}

// connect asks the proxy for a tunnel to address on conn.
func (h httpConnect) connect(conn net.Conn, address string) (*bufio.Reader, error) {
	if err := h.writeConnect(conn, address); err != nil {
		return nil, err
	}
	reader := bufio.NewReader(conn)
	resp, err := http.ReadResponse(reader, &http.Request{Method: http.MethodConnect})
	if err != nil {
		return nil, err
	}
	_ = resp.Body.Close()
	switch {
	case resp.StatusCode == http.StatusProxyAuthRequired:
		return nil, fmt.Errorf("the proxy wants a username and password, or other ones (%s)", resp.Status)
	case resp.StatusCode/100 != 2:
		return nil, fmt.Errorf("the proxy refused the tunnel to %s (%s)", address, resp.Status)
	}
	return reader, nil
}

// bufferedConn is a connection whose first bytes were read ahead.
type bufferedConn struct {
	net.Conn
	reader *bufio.Reader
}

func (c *bufferedConn) Read(p []byte) (int, error) { return c.reader.Read(p) }

// writeConnect sends the CONNECT request for address, with the login.
func (h httpConnect) writeConnect(conn net.Conn, address string) error {
	const crlf = "\r\n"
	request := "CONNECT " + address + " HTTP/1.1" + crlf + "Host: " + address + crlf
	if h.username != "" {
		login := base64.StdEncoding.EncodeToString([]byte(h.username + ":" + h.password))
		request += "Proxy-Authorization: Basic " + login + crlf
	}
	request += crlf
	_, err := io.WriteString(conn, request)
	return err
}
