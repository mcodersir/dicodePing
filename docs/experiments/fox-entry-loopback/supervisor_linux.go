//go:build linux && !android

package entry

import (
	"context"
	"errors"
	"io"
	"net"
	"os"
	"os/exec"
	"strconv"
	"sync"
	"syscall"
	"time"
)

// Supervisor is a local IPC experiment. Its child receives an anonymous control
// descriptor from os/exec. It never trusts a socket path, port or stdout message.
type Supervisor struct {
	ctx     context.Context
	cancel  context.CancelFunc
	control *net.UnixConn
	proc    *os.Process
	done    chan struct{}
	allowed map[string]struct{}
	handoff chan struct{}
	mu      sync.Mutex
	active  map[net.Conn]struct{}
}

const ipcWindow = 3 * time.Second
const ipcReady = 0x85
const ipcOpen = 0x86
const ipcOK = 0x87
const ipcDenied = 0x88

// StartSupervisor takes an unstarted, trusted child command. Its descriptor 3
// must be passed to ServeOwnedProvider. Selecting and verifying the binary is
// the responsibility of the caller; this is not a WARP binary launcher yet.
func StartSupervisor(ctx context.Context, cmd *exec.Cmd, hosts []string) (*Supervisor, error) {
	allowed, err := exactHosts(hosts)
	if err != nil || cmd == nil || cmd.Process != nil || len(cmd.ExtraFiles) != 0 {
		return nil, ErrPolicy
	}
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	owner, child, err := pair(syscall.SOCK_SEQPACKET)
	if err != nil {
		return nil, ErrProvider
	}
	defer child.Close()
	ctl, err := unixConn(owner)
	if err != nil {
		return nil, ErrProvider
	}
	cmd.ExtraFiles = []*os.File{child}
	if err := cmd.Start(); err != nil {
		_ = ctl.Close()
		return nil, ErrProvider
	}
	// Closing this copy leaves precisely the exec child's inherited peer.
	_ = child.Close()
	life, cancel := context.WithCancel(ctx)
	s := &Supervisor{ctx: life, cancel: cancel, control: ctl, proc: cmd.Process, done: make(chan struct{}), allowed: allowed, handoff: make(chan struct{}, 1), active: map[net.Conn]struct{}{}}
	go func() { _ = cmd.Wait(); s.stop(); close(s.done) }()
	go func() { <-life.Done(); s.stop() }()
	_ = ctl.SetReadDeadline(time.Now().Add(ipcWindow))
	var ready [2]byte
	n, err := ctl.Read(ready[:])
	if n != 1 || err != nil || ready[0] != ipcReady || life.Err() != nil {
		s.Close()
		return nil, ErrProvider
	}
	_ = ctl.SetReadDeadline(time.Time{})
	return s, nil
}

func (s *Supervisor) stop() {
	s.mu.Lock()
	if s.active == nil {
		s.mu.Unlock()
		return
	}
	sockets := s.active
	s.active = nil
	s.mu.Unlock()
	s.cancel()
	_ = s.control.Close()
	for c := range sockets {
		_ = c.Close()
	}
	_ = s.proc.Kill()
}

func (s *Supervisor) Close()                { s.stop(); <-s.done }
func (s *Supervisor) Done() <-chan struct{} { return s.done }

func (s *Supervisor) DialContext(ctx context.Context, network, addr string) (net.Conn, error) {
	host, port, err := net.SplitHostPort(addr)
	if err != nil || network != "tcp" || port != "443" {
		return nil, ErrPolicy
	}
	if _, ok := s.allowed[host]; !ok {
		return nil, ErrPolicy
	}
	setup, cancel := context.WithTimeout(ctx, ipcWindow)
	defer cancel()
	select {
	case <-s.ctx.Done():
		return nil, ErrClosed
	case <-setup.Done():
		return nil, setup.Err()
	case s.handoff <- struct{}{}:
	}
	owner, peer, err := pair(syscall.SOCK_STREAM)
	if err != nil {
		<-s.handoff
		return nil, ErrProvider
	}
	defer peer.Close()
	conn, err := unixConn(owner)
	if err != nil {
		<-s.handoff
		return nil, ErrProvider
	}
	s.mu.Lock()
	if s.active == nil {
		s.mu.Unlock()
		<-s.handoff
		conn.Close()
		return nil, ErrClosed
	}
	s.active[conn] = struct{}{}
	s.mu.Unlock()
	owned := &supervisedConn{UnixConn: conn, s: s}
	success := false
	defer func() {
		if !success {
			_ = owned.Close()
		}
	}()
	deadline, _ := setup.Deadline()
	_ = s.control.SetWriteDeadline(deadline)
	payload := append([]byte{ipcOpen}, host...)
	n, oob, err := s.control.WriteMsgUnix(payload, syscall.UnixRights(int(peer.Fd())), nil)
	// A single packet is fully transferred or the private channel is unhealthy.
	<-s.handoff
	if err != nil || n != len(payload) || oob != syscall.CmsgSpace(4) {
		return nil, s.failure(setup, err)
	}
	_ = peer.Close()
	_ = conn.SetReadDeadline(deadline)
	stop := context.AfterFunc(setup, func() { _ = conn.Close() })
	var ack [1]byte
	_, err = io.ReadFull(conn, ack[:])
	stopped := stop()
	if err != nil || ack[0] != ipcOK || !stopped || setup.Err() != nil || s.ctx.Err() != nil {
		return nil, s.failure(setup, err)
	}
	_ = conn.SetReadDeadline(time.Time{})
	success = true
	return owned, nil
}

