package entry

import (
	"context"
	"math/bits"
	"net"
	"net/netip"
	"syscall"
)

// WindowsGateway pins one TCP gateway socket to a parent-selected uplink.
// It does not choose a route, invoke netsh, or alter the system routing table.
// The caller must select a trusted physical uplink before enabling the tunnel.
type WindowsGateway struct {
	target netip.AddrPort
	iface  net.Interface
}

// NewWindowsGateway validates the interface at creation and again before each
// dial, so removal or index reuse cannot silently move the socket elsewhere.
func NewWindowsGateway(target netip.AddrPort, uplinkIndex int) (*WindowsGateway, error) {
	if !target.IsValid() || target.Port() != 443 || target.Addr().Zone() != "" ||
		!target.Addr().Is4() || target.Addr().IsUnspecified() || target.Addr().IsMulticast() ||
		target.Addr().IsLoopback() || target.Addr().IsLinkLocalUnicast() || uplinkIndex <= 0 ||
		uint64(uplinkIndex) > uint64(^uint32(0)) {
		return nil, ErrPolicy
	}
	nic, err := net.InterfaceByIndex(uplinkIndex)
	if err != nil || !usableUplink(nic) {
		return nil, ErrProtection
	}
	return &WindowsGateway{target: target, iface: *nic}, nil
}

func usableUplink(nic *net.Interface) bool {
	return nic != nil && nic.Flags&net.FlagUp != 0 && nic.Flags&net.FlagLoopback == 0 &&
		len(nic.HardwareAddr) != 0 && nic.Name != ""
}

func (g *WindowsGateway) DialContext(ctx context.Context, target netip.AddrPort) (net.Conn, error) {
	if g == nil || !g.target.IsValid() || target != g.target {
		return nil, ErrPolicy
	}
	nic, err := net.InterfaceByIndex(g.iface.Index)
	if err != nil || !usableUplink(nic) || nic.Name != g.iface.Name ||
		nic.HardwareAddr.String() != g.iface.HardwareAddr.String() {
		return nil, ErrProtection
	}
	index := uint32(g.iface.Index)
	sockets, err := NewGatewaySockets([]netip.AddrPort{g.target}, func(descriptor uintptr) bool {
		return bindWindowsIPv4Uplink(syscall.Handle(descriptor), index)
	})
	if err != nil {
		return nil, err
	}
	return sockets.DialContext(ctx, "tcp", target)
}

// Winsock sets IP_UNICAST_IF in network byte order but gets the
// interface index in host byte order. The IPv6 adapter index is distinct.
func bindWindowsIPv4Uplink(h syscall.Handle, index uint32) bool {
	const unicastIf = 31
	if index == 0 || index > 0xffffff {
		return false
	}
	if err := syscall.SetsockoptInt(h, syscall.IPPROTO_IP, unicastIf, int(bits.ReverseBytes32(index))); err != nil {
		return false
	}
	result, err := syscall.GetsockoptInt(h, syscall.IPPROTO_IP, unicastIf)
	return err == nil && result == int(index)
}
