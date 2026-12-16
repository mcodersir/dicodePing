package proxy

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"net/netip"
	"net/url"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"golang.org/x/net/http2"
	"golang.org/x/net/http2/hpack"

	"dicodeping/fox/internal/guardian"
)

func TestOwnedVerifiedFoxEntrySupportsTCPAndUDP(t *testing.T) {
	certServer := httptest.NewUnstartedServer(http.NotFoundHandler())
	certServer.EnableHTTP2 = true
	certServer.StartTLS()
	cert := certServer.TLS.Certificates[0]
	leaf := certServer.Certificate()
	certServer.Close()

	roots := x509.NewCertPool()
	roots.AddCert(leaf)
	priorRoots := upstreamRoots.Load()
	upstreamRoots.Store(roots)
	defer upstreamRoots.Store(priorRoots)

	ln, err := tls.Listen("tcp", "127.0.0.1:0", &tls.Config{
		Certificates: []tls.Certificate{cert},
		NextProtos:   []string{"h2"},
	})
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()

	var accepted atomic.Int32
	go serveUnifiedH2TestProxy(t, ln, &accepted)

	var dials atomic.Int32
	via := func(ctx context.Context, requested string) (net.Conn, error) {
		dials.Add(1)
		if requested != "example.com:443" {
			return nil, errors.New("unexpected authority")
		}
		return (&net.Dialer{}).DialContext(ctx, "tcp", ln.Addr().String())
	}

	pass := &guardian.ProxyPassInfo{
		RawToken: "owned-udp-token",
		Claims:   guardian.ProxyPassClaims{Exp: time.Now().Add(time.Hour).Unix()},
	}
	entry, err := openOwnedFoxWithProbe(t.Context(), t.Context(),
		&url.URL{Scheme: "https", Host: "example.com:443"},
		pass, 4*time.Second, via,
		func(ctx context.Context, s tunnelOpener) error {
			conn, err := s.OpenTunnel("probe.example:443")
			if err != nil {
				return err
			}
			defer conn.Close()
			if _, err := io.WriteString(conn, "ping"); err != nil {
				return err
			}
			buf := make([]byte, 9)
			if _, err := io.ReadFull(conn, buf); err != nil {
				return err
			}
			if string(buf) != "tcp:ping!" {
				return errors.New("unexpected tcp echo: " + string(buf))
			}
			return nil
		})
	if err != nil {
		t.Fatalf("openOwnedFoxWithProbe failed: %v", err)
	}
	defer entry.Close()

	if dials.Load() != 1 || accepted.Load() != 1 {
		t.Fatalf("expected single owned dial, got dials=%d accepted=%d", dials.Load(), accepted.Load())
	}

	// Verify unsupported non-DNS UDP ports are refused cleanly.
	if _, err := entry.OpenUDP("discord.example:3479", ""); !errors.Is(err, ErrUDPPort) {
		t.Fatalf("expected ErrUDPPort for port 3479, got %v", err)
	}

	// Verify DNS over UDP (port 53) uses DoH exchange.
	entry.exchange = func(_ context.Context, q []byte) ([]byte, error) {
		return append([]byte("dns:"), q...), nil
	}
	dnsTun, err := entry.OpenUDP("1.1.1.1:53", "")
	if err != nil {
		t.Fatalf("OpenUDP port 53 failed: %v", err)
	}
	if err := dnsTun.WritePacket([]byte("q1")); err != nil {
		t.Fatal(err)
	}
	if got := readPacket(t, dnsTun); got != "dns:q1" {
		t.Fatalf("expected dns:q1, got %q", got)
	}
	_ = dnsTun.Close()

	// Serve over SOCKS5 to verify UDP ASSOCIATE works (not 0x07 Command Not Supported).
	socksLn, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer socksLn.Close()
	go ServeSOCKS(socksLn, NewSOCKSServer(entry, 3*time.Second, 0, 16))

	tcpCtrl, udpConn, relay := dialSOCKS5UDPAssociate(t, socksLn.Addr().String())
	defer tcpCtrl.Close()
	defer udpConn.Close()

	for _, target := range []string{"198.51.100.10:443", "198.51.100.11:3478", "198.51.100.12:50000"} {
		pkt := buildTestSOCKSUDPPacket(target, []byte("voice-"+target))
		if _, err := udpConn.WriteToUDPAddrPort(pkt, relay); err != nil {
			t.Fatal(err)
		}
		gotTarget, gotPayload := readTestSOCKSUDPPacket(t, udpConn)
		if gotTarget != target || string(gotPayload) != "udp:voice-"+target {
			t.Fatalf("target=%s payload=%q", gotTarget, gotPayload)
		}
	}
}

