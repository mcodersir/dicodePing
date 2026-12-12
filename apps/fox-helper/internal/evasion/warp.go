package evasion

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"sync"
	"time"
)

// The WARP engine's tactics: the ways it reaches Cloudflare's gateways,
// what is kept per network operator (the gateways and the way that worked
// there, and whether the network needed WARP at all), the operator's name,
// and the registration ahead of time.

// fragmentAtSNI cuts the first piece of the ClientHello in the middle of
// the server name.
const fragmentAtSNI = "AETHER_MASQUE_H2_FRAGMENT_SNI=1"

// sniNames are the server names the "sni" way may send, in the order they
// are preferred: sites Cloudflare serves itself, so the name fits the
// address it goes to, and ones a filter has reason to let through. The core
// puts the update manifest's list ("warp": {"sni"}) and the name that
// worked on the operator before these, and the engine takes the first one
// a TLS handshake gets through with (warp.chooseSNI). These are for when
// the manifest has never been read. Measured 2026-12-08 against
// 162.159.198.2: on a home line every name of 129 but a few got through; on
// Irancell only OpenAI's, android.chat.openai.com every time, the others
// one or two times in three, and chatgpt.com not at all: a filter judges
// the exact name, so android.chat.openai.com stays first, and openai.com and
// chatgpt.com stand for the rest of OpenAI's. After them, for a network
// that cuts OpenAI's names, three of other kinds whose real tunnels were
// held 30 s without a cut on a home line (2026-12-08 and 12-09; not yet
// measured on Irancell): grok.com, nodejs.org, hubspot.com.
const sniNames = "android.chat.openai.com,openai.com,chatgpt.com,grok.com,nodejs.org,hubspot.com"

// Tunnels are the ways the engine reaches the gateways, lightest first: with
// another server name (sniNames) than the engine's own (www.cloudflare.com),
// which costs nothing (measured on Irancell, 2026-12-02: every name tried,
// chatgpt.com, yahoo.com and the official client's among them, reached a
// tunnel in 2-9 s) and is first since 2026-12-07, when filters began to
// cut MASQUE over HTTP/2 with the engine's name on IPv4 some 20 s into the
// tunnel while chatgpt.com kept working; then as it is, the engine's own
// name; then with the ClientHello cut in the middle
// of the server name and the rest in large pieces, which defeats inspectors
// that read the name from one packet and costs next to nothing (measured:
// the same 28 s to a tunnel as the plain way); then all of it in 8-16 byte
// pieces with a delay after each, against inspectors that reassemble a few
// packets, which makes a scan slow (two minutes to a gateway where the
// others took 30 s). Each applies to the scan, the tunnel, and the calls to
// the WARP API.
func (builtin) Tunnels() []struct {
	Name      string
	Args, Env []string
} {
	return []struct {
		Name      string
		Args, Env []string
	}{
		{Name: "sni", Env: []string{"AETHER_MASQUE_SNI=" + sniNames}},
		{Name: "plain"},
		{Name: "fragment", Args: []string{"--fragment", "--fragment-size", "100-200", "--fragment-delay", "1-3"}, Env: []string{fragmentAtSNI}},
		{Name: "fragment-fine", Args: []string{"--fragment"}, Env: []string{fragmentAtSNI}},
	}
}

// NetworkOperator finds the network's AS, a name for it, and its country;
// all empty when nothing answers. The key is the AS ("AS58224"): a new
// Wi-Fi of the same operator starts with what worked on the others.
//
// The country is where Cloudflare places the address, not where it is
// registered: networks in Iran also use addresses leased from abroad, which
// every registry puts in Germany or Azerbaijan. Cloudflare's speed test
// (metaURL) answers all three at once, the AS as the Internet routes the
// address; it answers only a request that comes from its own page, which
// fetchDirect's Referer says. Without it, ipwho.is, which names the ISP
// that serves the address ("Iran Telecommunication Company PJS") rather
// than the AS holder, and Cloudflare's trace for the country. ifconfig.co,
// asked until 2026-12-09, named a third country for the same address at
// the same time, and is no longer asked.
func (builtin) NetworkOperator(ctx context.Context, fetch func(ctx context.Context, url string) ([]byte, error)) (key, name, country string) {
	if key, name, country := cloudflareMeta(ctx, fetch); key != "" {
		return key, name, country
	}
	body, err := fetch(ctx, whoURL)
	if err != nil {
		return "", "", ""
	}
	var m map[string]any
	if json.Unmarshal(body, &m) != nil {
		return "", "", ""
	}
	c, _ := m["connection"].(map[string]any)
	asn := strings.TrimPrefix(fmt.Sprint(c["asn"]), "AS")
	if asn == "" || asn == "<nil>" || asn == "0" {
		return "", "", ""
	}
	key = "AS" + asn
	org := fmt.Sprint(c["isp"])
	if org == "" || org == "<nil>" {
		org = fmt.Sprint(c["org"])
	}
	org = strings.TrimSpace(strings.TrimSuffix(org, "<nil>"))
	country = cloudflareCountry(ctx, fetch)
	if country == "" {
		country = countryCode(fmt.Sprint(m["country_code"]))
	}
	if org == "" {
		return key, key, country
	}
	return key, org + " (" + key + ")", country
}

