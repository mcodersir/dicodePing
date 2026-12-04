package proxy

import (
	"context"
	"io"
	"net"
	"os"
	"strings"
	"time"

	"golang.org/x/sys/unix"
)

const ownedUnixAck byte = 0x46
const ownedUnixPrefix = "dicode-fox-stream-"

// openOwnedUnixEntry has no network dial or TCP listener. Android owns the
// matching per-attempt abstract socket and must already know this child's PID.
// The Go side accepts bytes only from that exact Android owner.
func openOwnedUnixEntry(setup, life context.Context, name string, ownerPID, ownerUID int) (*ownedEntryPipe, error) {
	if !validOwnedUnixName(name) || ownerPID <= 0 || ownerPID == os.Getpid() || ownerUID != os.Getuid() {
		return nil, errEntryProtocol
	}
	if err := life.Err(); err != nil {
		return nil, err
	}
	d := net.Dialer{}
	raw, err := d.DialContext(setup, "unix", "@"+name)
	if err != nil {
		if e := setup.Err(); e != nil {
			return nil, e
		}
		return nil, errEntryProtocol
	}
	conn, ok := raw.(*net.UnixConn)
	if !ok {
		_ = raw.Close()
		return nil, errEntryProtocol
	}
	p := newOwnedEntryPipe(conn, conn)
	owned := false
	defer func() {
		if !owned {
			p.close()
		}
	}()
	if err := verifyOwnedUnixPeer(conn, ownerPID, ownerUID); err != nil {
		return nil, err
	}
	// A stalled untrusted acknowledgement cannot outlive setup or the owner.
	cancelSetup := context.AfterFunc(setup, p.close)
	defer cancelSetup()
	cancelLife := context.AfterFunc(life, p.close)
	if !setOwnedUnixDeadline(conn, setup) {
		cancelLife()
		return nil, errEntryProtocol
	}
	var reply [1]byte
	if _, err := io.ReadFull(conn, reply[:]); err != nil || reply[0] != ownedUnixAck {
		cancelLife()
		if e := setup.Err(); e != nil {
			return nil, e
		}
		if e := life.Err(); e != nil {
			return nil, e
		}
		return nil, errEntryProtocol
	}
	if !cancelSetup() || setup.Err() != nil || life.Err() != nil || conn.SetDeadline(time.Time{}) != nil {
		cancelLife()
		return nil, errEntryProtocol
	}
	go func() { <-p.stop; cancelLife() }()
	owned = true
	return p, nil
}

// OpenAndroidOwnedAppChannel wraps an authenticated Android process peer.
// The named socket is never used by the stock connection flow.
func OpenAndroidOwnedAppChannel(setup, life context.Context, name string, ownerPID, ownerUID int) (*OwnedAppChannel, error) {
	p, err := openOwnedUnixEntry(setup, life, name, ownerPID, ownerUID)
	if err != nil {
		return nil, err
	}
	return &OwnedAppChannel{pipe: p}, nil
}

func setOwnedUnixDeadline(c net.Conn, ctx context.Context) bool {
	deadline := time.Now().Add(4 * time.Second)
	if limit, ok := ctx.Deadline(); ok && limit.Before(deadline) {
		deadline = limit
	}
	return c.SetDeadline(deadline) == nil
}

func verifyOwnedUnixPeer(conn *net.UnixConn, pid, uid int) error {
	fd, err := conn.SyscallConn()
	if err != nil {
		return errEntryProtocol
	}
	verified := false
	err = fd.Control(func(raw uintptr) {
		credential, err := unix.GetsockoptUcred(int(raw), unix.SOL_SOCKET, unix.SO_PEERCRED)
		verified = err == nil && credential != nil && int(credential.Pid) == pid && int(credential.Uid) == uid
	})
	if err != nil || !verified {
		return errEntryProtocol
	}
	return nil
}

func validOwnedUnixName(name string) bool {
	if !strings.HasPrefix(name, ownedUnixPrefix) {
		return false
	}
	id := strings.TrimPrefix(name, ownedUnixPrefix)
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
