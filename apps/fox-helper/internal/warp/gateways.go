package warp

import (
	"context"
	"slices"
	"strings"
	"time"

	"dicodeping/fox/internal/evasion"
	"dicodeping/fox/internal/logx"
)

// The engine tries the gateways it is handed one after another, 5 s each
// that does not answer, before it scans anew. So just before it starts,
// every gateway that worked on the network's operator
// (evasion.Networks.Gateways, more than the engine keeps itself) gets a TLS
// handshake with the run's server name, all at once, and the engine is
// handed those that answered, the quickest first (Networks.Checked).

const (
	// gatewayCheckWait bounds the check; gatewayCheckMore is how much
	// longer the others are waited for once one answered (a handshake
	// that gets through takes 0.2-0.6 s on Irancell).
	gatewayCheckWait = 3 * time.Second
	gatewayCheckMore = time.Second
	// defaultSNI is the engine's own server name, for a way without one.
	defaultSNI = "www.cloudflare.com"
)

// checkGateways checks the operator's gateways with the server name sni
// ("" for the way's own, else the engine's) before a run of the way w.
func (e *Engine) checkGateways(ctx context.Context, dir string, w evasion.Tunnel, sni string) {
	opts := e.options()
	network := e.networkKey()
	if network == "" || opts.Endpoint != "" || opts.Transport == "h3" {
		// A gateway set by hand is used as it is; HTTP/3's handshakes are
		// not TLS over TCP.
		return
	}
	memory := evasion.NetworkMemory()
	gateways := memory.Gateways(dir, network)
	if len(gateways) == 0 {
		return
	}
	switch {
	case opts.SNI != "":
		sni = strings.TrimSpace(strings.Split(opts.SNI, ",")[0])
	case sni == "":
		sni = wayName(w)
	}
	start := time.Now()
	answered, silent := pickGateways(ctx, gateways, sni)
	if ctx.Err() != nil {
		// The run was called off (Mozilla connected first): the gateways
		// cut short did not miss.
		return
	}
	memory.Checked(dir, network, answered, silent)
	if len(answered) == 0 {
		logx.Info("WARP: none of the %d gateways kept for the network answered a handshake in %s", len(gateways), time.Since(start).Round(100*time.Millisecond))
		return
	}
	logx.Info("WARP: %d of the %d gateways kept for the network answered in %s; the first %s", len(answered), len(gateways), time.Since(start).Round(100*time.Millisecond), answered[0])
}

// wayName is the one server name w sends, the engine's own when it sets
// none.
func wayName(w evasion.Tunnel) string {
	for _, kv := range w.Env {
		if v, ok := strings.CutPrefix(kv, sniEnv+"="); ok {
			if name := strings.TrimSpace(strings.Split(v, ",")[0]); name != "" {
				return name
			}
		}
	}
	return defaultSNI
}

// pickGateways makes a handshake with every gateway at once, with the
// server name sni, and returns those that answered, the quickest first, and
// those that did not; once one answered, the rest get gatewayCheckMore.
func pickGateways(ctx context.Context, gateways []string, sni string) (answered, silent []string) {
	ctx, cancel := context.WithTimeout(ctx, gatewayCheckWait)
	defer cancel()
	results := make(chan struct {
		addr string
		ok   bool
	}, len(gateways))
	probe := probeSNI
	for _, g := range gateways {
		go func() {
			_, err := probe(ctx, g, sni)
			results <- struct {
				addr string
				ok   bool
			}{g, err == nil}
		}()
	}
	var more <-chan time.Time
	done := map[string]bool{}
wait:
	for len(done) < len(gateways) {
		select {
		case r := <-results:
			done[r.addr] = true
			if r.ok {
				answered = append(answered, r.addr)
				if more == nil {
					more = time.After(gatewayCheckMore)
				}
			}
		case <-more:
			break wait
		case <-ctx.Done():
			break wait
		}
	}
	for _, g := range gateways {
		if !slices.Contains(answered, g) {
			silent = append(silent, g)
		}
	}
	return answered, silent
}
