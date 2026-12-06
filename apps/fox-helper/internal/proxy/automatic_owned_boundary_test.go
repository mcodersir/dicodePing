package proxy

import (
	"context"
	"errors"
	"io"
	"net"
	"os"
	"testing"
	"time"
)

func TestAutomaticOwnedDirectTimeoutCrossesPrivateFramesWithoutRetry(t *testing.T) {
	for _, ready := range []byte{entryReady, 0x44} {
		t.Run(map[bool]string{true: "owned", false: "refused"}[ready == entryReady], func(t *testing.T) {
			ctx, stop := context.WithTimeout(t.Context(), 3*time.Second)
			defer stop()
			client, peer := net.Pipe()
			defer peer.Close()
			_ = peer.SetDeadline(time.Now().Add(2 * time.Second))
			pipe := newOwnedEntryPipe(client, client)
			defer pipe.close()
			const authority = "regional.example.invalid:443"
			proof := make(chan error, 1)
			go func() {
				kind, data, err := readEntryFixture(peer)
				if err != nil || kind != entryOpen || string(data) != authority {
					proof <- errors.New("bad private OPEN")
					return
				}
				if err = writeEntryAll(peer, []byte{ready}); err != nil {
					proof <- err
					return
				}
				if ready != entryReady {
					var b [1]byte
					n, err := peer.Read(b[:])
					if n != 0 || !errors.Is(err, io.EOF) {
						proof <- errors.New("wrong READY left stream open")
						return
					}
					proof <- nil
					return
				}
				kind, data, err = readEntryFixture(peer)
				if err != nil || kind != entryData || string(data) != "payload" {
					proof <- errors.New("bad private DATA")
					return
				}
				proof <- writeEntryFrame(peer, entryData, []byte("response"))
			}()
			direct, warp := 0, 0
			active, route, err := selectAutomaticOwnedEntryWithSetup(ctx, ctx, true,
				func(_ context.Context, attempt context.Context) (io.Closer, error) {
					direct++
					reader, quiet := net.Pipe()
					defer reader.Close()
					defer quiet.Close()
					deadline, ok := attempt.Deadline()
					if !ok {
						return nil, errors.New("missing direct deadline")
					}
					_ = reader.SetReadDeadline(deadline)
					var b [1]byte
					if _, err := reader.Read(b[:]); !errors.Is(err, os.ErrDeadlineExceeded) {
						return nil, errors.New("direct stream did not time out")
					}
					<-attempt.Done()
					return nil, attempt.Err()
				},
				func(life, attempt context.Context) (io.Closer, error) {
					warp++
					c, err := pipe.dial(attempt, life, authority)
					if err != nil {
						return nil, err
					}
					return c, nil
				}, 30*time.Millisecond, time.Second)
			if route != entryWARP || direct != 1 || warp != 1 {
				t.Fatalf("direct=%d WARP=%d route=%s", direct, warp, route)
			}
			if ready != entryReady {
				if active != nil || err == nil {
					t.Fatal("refused route became active")
				}
			} else {
				if active == nil || err != nil {
					t.Fatalf("route failed: %v", err)
				}
				defer active.Close()
				conn := active.(net.Conn)
				_ = conn.SetDeadline(time.Now().Add(time.Second))
				if err = writeEntryAll(conn, []byte("payload")); err != nil {
					t.Fatal(err)
				}
				var b [8]byte
				if _, err = io.ReadFull(conn, b[:]); err != nil || string(b[:]) != "response" {
					t.Fatalf("bad response %q: %v", b, err)
				}
			}
			select {
			case err := <-proof:
				if err != nil {
					t.Fatal(err)
				}
			case <-ctx.Done():
				t.Fatal(ctx.Err())
			}
		})
	}
}