func serveUnifiedH2TestProxy(t *testing.T, ln net.Listener, accepted *atomic.Int32) {
	t.Helper()
	for {
		raw, err := ln.Accept()
		if err != nil {
			return
		}
		accepted.Add(1)
		go func(conn net.Conn) {
			defer conn.Close()
			preface := make([]byte, len(udpH2Preface))
			if _, err := io.ReadFull(conn, preface); err != nil || string(preface) != udpH2Preface {
				return
			}
			fr := http2.NewFramer(conn, conn)
			fr.ReadMetaHeaders = hpack.NewDecoder(4096, nil)
			var mu sync.Mutex
			write := func(fn func(*http2.Framer) error) {
				mu.Lock()
				defer mu.Unlock()
				_ = fn(fr)
			}
			write(func(f *http2.Framer) error {
				return f.WriteSettings(http2.Setting{ID: http2.SettingEnableConnectProtocol, Val: 1})
			})
			var hbuf bytes.Buffer
			henc := hpack.NewEncoder(&hbuf)
			streams := map[uint32]string{}
			for {
				frame, err := fr.ReadFrame()
				if err != nil {
					return
				}
				switch f := frame.(type) {
				case *http2.SettingsFrame:
					if !f.IsAck() {
						write(func(fr *http2.Framer) error { return fr.WriteSettingsAck() })
					}
				case *http2.PingFrame:
					if !f.IsAck() {
						d := f.Data
						write(func(fr *http2.Framer) error { return fr.WritePing(true, d) })
					}
				case *http2.MetaHeadersFrame:
					proto := f.PseudoValue("protocol")
					streams[f.StreamID] = proto
					hbuf.Reset()
					_ = henc.WriteField(hpack.HeaderField{Name: ":status", Value: "200"})
					if proto == "connect-udp" {
						_ = henc.WriteField(hpack.HeaderField{Name: "capsule-protocol", Value: "?1"})
					}
					hdrBytes := append([]byte(nil), hbuf.Bytes()...)
					id := f.StreamID
					write(func(fr *http2.Framer) error {
						return fr.WriteHeaders(http2.HeadersFrameParam{StreamID: id, BlockFragment: hdrBytes, EndHeaders: true})
					})
				case *http2.DataFrame:
					id := f.StreamID
					data := append([]byte(nil), f.Data()...)
					if streams[id] == "connect-udp" {
						k, n1 := quicVarint(data)
						sz, n2 := quicVarint(data[n1:])
						if n1 > 0 && n2 > 0 && k == 0 && int(sz) <= len(data)-n1-n2 {
							ctxID, n3 := quicVarint(data[n1+n2:])
							if n3 > 0 && ctxID == 0 {
								payload := append([]byte("udp:"), data[n1+n2+n3:n1+n2+int(sz)]...)
								cap := appendQUICVarint(nil, 0)
								cap = appendQUICVarint(cap, uint64(len(payload)+1))
								cap = append(cap, 0)
								cap = append(cap, payload...)
								write(func(fr *http2.Framer) error { return fr.WriteData(id, false, cap) })
							}
						}
					} else {
						resp := append([]byte("tcp:"), data...)
						resp = append(resp, '!')
						write(func(fr *http2.Framer) error { return fr.WriteData(id, false, resp) })
					}
				}
			}
		}(raw)
	}
}

type mockEchoUDPOpener struct {
	mu     sync.Mutex
	opened []string
}

func (m *mockEchoUDPOpener) OpenTunnel(string) (net.Conn, error) {
	return nil, errors.New("unused")
}

func (m *mockEchoUDPOpener) OpenUDP(authority, _ string) (UDPTunnel, error) {
	m.mu.Lock()
	m.opened = append(m.opened, authority)
	m.mu.Unlock()
	return &mockLoopbackUDPTunnel{target: authority, ch: make(chan []byte, 16), closed: make(chan struct{})}, nil
}

type mockLoopbackUDPTunnel struct {
	target string
	ch     chan []byte
	closed chan struct{}
	once   sync.Once
}

func (t *mockLoopbackUDPTunnel) ReadPacket(p []byte) (int, error) {
	select {
	case pkt := <-t.ch:
		return copy(p, pkt), nil
	case <-t.closed:
		return 0, net.ErrClosed
	}
}

func (t *mockLoopbackUDPTunnel) WritePacket(p []byte) error {
	select {
	case <-t.closed:
		return net.ErrClosed
	case t.ch <- append([]byte(t.target+"|"), p...):
		return nil
	}
}

func (t *mockLoopbackUDPTunnel) Close() error {
	t.once.Do(func() { close(t.closed) })
	return nil
}

