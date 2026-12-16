package proxy

import (
	"context"
	"errors"
	"io"
	"net"
	"net/url"
	"os"
	"strings"
	"sync"
	"time"
)

// ownedH2Session carries both TCP CONNECT and CONNECT-UDP streams over the
// single TLS connection returned by an ownedEntryDial.
type ownedH2Session struct {
	conn      *udpH2Conn
	token     string
	timeout   time.Duration
	closeOnce sync.Once
	stop      context.CancelFunc
}

func dialOwnedEntryUnifiedH2WithSetup(lifetime, attempt context.Context, proxyURL *url.URL, token string, timeout time.Duration, dial ownedEntryDial) (*ownedH2Session, error) {
	if dial == nil || proxyURL == nil || proxyURL.Scheme != "https" ||
		proxyURL.User != nil || proxyURL.Opaque != "" || proxyURL.Hostname() == "" ||
		(proxyURL.Port() != "" && proxyURL.Port() != "443" && proxyURL.Port() != "2499") ||
		strings.TrimSpace(token) == "" || timeout <= 0 {
		return nil, errOwnedEntryUnavailable
	}
	host := proxyURL.Hostname()
	port := proxyURL.Port()
	if port == "" {
		port = "443"
	}
	authority := net.JoinHostPort(host, port)
	setup, cancel := context.WithTimeout(attempt, timeout)
	defer cancel()

	if setup.Err() != nil {
		return nil, setup.Err()
	}
	dialed, err := dial(setup, authority)
	if err != nil {
		if dialed != nil {
			_ = dialed.Close()
		}
		return nil, err
	}
	if dialed == nil {
		return nil, errOwnedEntryUnavailable
	}
	raw := newWatchedConn(dialed)
	secured, err := goHandshake(setup, raw, host)
	if err != nil {
		_ = raw.Close()
		return nil, err
	}
	conn, err := newUDPH2ConnWithOptions(setup, secured, authority, false, 0)
	if err != nil {
		_ = secured.Close()
		return nil, err
	}
	conn.uploading = raw.uploading
	if err := lifetime.Err(); err != nil {
		conn.fail(err)
		return nil, err
	}
	release := make(chan struct{})
	s := &ownedH2Session{
		conn:    conn,
		token:   token,
		timeout: timeout,
		stop:    func() { close(release) },
	}
	go func() {
		select {
		case <-lifetime.Done():
			_ = s.Close()
		case <-release:
		}
	}()
	return s, nil
}

func (s *ownedH2Session) OpenTunnel(authority string) (net.Conn, error) {
	ctx := context.Background()
	if s.timeout > 0 {
		var cancel context.CancelFunc
		ctx, cancel = context.WithTimeout(ctx, s.timeout)
		defer cancel()
	}
	return s.conn.openConnect(ctx, s.token, authority)
}

func (s *ownedH2Session) OpenUDP(host, port string) (UDPTunnel, error) {
	ctx, cancel := context.WithTimeout(context.Background(), udpH2OpenTimeout)
	defer cancel()
	return s.conn.open(ctx, s.token, host, port)
}

func (s *ownedH2Session) IsAlive() bool {
	return s != nil && s.conn != nil && !s.conn.ended()
}

func (s *ownedH2Session) Close() error {
	s.closeOnce.Do(func() {
		if s.stop != nil {
			s.stop()
		}
		if s.conn != nil {
			s.conn.fail(errUDPConnClosed)
		}
	})
	return nil
}

// h2ConnectConn adapts a TCP CONNECT stream on udpH2Conn to net.Conn.
type h2ConnectConn struct {
	s         *udpH2Stream
	authority string
	closeOnce sync.Once
}

func (c *h2ConnectConn) Read(p []byte) (int, error) {
	s := c.s
	s.rxMu.Lock()
	for len(s.rxBuf) == 0 {
		if s.rxEOF {
			s.rxMu.Unlock()
			return 0, io.EOF
		}
		if s.isDone() {
			err := s.err
			s.rxMu.Unlock()
			if errors.Is(err, errUDPStreamEnded) {
				return 0, io.EOF
			}
			if err == nil {
				return 0, net.ErrClosed
			}
			return 0, err
		}
		if !s.readDeadline.IsZero() && !time.Now().Before(s.readDeadline) {
			s.rxMu.Unlock()
			return 0, os.ErrDeadlineExceeded
		}
		s.rxCond.Wait()
	}
	n := copy(p, s.rxBuf)
	copy(s.rxBuf, s.rxBuf[n:])
	s.rxBuf = s.rxBuf[:len(s.rxBuf)-n]
	s.rxUnacked += uint32(n)
	var ack uint32
	if s.rxUnacked >= udpH2WindowStep {
		ack = s.rxUnacked
		s.rxUnacked = 0
	}
	s.rxMu.Unlock()
	if ack > 0 && !s.stopped.Load() {
		id := s.id.Load()
		s.c.control(func() error {
			if s.stopped.Load() {
				return nil
			}
			return s.c.fr.WriteWindowUpdate(id, ack)
		})
	}
	return n, nil
}