// metaURL is Cloudflare's speed test's answer about the asking address: its
// AS, the AS's holder, and the country and city Cloudflare places it in.
const metaURL = "https://speed.cloudflare.com/meta"

// cloudflareMeta is the operator from metaURL, empty without an AS.
func cloudflareMeta(ctx context.Context, fetch func(ctx context.Context, url string) ([]byte, error)) (key, name, country string) {
	body, err := fetch(ctx, metaURL)
	if err != nil {
		return "", "", ""
	}
	var m struct {
		ASN     json.Number `json:"asn"`
		Org     string      `json:"asOrganization"`
		Country string      `json:"country"`
	}
	if json.Unmarshal(body, &m) != nil {
		return "", "", ""
	}
	if n, err := m.ASN.Int64(); err != nil || n <= 0 {
		return "", "", ""
	}
	key = "AS" + m.ASN.String()
	if org := strings.TrimSpace(m.Org); org != "" {
		return key, org + " (" + key + ")", countryCode(m.Country)
	}
	return key, key, countryCode(m.Country)
}

// whoURL is ipwho.is's answer about the asking address: its AS and ISP.
const whoURL = "https://ipwho.is/?fields=connection,country_code"

// traceURL is Cloudflare's answer about the asking address, reached by its
// own address, without a name to look up.
const traceURL = "https://1.1.1.1/cdn-cgi/trace"

// cloudflareCountry is the country Cloudflare places the address in (its
// loc), or "" when it does not answer or does not know.
func cloudflareCountry(ctx context.Context, fetch func(ctx context.Context, url string) ([]byte, error)) string {
	body, err := fetch(ctx, traceURL)
	if err != nil {
		return ""
	}
	for _, line := range strings.Split(string(body), "\n") {
		if loc, ok := strings.CutPrefix(strings.TrimSpace(line), "loc="); ok {
			return countryCode(loc)
		}
	}
	return ""
}

// countryCode is s as a country's two capital letters, or "": Cloudflare's
// XX (unknown) and T1 (Tor) are none.
func countryCode(s string) string {
	s = strings.ToUpper(strings.TrimSpace(s))
	if len(s) != 2 || s == "XX" || s == "T1" || s[0] < 'A' || s[0] > 'Z' || s[1] < 'A' || s[1] > 'Z' {
		return ""
	}
	return s
}

// warpRemember is how long a network's strikes are kept (a connection
// that did not get through to Mozilla directly): after it, the network is
// tried directly again, in case it has changed.
const warpRemember = 24 * time.Hour

// networkForget drops a network, and a gateway, not seen working for this
// long.
const networkForget = 30 * 24 * time.Hour

// clock is time.Now; tests replace it.
var clock = time.Now

// networks guards networks.json, ways.json, and the gateway files.
var networks sync.Mutex

// strikes is what networks.json keeps of a network: the direct connections
// in a row that did not get through, the last at At.
type strikes struct {
	Count int       `json:"strikes"`
	At    time.Time `json:"at"`
}

// NetworkStrikes is how many connections in a row did not get through to
// Mozilla directly on the network, the last within warpRemember
// (networks.json in the engine's folder).
func (builtin) NetworkStrikes(dir, key string) int {
	if key == "" {
		return 0
	}
	networks.Lock()
	defer networks.Unlock()
	s, ok := readStrikes(dir)[key]
	if !ok || clock().Sub(s.At) >= warpRemember {
		return 0
	}
	return s.Count
}

