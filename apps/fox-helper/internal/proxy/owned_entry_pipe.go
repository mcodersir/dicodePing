package proxy

import (
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"strings"
	"sync"
)

const (
	entryReady = 0x45
	entryOpen  = 0x50
	entryData  = 0x51
	entryClose = 0x52
	entryLimit = 16384
)

var errEntryProtocol = errors.New("owned Fox provider stream protocol failed")

// ownedEntryPipe is the private inherited channel to exactly one verified
// provider generation. The owner has checked the provider PID and sent GO
// before constructing it; this type never listens on or dials a network port.
// The owner revokes the child separately when the pipe is closed.
type ownedEntryPipe struct {
	r      io.ReadCloser
	w      io.WriteCloser
	finish sync.Once
	claim  sync.Once
	stop   chan struct{}
}

func newOwnedEntryPipe(r io.ReadCloser, w io.WriteCloser) *ownedEntryPipe {
	return &ownedEntryPipe{r: r, w: w, stop: make(chan struct{})}
}

func (p *ownedEntryPipe) close() {
	p.finish.Do(func() {
		close(p.stop)
		_ = p.w.Close()
		_ = p.r.Close()
	})
}

// dial returns only after the provider reports that its userspace stack opened
// the approved upstream. That signal alone is not Fox readiness: the caller
// still must complete the original Mozilla TLS and verify actual egress.
func (p *ownedEntryPipe) dial(setup, lifetime context.Context, authority string) (net.Conn, error) {
	if p == nil || p.r == nil || p.w == nil || !ownedPipeAuthority(authority) {
		return nil, errEntryProtocol
	}
	if err := setup.Err(); err != nil {
		return nil, err
	}
	if err := lifetime.Err(); err != nil {
		return nil, err
	}
	owned := false
	p.claim.Do(func() { owned = true })
	if !owned {
		return nil, errEntryProtocol
	}
	ready := make(chan error, 1)
	go func() {
		err := writeEntryFrame(p.w, entryOpen, []byte(authority))
		if err == nil {
			var reply [1]byte
			_, err = io.ReadFull(p.r, reply[:])
			if err == nil && reply[0] != entryReady {
				err = errEntryProtocol
			}
		}
		ready <- err
	}()
	select {
	case err := <-ready:
		if err != nil {
			p.close()
			return nil, errEntryProtocol
		}
	case <-setup.Done():
		p.close()
		return nil, setup.Err()
	case <-lifetime.Done():
		p.close()
		return nil, lifetime.Err()
	case <-p.stop:
		return nil, errEntryProtocol
	}
	if err := setup.Err(); err != nil {
		p.close()
		return nil, err
	}
	if err := lifetime.Err(); err != nil {
		p.close()
		return nil, err
	}

	// net.Pipe gives the end-to-end TLS stream cancellable deadlines on every
	// platform, without ever creating a second network socket on the host.
	owner, link := net.Pipe()
	go func() {
		select {
		case <-lifetime.Done():
		case <-p.stop:
		}
		_ = link.Close()
		p.close()
	}()
	go p.readData(link)
	go p.writeData(link)
	return owner, nil
}

func (p *ownedEntryPipe) readData(link net.Conn) {
	defer p.close()
	defer link.Close()
	var header [3]byte
	var data [entryLimit]byte
	for {
		if _, err := io.ReadFull(p.r, header[:]); err != nil {
			return
		}
		size := int(binary.BigEndian.Uint16(header[1:]))
		if header[0] != entryData || size == 0 || size > len(data) {
			return // Includes valid CLOSE, and rejects malformed/unknown frames.
		}
		if _, err := io.ReadFull(p.r, data[:size]); err != nil {
			return
		}
		if err := writeEntryAll(link, data[:size]); err != nil {
			return
		}
	}
}

func (p *ownedEntryPipe) writeData(link net.Conn) {
	defer p.close()
	defer link.Close()
	var data [entryLimit]byte
	for {
		n, err := link.Read(data[:])
		if n > 0 && writeEntryFrame(p.w, entryData, data[:n]) != nil {
			return
		}
		if err != nil {
			return // Pipe closure also revokes the provider's owner capability.
		}
	}
}

func writeEntryFrame(w io.Writer, kind byte, data []byte) error {
	if len(data) > entryLimit || (len(data) == 0 && kind != entryClose) {
		return errEntryProtocol
	}
	var head [3]byte
	head[0] = kind
	binary.BigEndian.PutUint16(head[1:], uint16(len(data)))
	if err := writeEntryAll(w, head[:]); err != nil {
		return err
	}
	return writeEntryAll(w, data)
}

func writeEntryAll(w io.Writer, b []byte) error {
	for len(b) != 0 {
		n, err := w.Write(b)
		if err != nil {
			return err
		}
		if n <= 0 || n > len(b) {
			return io.ErrShortWrite
		}
		b = b[n:]
	}
	return nil
}

func ownedPipeAuthority(authority string) bool {
	host, port, err := net.SplitHostPort(authority)
	if err != nil || (port != "443" && port != "2499") || len(host) == 0 || len(host) > 253 ||
		net.ParseIP(host) != nil || host != strings.ToLower(host) {
		return false
	}
	labels := strings.Split(host, ".")
	if len(labels) < 2 {
		return false
	}
	for _, label := range labels {
		if len(label) == 0 || len(label) > 63 || label[0] == '-' || label[len(label)-1] == '-' {
			return false
		}
		for _, c := range label {
			if !((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-') {
				return false
			}
		}
	}
	return true
}

const ownedAppChannelPrefix = "dicode-fox-stream-"

func validOwnedAppChannelName(name string) bool {
	if !strings.HasPrefix(name, ownedAppChannelPrefix) {
		return false
	}
	id := strings.TrimPrefix(name, ownedAppChannelPrefix)
	if len(id) != 36 {
		return false
	}
	for i, b := range []byte(id) {
		if i == 8 || i == 13 || i == 18 || i == 23 {
			if b != '-' {
				return false
			}
		} else if !((b >= '0' && b <= '9') || (b >= 'a' && b <= 'f')) {
			return false
		}
	}
	return true
}
