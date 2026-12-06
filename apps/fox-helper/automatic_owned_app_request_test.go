package main

import (
	"context"
	"dicodeping/fox/internal/proxy"
	"encoding/json"
	"errors"
	"io"
	"os"
	"os/exec"
	"testing"
	"time"
)

func TestAutomaticOwnedAppEmitsExactRequestAndHonorsRefusal(t *testing.T) {
	target := proxy.OwnedEntryTarget{Authority: "regional.example.invalid:443", Address: "192.0.2.1"}
	if os.Getenv("DICODE_OWNED_APP_REQUEST_TEST") == "child" {
		ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
		defer cancel()
		c, err := requestOwnedFoxChannel(ctx, ctx, json.NewDecoder(os.Stdin), target)
		var pe *ProviderError
		if c != nil || !errors.As(err, &pe) || pe.Code != "warp_unavailable" {
			os.Exit(3)
		}
		os.Exit(0)
	}
	ctx, cancel := context.WithTimeout(t.Context(), 5*time.Second)
	defer cancel()
	child := exec.CommandContext(ctx, os.Args[0], "-test.run=^TestAutomaticOwnedAppEmitsExactRequestAndHonorsRefusal$")
	child.Env = append(os.Environ(), "DICODE_OWNED_APP_REQUEST_TEST=child")
	stdout, err := child.StdoutPipe()
	if err != nil {
		t.Fatal(err)
	}
	stdin, err := child.StdinPipe()
	if err != nil {
		t.Fatal(err)
	}
	if err = child.Start(); err != nil {
		t.Fatal(err)
	}
	defer func() { _ = stdin.Close(); _ = child.Process.Kill(); _ = child.Wait() }()
	response := json.NewDecoder(stdout)
	var req Response
	if err = response.Decode(&req); err != nil {
		t.Fatal(err)
	}
	if !req.OK || req.Event != "owned_warp_open" || req.ChildPID != child.Process.Pid || req.FoxAuthority != target.Authority || req.FoxLiteral != target.Address || req.Listen != "" {
		t.Fatal("incorrect private WARP request")
	}
	if err = json.NewEncoder(stdin).Encode(ownedFoxHandoff{Operation: "owned_warp_handoff", Ready: false}); err != nil {
		t.Fatal(err)
	}
	_ = stdin.Close()
	if err = response.Decode(&req); !errors.Is(err, io.EOF) {
		t.Fatalf("unexpected second protocol response: %v", err)
	}
	if err = child.Wait(); err != nil {
		t.Fatal(err)
	}
}