// NetworkNote records how a direct connection went: through, the strikes
// are forgotten; not, one more. Networks not seen for networkForget are
// dropped.
func (builtin) NetworkNote(dir, key string, direct bool) {
	if key == "" {
		return
	}
	networks.Lock()
	defer networks.Unlock()
	nets := readStrikes(dir)
	now := clock()
	if direct {
		if _, ok := nets[key]; !ok {
			return
		}
		delete(nets, key)
	} else {
		s := nets[key]
		if now.Sub(s.At) >= warpRemember {
			s.Count = 0
		}
		s.Count, s.At = min(s.Count+1, 9), now
		nets[key] = s
	}
	for k, s := range nets {
		if now.Sub(s.At) > networkForget {
			delete(nets, k)
		}
	}
	raw, err := json.MarshalIndent(struct {
		Networks map[string]strikes `json:"networks"`
	}{nets}, "", "  ")
	if err == nil {
		_ = writePrivate(filepath.Join(dir, "networks.json"), raw)
	}
}

func readStrikes(dir string) map[string]strikes {
	var saved struct {
		Networks map[string]strikes `json:"networks"`
	}
	if raw, err := os.ReadFile(filepath.Join(dir, "networks.json")); err == nil {
		_ = json.Unmarshal(raw, &saved)
	}
	if saved.Networks == nil {
		saved.Networks = map[string]strikes{}
	}
	return saved.Networks
}

// lastConn is the file the engine keeps its last gateways in: the one it
// used last (peer), and the ones before (recent), which it tries in turn,
// 5 s each, before it scans anew.
const lastConn = "aether-masque-lastconn.toml"

const (
	// keptGateways is how many gateways are kept per operator: WARP's
	// gateways are few, and those a network lets through fewer, so one
	// that worked is worth keeping for a while.
	keptGateways = 24
	// handedGateways is how many the engine gets without a check: those
	// that did not answer cost it 5 s each.
	handedGateways = 8
	// gatewayMisses is how many checks in a row a gateway may miss (while
	// others answered) before it is dropped.
	gatewayMisses = 3
)

// gatewayFile is where an operator's gateways are kept.
func gatewayFile(dir, key string) string {
	safe := strings.Map(func(r rune) rune {
		switch {
		case r >= 'a' && r <= 'z', r >= 'A' && r <= 'Z', r >= '0' && r <= '9', r == '-', r == '_':
			return r
		}
		return '_'
	}, key)
	if len(safe) > 80 {
		safe = safe[:80]
	}
	return filepath.Join(dir, "gateways", safe+".json")
}

// gatewayHistory is an operator's gateways (gatewayFile): the engine's
// carrier and noise profile they were reached with, and each gateway with
// when it last carried a tunnel and the checks it missed since.
type gatewayHistory struct {
	Carrier  string    `json:"carrier,omitempty"`
	Profile  string    `json:"profile,omitempty"`
	Gateways []gateway `json:"gateways"`
}

type gateway struct {
	Addr   string    `json:"addr"`
	Worked time.Time `json:"worked"`
	Missed int       `json:"missed,omitempty"`
}

func readHistory(dir, key string) gatewayHistory {
	var h gatewayHistory
	path := gatewayFile(dir, key)
	if raw, err := os.ReadFile(path); err == nil {
		_ = json.Unmarshal(raw, &h)
		return h
	}
	// Kept as the engine's own file until 1.0.22: its gateways, as of the
	// file's time.
	old := strings.TrimSuffix(path, ".json") + ".toml"
	info, err := os.Stat(old)
	if err != nil {
		return h
	}
	c := parseLastConn(old)
	h.Carrier, h.Profile = c.carrier, c.profile
	for _, addr := range append([]string{c.peer}, c.recent...) {
		h.add(addr, info.ModTime())
	}
	return h
}

// add keeps addr as having worked at at.
func (h *gatewayHistory) add(addr string, at time.Time) {
	if addr == "" {
		return
	}
	for i := range h.Gateways {
		if h.Gateways[i].Addr == addr {
			if at.After(h.Gateways[i].Worked) {
				h.Gateways[i].Worked = at
			}
			h.Gateways[i].Missed = 0
			return
		}
	}
	h.Gateways = append(h.Gateways, gateway{Addr: addr, Worked: at})
}

