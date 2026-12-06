package entry

import (
	"context"
	"errors"
	"net"
	"net/netip"
	"syscall"
	"testing"
)

func TestWindowsGatewayNeverConnectsToAlternateGateway(t *testing.T) {
	target := netip.MustParseAddrPort("192.0.2.1:443")
	g := &WindowsGateway{target: target}
	for _, endpoint := range []string{"192.0.2.2:443", "192.0.2.1:8443", "[2001:db8::1]:443"} {
		if c, err := g.DialContext(context.Background(), netip.MustParseAddrPort(endpoint)); c != nil || !errors.Is(err, ErrPolicy) {
			t.Fatalf("unexpected result for %s: %v, %v", endpoint, c, err)
		}
	}
	for _, endpoint := range []string{"127.0.0.1:443", "169.254.1.1:443", "[::ffff:192.0.2.1]:443", "[fe80::1]:443", "0.0.0.0:443", "192.0.2.1:8443"} {
		if cap, err := NewWindowsGateway(netip.MustParseAddrPort(endpoint), 1); cap != nil || !errors.Is(err, ErrPolicy) {
			t.Fatalf("invalid gateway %s wasn't rejected: %v", endpoint, err)
		}
	}
	if c, err := g.DialContext(context.Background(), target); c != nil || !errors.Is(err, ErrProtection) {
		t.Fatalf("missing adapter should stop before dialing: %v, %v", c, err)
	}
}

func TestWindowsSocketUplinkOptions(t *testing.T) {
	interfaces, err := net.Interfaces()
	if err != nil {
		t.Fatal(err)
	}
	for _, nic := range interfaces {
		if !usableUplink(&nic) {
			continue
		}
		addrs, err := nic.Addrs()
		if err != nil {
			t.Fatal(err)
		}
		for _, address := range addrs {
			prefix, err := netip.ParsePrefix(address.String())
			if err != nil || !prefix.Addr().Is4() {
				continue
			}
			fd, err := syscall.Socket(syscall.AF_INET, syscall.SOCK_STREAM, syscall.IPPROTO_TCP)
			if err != nil {
				t.Fatal(err)
			}
			defer syscall.Closesocket(fd)
			if bindWindowsIPv4Uplink(fd, 0) || bindWindowsIPv4Uplink(fd, 0x1000000) {
				t.Fatal("unsafe interface index accepted")
			}
			if !bindWindowsIPv4Uplink(fd, uint32(nic.Index)) {
				t.Fatal("Winsock did not confirm the requested IPv4 uplink")
			}
			return // No socket connect or traffic in this test.
		}
	}
	t.Fatal("no active IPv4 uplink for Winsock binding test")
}
