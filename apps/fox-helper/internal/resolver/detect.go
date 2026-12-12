package resolver

import (
	"bufio"
	"context"
	"errors"
	"net"
	"net/http"
	"sync/atomic"
	"time"

	"golang.org/x/net/proxy"
)

// ErrNotAProxy is a server that speaks neither SOCKS5 nor HTTP CONNECT.
var ErrNotAProxy = errors.New("not a SOCKS5 or HTTP proxy")

// probeTimeout bounds each of DetectProxy's two questions, which it asks
// at once; socksAnswerWait and httpAnswerWait are how long each answer may
// take once the connection is open.
const (
	probeTimeout    = 8 * time.Second
	socksAnswerWait = 3 * time.Second
	httpAnswerWait  = 5 * time.Second
)

// probeTarget is the destination the HTTP question names; nothing is sent
// to it.
const probeTarget = "www.cloudflare.com:443"

// DetectProxy asks the server at address, on a connection each, whether it
// speaks SOCKS5 (a greeting answered as SOCKS5 answers it) and HTTP CONNECT
// (a CONNECT answered with a tunnel, or with 407 for a login); a "mixed"
// port speaks both. err is why neither answered: the server could not be
// reached, or ErrNotAProxy.
func DetectProxy(ctx context.Context, address, username, password string) (socks5, http bool, err error) {
	return detect(ctx, address, username, password, false)
}

// detect is DetectProxy; firstSOCKS stops at a SOCKS5 answer, without
// waiting for the HTTP one (a connection needs one kind, not both).
func detect(ctx context.Context, address, username, password string, firstSOCKS bool) (socks5, http bool, err error) {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	type answer struct {
		ok  bool
		err error
	}
	httpAnswer := make(chan answer, 1)
	go func() {
		ok, err := probeHTTP(ctx, address, username, password)
		httpAnswer <- answer{ok, err}
	}()
	socks5, socksErr := probeSOCKS5(ctx, address, username)
	if socks5 && firstSOCKS {
		return true, false, nil
	}
	h := <-httpAnswer
	switch {
	case socks5 || h.ok:
		return socks5, h.ok, nil
	case socksErr != nil && h.err != nil:
		return false, false, socksErr
	}
	return false, false, ErrNotAProxy
}

// probeSOCKS5 sends a SOCKS5 greeting; err is a server that was not
// reached, or did not answer.
func probeSOCKS5(ctx context.Context, address, username string) (bool, error) {
	ctx, cancel := context.WithTimeout(ctx, probeTimeout)
	defer cancel()
	conn, err := proxyForward{}.DialContext(ctx, "tcp", address)
	if err != nil {
		return false, err
	}
	defer conn.Close()
	defer context.AfterFunc(ctx, func() { _ = conn.SetDeadline(time.Unix(1, 0)) })()
	deadline, _ := ctx.Deadline()
	_ = conn.SetDeadline(deadline)
	greeting := []byte{5, 1, 0} // no login
	if username != "" {
		greeting = []byte{5, 2, 0, 2} // or username and password
	}
	if _, err := conn.Write(greeting); err != nil {
		return answeredNot(err)
	}
	// A SOCKS5 server answers at once; an HTTP one waits for the rest of a
	// request line that never comes.
	_ = conn.SetReadDeadline(time.Now().Add(socksAnswerWait))
	answer := make([]byte, 2)
	if _, err := conn.Read(answer); err != nil {
		return answeredNot(err)
	}
	return answer[0] == 5, nil
}

// probeHTTP asks for a tunnel with CONNECT; a tunnel, or a demand for a
// login, is an HTTP proxy, anything else (an ordinary web server) is not.
func probeHTTP(ctx context.Context, address, username, password string) (bool, error) {
	ctx, cancel := context.WithTimeout(ctx, probeTimeout)
	defer cancel()
	conn, err := proxyForward{}.DialContext(ctx, "tcp", address)
	if err != nil {
		return false, err
	}
	defer conn.Close()
	defer context.AfterFunc(ctx, func() { _ = conn.SetDeadline(time.Unix(1, 0)) })()
	deadline, _ := ctx.Deadline()
	_ = conn.SetDeadline(deadline)
	h := httpConnect{address: address, username: username, password: password}
	if err := h.writeConnect(conn, probeTarget); err != nil {
		return answeredNot(err)
	}
	// An HTTP proxy answers a CONNECT quickly, with a tunnel or a refusal;
	// a SOCKS5 server may wait for bytes that make sense to it.
	_ = conn.SetReadDeadline(time.Now().Add(httpAnswerWait))
	resp, err := http.ReadResponse(bufio.NewReader(conn), &http.Request{Method: http.MethodConnect})
	if err != nil {
		return answeredNot(err)
	}
	_ = resp.Body.Close()
	return resp.StatusCode/100 == 2 || resp.StatusCode == http.StatusProxyAuthRequired, nil
}

// answeredNot is a probe's result when the server was reached but the
// exchange failed: a closed or reset connection, or an answer that is not
// the protocol's, is a server that does not speak it; a timeout stays an
// error (a slow or distant server, or the caller gave up).
func answeredNot(err error) (bool, error) {
	var timeout interface{ Timeout() bool }
	if errors.As(err, &timeout) && timeout.Timeout() {
		return false, err
	}
	return false, nil
}

// autoProxy finds out at its first connection which of SOCKS5 and HTTP
// CONNECT its proxy speaks, SOCKS5 first, and keeps to it until a
// connection through it fails.
type autoProxy struct {
	address, username, password string
	dial                        atomic.Pointer[proxy.ContextDialer]
}

func (a *autoProxy) Dial(network, address string) (net.Conn, error) {
	return a.DialContext(context.Background(), network, address)
}

func (a *autoProxy) DialContext(ctx context.Context, network, address string) (net.Conn, error) {
	d := a.dial.Load()
	if d == nil {
		socks5, http, err := detect(ctx, a.address, a.username, a.password, true)
		if err != nil {
			return nil, err
		}
		var dial proxy.ContextDialer = httpConnect{address: a.address, username: a.username, password: a.password}
		if socks5 || !http {
			if dial, err = socks5Dialer(a.address, a.username, a.password); err != nil {
				return nil, err
			}
		}
		d = &dial
		a.dial.Store(d)
	}
	conn, err := (*d).DialContext(ctx, network, address)
	if err != nil {
		a.dial.CompareAndSwap(d, nil) // ask again next time: it may be another proxy now
	}
	return conn, err
}