// tidy orders the gateways, the latest first, and drops those that missed
// gatewayMisses checks, did not work for networkForget, or are past
// keptGateways.
func (h *gatewayHistory) tidy(now time.Time) {
	kept := h.Gateways[:0]
	for _, g := range h.Gateways {
		if g.Missed < gatewayMisses && now.Sub(g.Worked) <= networkForget {
			kept = append(kept, g)
		}
	}
	slices.SortStableFunc(kept, func(a, b gateway) int { return b.Worked.Compare(a.Worked) })
	h.Gateways = kept[:min(len(kept), keptGateways)]
}

func (h gatewayHistory) addrs() []string {
	out := make([]string, 0, len(h.Gateways))
	for _, g := range h.Gateways {
		out = append(out, g.Addr)
	}
	return out
}

func writeHistory(dir, key string, h gatewayHistory) {
	raw, err := json.MarshalIndent(h, "", "  ")
	if err != nil {
		return
	}
	path := gatewayFile(dir, key)
	if writePrivate(path, raw) == nil {
		_ = os.Remove(strings.TrimSuffix(path, ".json") + ".toml")
	}
}

// NetworkStart puts the operator's gateways in front of the engine, the
// latest handedGateways of them (a check, NetworkChecked, may put others
// first), so switching operators does not start a new search each time;
// it returns the way that reached them there. Without any, the engine
// starts from the last ones it used anywhere.
func (builtin) NetworkStart(dir, key string) string {
	if key == "" {
		return ""
	}
	networks.Lock()
	defer networks.Unlock()
	way := readWays(dir)[key]
	if way == "plain" {
		// The engine's own name is no longer a way worth starting from:
		// a network that worked with it starts from the first way, another
		// name, which costs nothing and is what filters let through now
		// (Tunnels). Started from "plain", a cut there would move on to the
		// slow fragmenting ways before that one.
		way = ""
	}
	h := readHistory(dir, key)
	h.tidy(clock())
	if addrs := h.addrs(); len(addrs) > 0 {
		writeLastConn(dir, h, addrs[:min(len(addrs), handedGateways)])
	}
	return way
}

// NetworkGateways are the operator's gateways, the latest first.
func (builtin) NetworkGateways(dir, key string) []string {
	if key == "" {
		return nil
	}
	networks.Lock()
	defer networks.Unlock()
	h := readHistory(dir, key)
	h.tidy(clock())
	return h.addrs()
}

// NetworkChecked hands the engine the gateways that answered a check, the
// best first, and counts a miss against those that did not. With none
// answered, nothing changes: the check itself may be what did not get
// through (a way that cuts its handshakes into pieces gets through where
// a whole one does not).
func (builtin) NetworkChecked(dir, key string, answered, silent []string) {
	if key == "" || len(answered) == 0 {
		return
	}
	networks.Lock()
	defer networks.Unlock()
	h := readHistory(dir, key)
	for i := range h.Gateways {
		switch {
		case slices.Contains(answered, h.Gateways[i].Addr):
			h.Gateways[i].Missed = 0
		case slices.Contains(silent, h.Gateways[i].Addr):
			h.Gateways[i].Missed++
		}
	}
	h.tidy(clock())
	writeHistory(dir, key, h)
	writeLastConn(dir, h, answered[:min(len(answered), handedGateways)])
}

// NetworkReady keeps the gateway the engine works with now, and the way
// that reached it, for the operator.
func (builtin) NetworkReady(dir, key, way string) {
	if key == "" {
		return
	}
	networks.Lock()
	defer networks.Unlock()
	if c := parseLastConn(filepath.Join(dir, lastConn)); c.peer != "" {
		h := readHistory(dir, key)
		if c.carrier != "" {
			h.Carrier, h.Profile = c.carrier, c.profile
		}
		h.add(c.peer, clock())
		h.tidy(clock())
		writeHistory(dir, key, h)
	}
	if way == "" {
		return
	}
	ways := readWays(dir)
	if ways[key] == way {
		return
	}
	ways[key] = way
	if raw, err := json.MarshalIndent(ways, "", "  "); err == nil {
		_ = writePrivate(filepath.Join(dir, "ways.json"), raw)
	}
}

