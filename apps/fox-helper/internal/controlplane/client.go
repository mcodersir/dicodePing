// Package controlplane owns the shared HTTP client for every control-plane
// API request (Firefox Accounts, Guardian, Remote Settings). It is kept
// separate from the data-plane CONNECT sessions and from http.DefaultClient.
package controlplane

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/cookiejar"
	"net/url"
	"sync/atomic"
	"time"

	utls "github.com/refraction-networking/utls"
	"golang.org/x/net/http2"

	"dicodeping/fox/internal/firefoxtls"
	"dicodeping/fox/internal/hellosplit"
	"dicodeping/fox/internal/resolver"
)

const (
	clientTimeout      = 30 * time.Second
	dialTimeout        = 30 * time.Second
	handshakeTimeout   = 10 * time.Second
	directHTTP2Timeout = 8 * time.Second
	errorBodyLogLimit  = 16 * 1024
)

// defaultTransport is Go's default transport with its connections resolved
// through the configured DNS servers (package resolver), and without
// HTTP_PROXY and HTTPS_PROXY: another program's proxy left in the
// environment (v2rayN's 127.0.0.1:10808), not running, refused every
// sign-in and Guardian request, which then read as Mozilla being blocked.
// The user's own relay is network.api_relay. Its TLS starts with
// Firefox's hello (firefoxTLS).
var defaultTransport = func() *http.Transport {
	t := http.DefaultTransport.(*http.Transport).Clone()
	t.Proxy = nil
	t.DialContext = DialContext
	t.DialTLSContext = firefoxTLS(DialContext, handshakeTimeout)
	return t
}()

// QuickTransport is the default transport that gives up on a server it
// cannot connect to within wait (the connection and TLS each; the name has
// its own time, resolver.DialWithin): the user's relay is tried then
// (service.relayFallback), rather than waiting for the default's half a
// minute.
func QuickTransport(wait time.Duration) *http.Transport {
	return quickTransport(wait, hellosplit.Wrap)
}

// QuickTransportWithMode fixes the ClientHello mode for an individual route.
func QuickTransportWithMode(wait time.Duration, mode string) *http.Transport {
	return quickTransport(wait, func(conn net.Conn) net.Conn { return hellosplit.WrapMode(conn, mode) })
}

// QuickTransportTo is QuickTransportWithMode sending every connection to a
// fixed TCP address instead of the one the request names. Only the address
// changes: the hello is still Firefox's and still carries the request's own
// server name, so the server sees the client it always sees.
func QuickTransportTo(wait time.Duration, mode, address string) *http.Transport {
	t := QuickTransportWithMode(wait, mode)
	resolve := t.DialContext
	t.DialContext = func(ctx context.Context, network, _ string) (net.Conn, error) {
		return resolve(ctx, network, address)
	}
	// Rebuilt on the fixed dialer, and after it: firefoxTLS captures the
	// dialer it is given, so wrapping the old one would still resolve the
	// request's own address.
	t.DialTLSContext = firefoxTLS(t.DialContext, wait)
	return t
}

func quickTransport(wait time.Duration, wrap func(net.Conn) net.Conn) *http.Transport {
	t := defaultTransport.Clone()
	t.DialContext = func(ctx context.Context, network, address string) (net.Conn, error) {
		ctx, cancel := context.WithTimeout(ctx, dialTimeout)
		defer cancel()
		conn, err := resolver.DialWithin(ctx, wait, network, address)
		if err != nil {
			return nil, err
		}
		return wrap(conn), nil
	}
	t.DialTLSContext = firefoxTLS(t.DialContext, wait)
	t.TLSHandshakeTimeout = wait
	return t
}

// firefoxSessions lets a new connection to a server resume its TLS session.
var trustRoots atomic.Pointer[x509.CertPool]

func SetRoots(roots *x509.CertPool) { trustRoots.Store(roots) }

var firefoxSessions = utls.NewLRUClientSessionCache(64)

// firefoxTLS connects with connect and completes TLS with desktop Firefox's
// hello within wait, the way to Mozilla's servers looking like the Firefox
// the User-Agent names (package firefoxtls). It offers HTTP/1.1 alone:
// net/http speaks HTTP/2 only over its own TLS.
func firefoxTLS(connect func(ctx context.Context, network, address string) (net.Conn, error), wait time.Duration) func(ctx context.Context, network, address string) (net.Conn, error) {
	return func(ctx context.Context, network, address string) (net.Conn, error) {
		conn, err := dialFirefoxTLS(ctx, network, address, connect, wait, firefoxSessions, "http/1.1")
		if err != nil {
			return nil, err
		}
		return conn, nil
	}
}

func dialFirefoxTLS(ctx context.Context, network, address string, connect func(context.Context, string, string) (net.Conn, error), wait time.Duration, sessions utls.ClientSessionCache, alpn ...string) (*utls.UConn, error) {
	host, _, err := net.SplitHostPort(address)
	if err != nil {
		return nil, err
	}
	raw, err := connect(ctx, network, address)
	if err != nil {
		return nil, err
	}
	shakeCtx, cancel := context.WithTimeout(ctx, wait)
	defer cancel()
	conn, err := firefoxtls.Handshake(shakeCtx, raw, host, trustRoots.Load(), sessions, alpn...)
	if err != nil {
		raw.Close()
		return nil, err
	}
	return conn, nil
}

// DialContext connects through the configured resolver with a timeout; a
// custom transport (the API proxy) uses it to reach its proxy.
func DialContext(ctx context.Context, network, address string) (net.Conn, error) {
	ctx, cancel := context.WithTimeout(ctx, dialTimeout)
	defer cancel()
	return dial(ctx, network, address)
}

