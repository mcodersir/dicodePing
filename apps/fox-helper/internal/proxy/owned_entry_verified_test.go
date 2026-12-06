package proxy

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"net"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strconv"
	"sync/atomic"
	"testing"
	"time"

	"dicodeping/fox/internal/guardian"
)

type syntheticHTTPSOpener struct {
	destination string
	calls       int
}

func (s *syntheticHTTPSOpener) OpenTunnel(authority string) (net.Conn, error) {
	s.calls++
	if authority != "example.com:443" {
		return nil, errors.New("rejected unexpected origin")
	}
	// Only the synthetic loopback fixture can be opened.
	return net.Dial("tcp", s.destination)
}

func TestOwnedVerifiedFoxRequiresActualTunneledHTTPS(t *testing.T) {
	var seen atomic.Int32
	mux := http.NewServeMux()
	mux.HandleFunc("/success", func(w http.ResponseWriter, _ *http.Request) { seen.Add(1); w.WriteHeader(204) })
	mux.HandleFunc("/redirect", func(w http.ResponseWriter, r *http.Request) { http.Redirect(w, r, "https://example.com/success", 302) })
	mux.HandleFunc("/wrong", func(w http.ResponseWriter, _ *http.Request) { _, _ = w.Write([]byte("not the exact response")) })
	origin := httptest.NewTLSServer(mux)
	defer origin.Close()
	pool := x509.NewCertPool()
	pool.AddCert(origin.Certificate())
	opts := &tls.Config{RootCAs: pool, MinVersion: tls.VersionTLS12}
	through := &syntheticHTTPSOpener{destination: origin.Listener.Addr().String()}
	if err := verifyOwnedFoxHTTPS(t.Context(), through, []ownedHealthTarget{
		{"https://example.com/redirect", 204, ""},
		{"https://example.com/wrong", 200, "expected"},
	}, opts); !errors.Is(err, errEntryNotReady) || seen.Load() != 0 {
		t.Fatalf("misleading health response accepted: %v", err)
	}
	if err := verifyOwnedFoxHTTPS(t.Context(), through, []ownedHealthTarget{{"https://example.com/success", 204, ""}}, opts); err != nil || seen.Load() != 1 {
		t.Fatalf("verified health request not tunneled: %v", err)
	}
}

func TestOwnedVerifiedFoxRequiresAnActivePassBeforeProvider(t *testing.T) {
	opened := false
	now := time.Now()
	for _, lifetime := range []int64{0, now.Unix() - 10} {
		pass := &guardian.ProxyPassInfo{RawToken: "synthetic-pass", Claims: guardian.ProxyPassClaims{Exp: lifetime}}
		_, err := openOwnedFoxWithProbe(t.Context(), t.Context(),
			&url.URL{Scheme: "https", Host: "example.com:443"}, pass, time.Second,
			func(context.Context, string) (net.Conn, error) { opened = true; return nil, nil },
			func(context.Context, tunnelOpener) error { return nil })
		if !errors.Is(err, errOwnedPassLifetime) || opened {
			t.Fatal("expired pass reached provider: " + strconv.FormatInt(lifetime, 10))
		}
	}
}