func (c *h2ConnectConn) Write(p []byte) (int, error) {
	s := c.s
	conn := s.c
	written := 0
	for len(p) > 0 {
		conn.mu.Lock()
		for conn.err == nil && !s.isDone() && !s.writeClosed &&
			(conn.queued >= udpH2MaxQueued || conn.sendWindow <= 0 || s.sendWindow <= 0) &&
			(s.writeDeadline.IsZero() || time.Now().Before(s.writeDeadline)) {
			conn.winCond.Wait()
		}
		if s.writeClosed {
			conn.mu.Unlock()
			return written, net.ErrClosed
		}
		if s.isDone() {
			err := s.err
			conn.mu.Unlock()
			if err == nil {
				err = net.ErrClosed
			}
			return written, err
		}
		if conn.err != nil {
			err := conn.err
			conn.mu.Unlock()
			return written, err
		}
		if !s.writeDeadline.IsZero() && !time.Now().Before(s.writeDeadline) {
			conn.mu.Unlock()
			return written, os.ErrDeadlineExceeded
		}
		avail := min(len(p), udpH2MaxQueued-conn.queued, int(conn.sendWindow), int(s.sendWindow), int(conn.maxFrameSize))
		if avail <= 0 {
			conn.mu.Unlock()
			continue
		}
		chunk := append([]byte(nil), p[:avail]...)
		conn.queued += avail
		conn.sendWindow -= int64(avail)
		s.sendWindow -= int64(avail)
		conn.mu.Unlock()

		select {
		case conn.data <- udpH2Packet{stream: s, capsule: chunk}:
			p = p[avail:]
			written += avail
		case <-s.done:
			conn.mu.Lock()
			conn.queued -= avail
			conn.sendWindow += int64(avail)
			s.sendWindow += int64(avail)
			conn.winCond.Broadcast()
			conn.mu.Unlock()
			err := s.err
			if err == nil {
				err = net.ErrClosed
			}
			return written, err
		case <-conn.done:
			return written, errUDPConnClosed
		}
	}
	return written, nil
}

func (c *h2ConnectConn) CloseWrite() error {
	s := c.s
	conn := s.c
	conn.mu.Lock()
	if s.writeClosed || s.isDone() || conn.err != nil {
		conn.mu.Unlock()
		return nil
	}
	s.writeClosed = true
	conn.winCond.Broadcast()
	conn.mu.Unlock()
	select {
	case conn.data <- udpH2Packet{stream: s, endStream: true}:
	case <-s.done:
	case <-conn.done:
	}
	return nil
}

func (c *h2ConnectConn) Close() error {
	c.closeOnce.Do(func() {
		c.s.c.endStream(c.s, net.ErrClosed)
	})
	return nil
}

type h2TunnelAddr string

func (a h2TunnelAddr) Network() string { return "tcp" }
func (a h2TunnelAddr) String() string  { return string(a) }

func (c *h2ConnectConn) LocalAddr() net.Addr  { return c.s.c.conn.LocalAddr() }
func (c *h2ConnectConn) RemoteAddr() net.Addr { return h2TunnelAddr(c.authority) }

func (c *h2ConnectConn) SetDeadline(t time.Time) error {
	_ = c.SetReadDeadline(t)
	return c.SetWriteDeadline(t)
}

func (c *h2ConnectConn) SetReadDeadline(t time.Time) error {
	s := c.s
	s.rxMu.Lock()
	defer s.rxMu.Unlock()
	s.readDeadline = t
	if s.readTimer != nil {
		s.readTimer.Stop()
		s.readTimer = nil
	}
	if !t.IsZero() && !s.isDone() {
		wait := time.Until(t)
		if wait <= 0 {
			s.rxCond.Broadcast()
		} else {
			s.readTimer = time.AfterFunc(wait, func() {
				s.rxMu.Lock()
				s.rxCond.Broadcast()
				s.rxMu.Unlock()
			})
		}
	}
	return nil
}

func (c *h2ConnectConn) SetWriteDeadline(t time.Time) error {
	s := c.s
	conn := s.c
	conn.mu.Lock()
	defer conn.mu.Unlock()
	s.writeDeadline = t
	if s.writeTimer != nil {
		s.writeTimer.Stop()
		s.writeTimer = nil
	}
	if !t.IsZero() && !s.isDone() {
		wait := time.Until(t)
		if wait <= 0 {
			conn.winCond.Broadcast()
		} else {
			s.writeTimer = time.AfterFunc(wait, func() {
				conn.mu.Lock()
				conn.winCond.Broadcast()
				conn.mu.Unlock()
			})
		}
	}
	return nil
}
