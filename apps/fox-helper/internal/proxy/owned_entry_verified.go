package proxy

import (
	"context"
	"crypto/tls"
	"errors"
	"io"
	"net"
	"net/http"
	"net/url"
	"strings"
	"time"

	"dicodeping/fox/internal/guardian"
	"dicodeping/fox/internal/resolver"
)

var errOwnedPassLifetime = errors.New("Fox entry requires a currently valid Mozilla pass")

type ownedHealthTarget struct {
	url    string
	status int
	body   string
}

// ownedVerifiedFoxEntry never renews its pass through an unowned route.
// Keeping this separate also means existing Fox is unchanged while disabled.
type ownedVerifiedFoxEntry struct {
	session  *ownedH2Session
	exchange ExchangeFunc
	cancel   context.CancelFunc
}

func (x *ownedVerifiedFoxEntry) OpenTunnel(authority string) (net.Conn, error) {
	_, port, err := net.SplitHostPort(authority)
	if err != nil || !PortAllowed(port) {
		return nil, ErrNoUsableSession
	}
	return x.session.OpenTunnel(authority)
}

func (x *ownedVerifiedFoxEntry) OpenUDP(authority, _ string) (UDPTunnel, error) {
	host, port, err := net.SplitHostPort(authority)
	if err != nil {
		return nil, err
	}
	if host == "" {
		return nil, ErrUDPPort
	}
	if port == DNSPort && x.exchange != nil {
		return newDNSUDPTunnel(x.exchange), nil
	}
	if !UDPPortAllowed(port) {
		return nil, ErrUDPPort
	}
	return x.session.OpenUDP(host, port)
}

func (x *ownedVerifiedFoxEntry) IsAlive() bool {
	return x.session != nil && x.session.IsAlive()
}

func (x *ownedVerifiedFoxEntry) Close() error {
	x.cancel()
	return x.session.Close()
}

// openVerifiedOwnedFox checks the same Mozilla pass, upstream TLS, and
// authenticated Fox CONNECT with real tunneled HTTPS before handing ownership
// to the caller. The provider cannot self-assert readiness. No direct
// dial, system proxy, or renewal is reachable from this session.
func openVerifiedOwnedFox(life, setup context.Context, target *url.URL,
	pass *guardian.ProxyPassInfo, timeout time.Duration, dial ownedEntryDial) (*ownedVerifiedFoxEntry, error) {
	return openOwnedFoxWithProbe(life, setup, target, pass, timeout, dial, func(ctx context.Context, s tunnelOpener) error {
		return verifyOwnedFoxHTTPS(ctx, s, []ownedHealthTarget{
			{url: "https://detectportal.firefox.com/success.txt", status: http.StatusOK, body: "success"},
			{url: "https://cp.cloudflare.com/generate_204", status: http.StatusNoContent},
		}, nil)
	})
}

func openOwnedFoxWithProbe(life, setup context.Context, target *url.URL,
	pass *guardian.ProxyPassInfo, timeout time.Duration, dial ownedEntryDial,
	verify func(context.Context, tunnelOpener) error) (*ownedVerifiedFoxEntry, error) {
	now := time.Now()
	if pass == nil || strings.TrimSpace(pass.RawToken) == "" || pass.ExpiresAt().IsZero() ||
		!now.Before(pass.ExpiresAt()) || now.Before(pass.NotBefore()) || verify == nil || timeout <= 0 {
		return nil, errOwnedPassLifetime
	}
	generation, cancel := context.WithDeadline(life, pass.ExpiresAt())
	s, err := dialOwnedEntryUnifiedH2WithSetup(generation, setup, target, pass.RawToken, timeout, dial)
	if err != nil {
		cancel()
		return nil, err
	}
	checked, stop := context.WithTimeout(setup, timeout)
	defer stop()
	entry := &ownedVerifiedFoxEntry{session: s, cancel: cancel}
	entry.exchange = resolver.NewThrough(func(_ context.Context, _, authority string) (net.Conn, error) {
		return entry.OpenTunnel(authority)
	}).Exchange
	if err = verify(checked, entry); err != nil {
		_ = entry.Close()
		return nil, err
	}
	if checked.Err() != nil || generation.Err() != nil {
		_ = entry.Close()
		return nil, errEntryNotReady
	}
	return entry, nil
}

func verifyOwnedFoxHTTPS(ctx context.Context, upstream tunnelOpener, targets []ownedHealthTarget, tlsConfig *tls.Config) error {
	if tlsConfig == nil {
		tlsConfig = &tls.Config{MinVersion: tls.VersionTLS12}
	}
	transport := &http.Transport{
		Proxy: nil, TLSClientConfig: tlsConfig,
		DialContext: func(ctx context.Context, _ string, authority string) (net.Conn, error) {
			return openTunnelContext(ctx, upstream, authority)
		},
	}
	defer transport.CloseIdleConnections()
	client := &http.Client{Transport: transport, CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
	for _, target := range targets {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, target.url, nil)
		if err != nil || req.URL.Scheme != "https" || req.URL.User != nil {
			continue
		}
		res, err := client.Do(req)
		if err != nil {
			continue
		}
		bytes, err := io.ReadAll(io.LimitReader(res.Body, 1025))
		_ = res.Body.Close()
		if err == nil && len(bytes) <= 1024 && res.StatusCode == target.status && strings.TrimSpace(string(bytes)) == target.body {
			return nil
		}
	}
	return errEntryNotReady
}
