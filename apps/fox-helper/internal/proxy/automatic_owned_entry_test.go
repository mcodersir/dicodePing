package proxy

import (
	"context"
	"crypto/x509"
	"errors"
	"io"
	"testing"
	"time"
)

type lifetimeFixture struct{ closed bool }

func (f *lifetimeFixture) Close() error { f.closed = true; return nil }

func TestAutomaticOwnedEntryPreservesDirectAndDoesNotRetryFailures(t *testing.T) {
	for _, test := range []struct {
		name      string
		enabled   bool
		directErr error
	}{
		{"disabled", false, errInitialEntryReachableOnly},
		{"direct healthy", true, nil},
		{"certificate failure", true, x509.CertificateInvalidError{}},
		{"login or verification failure", true, errors.New("authorization failed")},
		{"quota failure", true, errors.New("quota reached")},
		{"health response invalid", true, errEntryNotReady},
		{"unrelated timeout", true, context.DeadlineExceeded},
	} {
		t.Run(test.name, func(t *testing.T) {
			conn := &lifetimeFixture{}
			calls := 0
			got, route, err := selectAutomaticOwnedEntry(t.Context(), test.enabled,
				func(lifetime, attempt context.Context) (io.Closer, error) {
					calls++
					if !test.enabled && lifetime != attempt {
						t.Fatal("disabled route acquired new deadline")
					}
					return conn, test.directErr
				}, func(context.Context, context.Context) (io.Closer, error) {
					t.Fatal("automatic WARP invoked without a reachability failure")
					return nil, errEntryNotReady
				}, time.Second, time.Second)
			if route != entryDirect || calls != 1 || !errors.Is(err, test.directErr) ||
				(test.directErr != nil && (got != nil || !conn.closed)) || (test.directErr == nil && (got != conn || conn.closed)) {
				t.Fatalf("unexpected route %v calls %v err %v", route, calls, err)
			}
		})
	}
}

func TestAutomaticOwnedEntryTimeoutSwitchesOnceAndPreservesLifetime(t *testing.T) {
	life, cancel := context.WithCancel(t.Context())
	defer cancel()
	first := &lifetimeFixture{}
	second := &lifetimeFixture{}
	calls := 0
	got, route, err := selectAutomaticOwnedEntry(life, true,
		func(_, attempt context.Context) (io.Closer, error) {
			calls++
			<-attempt.Done()
			return first, attempt.Err()
		}, func(lifetime, attempt context.Context) (io.Closer, error) {
			calls++
			if lifetime != life || attempt == lifetime || attempt.Err() != nil {
				t.Fatal("setup deadline leaked into selected route")
			}
			return second, nil
		}, 15*time.Millisecond, time.Second)
	if err != nil || got != second || route != entryWARP || calls != 2 || !first.closed || second.closed || life.Err() != nil {
		t.Fatalf("unexpected route=%s calls=%d err=%v", route, calls, err)
	}
}

func TestAutomaticOwnedEntryCancellationWinsOverReachability(t *testing.T) {
	life, cancel := context.WithCancel(t.Context())
	defer cancel()
	got, route, err := selectAutomaticOwnedEntry(life, true,
		func(context.Context, context.Context) (io.Closer, error) {
			cancel()
			return nil, errInitialEntryReachableOnly
		},
		func(context.Context, context.Context) (io.Closer, error) {
			t.Fatal("canceled setup started WARP")
			return nil, nil
		},
		time.Second, time.Second)
	if got != nil || route != entryDirect || !errors.Is(err, context.Canceled) {
		t.Fatalf("route=%s err=%v", route, err)
	}
}
