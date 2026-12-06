package proxy

import (
	"context"
	"errors"
	"io"
	"time"
)

// Route values describe the entry to the same Fox exit, never a WARP exit.
type entryRoute string

const (
	entryDirect entryRoute = "fox-direct"
	entryWARP   entryRoute = "fox-via-warp"
)

var (
	errInitialEntryReachableOnly = errors.New("initial Fox transport could not reach its endpoint")
	errMissingOwnedProvider      = errors.New("automatic Fox WARP provider is unavailable")
	errEntryNotReady             = errors.New("Fox connection did not verify traffic")
)

// A starter returns a connection only after verified Fox egress. Only the
// transport reachability step may return errInitialEntryReachableOnly. Auth,
// quota, certificate, user cancellation and malformed health responses remain
// errors and may not be translated to a reachability outcome.
type verifiedEntryStart func(lifetime, attempt context.Context) (io.Closer, error)

// selectAutomaticOwnedEntry leaves disabled behavior alone, and returns at
// most one fallback of the same selected Fox endpoint. A successful entry's
// lifetime is independent of the deadline that applied to its setup only.
func selectAutomaticOwnedEntry(life context.Context, enabled bool, direct, warp verifiedEntryStart,
	directBudget, warpBudget time.Duration) (io.Closer, entryRoute, error) {
	return selectAutomaticOwnedEntryWithSetup(life, life, enabled, direct, warp, directBudget, warpBudget)
}

func selectAutomaticOwnedEntryWithSetup(life, setup context.Context, enabled bool, direct, warp verifiedEntryStart,
	directBudget, warpBudget time.Duration) (io.Closer, entryRoute, error) {
	if direct == nil {
		return nil, "", errEntryNotReady
	}
	if err := life.Err(); err != nil {
		return nil, "", err
	}
	if !enabled {
		conn, err := startVerifiedEntry(life, setup, direct)
		return conn, entryDirect, err
	}
	if directBudget <= 0 || warpBudget <= 0 {
		return nil, "", errEntryNotReady
	}

	first, finish := context.WithTimeout(setup, directBudget)
	conn, err := startVerifiedEntry(life, first, direct)
	typedTimeout := errors.Is(err, context.DeadlineExceeded) && first.Err() == context.DeadlineExceeded
	finish()
	if e := life.Err(); e != nil {
		if conn != nil {
			_ = conn.Close()
		}
		return nil, entryDirect, e
	}
	if canceled := setup.Err(); canceled != nil {
		if conn != nil {
			_ = conn.Close()
		}
		return nil, entryDirect, canceled
	}
	if err == nil {
		return conn, entryDirect, nil
	}
	if !typedTimeout && !errors.Is(err, errInitialEntryReachableOnly) {
		return nil, entryDirect, err
	}
	if warp == nil {
		return nil, entryDirect, errMissingOwnedProvider
	}

	fallback, finishFallback := context.WithTimeout(setup, warpBudget)
	defer finishFallback()
	conn, err = startVerifiedEntry(life, fallback, warp)
	return conn, entryWARP, err
}

func startVerifiedEntry(life, attempt context.Context, start verifiedEntryStart) (io.Closer, error) {
	if err := attempt.Err(); err != nil {
		return nil, err
	}
	conn, err := start(life, attempt)
	if err == nil {
		err = attempt.Err()
	}
	if err != nil {
		if conn != nil {
			_ = conn.Close()
		}
		return nil, err
	}
	if conn == nil {
		return nil, errEntryNotReady
	}
	return conn, nil
}
