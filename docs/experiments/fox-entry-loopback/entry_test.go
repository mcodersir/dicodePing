package entry

import (
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"io"
	"math/big"
	"net"
	"net/netip"
	"sync/atomic"
	"testing"
	"time"
)

const fixture = "mozilla-route.fixture.test"
const user = "test-client"
const password = "test-secret"

func listen(t *testing.T, run func(net.Conn)) (Provider, chan struct{}, *atomic.Int32) {
	t.Helper()
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	ready, done := make(chan struct{}), make(chan struct{})
	accepted := new(atomic.Int32)
	exited := make(chan struct{})
	go func() {
		defer close(exited)
		for {
			conn, err := l.Accept()
			if err != nil {
				return
			}
			accepted.Add(1)
			go func() { defer conn.Close(); _ = conn.SetDeadline(time.Now().Add(4 * time.Second)); run(conn) }()
		}
	}()
	t.Cleanup(func() { _ = l.Close(); <-exited })
	return Provider{l.Addr().(*net.TCPAddr).AddrPort(), user, password, ready, done}, done, accepted
}

func readExact(conn net.Conn, want []byte) bool {
	got := make([]byte, len(want))
	_, err := io.ReadFull(conn, got)
	return err == nil && string(got) == string(want)
}

func acceptFixture(conn net.Conn) bool {
	// Every target is a synthetic name negotiated only with the local mock.
	if !readExact(conn, []byte{5, 1, 2}) || writeAll(conn, []byte{5, 2}) != nil {
		return false
	}
	rule := append([]byte{1, byte(len(user))}, user...)
	rule = append(append(rule, byte(len(password))), password...)
	if !readExact(conn, rule) || writeAll(conn, []byte{1, 0}) != nil {
		return false
	}
	target := append([]byte{5, 1, 0, 3, byte(len(fixture))}, fixture...)
	target = append(target, 1, 187)
	return readExact(conn, target) && writeAll(conn, []byte{5, 0, 0, 1, 127, 0, 0, 1, 0, 0}) == nil
}

func fixtureCert(t *testing.T) (tls.Certificate, *x509.CertPool) {
	t.Helper()
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	cert := &x509.Certificate{
		SerialNumber: big.NewInt(1), DNSNames: []string{fixture},
		NotBefore: time.Now().Add(-time.Minute), NotAfter: time.Now().Add(time.Hour),
		ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth},
		KeyUsage:    x509.KeyUsageDigitalSignature,
	}
	der, err := x509.CreateCertificate(rand.Reader, cert, cert, &key.PublicKey, key)
	if err != nil {
		t.Fatal(err)
	}
	leaf, err := x509.ParseCertificate(der)
	if err != nil {
		t.Fatal(err)
	}
	roots := x509.NewCertPool()
	roots.AddCert(leaf)
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, roots
}

func TestTCPRoutePreservesEndToEndTLSAndProviderLifecycle(t *testing.T) {
	cert, roots := fixtureCert(t)
	payloads := new(atomic.Int32)
	p, done, accepted := listen(t, func(conn net.Conn) {
		if !acceptFixture(conn) {
			return
		}
		tlsConn := tls.Server(conn, &tls.Config{Certificates: []tls.Certificate{cert}, MinVersion: tls.VersionTLS12})
		if tlsConn.Handshake() != nil {
			return
		}
		if readExact(tlsConn, []byte("ping")) {
			payloads.Add(1)
			_ = writeAll(tlsConn, []byte("pong"))
		}
		_, _ = tlsConn.Read(make([]byte, 1))
	})
	ready := make(chan struct{})
	close(ready)
	p.Ready = ready
	e, err := New(t.Context(), p, []string{fixture})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(e.Close)
	dial := func(roots *x509.CertPool, name string) (*tls.Conn, error) {
		raw, err := e.DialContext(t.Context(), "tcp", fixture+":443")
		if err != nil {
			return nil, err
		}
		tlsConn := tls.Client(raw, &tls.Config{ServerName: name, RootCAs: roots, MinVersion: tls.VersionTLS12})
		if err := tlsConn.HandshakeContext(t.Context()); err != nil {
			_ = raw.Close()
			return nil, err
		}
		return tlsConn, nil
	}
	if _, err := dial(x509.NewCertPool(), fixture); err == nil {
		t.Fatal("accepted untrusted CA")
	}
	if _, err := dial(roots, "wrong.fixture.test"); err == nil {
		t.Fatal("accepted wrong peer name")
	}
	conn, err := dial(roots, fixture)
	if err != nil {
		t.Fatal(err)
	}
	defer conn.Close()
	if err := writeAll(conn, []byte("ping")); err != nil || !readExact(conn, []byte("pong")) {
		t.Fatalf("no response over TLS entry; write=%v", err)
	}
	if payloads.Load() != 1 || accepted.Load() != 3 {
		t.Fatal("unexpected tunneled payload count")
	}
	close(done)
	_ = conn.SetReadDeadline(time.Now().Add(time.Second))
	if _, err := conn.Read(make([]byte, 1)); !errors.Is(err, net.ErrClosed) {
		t.Fatalf("open connection not revoked on provider exit: %v", err)
	}
	if _, err := e.DialContext(t.Context(), "tcp", fixture+":443"); !errors.Is(err, ErrClosed) {
		t.Fatalf("tried an alternate route on provider death: %v", err)
	}
}

