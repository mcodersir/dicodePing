package proxy

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"testing"
	"time"
)

func readEntryFixture(r io.Reader) (byte, []byte, error) {
	var hdr [3]byte
	if _, err := io.ReadFull(r, hdr[:]); err != nil {
		return 0, nil, err
	}
	n := int(binary.BigEndian.Uint16(hdr[1:]))
	if n > entryLimit {
		return 0, nil, errEntryProtocol
	}
	data := make([]byte, n)
	_, err := io.ReadFull(r, data)
	return hdr[0], data, err
}

func TestOwnedEntryPipeUnsafeAuthorityNeverStarts(t *testing.T) {
	for _, value := range []string{"127.0.0.1:443", "example.com:8443", "example.com:0443",
		".example.com:443", "%41.example.com:443", "a.example.com.:443", "user@example.com:443",
		"example.COM:443", "-example.com:443", "example.com:443\n"} {
		if ownedPipeAuthority(value) {
			t.Errorf("authority accepted: %q", value)
		}
	}
	if !ownedPipeAuthority("regional.example.com:443") || !ownedPipeAuthority("legacy.example.com:2499") {
		t.Fatal("valid authority refused")
	}
}

func TestOwnedEntryPipeOnePrivateStreamBoundedAndRevoked(t *testing.T) {
	const authority = "regional.example.com:443"
	life, cancel := context.WithCancel(t.Context())
	defer cancel()
	pr, pw := io.Pipe()
	cr, cw := io.Pipe()
	defer pr.Close()
	defer cw.Close()
	start := newOwnedEntryPipe(cr, pw)
	done := make(chan error, 1)
	go func() {
		defer cw.Close()
		defer pr.Close()
		kind, data, err := readEntryFixture(pr)
		if err != nil || kind != entryOpen || string(data) != authority {
			done <- errEntryProtocol
			return
		}
		if err = writeEntryAll(cw, []byte{entryReady}); err != nil {
			done <- err
			return
		}
		for {
			kind, data, err = readEntryFixture(pr)
			if err != nil {
				done <- nil
				return
			}
			if kind != entryData || len(data) == 0 {
				done <- errEntryProtocol
				return
			}
			if err = writeEntryFrame(cw, entryData, data); err != nil {
				done <- err
				return
			}
		}
	}()
	setup, cancelSetup := context.WithTimeout(t.Context(), 2*time.Second)
	stream, err := start.dial(setup, life, authority)
	cancelSetup()
	if err != nil {
		t.Fatal(err)
	}
	defer stream.Close()
	if another, err := start.dial(t.Context(), life, authority); another != nil || !errors.Is(err, errEntryProtocol) {
		t.Fatalf("generation reused: %v", err)
	}
	payload := bytes.Repeat([]byte{0x0, 0x44, 0x52, 0xff}, entryLimit)
	writeDone := make(chan error, 1)
	go func() { writeDone <- writeEntryAll(stream, payload) }()
	_ = stream.SetDeadline(time.Now().Add(2 * time.Second))
	received := make([]byte, len(payload))
	if _, err := io.ReadFull(stream, received); err != nil || !bytes.Equal(payload, received) {
		t.Fatalf("opaque data lost: %v", err)
	}
	if err := <-writeDone; err != nil {
		t.Fatal(err)
	}
	cancel()
	if _, err := stream.Read(received[:1]); err == nil {
		t.Fatal("stream survived owner revocation")
	}
	select {
	case err := <-done:
		if err != nil {
			t.Fatal(err)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("provider channel did not stop")
	}
}

func TestOwnedEntryPipeTimeoutAndMalformedFrame(t *testing.T) {
	for _, tc := range []struct {
		name   string
		update []byte
		want   error
	}{
		{"wrong ready", []byte{0x44}, errEntryProtocol},
		{"stalled", nil, context.DeadlineExceeded},
		{"oversize", []byte{entryReady, entryData, 0xff, 0xff}, nil},
	} {
		t.Run(tc.name, func(t *testing.T) {
			pr, pw := io.Pipe()
			cr, cw := io.Pipe()
			defer pr.Close()
			defer cw.Close()
			p := newOwnedEntryPipe(cr, pw)
			defer p.close()
			go func() {
				if _, _, err := readEntryFixture(pr); err == nil && tc.update != nil {
					_ = writeEntryAll(cw, tc.update)
				}
			}()
			setup, cancel := context.WithTimeout(t.Context(), 250*time.Millisecond)
			defer cancel()
			conn, err := p.dial(setup, t.Context(), "example.com:443")
			if tc.want != nil {
				if conn != nil || !errors.Is(err, tc.want) {
					t.Fatalf("expected %v, got %v", tc.want, err)
				}
				return
			}
			if err != nil {
				t.Fatal(err)
			}
			defer conn.Close()
			_ = conn.SetReadDeadline(time.Now().Add(time.Second))
			var data [1]byte
			if _, err := conn.Read(data[:]); err == nil {
				t.Fatal("malformed frame did not close the channel")
			} else if ne, ok := err.(net.Error); ok && ne.Timeout() {
				t.Fatal("malformed frame stalled rather than closing")
			}
		})
	}
}