func TestSOCKS5UDPAssociationSupportsMultipleClientPorts(t *testing.T) {
	t.Parallel()
	if udpFlowIdle < 5*time.Minute {
		t.Fatalf("udpFlowIdle=%s, want >= 5m", udpFlowIdle)
	}
	opener := &mockEchoUDPOpener{}
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go ServeSOCKS(ln, NewSOCKSServer(opener, 3*time.Second, 0, 16))

	tcpCtrl, udp1, relay := dialSOCKS5UDPAssociate(t, ln.Addr().String())
	defer tcpCtrl.Close()
	defer udp1.Close()

	udp2, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer udp2.Close()

	// Two distinct client source ports on the same association sending to the same target
	// must both work and receive replies at their own respective source ports.
	if _, err := udp1.WriteToUDPAddrPort(buildTestSOCKSUDPPacket("198.51.100.2:3478", []byte("from-p1")), relay); err != nil {
		t.Fatal(err)
	}
	if _, err := udp2.WriteToUDPAddrPort(buildTestSOCKSUDPPacket("198.51.100.2:3478", []byte("from-p2")), relay); err != nil {
		t.Fatal(err)
	}
	if _, err := udp2.WriteToUDPAddrPort(buildTestSOCKSUDPPacket("198.51.100.3:50001", []byte("from-p2-rtp")), relay); err != nil {
		t.Fatal(err)
	}

	tgt1, pl1 := readTestSOCKSUDPPacket(t, udp1)
	if tgt1 != "198.51.100.2:3478" || string(pl1) != "198.51.100.2:3478|from-p1" {
		t.Fatalf("udp1 got target=%s payload=%q", tgt1, pl1)
	}
	seen := map[string]string{}
	for range 2 {
		tgt, pl := readTestSOCKSUDPPacket(t, udp2)
		seen[tgt] = string(pl)
	}
	if seen["198.51.100.2:3478"] != "198.51.100.2:3478|from-p2" || seen["198.51.100.3:50001"] != "198.51.100.3:50001|from-p2-rtp" {
		t.Fatalf("udp2 got %+v", seen)
	}
}

func TestOpenWarpUDPAndRoutedFallbackPorts(t *testing.T) {
	// Not parallel: uses SetWarpUDP global.
	socksAddr := startMockSOCKS5UDPServer(t)

	SetWarpUDP(func(ctx context.Context, authority string) (UDPTunnel, error) {
		return OpenWarpUDP(ctx, socksAddr, authority)
	}, false)
	t.Cleanup(func() { SetWarpUDP(nil, false) })

	upstream := &mockEchoUDPOpener{}
	routed := NewRoutedOpener(upstream)
	defer routed.Close()
	routed.exchange = func(_ context.Context, q []byte) ([]byte, error) {
		return append([]byte("doh:"), q...), nil
	}

	// Mozilla-carried ports go to upstream.
	for _, port := range []string{"443", "3478", "50000", "65534"} {
		target := "198.51.100.20:" + port
		tun, err := routed.OpenUDP(target, "")
		if err != nil {
			t.Fatalf("OpenUDP(%s): %v", target, err)
		}
		if err := tun.WritePacket([]byte("hi")); err != nil {
			t.Fatal(err)
		}
		if got := readPacket(t, tun); got != target+"|hi" {
			t.Fatalf("upstream %s got %q", target, got)
		}
		_ = tun.Close()
	}

	// Discord/Telegram/WebRTC ports not carried by Mozilla go through WARP SOCKS5 UDP ASSOCIATE.
	for _, port := range []string{"3479", "5349", "19302", "19309", "16384", "32768", "65535"} {
		target := "203.0.113.40:" + port
		tun, err := routed.OpenUDP(target, "")
		if err != nil {
			t.Fatalf("OpenUDP WARP(%s): %v", target, err)
		}
		if err := tun.WritePacket([]byte("call")); err != nil {
			t.Fatal(err)
		}
		if got := readPacket(t, tun); got != "warp:"+target+"|call" {
			t.Fatalf("WARP %s got %q", target, got)
		}
		_ = tun.Close()
	}

	// DNS port 53 uses DoH.
	dnsTun, err := routed.OpenUDP("1.1.1.1:53", "")
	if err != nil {
		t.Fatal(err)
	}
	if err := dnsTun.WritePacket([]byte("q")); err != nil {
		t.Fatal(err)
	}
	if got := readPacket(t, dnsTun); got != "doh:q" {
		t.Fatalf("DNS got %q", got)
	}
	_ = dnsTun.Close()
}