func TestRejectsUnreadyProviderNonTCPAndUnlistedAuthorityWithoutDials(t *testing.T) {
	p, _, accepted := listen(t, func(net.Conn) { t.Error("denied route reached provider") })
	e, err := New(t.Context(), p, []string{fixture})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(e.Close)
	if _, err := e.DialContext(t.Context(), "tcp", fixture+":443"); !errors.Is(err, ErrNotReady) {
		t.Fatalf("readiness not enforced: %v", err)
	}
	for _, s := range [][2]string{{"udp", fixture + ":443"}, {"tcp", fixture + ":80"}, {"tcp", "else.fixture.test:443"}, {"tcp", "127.0.0.1:443"}} {
		if _, err := e.DialContext(t.Context(), s[0], s[1]); !errors.Is(err, ErrPolicy) {
			t.Fatalf("%v: %v", s, err)
		}
	}
	if accepted.Load() != 0 {
		t.Fatal("policy refusal made a network connection")
	}
	p.Endpoint = netip.MustParseAddrPort("192.0.2.1:4321")
	if _, err := New(t.Context(), p, []string{fixture}); !errors.Is(err, ErrPolicy) {
		t.Fatalf("non-loopback provider allowed: %v", err)
	}
}

func TestRejectsNoAuthAndCancelsStalledSetup(t *testing.T) {
	cases := []struct {
		name  string
		reply []byte
		want  error
	}{
		{"auth not optional", []byte{5, 0}, ErrProvider},
		{"cancel negotiation", nil, context.DeadlineExceeded},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			received := make(chan struct{})
			p, _, accepted := listen(t, func(conn net.Conn) {
				if !readExact(conn, []byte{5, 1, 2}) {
					return
				}
				close(received)
				if len(tc.reply) > 0 {
					_ = writeAll(conn, tc.reply)
					return
				}
				_, _ = conn.Read(make([]byte, 1))
			})
			ready := make(chan struct{})
			close(ready)
			p.Ready = ready
			e, err := New(t.Context(), p, []string{fixture})
			if err != nil {
				t.Fatal(err)
			}
			t.Cleanup(e.Close)
			ctx := t.Context()
			if len(tc.reply) == 0 {
				var cancel context.CancelFunc
				ctx, cancel = context.WithTimeout(ctx, 500*time.Millisecond)
				defer cancel()
			}
			if _, err := e.DialContext(ctx, "tcp", fixture+":443"); !errors.Is(err, tc.want) {
				t.Fatalf("negotiation failure not terminal: %v", err)
			}
			select {
			case <-received:
			default:
				t.Fatal("SOCKS negotiation did not start")
			}
			if accepted.Load() != 1 {
				t.Fatal("adapter attempted another route")
			}
		})
	}
}

func TestProviderDeathCancelsInFlightNegotiation(t *testing.T) {
	gotGreeting := make(chan struct{})
	p, done, accepted := listen(t, func(conn net.Conn) {
		if !readExact(conn, []byte{5, 1, 2}) {
			return
		}
		// Remain unresponsive until the adapter notices provider termination.
		close(gotGreeting)
		_, _ = conn.Read(make([]byte, 1))
	})
	ready := make(chan struct{})
	close(ready)
	p.Ready = ready
	e, err := New(t.Context(), p, []string{fixture})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(e.Close)
	result := make(chan error, 1)
	go func() {
		conn, err := e.DialContext(t.Context(), "tcp", fixture+":443")
		if conn != nil {
			_ = conn.Close()
		}
		result <- err
	}()
	select {
	case <-gotGreeting:
	case <-time.After(time.Second):
		t.Fatal("no SOCKS greeting")
	}
	close(done)
	select {
	case err := <-result:
		if !errors.Is(err, ErrClosed) || accepted.Load() != 1 {
			t.Fatalf("provider termination did not fail closed: %v", err)
		}
	case <-time.After(time.Second):
		t.Fatal("provider termination did not cancel negotiation")
	}
}
