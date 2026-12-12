package evasion

import (
	"context"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"testing"
	"time"
)

// A network's strikes count the direct connections in a row that did not
// get through, per network, across a restart (the file); one that gets
// through forgets them, and they are forgotten after warpRemember.
func TestNetworkStrikes(t *testing.T) {
	dir := t.TempDir()
	now := time.Date(2026, 11, 30, 21, 0, 0, 0, time.UTC)
	t.Cleanup(func() { clock = time.Now })
	clock = func() time.Time { return now }
	p := builtin{}
	if p.NetworkStrikes(dir, "AS44244") != 0 || p.NetworkStrikes(dir, "") != 0 {
		t.Fatal("strikes before any")
	}
	p.NetworkNote(dir, "AS44244", false)
	p.NetworkNote(dir, "AS44244", false)
	if p.NetworkStrikes(dir, "AS44244") != 2 || p.NetworkStrikes(dir, "AS58224") != 0 {
		t.Fatal("not counted per network")
	}
	p.NetworkNote(dir, "AS44244", true)
	if got := p.NetworkStrikes(dir, "AS44244"); got != 0 {
		t.Fatalf("a direct connection left %d strikes", got)
	}
	p.NetworkNote(dir, "AS44244", false)
	clock = func() time.Time { return now.Add(warpRemember - time.Minute) }
	if p.NetworkStrikes(dir, "AS44244") != 1 {
		t.Fatal("forgotten too soon")
	}
	clock = func() time.Time { return now.Add(warpRemember + time.Minute) }
	if p.NetworkStrikes(dir, "AS44244") != 0 {
		t.Fatal("remembered past warpRemember")
	}
	// A strike long after the last counts from one again.
	p.NetworkNote(dir, "AS44244", false)
	if got := p.NetworkStrikes(dir, "AS44244"); got != 1 {
		t.Fatalf("%d strikes after a forgotten one", got)
	}
}

// engineSaved writes the engine's lastConn as it does after a tunnel came
// up on peer.
func engineSaved(t *testing.T, dir, peer string) {
	t.Helper()
	body := "peer = \"" + peer + "\"\nprofile = \"firewall\"\ncarrier = \"masque-h2\"\nrecent = [\n    \"" + peer + "\",\n]\n"
	if err := os.WriteFile(filepath.Join(dir, lastConn), []byte(body), 0o600); err != nil {
		t.Fatal(err)
	}
}

// The gateways and the way that worked are kept per operator and put back
// for it, so switching operators does not lose what each one found.
func TestNetworkGatewaysAndWays(t *testing.T) {
	dir := t.TempDir()
	last := filepath.Join(dir, lastConn)
	p := builtin{}

	if way := p.NetworkStart(dir, "AS44244"); way != "" {
		t.Fatalf("a way before any: %q", way)
	}
	engineSaved(t, dir, "162.159.198.1:443")
	p.NetworkReady(dir, "AS44244", "fragment")
	p.NetworkStart(dir, "AS197207")
	engineSaved(t, dir, "162.159.198.2:443")
	p.NetworkReady(dir, "AS197207", "plain")

	if way := p.NetworkStart(dir, "AS44244"); way != "fragment" {
		t.Fatalf("irancell's way: %q", way)
	}
	// The engine's own name kept for a network starts from the first way.
	if way := p.NetworkStart(dir, "AS197207"); way != "" {
		t.Fatalf("mci's way: %q, want the first", way)
	}
	p.NetworkStart(dir, "AS44244")
	if c := parseLastConn(last); c.peer != "162.159.198.1:443" || c.carrier != "masque-h2" || c.profile != "firewall" {
		t.Fatalf("back on the first operator: %+v", c)
	}
	p.NetworkStart(dir, "AS58224") // none kept yet: the last ones stay
	if c := parseLastConn(last); c.peer != "162.159.198.1:443" {
		t.Fatalf("an operator without gateways: %+v", c)
	}
	if got := filepath.Base(gatewayFile(dir, "Wi-Fi 2=192.168.1.100")); got != "Wi-Fi_2_192_168_1_100.json" {
		t.Fatalf("file name %q", got)
	}
}

