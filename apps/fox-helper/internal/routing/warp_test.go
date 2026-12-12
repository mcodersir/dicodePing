package routing

import (
	"context"
	"net/netip"
	"slices"
	"testing"
)

// The WARP rules send names and addresses through WARP; Direct and Block
// win over them, and what no rule names goes through the proxy.
func TestWarpRules(t *testing.T) {
	r, err := New(Config{
		Dir:    t.TempDir(),
		Direct: []string{"domain:web.chat.example"},
		Block:  []string{"domain:ads.chat.example"},
		Warp:   []string{"domain:chat.example", "domain:chat.test", "198.51.100.0/24"},
	})
	if err != nil {
		t.Fatal(err)
	}
	for host, want := range map[string]Action{
		"chat.example":     Warp,
		"cdn.chat.example": Warp,
		"198.51.100.7":     Warp,
		"web.chat.example": Direct,
		"ads.chat.example": Block,
		"example.com":      Proxy,
	} {
		if got := r.Decide(context.Background(), host, nil); got != want {
			t.Errorf("%s: %s, want %s", host, got, want)
		}
	}
	if Warp.String() != "warp" {
		t.Fatal(Warp.String())
	}
}

// The Proxy rules win over every other list: what they name goes through
// Mozilla, blocked, direct, or WARP's otherwise, and the decision names
// the rule.
func TestProxyRulesComeFirst(t *testing.T) {
	r, err := New(Config{
		Dir:    t.TempDir(),
		Direct: []string{"domain:example.ir", "192.0.2.0/24"},
		Block:  []string{"domain:ads.example"},
		Warp:   []string{"domain:chat.example"},
		Proxy:  []string{"domain:bank.example.ir", "full:ads.example", "keyword:chat", "192.0.2.8"},
	})
	if err != nil {
		t.Fatal(err)
	}
	for host, want := range map[string]Decision{
		"bank.example.ir":     {Action: Proxy, Rule: "domain:bank.example.ir"},
		"www.bank.example.ir": {Action: Proxy, Rule: "domain:bank.example.ir"},
		"shop.example.ir":     {Action: Direct, Rule: "domain:example.ir"},
		"ads.example":         {Action: Proxy, Rule: "full:ads.example"},
		"x.ads.example":       {Action: Block, Rule: "domain:ads.example"},
		"chat.example":        {Action: Proxy, Rule: "keyword:chat"},
		"192.0.2.8":           {Action: Proxy, Rule: "192.0.2.8/32"},
		"192.0.2.9":           {Action: Direct, Rule: "192.0.2.0/24"},
		"example.com":         {Action: Proxy},
	} {
		if got := r.Explain(context.Background(), host, nil); got != want {
			t.Errorf("%s: %+v, want %+v", host, got, want)
		}
	}
	// With ResolveDomains, a name whose address a Proxy rule names goes
	// through Mozilla too.
	r, err = New(Config{Dir: t.TempDir(), Direct: []string{"192.0.2.0/24"}, Proxy: []string{"192.0.2.8"}, ResolveDomains: true})
	if err != nil {
		t.Fatal(err)
	}
	lookup := func(context.Context, string) ([]netip.Addr, error) {
		return []netip.Addr{netip.MustParseAddr("192.0.2.8")}, nil
	}
	if got := r.Explain(context.Background(), "pinned.example", lookup); got.Action != Proxy || got.Rule != "192.0.2.8/32" {
		t.Fatalf("resolved: %+v", got)
	}
}

// A rule's tag the lists lack (another source's lists), or a WARP rule's
// lists not downloaded yet, leave that rule out (MissingTags), not the whole
// routing; a Direct rule's missing file is still an error.
func TestRulesWithMissingTagsAreLeftOut(t *testing.T) {
	dir := writeLists(t)
	r, err := New(Config{
		Dir:    dir,
		Direct: []string{"geosite:ir", "geoip:private", "domain:direct.example"},
		Block:  []string{"geoip:zz"},
		Warp:   []string{"geosite:telegram", "geoip:telegram", "geosite:all", "domain:chat.example", "geosite:ir"},
	})
	if err != nil {
		t.Fatal(err)
	}
	if want := []string{"geosite:ir", "geoip:zz", "geosite:telegram", "geoip:telegram"}; !slices.Equal(r.MissingTags, want) {
		t.Fatalf("missing %v, want %v", r.MissingTags, want)
	}
	for host, want := range map[string]Action{"digikala.com": Warp, "chat.example": Warp, "10.1.2.3": Direct, "direct.example": Direct} {
		if got := r.Decide(context.Background(), host, nil); got != want {
			t.Errorf("%s: %s, want %s", host, got, want)
		}
	}

	r, err = New(Config{Dir: t.TempDir(), Warp: []string{"geosite:telegram", "geoip:telegram", "domain:chat.example"}})
	if err != nil {
		t.Fatal(err)
	}
	if len(r.MissingTags) != 2 || r.Decide(context.Background(), "chat.example", nil) != Warp {
		t.Fatalf("missing %v", r.MissingTags)
	}
	if _, err := New(Config{Dir: t.TempDir(), Direct: []string{"geosite:ir"}}); err == nil {
		t.Fatal("a Direct rule's missing file was taken")
	}
}