// dial connects through the configured resolver, the TLS over it sending
// its ClientHello as network.hello_split says: the filter that stops the
// VPN's servers may stop these names too.
func dial(ctx context.Context, network, address string) (net.Conn, error) {
	conn, err := resolver.Dial(ctx, network, address)
	if err != nil {
		return nil, err
	}
	return hellosplit.Wrap(conn), nil
}

// client carries an explicit timeout so requests can never hang
// indefinitely; SetTransport may replace its Transport. Its cookie jar holds
// the Fastly anti-bot challenge cookies earned by the FxA challenge solver.
var client = func() *http.Client {
	jar, err := cookiejar.New(nil)
	if err != nil {
		panic(fmt.Sprintf("creating control plane cookie jar: %v", err))
	}
	return &http.Client{
		Timeout:       clientTimeout,
		Jar:           jar,
		Transport:     defaultTransport,
		CheckRedirect: checkControlRedirect,
	}
}()

// Keep credentials and replayable bodies on their original Mozilla origin.
func checkControlRedirect(req *http.Request, via []*http.Request) error {
	if len(via) == 0 {
		return nil
	}
	switch via[0].URL.Hostname() {
	case "vpn.mozilla.org", "accounts.firefox.com", "api.accounts.firefox.com",
		"oauth.accounts.firefox.com", "firefox.settings.services.mozilla.com", "product-details.mozilla.org":
		if !sameControlOrigin(via[0].URL, req.URL) {
			return http.ErrUseLastResponse
		}
	}
	if len(via) >= 10 {
		return errors.New("stopped after 10 redirects")
	}
	return nil
}

var directHTTP2Client = &http.Client{
	Jar:     client.Jar,
	Timeout: directHTTP2Timeout,
	Transport: &http2.Transport{
		IdleConnTimeout: clientTimeout,
		DialTLSContext: func(ctx context.Context, network, address string, config *tls.Config) (net.Conn, error) {
			// The recovery must change the TLS fingerprint as well as ALPN.
			// Retrying HTTP/2 with the same emulated Firefox hello can still
			// receive an empty 406 before FxA sees the request.
			conn, err := DialContext(ctx, network, address)
			if err != nil {
				return nil, err
			}
			config = config.Clone()
			config.RootCAs = trustRoots.Load()
			config.MinVersion = tls.VersionTLS12
			secured := tls.Client(conn, config)
			handshake, cancel := context.WithTimeout(ctx, handshakeTimeout)
			defer cancel()
			if err := secured.HandshakeContext(handshake); err != nil {
				conn.Close()
				return nil, err
			}
			if secured.ConnectionState().NegotiatedProtocol != "h2" {
				secured.Close()
				return nil, errors.New("server did not negotiate HTTP/2")
			}
			return secured, nil
		},
	},
	CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse },
}

// ErrDirectHTTP2Unavailable indicates that the configured transport must be used.
var ErrDirectHTTP2Unavailable = errors.New("direct HTTP/2 unavailable with a custom control plane transport")

// DoDirectHTTP2 sends a short HTTP/2 probe with the shared cookie jar. It
// is available only on the default route so it cannot skip a configured
// API relay. The response body remains readable until the request deadline.
func DoDirectHTTP2(req *http.Request) (*http.Response, error) {
	if client.Transport != defaultTransport {
		return nil, ErrDirectHTTP2Unavailable
	}
	return directHTTP2Client.Do(req)
}

// SetTransport routes Firefox Accounts, Guardian, and Remote Settings
// requests through transport (nil restores the default transport). It must
// be called before any control plane request is issued, because the client
// is shared process-wide.
func SetTransport(transport http.RoundTripper) {
	if transport == nil {
		transport = defaultTransport
	}
	client.Transport = transport
}

// Transport returns the configured transport.
func Transport() http.RoundTripper {
	return client.Transport
}

// UsesDefaultTransport reports whether no external transport has been installed.
func UsesDefaultTransport() bool { return client.Transport == defaultTransport }

// Do sends req with the shared control plane client.
func Do(req *http.Request) (*http.Response, error) {
	resp, err := remoteDo(req)
	if err != nil || resp.StatusCode != http.StatusNotAcceptable || client.Transport != defaultTransport {
		return resp, err
	}
	// Keep every control-plane caller on the same recovery path, including
	// Guardian quota and server metadata. Only replay requests whose body
	// can be rebuilt; never skip a configured relay or retry an accepted call.
	if req.Body != nil && req.Body != http.NoBody && req.GetBody == nil {
		return resp, nil
	}
	retry := req.Clone(req.Context())
	if req.GetBody != nil {
		retry.Body, err = req.GetBody()
		if err != nil {
			return resp, nil
		}
	}
	alternate, err := DoDirectHTTP2(retry)
	if err != nil {
		return resp, nil
	}
	resp.Body.Close()
	return alternate, nil
}

// Cookies exposes only cookies applicable to this URL.
func Cookies(u *url.URL) []*http.Cookie {
	if u == nil {
		return nil
	}
	return client.Jar.Cookies(u)
}

// SetCookies stores cookies for u in the shared client's cookie jar.
func SetCookies(u *url.URL, cookies []*http.Cookie) {
	client.Jar.SetCookies(u, cookies)
}

// ReadErrorBody reads a bounded prefix of an error response body for
// diagnostics.
func ReadErrorBody(r io.Reader) string {
	body, err := io.ReadAll(io.LimitReader(r, errorBodyLogLimit))
	if err != nil {
		return "reading error body failed: " + err.Error()
	}
	return string(body)
}
