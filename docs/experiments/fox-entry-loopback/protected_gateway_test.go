package entry

import (
	"context"
	"errors"
	"io"
	"net"
	"net/netip"
	"sync/atomic"
	"testing"
	"time"
)

func TestGatewaySocketsTCPProtectionBeforeFlow(t *testing.T) {
	server, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer server.Close()
	addr := server.Addr().(*net.TCPAddr).AddrPort()
	addr = netip.AddrPortFrom(addr.Addr().Unmap(), addr.Port())
	attempts := new(atomic.Int32)
	deny, err := NewGatewaySockets([]netip.AddrPort{addr}, func(uintptr) bool { attempts.Add(1); return false })
	if err != nil {
		t.Fatal(err)
	}
	if c, err := deny.DialContext(t.Context(), "tcp", addr); c != nil || !errors.Is(err, ErrProtection) {
		t.Fatalf("unprotected TCP socket accepted: %v", err)
	}
	_ = server.SetDeadline(time.Now().Add(25 * time.Millisecond))
	if c, err := server.Accept(); err == nil {
		c.Close()
		t.Fatal("unprotected TCP connect reached the listener")
	}
	if attempts.Load() != 1 {
		t.Fatalf("expected one protection attempt, got %d", attempts.Load())
	}
	_ = server.SetDeadline(time.Now().Add(time.Second))
	allow, err := NewGatewaySockets([]netip.AddrPort{addr}, func(uintptr) bool { attempts.Add(1); return true })
	if err != nil {
		t.Fatal(err)
	}
	client, err := allow.DialContext(t.Context(), "tcp", addr)
	if err != nil {
		t.Fatal(err)
	}
	defer client.Close()
	peer, err := server.Accept()
	if err != nil {
		t.Fatal(err)
	}
	defer peer.Close()
	if attempts.Load() != 2 {
		t.Fatal("TCP connected before confirming protection")
	}
	if err := writeAll(client, []byte("data")); err != nil {
		t.Fatal(err)
	}
	_ = peer.SetReadDeadline(time.Now().Add(time.Second))
	var data [4]byte
	if _, err := io.ReadFull(peer, data[:]); err != nil || string(data[:]) != "data" {
		t.Fatalf("protected fixture data: %v", err)
	}
}

func TestGatewaySocketsUDPProtectionAndAllowlist(t *testing.T) {
	taddr := netip.MustParseAddrPort("127.0.0.1:0")
	server, err := net.ListenUDP("udp4", net.UDPAddrFromAddrPort(taddr))
	if err != nil {
		t.Fatal(err)
	}
	defer server.Close()
	addr := server.LocalAddr().(*net.UDPAddr).AddrPort()
	attempts := new(atomic.Int32)
	allowed, err := NewGatewaySockets([]netip.AddrPort{addr}, func(uintptr) bool { attempts.Add(1); return attempts.Load() > 1 })
	if err != nil {
		t.Fatal(err)
	}
	for _, target := range []netip.AddrPort{netip.AddrPort{}, netip.AddrPortFrom(addr.Addr(), 0), netip.MustParseAddrPort("[::1]:443")} {
		if c, err := allowed.DialContext(t.Context(), "udp", target); c != nil || !errors.Is(err, ErrPolicy) {
			t.Fatalf("unlisted address accepted: %v", err)
		}
	}
	ctx, cancel := context.WithCancel(t.Context())
	cancel()
	if c, err := allowed.DialContext(ctx, "udp", addr); c != nil || !errors.Is(err, context.Canceled) {
		t.Fatalf("canceled context returned: %v", err)
	}
	if attempts.Load() != 0 {
		t.Fatal("disallowed sockets reached the owner")
	}
	if c, err := allowed.DialContext(t.Context(), "udp", addr); c != nil || !errors.Is(err, ErrProtection) {
		t.Fatalf("unprotected UDP accepted: %v", err)
	}
	_ = server.SetReadDeadline(time.Now().Add(25 * time.Millisecond))
	var data [10]byte
	if _, _, err := server.ReadFromUDP(data[:]); err == nil {
		t.Fatal("unprotected UDP data reached server")
	}
	c, err := allowed.DialContext(t.Context(), "udp", addr)
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	if err := writeAll(c, []byte("provider")); err != nil {
		t.Fatal(err)
	}
	_ = server.SetReadDeadline(time.Now().Add(time.Second))
	n, _, err := server.ReadFromUDP(data[:])
	if err != nil || string(data[:n]) != "provider" || attempts.Load() != 2 {
		t.Fatalf("protected UDP fixture failed: %v", err)
	}
}

func TestGatewaySocketsRejectMissingProtector(t *testing.T) {
	addr := netip.MustParseAddrPort("127.0.0.1:443")
	if g, err := NewGatewaySockets([]netip.AddrPort{addr}, nil); g != nil || !errors.Is(err, ErrPolicy) {
		t.Fatalf("missing protector: %v", err)
	}
	for _, bad := range []netip.AddrPort{netip.MustParseAddrPort("0.0.0.0:443"), netip.MustParseAddrPort("[::ffff:127.0.0.1]:443"), netip.MustParseAddrPort("224.0.0.1:443")} {
		if g, err := NewGatewaySockets([]netip.AddrPort{bad}, func(uintptr) bool { return true }); g != nil || !errors.Is(err, ErrPolicy) {
			t.Fatalf("unsafe allowlist entry accepted: %v", err)
		}
	}
}