// More gateways are kept per operator than the engine keeps: each one that
// carried a tunnel, the latest first, up to keptGateways; the engine gets
// the latest handedGateways.
func TestNetworkGatewayHistory(t *testing.T) {
	dir := t.TempDir()
	now := time.Date(2026, 12, 9, 12, 0, 0, 0, time.UTC)
	t.Cleanup(func() { clock = time.Now })
	p := builtin{}
	for i := range keptGateways + 4 {
		clock = func() time.Time { return now.Add(time.Duration(i) * time.Minute) }
		engineSaved(t, dir, fmt.Sprintf("162.159.198.%d:443", i))
		p.NetworkReady(dir, "AS58224", "sni")
	}
	got := p.NetworkGateways(dir, "AS58224")
	if len(got) != keptGateways || got[0] != fmt.Sprintf("162.159.198.%d:443", keptGateways+3) {
		t.Fatalf("kept %d, first %v", len(got), got[:1])
	}
	p.NetworkStart(dir, "AS58224")
	c := parseLastConn(filepath.Join(dir, lastConn))
	if c.peer != got[0] || !slices.Equal(c.recent, got[:handedGateways]) {
		t.Fatalf("handed %+v", c)
	}
	// A month later without a tunnel, they are forgotten.
	clock = func() time.Time { return now.Add(networkForget + time.Hour) }
	if got := p.NetworkGateways(dir, "AS58224"); len(got) != 0 {
		t.Fatalf("kept past networkForget: %v", got)
	}
}

// A check hands the engine the gateways that answered, the best first, and
// drops a gateway that missed gatewayMisses checks in a row; a check with
// none answered changes nothing.
func TestNetworkChecked(t *testing.T) {
	dir := t.TempDir()
	p := builtin{}
	for _, peer := range []string{"10.0.0.1:443", "10.0.0.2:443", "10.0.0.3:443"} {
		engineSaved(t, dir, peer)
		p.NetworkReady(dir, "AS58224", "")
	}
	last := filepath.Join(dir, lastConn)
	p.NetworkChecked(dir, "AS58224", []string{"10.0.0.1:443"}, []string{"10.0.0.2:443", "10.0.0.3:443"})
	if c := parseLastConn(last); c.peer != "10.0.0.1:443" || len(c.recent) != 1 {
		t.Fatalf("handed %+v", c)
	}
	p.NetworkChecked(dir, "AS58224", nil, []string{"10.0.0.1:443", "10.0.0.2:443", "10.0.0.3:443"})
	if c := parseLastConn(last); c.peer != "10.0.0.1:443" {
		t.Fatalf("a check with none answered changed it: %+v", c)
	}
	p.NetworkChecked(dir, "AS58224", []string{"10.0.0.3:443", "10.0.0.1:443"}, []string{"10.0.0.2:443"})
	p.NetworkChecked(dir, "AS58224", []string{"10.0.0.1:443"}, []string{"10.0.0.2:443"})
	if got := p.NetworkGateways(dir, "AS58224"); !slices.Equal(got, []string{"10.0.0.3:443", "10.0.0.1:443"}) {
		t.Fatalf("after three misses of .2: %v", got)
	}
}

// The engine's own file, kept per operator until 1.0.22, gives the
// gateways at its time.
func TestNetworkGatewaysFromEngineFile(t *testing.T) {
	dir := t.TempDir()
	old := strings.TrimSuffix(gatewayFile(dir, "AS58224"), ".json") + ".toml"
	_ = os.MkdirAll(filepath.Dir(old), 0o700)
	body := "peer = \"162.159.198.125:443\"\nprofile = \"firewall\"\ncarrier = \"masque-h2\"\nrecent = [\n    \"162.159.198.125:443\",\n    \"162.159.198.131:443\",\n]\n"
	if err := os.WriteFile(old, []byte(body), 0o600); err != nil {
		t.Fatal(err)
	}
	oldMod := time.Now().Add(-5 * time.Second)
	_ = os.Chtimes(old, oldMod, oldMod)
	if got := (builtin{}).NetworkGateways(dir, "AS58224"); !slices.Equal(got, []string{"162.159.198.125:443", "162.159.198.131:443"}) {
		t.Fatalf("gateways %v", got)
	}
	engineSaved(t, dir, "162.159.198.4:443")
	(builtin{}).NetworkReady(dir, "AS58224", "")
	if _, err := os.Stat(old); err == nil {
		t.Fatal("the engine's file was kept beside the new one")
	}
	if got := (builtin{}).NetworkGateways(dir, "AS58224"); len(got) != 3 || got[0] != "162.159.198.4:443" {
		t.Fatalf("gateways %v", got)
	}
}