func TestUDPH2StoppedStreamRefundsSendWindow(t *testing.T) {
	t.Parallel()
	a, b := net.Pipe()
	defer a.Close()
	defer b.Close()
	c := &udpH2Conn{
		conn:       a,
		done:       make(chan struct{}),
		streams:    map[uint32]*udpH2Stream{},
		sendWindow: 1000,
		maxFrameSize: 16384,
	}
	c.winCond = sync.NewCond(&c.mu)
	s := &udpH2Stream{c: c, sendWindow: 500, done: make(chan struct{})}
	s.stopped.Store(true)
	c.queued = 120
	c.sendWindow -= 120
	s.sendWindow -= 120

	if err := c.writeCapsule(udpH2Packet{stream: s, capsule: make([]byte, 120)}); err != nil {
		t.Fatal(err)
	}
	c.mu.Lock()
	defer c.mu.Unlock()
	if c.queued != 0 || c.sendWindow != 1000 || s.sendWindow != 500 {
		t.Fatalf("send window leaked: queued=%d connWin=%d streamWin=%d", c.queued, c.sendWindow, s.sendWindow)
	}
}

func startMockSOCKS5UDPServer(t *testing.T) string {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = ln.Close() })
	go func() {
		for {
			conn, err := ln.Accept()
			if err != nil {
				return
			}
			go serveMockSOCKS5UDP(conn)
		}
	}()
	return ln.Addr().String()
}

func serveMockSOCKS5UDP(conn net.Conn) {
	defer conn.Close()
	var hdr [2]byte
	if _, err := io.ReadFull(conn, hdr[:]); err != nil {
		return
	}
	methods := make([]byte, int(hdr[1]))
	if _, err := io.ReadFull(conn, methods); err != nil {
		return
	}
	if _, err := conn.Write([]byte{socksVersion5, socksAuthNoAuth}); err != nil {
		return
	}
	var req [4]byte
	if _, err := io.ReadFull(conn, req[:]); err != nil || req[1] != socksCmdUDP {
		return
	}
	_, _ = readSOCKSAddr(conn, req[3])
	var port [2]byte
	_, _ = io.ReadFull(conn, port[:])

	udpSock, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		return
	}
	defer udpSock.Close()
	// Reply with 0.0.0.0:<port> to verify unspecified BND.ADDR substitution too.
	udpPort := udpSock.LocalAddr().(*net.UDPAddr).Port
	_, err = conn.Write([]byte{socksVersion5, socksReplySuccess, 0x00, socksAtypIPv4, 0, 0, 0, 0, byte(udpPort >> 8), byte(udpPort)})
	if err != nil {
		return
	}
	go func() {
		_, _ = io.Copy(io.Discard, conn)
		_ = udpSock.Close()
	}()
	buf := make([]byte, 65536)
	for {
		n, from, err := udpSock.ReadFromUDPAddrPort(buf)
		if err != nil {
			return
		}
		target, payload, ok := parseUDPRequest(buf[:n])
		if !ok {
			continue
		}
		reply := buildTestSOCKSUDPPacket(target, append([]byte("warp:"+target+"|"), payload...))
		_, _ = udpSock.WriteToUDPAddrPort(reply, from)
	}
}

func dialSOCKS5UDPAssociate(t *testing.T, addr string) (net.Conn, *net.UDPConn, netip.AddrPort) {
	t.Helper()
	tcpConn, err := net.Dial("tcp", addr)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := tcpConn.Write([]byte{socksVersion5, 0x01, socksAuthNoAuth}); err != nil {
		t.Fatal(err)
	}
	var method [2]byte
	if _, err := io.ReadFull(tcpConn, method[:]); err != nil {
		t.Fatal(err)
	}
	if _, err := tcpConn.Write([]byte{socksVersion5, socksCmdUDP, 0x00, socksAtypIPv4, 0, 0, 0, 0, 0, 0}); err != nil {
		t.Fatal(err)
	}
	relay, err := readSOCKSUDPAssociateReply(tcpConn)
	if err != nil {
		t.Fatalf("UDP ASSOCIATE failed: %v", err)
	}
	udpConn, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	_ = udpConn.SetReadDeadline(time.Now().Add(4 * time.Second))
	return tcpConn, udpConn, relay
}

func buildTestSOCKSUDPPacket(target string, payload []byte) []byte {
	hdr := udpReplyHeader(target)
	return append(hdr, payload...)
}

func readTestSOCKSUDPPacket(t *testing.T, conn *net.UDPConn) (string, []byte) {
	t.Helper()
	buf := make([]byte, 65536)
	n, _, err := conn.ReadFromUDPAddrPort(buf)
	if err != nil {
		t.Fatal(err)
	}
	target, payload, ok := parseUDPRequest(buf[:n])
	if !ok {
		t.Fatalf("invalid SOCKS5 UDP reply: %x", buf[:n])
	}
	return target, append([]byte(nil), payload...)
}

func init() {
	// Ensure binary is referenced if needed; kept explicit.
	_ = binary.BigEndian
}
