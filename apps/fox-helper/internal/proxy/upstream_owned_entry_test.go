package proxy

import (
	"context"
	"crypto/x509"
	"errors"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"net/url"
	"sync/atomic"
	"testing"
	"time"
)

func TestOwnedFoxEntryCarriesExistingAuthenticatedH2Connect(t *testing.T) {
	const authority = "example.com:443"
	const payload = "authenticated Fox exit fixture"
	const credential = "owned-entry-fixture-token"
	var requests atomic.Int32
	fixture := httptest.NewUnstartedServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.ProtoMajor != 2 || r.Method != http.MethodConnect || r.Host != "destination.invalid:443" ||
			r.Header.Get("Proxy-Authorization") != "Bearer "+credential {
			w.WriteHeader(http.StatusBadRequest)
			return
		}
		requests.Add(1)
		w.WriteHeader(http.StatusOK)
		_, _ = io.WriteString(w, payload)
	}))
	fixture.EnableHTTP2 = true
	fixture.StartTLS()
	defer fixture.Close()
	roots := x509.NewCertPool()
	roots.AddCert(fixture.Certificate())
	prior := upstreamRoots.Load()
	upstreamRoots.Store(roots)
	defer upstreamRoots.Store(prior)

	life, cancel := context.WithCancel(t.Context())
	defer cancel()
	dials := 0
	via := func(ctx context.Context, requested string) (net.Conn, error) {
		dials++
		if requested != authority {
			t.Fatalf("provider received wrong authority: %q", requested)
		}
		return (&net.Dialer{}).DialContext(ctx, "tcp", fixture.Listener.Addr().String())
	}
	session, err := dialOwnedEntryH2(life, &url.URL{Scheme: "https", Host: "example.com"}, credential, 4*time.Second, via)
	if err != nil {
		t.Fatal(err)
	}
	defer session.Close()
	stream, err := session.OpenTunnel("destination.invalid:443")
	if err != nil {
		t.Fatal(err)
	}
	got, readErr := io.ReadAll(io.LimitReader(stream, 128))
	_ = stream.Close()
	if string(got) != payload || readErr != nil || requests.Load() != 1 || dials != 1 {
		t.Fatalf("authenticated local CONNECT not preserved, reads=%d dials=%d err=%v", requests.Load(), dials, readErr)
	}
	cancel()
	deadline := time.Now().Add(2 * time.Second)
	for session.alive.Load() && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	if session.alive.Load() {
		t.Fatal("canceled provider lifetime left a live Fox session")
	}
}

func TestOwnedFoxEntryDoesNotRetryUnavailableProvider(t *testing.T) {
	var calls int
	want := errors.New("provider declined")
	_, err := dialOwnedEntryH2(t.Context(), &url.URL{Scheme: "https", Host: "example.com"},
		"fixture", time.Second, func(context.Context, string) (net.Conn, error) {
			calls++
			return nil, want
		})
	if calls != 1 || !errors.Is(err, want) {
		t.Fatalf("unexpected retries=%d err=%v", calls, err)
	}
}
