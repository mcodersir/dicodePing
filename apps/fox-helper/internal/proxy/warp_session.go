package proxy

import (
	"context"
	"errors"
	"net"
	"strings"
	"time"
)

// WARP alone, without Mozilla (network.warp_only): for a time when
// Mozilla's service does not answer at all. The controller then has a
// session that opens each tunnel through the WARP engine's SOCKS5 port
// (SetWarpDial) instead of Mozilla's proxy; there is no pass to renew and
// no quota to watch, and the traffic leaves where WARP does, usually the
// user's own country. UDP does not go through it.

// errWarpNotReady is a tunnel asked for before WARP has a tunnel.
var errWarpNotReady = errors.New("WARP is not ready")

// warpTunnelTimeout bounds one tunnel through WARP.
const warpTunnelTimeout = 20 * time.Second

// WarpError is a tunnel WARP did not open: WARP itself is not up, or it
// refused that one destination (FailureWarp).
type WarpError struct{ Err error }

func (e *WarpError) Error() string { return "WARP: " + e.Err.Error() }
func (e *WarpError) Unwrap() error { return e.Err }

// Reason is the failure without what differs from one connection to the
// next (the destination, the local port), so the connections one outage
// fails are logged once.
func (e *WarpError) Reason() string {
	msg := e.Err.Error()
	switch {
	case errors.Is(e.Err, errWarpNotReady):
		return "WARP is not ready"
	case strings.Contains(msg, "general SOCKS server failure"):
		return "WARP did not reach the destination (general SOCKS server failure)"
	case strings.Contains(msg, "timeout"), errors.Is(e.Err, context.DeadlineExceeded):
		return "WARP did not answer in time; it may be looking for a new gateway"
	case strings.Contains(msg, "refused"), strings.Contains(msg, "forcibly closed"),
		strings.Contains(msg, "reset"), strings.Contains(msg, "EOF"):
		return "WARP closed the connection; it may be starting again"
	}
	return "WARP: " + msg
}

// warpSession opens tunnels through WARP alone.
type warpSession struct{}

func (warpSession) OpenTunnel(authority string) (net.Conn, error) {
	dial := warpDial.Load()
	if dial == nil {
		return nil, &WarpError{errWarpNotReady}
	}
	ctx, cancel := context.WithTimeout(context.Background(), warpTunnelTimeout)
	defer cancel()
	conn, err := (*dial)(ctx, "tcp", authority)
	if err != nil {
		return nil, &WarpError{err}
	}
	return conn, nil
}

func (warpSession) Close() error { return nil }
