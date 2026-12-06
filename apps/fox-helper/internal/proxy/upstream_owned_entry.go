package proxy

import (
	"context"
	"errors"
	"net"
	"net/url"
	"strings"
	"time"
)

// ownedEntryDial must hand back a fresh stream owned by the verified provider
// instance, limited to exactly the authority requested here. It must not
// resolve through a different network, reconnect itself, or fall back.
type ownedEntryDial func(context.Context, string) (net.Conn, error)

var errOwnedEntryUnavailable = errors.New("owned Fox entry is unavailable")

// dialOwnedEntryH2 is a separate, not-default entry into the existing Fox
// HTTP/2 session. The provider only carries encrypted bytes; Mozilla's
// authenticated TLS endpoint still accepts CONNECT and owns the egress.
// Neither legacy dialers nor the Firefox hello selector are changed here.
func dialOwnedEntryH2(lifetime context.Context, proxyURL *url.URL, token string, timeout time.Duration, dial ownedEntryDial) (*h2ProxySession, error) {
	return dialOwnedEntryH2WithSetup(lifetime, lifetime, proxyURL, token, timeout, dial)
}

func dialOwnedEntryH2WithSetup(lifetime, attempt context.Context, proxyURL *url.URL, token string, timeout time.Duration, dial ownedEntryDial) (*h2ProxySession, error) {
	if dial == nil || proxyURL == nil || proxyURL.Scheme != "https" ||
		proxyURL.User != nil || proxyURL.Opaque != "" || proxyURL.Hostname() == "" ||
		(proxyURL.Port() != "" && proxyURL.Port() != "443" && proxyURL.Port() != "2499") ||
		strings.TrimSpace(token) == "" || timeout <= 0 {
		return nil, errOwnedEntryUnavailable
	}
	host := proxyURL.Hostname()
	port := proxyURL.Port()
	if port == "" {
		port = "443"
	}
	authority := net.JoinHostPort(host, port)
	setup, cancel := context.WithTimeout(attempt, timeout)
	defer cancel()

	if setup.Err() != nil {
		return nil, setup.Err()
	}
	dialed, err := dial(setup, authority)
	if err != nil {
		if dialed != nil {
			_ = dialed.Close()
		}
		return nil, err
	}
	if dialed == nil {
		return nil, errOwnedEntryUnavailable
	}
	raw := newWatchedConn(dialed)
	secured, err := goHandshake(setup, raw, host)
	if err != nil {
		_ = raw.Close()
		return nil, err
	}
	transport, err := newUpstreamH2Transport()
	if err != nil {
		_ = secured.Close()
		return nil, err
	}
	cc, err := transport.NewClientConn(secured)
	if err != nil {
		_ = secured.Close()
		return nil, err
	}
	if err := cc.Ping(setup); err != nil {
		_ = cc.Close()
		_ = secured.Close()
		return nil, err
	}
	if err := lifetime.Err(); err != nil {
		_ = cc.Close()
		_ = secured.Close()
		return nil, err
	}

	life, stop := context.WithCancel(lifetime)
	session := &h2ProxySession{
		raw: secured, cc: cc, watched: raw, opened: time.Now(),
		proxyHost: authority, token: token, timeout: timeout,
	}
	release := make(chan struct{})
	session.stopKeepAlive = func() {
		stop()
		close(release)
	}
	session.alive.Store(true)
	go session.runKeepAlive(life)
	go func() {
		select {
		case <-lifetime.Done():
			_ = session.Close()
		case <-release:
		}
	}()
	return session, nil
}
