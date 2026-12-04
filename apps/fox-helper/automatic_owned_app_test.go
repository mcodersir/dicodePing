package main

import (
	"os"
	"runtime"
	"testing"
)

func TestAutomaticOwnedAppRequiresOneMarkedOwnerHandoff(t *testing.T) {
	uid := 0
	ok := ownedFoxHandoff{Operation: "owned_warp_handoff", Ready: true, Channel: "android-unix",
		SocketName: "dicode-fox-stream-01234567-89ab-cdef-0123-456789abcdef", OwnerPID: os.Getpid() + 1, OwnerUID: &uid}
	if runtime.GOOS == "windows" {
		ok.Channel = "windows-pipe"
		ok.OwnerUID = nil
	}
	if !validOwnedFoxReply(ok) {
		t.Fatal("valid owner response rejected")
	}
	for _, update := range []func(*ownedFoxHandoff){
		func(r *ownedFoxHandoff) { r.Ready = false },
		func(r *ownedFoxHandoff) { r.Operation = "serve" },
		func(r *ownedFoxHandoff) { r.SocketName = "127.0.0.1:1234" },
		func(r *ownedFoxHandoff) { r.Channel = "tcp" },
		func(r *ownedFoxHandoff) { r.OwnerPID = os.Getpid() },
		func(r *ownedFoxHandoff) {
			if runtime.GOOS == "windows" {
				r.OwnerUID = &uid
			} else {
				r.OwnerUID = nil
			}
		},
	} {
		fixture := ok
		update(&fixture)
		if validOwnedFoxReply(fixture) {
			t.Fatalf("invalid reply accepted: %v", fixture.Operation)
		}
	}
}
