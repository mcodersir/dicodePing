package main

import (
	"context"
	"encoding/json"
	"net"
	"os"
	"runtime"
	"time"

	"dicodeping/fox/internal/proxy"
)

type ownedFoxHandoff struct {
	Operation  string `json:"operation"`
	Ready      bool   `json:"ready"`
	Channel    string `json:"channel"`
	SocketName string `json:"socket_name"`
	OwnerPID   int    `json:"owner_pid"`
	OwnerUID   *int   `json:"owner_uid"`
}

func requestOwnedFoxChannel(life, setup context.Context, reader *json.Decoder, target proxy.OwnedEntryTarget) (*proxy.OwnedAppChannel, error) {
	if setup.Err() != nil {
		return nil, setup.Err()
	}
	output(Response{OK: true, Event: "owned_warp_open", ChildPID: os.Getpid(), FoxAuthority: target.Authority, FoxLiteral: target.Address})
	signal := make(chan ownedFoxHandoff, 1)
	go func() {
		var reply ownedFoxHandoff
		if reader.Decode(&reply) == nil {
			signal <- reply
		} else {
			close(signal)
		}
	}()
	select {
	case <-setup.Done():
		// The serve operation ends on this path and closes its parent request
		// stream. No read goroutine or alternate connection can survive it.
		return nil, setup.Err()
	case reply, ok := <-signal:
		if !ok || !validOwnedFoxReply(reply) {
			return nil, &ProviderError{Code: "warp_unavailable", Message: "Automatic WARP could not open a protected Fox entry."}
		}
		return openOwnedAppChannel(setup, life, reply)
	}
}

func validOwnedFoxReply(reply ownedFoxHandoff) bool {
	if reply.Operation != "owned_warp_handoff" || !reply.Ready || reply.OwnerPID <= 0 ||
		len(reply.SocketName) != 54 || reply.OwnerPID == os.Getpid() {
		return false
	}
	switch runtime.GOOS {
	case "windows":
		return reply.Channel == "windows-pipe" && reply.OwnerUID == nil
	default:
		return reply.Channel == "android-unix" && reply.OwnerUID != nil && *reply.OwnerUID >= 0
	}
}

// Only application owners that explicitly support the private handoff call
// this. The normal Fox servicer keeps its existing lifecycle untouched.
func serveAutomaticFox(ctx context.Context, finish, cancel context.CancelFunc, req Request, reader *json.Decoder,
	e *engine, country string, info AccountInfo, connection *proxy.AutomaticFoxConnection) error {
	listen := req.Listen
	if listen == "" {
		listen = "127.0.0.1:0"
	}
	host, _, err := net.SplitHostPort(listen)
	if err != nil || host != "127.0.0.1" {
		return &ProviderError{Code: "input", Message: "Fox helper must listen on IPv4 loopback"}
	}
	ln, err := net.Listen("tcp", listen)
	if err != nil {
		return &ProviderError{Code: "port_in_use", Message: "The Fox SOCKS port is occupied."}
	}
	defer ln.Close()
	if ctx.Err() != nil {
		return ctx.Err()
	}
	e.mu.Lock()
	e.streaming = true
	state := e.state
	e.mu.Unlock()
	output(Response{OK: true, Event: "ready", State: &state, Account: &info, Country: country, Listen: ln.Addr().String(), EntryRoute: connection.Route})
	finish()
	direct := connection.DirectController()
	if direct != nil {
		go direct.RunRenewalLoop()
		go direct.RunQuotaMonitorLoop()
	}
	go proxy.ServeSOCKS(ln, connection.Server())
	go func() {
		var ignore any
		for reader.Decode(&ignore) == nil {
		}
		cancel()
	}()
	watch := time.NewTicker(2 * time.Second)
	defer watch.Stop()
	quota := time.NewTicker(15 * time.Second)
	defer quota.Stop()
	for {
		select {
		case <-ctx.Done():
			return nil
		case <-quota.C:
			if direct != nil {
				status := direct.CurrentStatus("quota")
				info := AccountInfo{QuotaMax: status.QuotaLimitBytes, QuotaRemaining: status.QuotaRemainingBytes}
				if status.QuotaUnlimited || status.QuotaLimitBytes != nil {
					info.QuotaUnlimited = &status.QuotaUnlimited
				}
				if reset, err := time.Parse(time.RFC3339, status.QuotaResetAt); err == nil {
					n := reset.Unix()
					info.QuotaReset = &n
				}
				output(Response{OK: true, Event: "quota", Account: &info})
			}
		case <-watch.C:
			if !connection.OwnedEntryAlive() {
				return &ProviderError{Code: "warp_disconnected", Message: "The protected Fox route disconnected. Reconnect to try again."}
			}
		}
	}
}
