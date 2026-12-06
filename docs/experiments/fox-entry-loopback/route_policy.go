package entry

import (
	"context"
	"errors"
	"net"
	"time"
)

type Route string

const (
	Direct        Route = "fox-direct"
	AutomaticWARP Route = "fox-via-warp"
)

var (
	// A connector can return this only for infrastructure reachability failures.
	// An authentication, certificate, quota or application error must not wrap it.
	ErrRouteUnreachable     = errors.New("Fox entry is unreachable")
	ErrWARPUnavailable      = errors.New("automatic WARP entry is unavailable")
	errNoVerifiedConnection = errors.New("connector returned no verified transport")
)

// OpenVerifiedEntry only establishes an authenticated transport to the Fox
// endpoint. It never submits account credentials, verifies codes, changes the
// VPN exit, or reuses an attempt's canceled context. It must honor cancellation.
type OpenVerifiedEntry func(context.Context) (net.Conn, error)

// ConnectWithAutomaticWARP performs one direct attempt and, only if opted in
// and direct reachability fails, one WARP entry attempt. It never requests a
// WARP-only exit or changes the route of an already authenticated connection.
func ConnectWithAutomaticWARP(ctx context.Context, enabled bool, direct, warp OpenVerifiedEntry) (net.Conn, Route, error) {
	return connectWithBudget(ctx, enabled, direct, warp, 6*time.Second, 12*time.Second)
}

func connectWithBudget(ctx context.Context, enabled bool, direct, warp OpenVerifiedEntry, directBudget, warpBudget time.Duration) (net.Conn, Route, error) {
	if err := ctx.Err(); err != nil {
		return nil, "", err
	}
	if direct == nil {
		return nil, "", errNoVerifiedConnection
	}
	if !enabled {
		conn, err := checkedOpen(ctx, direct)
		return conn, Direct, err
	}

	first, cancel := context.WithTimeout(ctx, directBudget)
	conn, err := checkedOpen(first, direct)
	timedOut := first.Err() == context.DeadlineExceeded && errors.Is(err, context.DeadlineExceeded)
	cancel()
	if err == nil {
		return conn, Direct, nil
	}
	if ctx.Err() != nil {
		return nil, Direct, ctx.Err()
	}
	if !timedOut && !errors.Is(err, ErrRouteUnreachable) {
		return nil, Direct, err
	}
	if warp == nil {
		return nil, Direct, ErrWARPUnavailable
	}
	second, cancel := context.WithTimeout(ctx, warpBudget)
	defer cancel()
	conn, err = checkedOpen(second, warp)
	return conn, AutomaticWARP, err
}

func checkedOpen(ctx context.Context, open OpenVerifiedEntry) (net.Conn, error) {
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	conn, err := open(ctx)
	if err == nil {
		err = ctx.Err()
	}
	if err != nil {
		if conn != nil {
			_ = conn.Close()
		}
		return nil, err
	}
	if conn == nil {
		return nil, errNoVerifiedConnection
	}
	return conn, nil
}
