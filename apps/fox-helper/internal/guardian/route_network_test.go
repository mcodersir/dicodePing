package guardian

import (
	"testing"

	"dicodeping/fox/internal/netstate"
	"dicodeping/fox/internal/resolver"
)

// The route is remembered by the network's operator when known, which a
// mobile network keeps while its addresses change, and apart through a
// proxy, on which other routes answer.
func TestTokenRouteNetwork(t *testing.T) {
	t.Cleanup(func() {
		netstate.SetLabel("")
		_ = resolver.SetUpstreamProxy("socks5", "", "", "")
	})
	netstate.SetLabel("AS44244")
	if got := tokenRouteNetwork(); got != "AS44244" {
		t.Fatalf("by operator: %q", got)
	}
	if err := resolver.SetUpstreamProxy("socks5", "127.0.0.1:1", "", ""); err != nil {
		t.Fatal(err)
	}
	if got := tokenRouteNetwork(); got != "AS44244 via proxy" {
		t.Fatalf("through a proxy: %q", got)
	}
	netstate.Report(true) // a change forgets the operator
	if netstate.Label() != "" {
		t.Fatal("the operator outlived a network change")
	}
}
