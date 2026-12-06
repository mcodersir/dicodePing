package proxy

import (
	"context"
	"crypto/rand"
	"fmt"
	"net"
	"os"
	"os/exec"
	"strconv"
	"testing"
	"time"
)

func TestOwnedUnixProcessFixture(t *testing.T) {
	name := os.Getenv("DICODE_OWNED_UNIX_TEST_NAME")
	if name == "" {
		return
	}
	pid, err := strconv.Atoi(os.Getenv("DICODE_OWNED_UNIX_TEST_PID"))
	if err != nil || pid != os.Getppid() {
		t.Fatalf("invalid fixture parent PID %d: %v", pid, err)
	}
	if os.Getenv("DICODE_OWNED_UNIX_TEST_WRONG_PID") == "1" {
		wrong := os.Getpid() + 1
		if wrong == pid {
			wrong++
		}
		pid = wrong
	}
	setup, end := context.WithTimeout(t.Context(), 2*time.Second)
	defer end()
	p, err := openOwnedUnixEntry(setup, t.Context(), name, pid, os.Getuid())
	if os.Getenv("DICODE_OWNED_UNIX_TEST_RESULT") == "reject" {
		if p != nil || err == nil {
			os.Exit(3)
		}
		os.Exit(0)
	}
	if err != nil {
		os.Exit(2)
	}
	defer p.close()
	c, err := p.dial(setup, t.Context(), "regional.example.com:443")
	if err != nil {
		os.Exit(4)
	}
	defer c.Close()
	_ = c.SetDeadline(time.Now().Add(time.Second))
	if writeEntryAll(c, []byte{0xab}) != nil {
		os.Exit(5)
	}
	var msg [1]byte
	if _, err := c.Read(msg[:]); err != nil || msg[0] != 0xba {
		os.Exit(6)
	}
	os.Exit(0)
}

func TestOwnedUnixHandshakeRequiresKernelPeerBeforeAck(t *testing.T) {
	for _, test := range []struct {
		name     string
		wrongPID bool
		ack      byte
		reject   bool
	}{
		{"verified", false, ownedUnixAck, false}, {"wrong server PID", true, ownedUnixAck, true}, {"wrong ACK", false, 0x44, true},
	} {
		t.Run(test.name, func(t *testing.T) {
			var nonce [16]byte
			if _, err := rand.Read(nonce[:]); err != nil {
				t.Fatal(err)
			}
			name := ownedUnixAddressForFixture(nonce)
			listener, err := net.ListenUnix("unix", &net.UnixAddr{Name: "@" + name, Net: "unix"})
			if err != nil {
				t.Fatal(err)
			}
			defer listener.Close()
			_ = listener.SetDeadline(time.Now().Add(3 * time.Second))
			child := exec.Command(os.Args[0], "-test.run=^TestOwnedUnixProcessFixture$")
			child.Env = append(os.Environ(), "DICODE_OWNED_UNIX_TEST_NAME="+name,
				"DICODE_OWNED_UNIX_TEST_PID="+strconv.Itoa(os.Getpid()))
			if test.wrongPID {
				child.Env = append(child.Env, "DICODE_OWNED_UNIX_TEST_WRONG_PID=1")
			}
			child.Stdout, child.Stderr = os.Stdout, os.Stderr
			if test.reject {
				child.Env = append(child.Env, "DICODE_OWNED_UNIX_TEST_RESULT=reject")
			}
			if err = child.Start(); err != nil {
				t.Fatal(err)
			}
			defer func() { _ = child.Process.Kill(); _ = child.Wait() }()
			c, err := listener.AcceptUnix()
			if err != nil {
				t.Fatal(err)
			}
			defer c.Close()
			_ = c.SetDeadline(time.Now().Add(2 * time.Second))
			if err = verifyOwnedUnixPeer(c, child.Process.Pid, os.Getuid()); err != nil {
				t.Fatal(err)
			}
			if test.reject {
				_ = writeEntryAll(c, []byte{test.ack})
				if _, _, err := readEntryFixture(c); err == nil {
					t.Fatal("unapproved bytes reached server")
				}
			} else {
				if err := writeEntryAll(c, []byte{test.ack}); err != nil {
					t.Fatal(err)
				}
				if kind, data, err := readEntryFixture(c); err != nil || kind != entryOpen || string(data) != "regional.example.com:443" {
					t.Fatal("missing OPEN")
				}
				if err := writeEntryAll(c, []byte{entryReady}); err != nil {
					t.Fatal(err)
				}
				if kind, data, err := readEntryFixture(c); err != nil || kind != entryData || len(data) != 1 || data[0] != 0xab {
					t.Fatal("missing DATA")
				}
				if err := writeEntryFrame(c, entryData, []byte{0xba}); err != nil {
					t.Fatal(err)
				}
			}
			if err := child.Wait(); err != nil {
				t.Fatal(err)
			}
		})
	}
}

func ownedUnixAddressForFixture(id [16]byte) string {
	return fmt.Sprintf("%s%x-%x-%x-%x-%x", ownedAppChannelPrefix, id[:4], id[4:6], id[6:8], id[8:10], id[10:])
}

func TestOwnedUnixNameIsAbstractFixedGeneration(t *testing.T) {
	const name = "dicode-fox-stream-01234567-89ab-cdef-0123-456789abcdef"
	if !validOwnedAppChannelName(name) {
		t.Fatal("valid private name rejected")
	}
	for _, bad := range []string{"@" + name, "/tmp/" + name, name + "a", name + "\x00",
		"dicode-fox-stream-01234567-89ab-cdef-0123-456789ABCDEF", "dicode-fox-protect-01234567-89ab-cdef-0123-456789abcdef"} {
		if validOwnedAppChannelName(bad) {
			t.Fatalf("unapproved socket name: %q", bad)
		}
	}
}
