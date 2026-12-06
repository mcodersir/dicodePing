//go:build linux && !android

package entry

import (
	"context"
	"crypto/tls"
	"errors"
	"io"
	"net"
	"net/netip"
	"os"
	"os/exec"
	"sync"
	"testing"
	"time"
)

// This child has no external route: even the destination probe is loopback-only.
func TestOwnedProviderFixtureProcess(t *testing.T) {
	mode := os.Getenv("DICODE_OWNED_IPC_FIXTURE")
	if mode == "" {
		return
	}
	defer os.Exit(1)
	inherited := os.NewFile(3, "private-provider-control")
	addr, err := netip.ParseAddrPort(os.Getenv("DICODE_OWNED_TLS_FIXTURE"))
	if err != nil || addr.Addr() != netip.MustParseAddr("127.0.0.1") {
		return
	}
	ready := func(ctx context.Context) error {
		if mode == "noprovider" {
			return errors.New("fixture not ready")
		}
		probe, err := (&net.Dialer{}).DialContext(ctx, "tcp", addr.String())
		if err == nil {
			_ = probe.Close()
		}
		return err
	}
	dial := func(ctx context.Context, network, authority string) (net.Conn, error) {
		if network != "tcp" || authority != fixture+":443" {
			return nil, ErrPolicy
		}
		if mode == "stalled" {
			<-ctx.Done()
			return nil, ctx.Err()
		}
		return (&net.Dialer{}).DialContext(ctx, "tcp", addr.String())
	}
	if ServeOwnedProvider(context.Background(), inherited, []string{fixture}, ready, dial) == nil {
		os.Exit(0)
	}
}

func fixtureCommand(mode, addr string) *exec.Cmd {
	cmd := exec.Command(os.Args[0], "-test.run=^TestOwnedProviderFixtureProcess$")
	cmd.Env = append(os.Environ(), "DICODE_OWNED_IPC_FIXTURE="+mode, "DICODE_OWNED_TLS_FIXTURE="+addr)
	return cmd
}

func TestOwnedProviderTLSConcurrentAndRevocation(t *testing.T) {
	cert, roots := fixtureCert(t)
	l, err := tls.Listen("tcp", "127.0.0.1:0", &tls.Config{Certificates: []tls.Certificate{cert}, MinVersion: tls.VersionTLS12})
	if err != nil {
		t.Fatal(err)
	}
	defer l.Close()
	var wg sync.WaitGroup
	defer wg.Wait()
	defer l.Close()
	wg.Add(1)
	go func() {
		defer wg.Done()
		for {
			conn, err := l.Accept()
			if err != nil {
				return
			}
			wg.Add(1)
			go func() {
				defer wg.Done()
				defer conn.Close()
				_ = conn.SetDeadline(time.Now().Add(4 * time.Second))
				if readExact(conn, []byte("ping")) {
					_ = writeAll(conn, []byte("pong"))
				}
				_, _ = conn.Read(make([]byte, 1))
			}()
		}
	}()
	addr := l.Addr().String()
	if s, err := StartSupervisor(t.Context(), fixtureCommand("noprovider", addr), []string{fixture}); !errors.Is(err, ErrProvider) || s != nil {
		t.Fatalf("unready provider started: %v", err)
	}
	s, err := StartSupervisor(t.Context(), fixtureCommand("healthy", addr), []string{fixture})
	if err != nil {
		t.Fatal(err)
	}
	defer s.Close()
	for _, tc := range [][2]string{{"tcp", "outside.fixture.test:443"}, {"tcp", fixture + ":80"}, {"udp", fixture + ":443"}} {
		if c, err := s.DialContext(t.Context(), tc[0], tc[1]); !errors.Is(err, ErrPolicy) || c != nil {
			t.Fatalf("unapproved request: %v", err)
		}
	}
	open := func(server string) (*tls.Conn, error) {
		c, err := s.DialContext(t.Context(), "tcp", fixture+":443")
		if err != nil {
			return nil, err
		}
		_ = c.SetDeadline(time.Now().Add(3 * time.Second))
		secure := tls.Client(c, &tls.Config{ServerName: server, RootCAs: roots, MinVersion: tls.VersionTLS12})
		if err := secure.HandshakeContext(t.Context()); err != nil {
			_ = c.Close()
			return nil, err
		}
		return secure, nil
	}
	if c, err := open("wrong.fixture.test"); err == nil {
		c.Close()
		t.Fatal("TLS hostname mismatch accepted")
	}
	var parallel sync.WaitGroup
	for i := 0; i < 8; i++ {
		parallel.Add(1)
		go func() {
			defer parallel.Done()
			c, err := open(fixture)
			if err != nil {
				t.Errorf("authenticated child rejected pinned TLS fixture: %v", err)
				return
			}
			defer c.Close()
			if writeAll(c, []byte("ping")) != nil || !readExact(c, []byte("pong")) {
				t.Error("verified TLS ping failed")
			}
		}()
	}
	parallel.Wait()
	selected, route, err := connectWithBudget(t.Context(), true, func(ctx context.Context) (net.Conn, error) {
		<-ctx.Done()
		return nil, ctx.Err()
	}, func(context.Context) (net.Conn, error) {
		return open(fixture)
	}, 15*time.Millisecond, time.Second)
	if err != nil || route != AutomaticWARP {
		t.Fatalf("bounded policy did not choose the verified provider fixture: %v, %v", route, err)
	}
	if writeAll(selected, []byte("ping")) != nil || !readExact(selected, []byte("pong")) {
		t.Error("selected entry did not preserve the authentic Fox-side TLS fixture")
	}
	selected.Close()
	established, err := open(fixture)
	if err != nil {
		t.Fatal(err)
	}
	defer established.Close()
	if err := s.proc.Kill(); err != nil {
		t.Fatal(err)
	}
	select {
	case <-s.Done():
	case <-time.After(2 * time.Second):
		t.Fatal("provider death did not revoke session")
	}
	if _, err := io.ReadFull(established, make([]byte, 1)); err == nil {
		t.Fatal("established connection survived child")
	}
	if c, err := s.DialContext(t.Context(), "tcp", fixture+":443"); !errors.Is(err, ErrClosed) || c != nil {
		t.Fatalf("dead provider accepted socket: %v", err)
	}
}

func TestOwnedProviderCancellationWhileHandoffIsPending(t *testing.T) {
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer l.Close()
	ctx, cancel := context.WithCancel(t.Context())
	s, err := StartSupervisor(ctx, fixtureCommand("stalled", l.Addr().String()), []string{fixture})
	if err != nil {
		cancel()
		t.Fatal(err)
	}
	defer s.Close()
	caller, stopCaller := context.WithTimeout(t.Context(), 60*time.Millisecond)
	defer stopCaller()
	if c, err := s.DialContext(caller, "tcp", fixture+":443"); !errors.Is(err, context.DeadlineExceeded) || c != nil {
		t.Fatalf("caller timeout: %v", err)
	}
	pending := make(chan error, 1)
	go func() {
		c, err := s.DialContext(t.Context(), "tcp", fixture+":443")
		if c != nil {
			c.Close()
		}
		pending <- err
	}()
	cancel()
	select {
	case err := <-pending:
		if !errors.Is(err, ErrClosed) {
			t.Fatalf("canceled provider accepted dial: %v", err)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("pending connection stalled after cancellation")
	}
	select {
	case <-s.Done():
	case <-time.After(2 * time.Second):
		t.Fatal("canceled provider did not exit")
	}
}
