package warp

import (
	"context"
	"encoding/json"
	"errors"
	"net"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	utls "github.com/refraction-networking/utls"

	"dicodeping/fox/internal/evasion"
	"dicodeping/fox/internal/logx"
)

// A way may list several server names for the engine's TLS handshakes
// (AETHER_MASQUE_SNI with names separated by commas). Filters differ in
// what they let through: on one network every name passes, on another only
// a few, and which ones changes over time. So the list comes from the
// update manifest (SetSNIFetch), kept on disk for when it cannot be read,
// with the way's own names after it; the name that worked on a network's
// operator goes first there next time. Just before the engine starts, each
// name gets a TLS handshake with a WARP gateway, all at once, and the
// engine takes the first in that order that answered. A name a filter
// blocks gets a reset or no answer within seconds, where a way the engine
// tries for nothing costs a whole scan (45 s).

const sniEnv = "AETHER_MASQUE_SNI"

const (
	// sniFile keeps the manifest's names and the name that worked per
	// operator, in the engine's folder.
	sniFile = "sni.json"
	// The manifest's names are read again after sniFresh; a failed read is
	// not repeated within sniRetry, nor allowed more than sniFetchWait
	// before the engine starts.
	sniFresh     = 6 * time.Hour
	sniRetry     = time.Hour
	sniFetchWait = 3 * time.Second
	// sniProbeWait bounds the handshakes before the engine starts;
	// sniPreferWait is how much longer an earlier name is waited for once a
	// later one got through (a handshake that gets through takes 0.2-0.6 s,
	// rarely 3 s, on Irancell).
	sniProbeWait  = 4 * time.Second
	sniPreferWait = 1500 * time.Millisecond
	// maxSNINames bounds the names tried at once.
	maxSNINames = 12
	// sniForget drops an operator not seen for this long.
	sniForget = 60 * 24 * time.Hour
)

// SNIFetch reads the manifest's server names, in order.
type SNIFetch func(ctx context.Context) ([]string, error)

var sniFetch atomic.Pointer[SNIFetch]

// SetSNIFetch sets where the server names come from (the core reads them
// from the update manifest).
func SetSNIFetch(f SNIFetch) { sniFetch.Store(&f) }

// sniFetchFailed is when reading the manifest's names last failed.
var sniFetchFailed atomic.Int64

// sniMu guards sniFile.
var sniMu sync.Mutex

type sniSaved struct {
	// Names are the manifest's, as last read, at Fetched.
	Names   []string  `json:"names,omitempty"`
	Fetched time.Time `json:"fetched,omitempty"`
	// Networks is the name that worked last per operator, and when.
	Networks map[string]sniWorked `json:"networks,omitempty"`
}

type sniWorked struct {
	Name string    `json:"name"`
	At   time.Time `json:"at"`
}

func readSNI(dir string) sniSaved {
	var s sniSaved
	if raw, err := os.ReadFile(filepath.Join(dir, sniFile)); err == nil {
		_ = json.Unmarshal(raw, &s)
	}
	return s
}

func writeSNI(dir string, s sniSaved) {
	raw, err := json.MarshalIndent(s, "", "  ")
	if err != nil {
		return
	}
	path := filepath.Join(dir, sniFile)
	tmp := path + ".tmp"
	if os.WriteFile(tmp, raw, 0o600) == nil {
		if os.Rename(tmp, path) != nil {
			_ = os.Remove(tmp)
		}
	}
}

// wayNames are the server names the way lists, when it lists several;
// nil when it has one or none, which it keeps as it is.
func wayNames(w evasion.Tunnel) []string {
	for _, kv := range w.Env {
		if v, ok := strings.CutPrefix(kv, sniEnv+"="); ok && strings.Contains(v, ",") {
			var names []string
			for _, n := range strings.Split(v, ",") {
				if n = strings.TrimSpace(n); n != "" {
					names = append(names, n)
				}
			}
			return names
		}
	}
	return nil
}

