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
	for _, framed := range []bool{false, true} {
		name := "native fixture stream"
		if framed {
			name = "private provider channel"
		}
		t.Run(name, func(t *testing.T) { verifyOwnedFoxH2Fixture(t, framed, "443") })
	}
	t.Run("legacy Fox port over private channel", func(t *testing.T) { verifyOwnedFoxH2Fixture(t, true, "2499") })
}

func verifyOwnedFoxH2Fixture(t *testing.T, framed bool, port string) {
	authority := net.JoinHostPort("example.com", port)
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
		if framed {
			return fixtureProviderPipe(ctx, life, authority, fixture.Listener.Addr().String())
		}
		return (&net.Dialer{}).DialContext(ctx, "tcp", fixture.Listener.Addr().String())
	}
	target := &url.URL{Scheme: "https", Host: authority}
	var session *h2ProxySession
	var err error
	if framed {
		var selected io.Closer
		var route entryRoute
		selected, route, err = selectAutomaticOwnedEntry(life, true,
			func(_, attempt context.Context) (io.Closer, error) {
				<-attempt.Done()
				return nil, attempt.Err()
			},
			func(lifetime, attempt context.Context) (io.Closer, error) {
				conn, err := dialOwnedEntryH2WithSetup(lifetime, attempt, target, credential, 4*time.Second, via)
				if err != nil {
					return nil, err
				}
				return conn, nil
			}, 15*time.Millisecond, 4*time.Second)
		if route != entryWARP {
			t.Fatalf("expected owned route after direct timeout, route=%s: %v", route, err)
		}
		if err == nil {
			session = selected.(*h2ProxySession)
		}
	} else {
		session, err = dialOwnedEntryH2(life, target, credential, 4*time.Second, via)
	}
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

// The fixture simulates the native provider's IPC while keeping Mozilla TLS,
// HTTP/2, token-based CONNECT and child lifetime in the actual Go path.
func fixtureProviderPipe(setup, lifetime context.Context, authority, listener string) (net.Conn, error) {
	input, toChild := io.Pipe()
	fromChild, output := io.Pipe()
	go func() {
		defer input.Close()
		defer output.Close()
		kind, data, err := readEntryFixture(input)
		if err != nil || kind != entryOpen || string(data) != authority {
			return
		}
		remote, err := (&net.Dialer{}).DialContext(setup, "tcp", listener)
		if err != nil {
			return
		}
		defer remote.Close()
		go func() {
			defer remote.Close()
			for {
				kind, data, err := readEntryFixture(input)
				if err != nil || kind != entryData || writeEntryAll(remote, data) != nil {
					return
				}
			}
		}()
		if writeEntryAll(output, []byte{entryReady}) != nil {
			return
		}
		buf := make([]byte, entryLimit)
		for {
			n, err := remote.Read(buf)
			if n > 0 && writeEntryFrame(output, entryData, buf[:n]) != nil {
				return
			}
			if err != nil {
				return
			}
		}
	}()
	return newOwnedEntryPipe(fromChild, toChild).dial(setup, lifetime, authority)
}
