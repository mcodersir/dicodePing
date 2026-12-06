package proxy

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"io"
	"os"
	"os/exec"
	"testing"
	"time"
)

func TestOwnedEntryProcessChildFixture(t *testing.T) {
	mode := os.Getenv("DICODE_OWNED_PROCESS_TEST")
	if mode == "" {
		return
	}
	var hello [8]byte
	binary.BigEndian.PutUint32(hello[:4], 0x44504631)
	pid := uint32(os.Getpid())
	if mode == "wrong-pid" {
		pid++
	}
	if mode == "stalled" {
		var signal [1]byte
		_, _ = io.ReadFull(os.Stdin, signal[:])
		os.Exit(0)
	}
	binary.BigEndian.PutUint32(hello[4:], pid)
	_ = writeEntryAll(os.Stdout, hello[:])
	var goSignal [1]byte
	if _, err := io.ReadFull(os.Stdin, goSignal[:]); err != nil || goSignal[0] != 0x44 {
		os.Exit(2)
	}
	kind, b, err := readEntryFixture(os.Stdin)
	if err != nil || kind != entryOpen || string(b) != "regional.example.com:443" {
		os.Exit(3)
	}
	_ = writeEntryAll(os.Stdout, []byte{entryReady})
	kind, b, err = readEntryFixture(os.Stdin)
	if err != nil || kind != entryData {
		os.Exit(4)
	}
	_ = writeEntryFrame(os.Stdout, entryData, b)
	_, _, _ = readEntryFixture(os.Stdin)
	os.Exit(0)
}

func TestOwnedEntryProcessVerifiesInheritedChildPIDBeforeGo(t *testing.T) {
	for _, tc := range []struct {
		name     string
		expected error
	}{
		{"healthy", nil},
		{"wrong-pid", errEntryProtocol},
		{"stalled", context.DeadlineExceeded},
	} {
		t.Run(tc.name, func(t *testing.T) {
			life, stop := context.WithCancel(t.Context())
			defer stop()
			child := exec.CommandContext(life, os.Args[0], "-test.run=^TestOwnedEntryProcessChildFixture$")
			child.Env = append(os.Environ(), "DICODE_OWNED_PROCESS_TEST="+tc.name)
			childOut, err := child.StdoutPipe()
			if err != nil {
				t.Fatal(err)
			}
			childIn, err := child.StdinPipe()
			if err != nil {
				t.Fatal(err)
			}
			if err := child.Start(); err != nil {
				t.Fatal(err)
			}
			defer func() { stop(); _ = child.Wait() }()
			budget := 2 * time.Second
			if tc.name == "stalled" {
				budget = 250 * time.Millisecond
			}
			setup, stopSetup := context.WithTimeout(life, budget)
			p, err := beginOwnedEntryProcess(setup, life, uint32(child.Process.Pid), childOut, childIn)
			stopSetup()
			if !errors.Is(err, tc.expected) {
				t.Fatalf("expected %v, got %v", tc.expected, err)
			}
			if err != nil {
				if p != nil {
					t.Fatal("failed child got a route")
				}
				return
			}
			defer p.close()
			stream, err := p.dial(life, life, "regional.example.com:443")
			if err != nil {
				t.Fatal(err)
			}
			defer stream.Close()
			_ = stream.SetDeadline(time.Now().Add(time.Second))
			payload := []byte{1, 2, 3, 4}
			if err = writeEntryAll(stream, payload); err != nil {
				t.Fatal(err)
			}
			got := make([]byte, len(payload))
			if _, err = io.ReadFull(stream, got); err != nil || !bytes.Equal(got, payload) {
				t.Fatalf("payload error %v", err)
			}
			stop()
			if _, err = stream.Read(got); err == nil {
				t.Fatal("pipe survived generation shutdown")
			}
		})
	}
}