// withSNI is w's environment with name as its one server name; no server
// name of its own when name is "".
func withSNI(env []string, name string) []string {
	out := make([]string, 0, len(env))
	for _, kv := range env {
		if strings.HasPrefix(kv, sniEnv+"=") {
			if name == "" {
				continue
			}
			kv = sniEnv + "=" + name
		}
		out = append(out, kv)
	}
	return out
}

// listedSNI are the manifest's names: read again when old, else as kept.
func listedSNI(ctx context.Context, dir string) []string {
	sniMu.Lock()
	saved := readSNI(dir)
	sniMu.Unlock()
	f := sniFetch.Load()
	if f == nil || time.Since(saved.Fetched) < sniFresh ||
		time.Since(time.Unix(sniFetchFailed.Load(), 0)) < sniRetry {
		return saved.Names
	}
	ctx, cancel := context.WithTimeout(ctx, sniFetchWait)
	defer cancel()
	names, err := (*f)(ctx)
	if err != nil {
		sniFetchFailed.Store(time.Now().Unix())
		logx.Info("WARP: the server name list was not read (%s); using the one kept (%d names)", logx.Err(err), len(saved.Names))
		return saved.Names
	}
	sniMu.Lock()
	defer sniMu.Unlock()
	saved = readSNI(dir)
	saved.Names, saved.Fetched = names, time.Now()
	writeSNI(dir, saved)
	logx.Info("WARP: server name list read names=%d", len(names))
	return names
}

// rememberSNI keeps name as the one that worked on the network's operator.
func rememberSNI(dir, network, name string) {
	if network == "" || name == "" {
		return
	}
	sniMu.Lock()
	defer sniMu.Unlock()
	saved := readSNI(dir)
	if saved.Networks == nil {
		saved.Networks = map[string]sniWorked{}
	}
	now := time.Now()
	saved.Networks[network] = sniWorked{Name: name, At: now}
	for k, w := range saved.Networks {
		if now.Sub(w.At) > sniForget {
			delete(saved.Networks, k)
		}
	}
	writeSNI(dir, saved)
}

func rememberedSNI(dir, network string) string {
	if network == "" {
		return ""
	}
	sniMu.Lock()
	defer sniMu.Unlock()
	return readSNI(dir).Networks[network].Name
}

// sniOrder is the names in the order they are preferred: the one that
// worked on this operator, the manifest's, the way's own; each once, at
// most maxSNINames.
func sniOrder(remembered string, listed, own []string) []string {
	var out []string
	seen := map[string]bool{}
	for _, group := range [][]string{{remembered}, listed, own} {
		for _, n := range group {
			n = strings.ToLower(strings.TrimSpace(n))
			if n == "" || seen[n] || len(out) >= maxSNINames {
				continue
			}
			seen[n] = true
			out = append(out, n)
		}
	}
	return out
}

// sniGateway is the gateway the names are tried against: the one set by
// hand, else one of WARP's MASQUE gateways (every one of them meets the
// same filter; 162.159.198.1 refuses tunnels over HTTP/2, not
// handshakes, but .2 is used all the same).
func sniGateway(o Options) string {
	if o.Endpoint != "" {
		return o.Endpoint
	}
	if o.IP == "v6" {
		return "[2606:4700:103::2]:443"
	}
	return "162.159.198.2:443"
}

// probeSNI makes one TLS handshake with gateway, with name, and reports
// whether the TCP connection was made at all (reached).
var probeSNI = func(ctx context.Context, gateway, name string) (reached bool, err error) {
	d := net.Dialer{Timeout: sniProbeWait - time.Second}
	raw, err := d.DialContext(ctx, "tcp", gateway)
	if err != nil {
		return false, err
	}
	defer raw.Close()
	if deadline, ok := ctx.Deadline(); ok {
		_ = raw.SetDeadline(deadline)
	}
	conn := utls.UClient(raw, &utls.Config{ServerName: name, InsecureSkipVerify: true, NextProtos: []string{"h2"}}, utls.HelloChrome_Auto)
	return true, conn.HandshakeContext(ctx)
}

