package proxy

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"sync"
	"sync/atomic"
	"time"
)

// OpenWarpUDP opens a UDP tunnel to authority through a local SOCKS5 proxy
// (such as the WARP engine's listener) using RFC 1928 UDP ASSOCIATE.
func OpenWarpUDP(ctx context.Context, proxyAddr, authority string) (UDPTunnel, error) {
	if proxyAddr == "" {
		return nil, errWarpNotReady
	}
	if _, _, err := net.SplitHostPort(authority); err != nil {
		return nil, err
	}
	tcpConn, err := (&net.Dialer{}).DialContext(ctx, "tcp", proxyAddr)
	if err != nil {
		return nil, err
	}
	cleanup := true
	defer func() {
		if cleanup {
			_ = tcpConn.Close()
		}
	}()

	if deadline, ok := ctx.Deadline(); ok {
		_ = tcpConn.SetDeadline(deadline)
	} else {
		_ = tcpConn.SetDeadline(time.Now().Add(warpTunnelTimeout))
	}
	stop := context.AfterFunc(ctx, func() { _ = tcpConn.SetDeadline(time.Unix(1, 0)) })

	if _, err := tcpConn.Write([]byte{socksVersion5, 0x01, socksAuthNoAuth}); err != nil {
		stop()
		return nil, err
	}
	var method [2]byte
	if _, err := io.ReadFull(tcpConn, method[:]); err != nil {
		stop()
		return nil, err
	}
	if method[0] != socksVersion5 || method[1] != socksAuthNoAuth {
		stop()
		return nil, fmt.Errorf("WARP SOCKS5 rejected no-auth (method=%d)", method[1])
	}

	localIP, _ := addrOf(tcpConn.LocalAddr())
	if !localIP.IsValid() {
		localIP = netip.IPv4Unspecified()
	}
	udpConn, err := net.ListenUDP("udp", &net.UDPAddr{IP: localIP.AsSlice()})
	if err != nil {
		stop()
		return nil, err
	}
	defer func() {
		if cleanup {
			_ = udpConn.Close()
		}
	}()

	req := buildSOCKSUDPAssociateReq(udpConn.LocalAddr())
	if _, err := tcpConn.Write(req); err != nil {
		stop()
		return nil, err
	}
	relay, err := readSOCKSUDPAssociateReply(tcpConn)
	if !stop() && err == nil {
		err = ctx.Err()
	}
	if err != nil {
		return nil, err
	}
	if !relay.Addr().IsValid() || relay.Addr().IsUnspecified() {
		if remoteIP, ok := addrOf(tcpConn.RemoteAddr()); ok {
			relay = netip.AddrPortFrom(remoteIP, relay.Port())
		}
	}
	if !relay.IsValid() || relay.Port() == 0 {
		return nil, errors.New("WARP SOCKS5 returned an invalid UDP relay address")
	}
	_ = tcpConn.SetDeadline(time.Time{})
	cleanup = false

	t := &warpUDPTunnel{
		tcp:    tcpConn,
		udp:    udpConn,
		relay:  relay,
		header: udpReplyHeader(authority),
	}
	go func() {
		_, _ = io.Copy(io.Discard, tcpConn)
		_ = t.Close()
	}()
	return t, nil
}

func buildSOCKSUDPAssociateReq(addr net.Addr) []byte {
	ip := net.IPv4zero
	port := 0
	if udpAddr, ok := addr.(*net.UDPAddr); ok {
		if udpAddr.IP != nil {
			ip = udpAddr.IP
		}
		port = udpAddr.Port
	}
	atyp := byte(socksAtypIPv4)
	addrBytes := ip.To4()
	if addrBytes == nil {
		atyp = socksAtypIPv6
		addrBytes = ip.To16()
		if addrBytes == nil {
			atyp = socksAtypIPv4
			addrBytes = net.IPv4zero.To4()
		}
	}
	req := make([]byte, 0, 6+len(addrBytes))
	req = append(req, socksVersion5, socksCmdUDP, 0x00, atyp)
	req = append(req, addrBytes...)
	return binary.BigEndian.AppendUint16(req, uint16(port))
}

func readSOCKSUDPAssociateReply(r io.Reader) (netip.AddrPort, error) {
	var hdr [4]byte
	if _, err := io.ReadFull(r, hdr[:]); err != nil {
		return netip.AddrPort{}, err
	}
	if hdr[0] != socksVersion5 {
		return netip.AddrPort{}, fmt.Errorf("unexpected SOCKS5 reply version %d", hdr[0])
	}
	if hdr[1] != socksReplySuccess {
		return netip.AddrPort{}, fmt.Errorf("WARP SOCKS5 UDP ASSOCIATE failed (reply=%d)", hdr[1])
	}
	var ip netip.Addr
	switch hdr[3] {
	case socksAtypIPv4:
		var buf [4]byte
		if _, err := io.ReadFull(r, buf[:]); err != nil {
			return netip.AddrPort{}, err
		}
		ip = netip.AddrFrom4(buf)
	case socksAtypIPv6:
		var buf [16]byte
		if _, err := io.ReadFull(r, buf[:]); err != nil {
			return netip.AddrPort{}, err
		}
		ip = netip.AddrFrom16(buf)
	case socksAtypDomain:
		var size [1]byte
		if _, err := io.ReadFull(r, size[:]); err != nil {
			return netip.AddrPort{}, err
		}
		buf := make([]byte, int(size[0]))
		if _, err := io.ReadFull(r, buf); err != nil {
			return netip.AddrPort{}, err
		}
		if parsed, err := netip.ParseAddr(string(buf)); err == nil {
			ip = parsed.Unmap()
		}
	default:
		return netip.AddrPort{}, errUnsupportedAddrType
	}
	var portBuf [2]byte
	if _, err := io.ReadFull(r, portBuf[:]); err != nil {
		return netip.AddrPort{}, err
	}
	port := binary.BigEndian.Uint16(portBuf[:])
	return netip.AddrPortFrom(ip.Unmap(), port), nil
}

type warpUDPTunnel struct {
	tcp       net.Conn
	udp       *net.UDPConn
	relay     netip.AddrPort
	header    []byte
	closed    atomic.Bool
	closeOnce sync.Once
}

func (t *warpUDPTunnel) ReadPacket(p []byte) (int, error) {
	buf := make([]byte, len(t.header)+udpMaxPacket+260)
	for {
		n, from, err := t.udp.ReadFromUDPAddrPort(buf)
		if err != nil {
			if t.closed.Load() || errors.Is(err, net.ErrClosed) {
				return 0, err
			}
			time.Sleep(udpSocketErrorPause)
			continue
		}
		if netip.AddrPortFrom(from.Addr().Unmap(), from.Port()) != t.relay {
			continue
		}
		_, payload, ok := parseUDPRequest(buf[:n])
		if !ok {
			continue
		}
		return copy(p, payload), nil
	}
}

func (t *warpUDPTunnel) WritePacket(p []byte) error {
	if t.closed.Load() {
		return net.ErrClosed
	}
	pkt := make([]byte, len(t.header)+len(p))
	copy(pkt, t.header)
	copy(pkt[len(t.header):], p)
	if _, err := t.udp.WriteToUDPAddrPort(pkt, t.relay); err != nil && (t.closed.Load() || errors.Is(err, net.ErrClosed)) {
		return err
	}
	return nil
}

func (t *warpUDPTunnel) Close() error {
	t.closeOnce.Do(func() {
		t.closed.Store(true)
		_ = t.udp.Close()
		_ = t.tcp.Close()
	})
	return nil
}
