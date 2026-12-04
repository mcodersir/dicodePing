package entry

import (
	"context"
	"errors"
	"net"
	"net/netip"
	"syscall"
)

// NativeSocketProtection must act on the live OS descriptor before connect.
// Android will need VpnService.protect; Windows can supply its audited egress
// binding. A successful callback is a platform contract, not proof by itself.
type NativeSocketProtection func(descriptor uintptr) bool

var ErrProtection = errors.New("entry gateway socket protection failed")

// GatewaySockets is a fail-closed provider-side prerequisite. The provider
// owns TLS/MASQUE and must still prove that these are its only network sockets.
type GatewaySockets struct {
	targets map[netip.AddrPort]struct{}
	protect NativeSocketProtection
}

func NewGatewaySockets(targets []netip.AddrPort, protect NativeSocketProtection) (*GatewaySockets, error) {
	if len(targets) == 0 || protect == nil {
		return nil, ErrPolicy
	}
	allow := make(map[netip.AddrPort]struct{}, len(targets))
	for _, target := range targets {
		if !target.IsValid() || target.Port() == 0 || target.Addr().Zone() != "" || target.Addr().IsUnspecified() || target.Addr().IsMulticast() || target.Addr().Is4In6() {
			return nil, ErrPolicy
		}
		allow[target] = struct{}{}
	}
	return &GatewaySockets{targets: allow, protect: protect}, nil
}

// DialContext never resolves names or adds retry/fallback destinations. The raw
// callback's descriptor is only valid for the duration of its synchronous use.
func (g *GatewaySockets) DialContext(ctx context.Context, network string, target netip.AddrPort) (net.Conn, error) {
	if g == nil || g.protect == nil || (network != "tcp" && network != "udp") {
		return nil, ErrPolicy
	}
	if _, ok := g.targets[target]; !ok {
		return nil, ErrPolicy
	}
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	if target.Addr().Is4() {
		network += "4"
	} else {
		network += "6"
	}
	d := net.Dialer{ControlContext: func(ctx context.Context, _, _ string, raw syscall.RawConn) error {
		if err := ctx.Err(); err != nil {
			return err
		}
		protected := false
		if err := raw.Control(func(fd uintptr) { protected = g.protect(fd) }); err != nil || !protected {
			return ErrProtection
		}
		return ctx.Err()
	}}
	conn, err := d.DialContext(ctx, network, target.String())
	if err == nil {
		return conn, nil
	}
	switch {
	case errors.Is(err, ErrProtection):
		return nil, ErrProtection
	case ctx.Err() != nil:
		return nil, ctx.Err()
	default:
		return nil, ErrProvider
	}
}