func readWays(dir string) map[string]string {
	ways := map[string]string{}
	if raw, err := os.ReadFile(filepath.Join(dir, "ways.json")); err == nil {
		_ = json.Unmarshal(raw, &ways)
	}
	return ways
}

// lastConnection is the engine's lastConn file.
type lastConnection struct {
	peer, profile, carrier string
	recent                 []string
}

// parseLastConn reads the engine's lastConn file at path (a few TOML
// keys: peer, profile, carrier, and the list recent); empty when it is not
// there.
func parseLastConn(path string) lastConnection {
	var c lastConnection
	raw, err := os.ReadFile(path)
	if err != nil {
		return c
	}
	inRecent := false
	for _, line := range strings.Split(string(raw), "\n") {
		line = strings.TrimSpace(line)
		if inRecent {
			if strings.HasPrefix(line, "]") {
				inRecent = false
				continue
			}
			if v := unquote(strings.TrimSuffix(line, ",")); v != "" {
				c.recent = append(c.recent, v)
			}
			continue
		}
		key, value, ok := strings.Cut(line, "=")
		if !ok {
			continue
		}
		value = strings.TrimSpace(value)
		switch strings.TrimSpace(key) {
		case "peer":
			c.peer = unquote(value)
		case "profile":
			c.profile = unquote(value)
		case "carrier":
			c.carrier = unquote(value)
		case "recent":
			inner, ok := strings.CutPrefix(value, "[")
			if !ok {
				continue
			}
			inner, closed := strings.CutSuffix(inner, "]")
			for _, v := range strings.Split(inner, ",") {
				if v = unquote(strings.TrimSpace(v)); v != "" {
					c.recent = append(c.recent, v)
				}
			}
			inRecent = !closed
		}
	}
	return c
}

func unquote(s string) string {
	s = strings.TrimSpace(s)
	if len(s) >= 2 && s[0] == '"' && s[len(s)-1] == '"' {
		return s[1 : len(s)-1]
	}
	return ""
}

// writeLastConn hands the engine addrs, the first as its last gateway and
// the rest as the ones it tries after it, with h's carrier and profile.
func writeLastConn(dir string, h gatewayHistory, addrs []string) {
	if len(addrs) == 0 {
		return
	}
	var b strings.Builder
	fmt.Fprintf(&b, "peer = %q\n", addrs[0])
	if h.Profile != "" {
		fmt.Fprintf(&b, "profile = %q\n", h.Profile)
	}
	if h.Carrier != "" {
		fmt.Fprintf(&b, "carrier = %q\n", h.Carrier)
	}
	b.WriteString("recent = [\n")
	for _, a := range addrs {
		fmt.Fprintf(&b, "    %q,\n", a)
	}
	b.WriteString("]\n")
	_ = writePrivate(filepath.Join(dir, lastConn), []byte(b.String()))
}

// Prepare registers the engine's identity ahead of time, while Mozilla
// works: the engine needs one before its first tunnel, and gets it from
// Cloudflare's WARP API, which a network that blocks Mozilla may block as
// well. The API is called directly first, then through upstream, the
// program's own proxy, which reaches it through Mozilla. It returns how it
// got through.
func (builtin) Prepare(ctx context.Context, register func(ctx context.Context, upstream string) error, upstream string) (string, error) {
	err := register(ctx, "")
	if err == nil {
		return "directly", nil
	}
	if ctx.Err() != nil || upstream == "" {
		return "", err
	}
	if err2 := register(ctx, upstream); err2 != nil {
		return "", errors.Join(err, err2)
	}
	return "through Mozilla", nil
}

// writePrivate writes data to path for this user alone, through a file
// beside it, so a reader never sees half of it.
func writePrivate(path string, data []byte) error {
	if err := os.MkdirAll(filepath.Dir(path), 0o700); err != nil {
		return err
	}
	tmp, err := os.CreateTemp(filepath.Dir(path), "."+filepath.Base(path)+".*")
	if err != nil {
		return err
	}
	name := tmp.Name()
	_, err = tmp.Write(data)
	if cerr := tmp.Close(); err == nil {
		err = cerr
	}
	if err == nil {
		err = os.Chmod(name, 0o600)
	}
	if err == nil {
		err = os.Rename(name, path)
	}
	if err != nil {
		_ = os.Remove(name)
	}
	return err
}