// Cloudflare's speed test answers the AS, its holder, and the country at
// once.
func TestNetworkOperatorFromCloudflare(t *testing.T) {
	var asked []string
	fetch := func(_ context.Context, url string) ([]byte, error) {
		asked = append(asked, url)
		if url == metaURL {
			return []byte(`{"asn":58224,"asOrganization":"Iran Information Technology Company PJSC","country":"IR","city":"Tehran"}`), nil
		}
		return nil, errors.New("not asked: " + url)
	}
	key, name, country := (builtin{}).NetworkOperator(context.Background(), fetch)
	if key != "AS58224" || name != "Iran Information Technology Company PJSC (AS58224)" || country != "IR" || len(asked) != 1 {
		t.Fatalf("%q %q %q, asked %v", key, name, country, asked)
	}
}

// Without Cloudflare's speed test (it answers {} without its page's
// Referer), the AS and the ISP's name from ipwho.is, and the country where
// Cloudflare's trace places the address: a range leased from abroad is
// registered in Azerbaijan, and used in Iran.
func TestNetworkOperator(t *testing.T) {
	trace := "fl=1\nloc=IR\ncolo=FRA\n"
	var asked []string
	fetch := func(_ context.Context, url string) ([]byte, error) {
		asked = append(asked, url)
		switch url {
		case metaURL:
			return []byte(`{}`), nil
		case whoURL:
			return []byte(`{"country_code":"AZ","connection":{"asn":29049,"isp":"Delta Telecom Ltd"}}`), nil
		case traceURL:
			if trace == "" {
				return nil, errors.New("down")
			}
			return []byte(trace), nil
		}
		return nil, errors.New("not asked: " + url)
	}
	key, name, country := (builtin{}).NetworkOperator(context.Background(), fetch)
	if key != "AS29049" || name != "Delta Telecom Ltd (AS29049)" || country != "IR" {
		t.Fatalf("%q %q %q", key, name, country)
	}

	// Without Cloudflare's answer, or one that does not know, the
	// registry's country.
	for _, trace = range []string{"", "loc=XX\n"} {
		if _, _, country := (builtin{}).NetworkOperator(context.Background(), fetch); country != "AZ" {
			t.Fatalf("trace %q: country %q", trace, country)
		}
	}
	for _, url := range asked {
		if url != metaURL && url != whoURL && url != traceURL {
			t.Fatalf("asked %s", url)
		}
	}

	// Without either, no operator: another service named another country
	// for the same address at the same time.
	trace = "loc=IR\n"
	down := func(_ context.Context, url string) ([]byte, error) {
		if url == whoURL {
			return nil, errors.New("down")
		}
		return fetch(context.Background(), url)
	}
	if key, _, _ := (builtin{}).NetworkOperator(context.Background(), down); key != "" {
		t.Fatalf("without ipwho.is: %q", key)
	}
	none := func(context.Context, string) ([]byte, error) { return nil, errors.New("down") }
	if key, _, _ := (builtin{}).NetworkOperator(context.Background(), none); key != "" {
		t.Fatalf("without an answer: %q", key)
	}
}

// The registration goes directly first, then through the program's proxy.
func TestPrepare(t *testing.T) {
	var tried []string
	register := func(_ context.Context, upstream string) error {
		tried = append(tried, upstream)
		if upstream == "" {
			return errors.New("blocked")
		}
		return nil
	}
	how, err := (builtin{}).Prepare(context.Background(), register, "socks5://127.0.0.1:10810")
	if err != nil || how != "through Mozilla" || len(tried) != 2 {
		t.Fatalf("%q %v %v", how, err, tried)
	}
	if _, err := (builtin{}).Prepare(context.Background(), register, ""); err == nil {
		t.Fatal("no proxy, and directly blocked")
	}
}

// The ways start with another server name, then the engine's own, before
// any fragmentation.
func TestTunnels(t *testing.T) {
	ways := (builtin{}).Tunnels()
	if len(ways) < 3 || ways[0].Name != "sni" || len(ways[0].Args) != 0 || len(ways[0].Env) != 1 ||
		ways[0].Env[0] != "AETHER_MASQUE_SNI="+sniNames || !strings.HasPrefix(sniNames, "android.chat.openai.com,") {
		t.Fatalf("%+v", ways)
	}
	if ways[1].Name != "plain" || len(ways[1].Args) != 0 || len(ways[1].Env) != 0 || ways[2].Name != "fragment" {
		t.Fatalf("%+v", ways[1:])
	}
}