// errNoSNI says no server name got through, though the gateway answered.
var errNoSNI = errors.New("no server name got through")

// pickSNI tries every name at once and returns the first, in names' order,
// whose handshake succeeded. Once a later name got through, an earlier one
// still being tried gets sniPreferWait more, not the whole wait: a blocked
// name often gets no answer at all. With no name through, errNoSNI when
// the gateway was reached (the filter blocks them all), else the first
// name: the gateway tried may be the one that is blocked, and the engine's
// scan finds others.
func pickSNI(ctx context.Context, gateway string, names []string) (string, error) {
	if len(names) == 0 {
		return "", nil
	}
	ctx, cancel := context.WithTimeout(ctx, sniProbeWait)
	defer cancel()
	type result struct {
		i       int
		ok      bool
		reached bool
	}
	results := make(chan result, len(names))
	probe := probeSNI
	for i, n := range names {
		go func() {
			reached, err := probe(ctx, gateway, n)
			results <- result{i, err == nil, reached}
		}()
	}
	known := make([]*result, len(names))
	reached := false
	var prefer <-chan time.Time // runs once a later name got through
	best := func() (string, bool) {
		for _, k := range known {
			if k != nil && k.ok {
				return names[k.i], true
			}
		}
		return "", false
	}
	for got := 0; got < len(names); {
		select {
		case r := <-results:
			got++
			known[r.i] = &r
			reached = reached || r.reached
			for _, k := range known {
				if k == nil {
					break // an earlier name is still being tried
				}
				if k.ok {
					return names[k.i], nil
				}
			}
			if r.ok && prefer == nil {
				prefer = time.After(sniPreferWait)
			}
		case <-prefer:
			name, _ := best()
			return name, nil
		}
	}
	if reached {
		return "", errNoSNI
	}
	return names[0], nil
}

// chooseSNI sets the server name of a way that lists several: a name set
// by hand wins (and is put in by Options.env); else the one chosen by
// pickSNI. It returns the way's environment, the name, and errNoSNI when
// no name got through.
func (e *Engine) chooseSNI(ctx context.Context, dir string, w evasion.Tunnel) ([]string, string, error) {
	own := wayNames(w)
	if own == nil {
		return w.Env, "", nil
	}
	opts := e.options()
	if opts.SNI != "" {
		return withSNI(w.Env, ""), "", nil
	}
	network := e.networkKey()
	names := sniOrder(rememberedSNI(dir, network), listedSNI(ctx, dir), own)
	start := time.Now()
	name, err := pickSNI(ctx, sniGateway(opts), names)
	if err != nil {
		logx.Warn("WARP: none of %d server names got through to the gateway in %s", len(names), time.Since(start).Round(100*time.Millisecond))
		return nil, "", err
	}
	logx.Info("WARP: server name %s (of %d, in %s)", name, len(names), time.Since(start).Round(100*time.Millisecond))
	return withSNI(w.Env, name), name, nil
}

// SNI is the server name the engine chose for its way now; "" when the way
// has none of its own to choose, or it does not run.
func (e *Engine) SNI() string {
	if e.Address() == "" {
		return ""
	}
	if s := e.sni.Load(); s != nil {
		return *s
	}
	return ""
}

// SNINames are the server names to suggest for one set by hand: the
// manifest's, as kept in dir, then the build's own; none when no way
// chooses among names.
func SNINames(dir string) []string {
	var own []string
	for _, w := range evasion.Tunnels() {
		own = append(own, wayNames(w)...)
	}
	if len(own) == 0 {
		return nil
	}
	sniMu.Lock()
	listed := readSNI(dir).Names
	sniMu.Unlock()
	return sniOrder("", listed, own)
}

func (e *Engine) networkKey() string {
	if k := e.network.Load(); k != nil {
		return *k
	}
	return ""
}
