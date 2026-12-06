// Package entry is an isolated lifecycle experiment, not part of Fox.
package entry

import (
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"net/netip"
	"strings"
	"sync"
	"time"
)

var (
	ErrClosed   = errors.New("entry stopped")
	ErrNotReady = errors.New("entry not ready")
	ErrPolicy   = errors.New("entry route not permitted")
	ErrProvider = errors.New("entry provider unavailable")
)

// Provider identifies a SOCKS listener already owned by a trusted supervisor.
// SOCKS username/password authenticate the client to the provider, not the
// provider to the client. A real opener must separately attest ownership of
// the registered listener, e.g. by inheriting a private connected channel.
type Provider struct {
	Endpoint netip.AddrPort
	User     string
	Secret   string
	Ready    <-chan struct{}
	Done     <-chan struct{}
}

type Entry struct {
	p        Provider
	allowed  map[string]struct{}
	lifetime context.Context
	stop     context.CancelFunc
	lock     sync.Mutex
	closed   bool
	active   map[net.Conn]struct{}
}

func New(parent context.Context, p Provider, allowedHosts []string) (*Entry, error) {
	ep := p.Endpoint
	if !ep.IsValid() || ep.Port() == 0 ||
		(ep.Addr() != netip.MustParseAddr("127.0.0.1") && ep.Addr() != netip.IPv6Loopback()) ||
		len(p.User) == 0 || len(p.User) > 255 || len(p.Secret) == 0 || len(p.Secret) > 255 ||
		p.Ready == nil || p.Done == nil || len(allowedHosts) == 0 {
		return nil, ErrPolicy
	}
	allowed := make(map[string]struct{}, len(allowedHosts))
	for _, host := range allowedHosts {
		if !dnsHost(host) {
			return nil, ErrPolicy
		}
		allowed[host] = struct{}{}
	}
	lifetime, stop := context.WithCancel(parent)
	e := &Entry{p: p, allowed: allowed, lifetime: lifetime, stop: stop, active: map[net.Conn]struct{}{}}
	go func() {
		select {
		case <-e.p.Done:
		case <-lifetime.Done():
		}
		e.Close()
	}()
	return e, nil
}

func dnsHost(host string) bool {
	if len(host) < 3 || len(host) > 253 || !strings.Contains(host, ".") {
		return false
	}
	if _, err := netip.ParseAddr(host); err == nil {
		return false
	}
	for _, label := range strings.Split(host, ".") {
		if len(label) == 0 || len(label) > 63 || label[0] == '-' || label[len(label)-1] == '-' {
			return false
		}
		for _, c := range label {
			if !(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-') {
				return false
			}
		}
	}
	return true
}

func (e *Entry) Close() {
	e.stop()
	e.lock.Lock()
	if e.closed {
		e.lock.Unlock()
		return
	}
	e.closed = true
	active := e.active
	e.active = nil
	e.lock.Unlock()
	for conn := range active {
		_ = conn.Close()
	}
}

func (e *Entry) status() error {
	select {
	case <-e.lifetime.Done():
		return ErrClosed
	default:
	}
	select {
	case <-e.p.Done:
		return ErrClosed
	default:
	}
	select {
	case <-e.p.Ready:
		return nil
	default:
		return ErrNotReady
	}
}

// DialContext has no direct route, resolver, external relay or fallback dialer.
// The caller still owns end-to-end TLS validation, ALPN and original authority.
func (e *Entry) DialContext(ctx context.Context, network, address string) (net.Conn, error) {
	host, port, err := net.SplitHostPort(address)
	if _, ok := e.allowed[host]; err != nil || network != "tcp" || port != "443" || !ok {
		return nil, ErrPolicy
	}
	if err := e.status(); err != nil {
		return nil, err
	}
	setup, cancel := context.WithTimeout(ctx, 3*time.Second)
	defer cancel()
	stopLifetimeCancellation := context.AfterFunc(e.lifetime, cancel)
	defer stopLifetimeCancellation()
	conn, err := (&net.Dialer{}).DialContext(setup, "tcp", e.p.Endpoint.String())
	if err != nil {
		return nil, e.routeError(setup)
	}
	stopHandshakeCancellation := context.AfterFunc(setup, func() { _ = conn.Close() })
	defer stopHandshakeCancellation()
	if err := socksConnect(conn, e.p.User, e.p.Secret, host); err != nil {
		_ = conn.Close()
		return nil, e.routeError(setup)
	}
	if !stopHandshakeCancellation() || setup.Err() != nil {
		_ = conn.Close()
		return nil, e.routeError(setup)
	}
	e.lock.Lock()
	defer e.lock.Unlock()
	if e.closed || e.status() != nil {
		_ = conn.Close()
		return nil, ErrClosed
	}
	e.active[conn] = struct{}{}
	return &ownedConn{Conn: conn, e: e}, nil
}

func (e *Entry) routeError(ctx context.Context) error {
	if errors.Is(e.status(), ErrClosed) {
		return ErrClosed
	}
	if err := ctx.Err(); err != nil {
		return err
	}
	// Do not echo provider replies or authentication data to presentation/logs.
	return ErrProvider
}

type ownedConn struct {
	net.Conn
	e *Entry
}

func (c *ownedConn) Close() error {
	c.e.lock.Lock()
	delete(c.e.active, c.Conn)
	c.e.lock.Unlock()
	return c.Conn.Close()
}

func socksConnect(conn net.Conn, user, secret, domain string) error {
	if err := exchange(conn, []byte{5, 1, 2}, []byte{5, 2}); err != nil {
		return err
	}
	auth := append([]byte{1, byte(len(user))}, user...)
	auth = append(append(auth, byte(len(secret))), secret...)
	err := exchange(conn, auth, []byte{1, 0})
	clear(auth)
	if err != nil {
		return err
	}
	request := append([]byte{5, 1, 0, 3, byte(len(domain))}, domain...)
	request = binary.BigEndian.AppendUint16(request, 443)
	if err := writeAll(conn, request); err != nil {
		return err
	}
	header := make([]byte, 4)
	if _, err := io.ReadFull(conn, header); err != nil || header[0] != 5 || header[1] != 0 || header[2] != 0 {
		return ErrProvider
	}
	var size int
	switch header[3] {
	case 1:
		size = 4
	case 4:
		size = 16
	case 3:
		var length [1]byte
		if _, err := io.ReadFull(conn, length[:]); err != nil || length[0] == 0 {
			return ErrProvider
		}
		size = int(length[0])
	default:
		return ErrProvider
	}
	_, err = io.CopyN(io.Discard, conn, int64(size)+2)
	return err
}

func writeAll(w io.Writer, payload []byte) error {
	n, err := w.Write(payload)
	if err == nil && n != len(payload) {
		return io.ErrShortWrite
	}
	return err
}

func exchange(conn net.Conn, request, want []byte) error {
	if err := writeAll(conn, request); err != nil {
		return err
	}
	response := make([]byte, len(want))
	if _, err := io.ReadFull(conn, response); err != nil || string(response) != string(want) {
		return ErrProvider
	}
	return nil
}
