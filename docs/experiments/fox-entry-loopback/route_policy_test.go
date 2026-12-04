package entry

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"testing"
	"time"
)

func TestAutomaticWARPStaysDirectByDefaultAndOnSuccess(t *testing.T) {
	for _, enabled := range []bool{false, true} {
		c, peer := net.Pipe()
		result, route, err := ConnectWithAutomaticWARP(context.Background(), enabled, func(context.Context) (net.Conn, error) {
			return c, nil
		}, func(context.Context) (net.Conn, error) { t.Fatal("unexpected WARP"); return nil, nil })
		if result != c || route != Direct || err != nil {
			t.Fatalf("direct result = %v, %v", route, err)
		}
		_ = c.Close()
		_ = peer.Close()
	}
}

func TestAutomaticWARPFallsBackOnceOnNetworkTimeout(t *testing.T) {
	c, p := net.Pipe()
	defer c.Close()
	defer p.Close()
	attempts := 0
	result, route, err := connectWithBudget(context.Background(), true, func(ctx context.Context) (net.Conn, error) {
		<-ctx.Done()
		return nil, ctx.Err()
	}, func(ctx context.Context) (net.Conn, error) {
		attempts++
		if ctx.Err() != nil {
			t.Fatalf("WARP inherited canceled context: %v", ctx.Err())
		}
		return c, nil
	}, 15*time.Millisecond, time.Second)
	if result != c || route != AutomaticWARP || err != nil || attempts != 1 {
		t.Fatalf("fallback result %v, %v, %d", route, err, attempts)
	}
}

func TestAutomaticWARPOnlyRetriesExplicitNetworkErrors(t *testing.T) {
	for _, label := range []string{"certificate", "sign-in", "verification", "quota", "application"} {
		t.Run(label, func(t *testing.T) {
			want := errors.New(label)
			_, route, got := ConnectWithAutomaticWARP(context.Background(), true, func(context.Context) (net.Conn, error) {
				return nil, want
			}, func(context.Context) (net.Conn, error) { t.Fatal("unexpected WARP"); return nil, nil })
			if route != Direct || !errors.Is(got, want) {
				t.Fatalf("%v %v", route, got)
			}
		})
	}
	_, route, got := ConnectWithAutomaticWARP(context.Background(), true, func(context.Context) (net.Conn, error) {
		return nil, fmt.Errorf("transport: %w", ErrRouteUnreachable)
	}, nil)
	if route != Direct || !errors.Is(got, ErrWARPUnavailable) {
		t.Fatalf("%v %v", route, got)
	}
}

func TestAutomaticWARPNeverRetriesAfterCallerCancel(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	_, _, got := ConnectWithAutomaticWARP(ctx, true, func(context.Context) (net.Conn, error) {
		cancel()
		return nil, ErrRouteUnreachable
	}, func(context.Context) (net.Conn, error) { t.Fatal("unexpected WARP"); return nil, nil })
	if !errors.Is(got, context.Canceled) {
		t.Fatal(got)
	}
}

func TestAutomaticWARPClosesPartialDirectAndDoesNotRetryWarpFailure(t *testing.T) {
	partial, peer := net.Pipe()
	defer peer.Close()
	attempts := 0
	want := errors.New("WARP TLS verification failed")
	_, route, got := ConnectWithAutomaticWARP(context.Background(), true, func(context.Context) (net.Conn, error) {
		return partial, ErrRouteUnreachable
	}, func(context.Context) (net.Conn, error) {
		attempts++
		_ = peer.SetReadDeadline(time.Now().Add(time.Second))
		if _, e := peer.Read(make([]byte, 1)); !errors.Is(e, io.EOF) {
			t.Fatal("partial direct connection was not closed")
		}
		return nil, want
	})
	if route != AutomaticWARP || attempts != 1 || !errors.Is(got, want) {
		t.Fatalf("%v %v %d", route, got, attempts)
	}
}