func (s *Supervisor) failure(ctx context.Context, ioErr error) error {
	if s.ctx.Err() != nil {
		return ErrClosed
	}
	if ctx.Err() != nil {
		return ctx.Err()
	}
	// The netpoll deadline can fire immediately before the context timer.
	if errors.Is(ioErr, os.ErrDeadlineExceeded) {
		return context.DeadlineExceeded
	}
	return ErrProvider
}

type supervisedConn struct {
	*net.UnixConn
	s *Supervisor
}

func (c *supervisedConn) Close() error {
	c.s.mu.Lock()
	delete(c.s.active, c.UnixConn)
	c.s.mu.Unlock()
	return c.UnixConn.Close()
}

type protectedProvider func(context.Context, string, string) (net.Conn, error)

// ServeOwnedProvider runs only in the trusted child. A platform-specific
// provider owns readiness, protected socket creation, and network policy.
// No DNS lookup, direct dial, or fallback exists in this supervisor.
func ServeOwnedProvider(ctx context.Context, inherited *os.File, hosts []string, ready func(context.Context) error, dial protectedProvider) error {
	allowed, err := exactHosts(hosts)
	if err != nil || inherited == nil || ready == nil || dial == nil {
		return ErrPolicy
	}
	ctl, err := unixConn(inherited)
	if err != nil {
		return ErrProvider
	}
	defer ctl.Close()
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	stop := context.AfterFunc(ctx, func() { _ = ctl.Close() })
	defer stop()
	probe, stopProbe := context.WithTimeout(ctx, ipcWindow)
	err = ready(probe)
	expired := probe.Err() != nil
	stopProbe()
	if err != nil || expired {
		return ErrProvider
	}
	if err := writeAll(ctl, []byte{ipcReady}); err != nil {
		return ErrProvider
	}
	var workers sync.WaitGroup
	// Let relays drain only after context has closed their sockets.
	defer func() { cancel(); workers.Wait() }()
	slots := make(chan struct{}, 32)
	payload := make([]byte, 255)
	oob := make([]byte, syscall.CmsgSpace(4))
	for {
		n, oobn, flags, _, err := ctl.ReadMsgUnix(payload, oob)
		if err != nil {
			return nil
		}
		rights, err := fileRights(oob[:oobn])
		if err != nil || n < 2 || payload[0] != ipcOpen || flags&(syscall.MSG_CTRUNC|syscall.MSG_TRUNC) != 0 || len(rights) != 1 {
			for _, fd := range rights {
				_ = syscall.Close(fd)
			}
			return ErrProvider
		}
		file := os.NewFile(uintptr(rights[0]), "entry-data")
		conn, err := unixConn(file)
		if err != nil {
			return ErrProvider
		}
		host := string(payload[1:n])
		if _, ok := allowed[host]; !ok {
			_ = conn.Close()
			continue
		}
		select {
		case slots <- struct{}{}:
		default:
			_ = conn.Close()
			continue
		}
		workers.Add(1)
		go func() { defer workers.Done(); defer func() { <-slots }(); proxyOwned(ctx, conn, host, dial) }()
	}
}

func proxyOwned(ctx context.Context, client *net.UnixConn, host string, dial protectedProvider) {
	defer client.Close()
	route, stopRoute := context.WithTimeout(ctx, ipcWindow)
	upstream, err := dial(route, "tcp", net.JoinHostPort(host, strconv.Itoa(443)))
	expired := route.Err() != nil
	stopRoute()
	if err != nil || upstream == nil || expired {
		if upstream != nil {
			_ = upstream.Close()
		}
		_ = client.SetWriteDeadline(time.Now().Add(ipcWindow))
		_ = writeAll(client, []byte{ipcDenied})
		return
	}
	defer upstream.Close()
	stop := context.AfterFunc(ctx, func() { _ = client.Close(); _ = upstream.Close() })
	defer stop()
	_ = client.SetWriteDeadline(time.Now().Add(ipcWindow))
	if writeAll(client, []byte{ipcOK}) != nil {
		return
	}
	_ = client.SetWriteDeadline(time.Time{})
	done := make(chan struct{})
	go func() {
		_, _ = io.Copy(upstream, client)
		if c, ok := upstream.(interface{ CloseWrite() error }); ok {
			_ = c.CloseWrite()
		} else {
			_ = upstream.Close()
		}
		close(done)
	}()
	_, _ = io.Copy(client, upstream)
	_ = client.Close()
	_ = upstream.Close()
	<-done
}

func exactHosts(hosts []string) (map[string]struct{}, error) {
	if len(hosts) == 0 {
		return nil, ErrPolicy
	}
	out := make(map[string]struct{}, len(hosts))
	for _, host := range hosts {
		if !dnsHost(host) {
			return nil, ErrPolicy
		}
		out[host] = struct{}{}
	}
	return out, nil
}

func pair(mode int) (*os.File, *os.File, error) {
	fds, err := syscall.Socketpair(syscall.AF_UNIX, mode|syscall.SOCK_CLOEXEC, 0)
	if err != nil {
		return nil, nil, err
	}
	return os.NewFile(uintptr(fds[0]), "entry-owner"), os.NewFile(uintptr(fds[1]), "entry-child"), nil
}

func unixConn(f *os.File) (*net.UnixConn, error) {
	defer f.Close()
	c, err := net.FileConn(f)
	if err != nil {
		return nil, err
	}
	u, ok := c.(*net.UnixConn)
	if !ok {
		_ = c.Close()
		return nil, ErrProvider
	}
	return u, nil
}

func fileRights(control []byte) (rights []int, err error) {
	msgs, err := syscall.ParseSocketControlMessage(control)
	if err != nil {
		return nil, err
	}
	for _, msg := range msgs {
		fds, e := syscall.ParseUnixRights(&msg)
		if e != nil {
			return rights, e
		}
		rights = append(rights, fds...)
	}
	return rights, nil
}
