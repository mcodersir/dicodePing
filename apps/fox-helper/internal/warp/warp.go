// Package warp runs the WARP engine: a separate program (Aether) that
// connects to Cloudflare's WARP over MASQUE and offers it as a SOCKS5 proxy
// on loopback. The core sends its connections to Mozilla through that proxy
// (resolver.SetUpstreamProxy), for a network that blocks Mozilla's servers
// but not Cloudflare's: the traffic still leaves through Mozilla, so sites
// see Mozilla's location, not the user's.
//
// The engine is found beside the core's executable (aether, aether.exe), or
// where SetBinary says (Android: libaether.so in the app's native library
// folder). It keeps its identity and the last gateway that worked in its
// own folder, and runs without a terminal, so every question it would ask
// takes its default.
package warp

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"dicodeping/fox/internal/evasion"
	"dicodeping/fox/internal/logx"
	"dicodeping/fox/internal/netstate"
)

// binary is the engine's path set by SetBinary; empty looks beside the
// core's executable.
var binary atomic.Pointer[string]

// SetBinary sets where the engine is (the phone app passes its native
// library folder's libaether.so).
func SetBinary(path string) { binary.Store(&path) }

// Binary is the engine's path, and whether it is there.
func Binary() (string, bool) {
	path := ""
	if p := binary.Load(); p != nil && *p != "" {
		path = *p
	} else if exe, err := os.Executable(); err == nil {
		name := "aether"
		if runtime.GOOS == "windows" {
			name += ".exe"
		}
		path = filepath.Join(filepath.Dir(exe), name)
	}
	if path == "" {
		return "", false
	}
	info, err := os.Stat(path)
	return path, err == nil && !info.IsDir()
}

// Available reports whether this build has the engine.
func Available() bool {
	_, ok := Binary()
	return ok
}

// The spacing of restarts after the engine exits: it may have lost its
// gateway, or the network may be gone for a while.
var restartSteps = []time.Duration{2 * time.Second, 5 * time.Second, 15 * time.Second, 30 * time.Second, time.Minute}

// DefaultPort is the engine's SOCKS5 port when it is free; another free
// one otherwise.
const DefaultPort = 10830

// The ways the engine reaches WARP's gateways (evasion.Tunnels) are the
// build's profile's, the engine's own way alone by default. A network that
// answers no gateway one way is tried the next way (supervise), and the
// way that worked is kept per network by the profile (evasion.Networks).

// wayIndex is the index of the way named name in ways; the first for an
// unknown one.
func wayIndex(ways []evasion.Tunnel, name string) int {
	for i, w := range ways {
		if w.Name == name {
			return i
		}
	}
	return 0
}

// noGatewayLine is what the engine logs when a whole scan found no gateway
// that answers; it then scans again the same way, forever.
const noGatewayLine = "no usable MASQUE gateway found"

// keptLines is how many of the engine's last log lines are kept for the
// app's WARP page.
const keptLines = 60

// Engine is one running WARP engine.
type Engine struct {
	mu      sync.Mutex
	dir     string
	addr    string
	cancel  context.CancelFunc
	done    chan struct{}
	ready   atomic.Bool
	readyCh chan struct{}
	// ways are the ways this run of the engine has, and way the index of
	// the one it runs with now.
	ways atomic.Pointer[[]evasion.Tunnel]
	way  atomic.Int32
	// opts are the settings made by hand (SetOptions), for the next start.
	opts atomic.Pointer[Options]
	// network is the operator this run of the engine is on (StartWith).
	network atomic.Pointer[string]
	// sni is the server name chosen for the run now (chooseSNI); "" for
	// none.
	sni atomic.Pointer[string]

	// info is what the engine's log said of its tunnel, and its last
	// lines (guarded by infoMu).
	infoMu sync.Mutex
	info   Info
}

// Options are the engine's settings made by hand (network.warp_sni,
// warp_ip, warp_endpoint, warp_way, warp_scan, warp_mtu,
// warp_fingerprint); empty ones are automatic.
type Options struct {
	// SNI is the server name of the TLS handshake in every way.
	SNI string
	// IP is the addresses a search tries: "v4", "v6", or "both".
	IP string
	// Endpoint is the gateway (IP:port) to use without a search.
	Endpoint string
	// Way is the one way to use, by its name.
	Way string
	// Scan is how a search picks a gateway (aether's --scan); "" is
	// engineTuning's.
	Scan string
	// MTU is the tunnel's inner MTU; 0 is engineTuning's (1280).
	MTU int
	// Fingerprint is the TLS handshakes' fingerprint, by its name in
	// Fingerprints; "" is the engine's own.
	Fingerprint string
	// Transport is MASQUE's: "" is HTTP/2 over TCP, "h3" HTTP/3 over QUIC.
	Transport string
	// Noize is the engine's noise before a QUIC handshake (aether's
	// --noize: off, light, firewall, balanced, gfw, aggressive); HTTP/3
	// only, "" is the engine's (firewall).
	Noize string
}

// transportArg is the engine's flag for o's MASQUE transport.
func (o Options) transportArg() string {
	if o.Transport == "h3" {
		return "--h3"
	}
	return "--h2"
}

// Fingerprints are the TLS fingerprints the engine takes besides its own
// (Chrome's basics: its cipher suites, groups and GREASE, the extensions
// in a new order each time), as aether's settings. aether has no named
// browsers, only these settings; the values are those of its own tests
// (ClientHellos of October 2026).
//
//   - "chrome": Chrome's whole: ML-KEM key exchange, ML-DSA among the
//     signature algorithms, Brotli certificate compression, the new ALPS,
//     trust anchor IDs, padded server answers, GREASE in the signature
//     algorithms, and an ECH GREASE extension.
//   - "firefox": Firefox's suites in its order, its groups with three key
//     shares, its signature algorithms, zlib, Brotli and zstd certificate
//     compression, an ECH GREASE extension; no GREASE, no session ticket,
//     one order of the extensions. Near Firefox's, not the same: BoringSSL
//     has no record_size_limit or delegated_credentials, and its order of
//     the extensions is its own.
var Fingerprints = map[string][]string{
	"chrome": {
		"AETHER_TLS_CIPHERS=ALL:!aPSK:!ECDSA+SHA1:!3DES",
		"AETHER_TLS_GROUPS=X25519MLKEM768:X25519:P-256:P-384",
		"AETHER_TLS_SIGALGS=mldsa44:mldsa65:mldsa87:ecdsa_secp256r1_sha256:rsa_pss_rsae_sha256:rsa_pkcs1_sha256:ecdsa_secp384r1_sha384:rsa_pss_rsae_sha384:rsa_pkcs1_sha384:rsa_pss_rsae_sha512:rsa_pkcs1_sha512",
		"AETHER_TLS_CERT_COMPRESSION=brotli",
		"AETHER_TLS_ALPS=new",
		"AETHER_TLS_TRUST_ANCHORS=44947.2.1:44947.2.6:44947.2.13:44947.2.14:44947.2.15:44947.2.18:44947.2.19:44947.2.20:52580.200109.1.7:52580.200109.1.8:52580.200109.1.9:52580.200109.1.10:52580.200109.1.11:52580.200109.1.12:52580.200109.1.13:52580.200109.1.18:52580.200109.1.19:11129.9.1:11129.9.4:11129.9.5:11129.9.6:11129.9.7:11129.9.8:11129.9.10:11129.9.11:11129.9.12:11129.9.13:11129.9.15",
		"AETHER_TLS_SERVER_PADDING=6000",
		"AETHER_ENABLE_GREASE_SIGALGS=1",
		"AETHER_ENABLE_ECH_GREASE=1",
	},
	"firefox": {
		"AETHER_TLS13_CIPHERS=TLS_AES_128_GCM_SHA256:TLS_CHACHA20_POLY1305_SHA256:TLS_AES_256_GCM_SHA384",
		"AETHER_TLS_CIPHERS=ECDHE-ECDSA-AES128-GCM-SHA256:ECDHE-RSA-AES128-GCM-SHA256:ECDHE-ECDSA-CHACHA20-POLY1305:ECDHE-RSA-CHACHA20-POLY1305:ECDHE-ECDSA-AES256-GCM-SHA384:ECDHE-RSA-AES256-GCM-SHA384:ECDHE-ECDSA-AES256-SHA:ECDHE-ECDSA-AES128-SHA:ECDHE-RSA-AES128-SHA:ECDHE-RSA-AES256-SHA:AES128-GCM-SHA256:AES256-GCM-SHA384:AES128-SHA:AES256-SHA",
		"AETHER_TLS_GROUPS=X25519MLKEM768:X25519:P-256:P-384:P-521",
		"AETHER_TLS_KEY_SHARES=X25519MLKEM768:X25519:P-256",
		"AETHER_TLS_SIGALGS=ecdsa_secp256r1_sha256:ecdsa_secp384r1_sha384:ecdsa_secp521r1_sha512:rsa_pss_rsae_sha256:rsa_pss_rsae_sha384:rsa_pss_rsae_sha512:rsa_pkcs1_sha256:rsa_pkcs1_sha384:rsa_pkcs1_sha512:ecdsa_sha1:rsa_pkcs1_sha1",
		"AETHER_TLS_CERT_COMPRESSION=zlib:brotli:zstd",
		"AETHER_DISABLE_GREASE=1",
		"AETHER_ENABLE_ECH_GREASE=1",
		"AETHER_DISABLE_SESSION_TICKET=1",
		"AETHER_DISABLE_EXTENSION_PERMUTATION=1",
	},
}

// SetOptions keeps o for the engine's next start and reports whether they
// changed; a running engine keeps its own until it is started again.
func (e *Engine) SetOptions(o Options) bool {
	if old := e.opts.Swap(&o); old != nil {
		return *old != o
	}
	return o != Options{}
}

func (e *Engine) options() Options {
	if o := e.opts.Load(); o != nil {
		return *o
	}
	return Options{}
}

// apply narrows ways to what o asks: the one way named (when this build
// has it), and with a server name of its own, no "plain" beside "sni":
// both would then send the same name.
func (o Options) apply(ways []evasion.Tunnel) []evasion.Tunnel {
	if o.Way != "" {
		for _, w := range ways {
			if w.Name == o.Way {
				return []evasion.Tunnel{w}
			}
		}
	}
	if o.SNI != "" && len(ways) > 1 {
		out := make([]evasion.Tunnel, 0, len(ways))
		for _, w := range ways {
			if w.Name != "plain" {
				out = append(out, w)
			}
		}
		if len(out) > 0 {
			return out
		}
	}
	return ways
}

// env is the engine's environment for o (aether's AETHER_MASQUE_SNI,
// AETHER_IP, AETHER_PEER).
func (o Options) env() []string {
	var env []string
	if o.SNI != "" {
		env = append(env, "AETHER_MASQUE_SNI="+o.SNI)
	}
	if o.IP != "" {
		env = append(env, "AETHER_IP="+o.IP)
	}
	if o.Endpoint != "" {
		env = append(env, "AETHER_PEER="+o.Endpoint)
	}
	if o.Scan != "" {
		env = append(env, "AETHER_SCAN="+o.Scan)
	}
	if o.MTU != 0 {
		env = append(env, fmt.Sprintf("AETHER_MASQUE_MTU=%d", o.MTU))
	}
	env = append(env, Fingerprints[o.Fingerprint]...)
	if o.Noize != "" && o.Transport == "h3" {
		env = append(env, "AETHER_NOIZE="+o.Noize)
	}
	return env
}

// String names the settings made by hand, for the log; "" for none.
func (o Options) String() string {
	var parts []string
	mtu := ""
	if o.MTU != 0 {
		mtu = fmt.Sprint(o.MTU)
	}
	for _, kv := range [][2]string{{"sni", o.SNI}, {"ip", o.IP}, {"endpoint", o.Endpoint}, {"way", o.Way}, {"scan", o.Scan}, {"mtu", mtu}, {"fingerprint", o.Fingerprint}, {"transport", o.Transport}, {"noize", o.Noize}} {
		if kv[1] != "" {
			parts = append(parts, kv[0]+"="+kv[1])
		}
	}
	return strings.Join(parts, " ")
}

// Ways are the names of the ways this build reaches WARP's gateways by.
func Ways() []string {
	var names []string
	for _, w := range evasion.Tunnels() {
		names = append(names, w.Name)
	}
	return names
}

// Info is what the engine's log said of its tunnel, for the app's WARP
// page: the gateway, where WARP's own exit is, and the last lines.
type Info struct {
	// Gateway is the Cloudflare address the tunnel goes to.
	Gateway string `json:"gateway,omitempty"`
	// Exit is WARP's own exit as the engine reports it ("IR via FRA,
	// 384ms to cloudflare"); the traffic then goes on to Mozilla. Colo is
	// its Cloudflare data center ("FRA") and Latency the time to it
	// ("384ms"), read from it.
	Exit string `json:"exit,omitempty"`
	Colo string `json:"colo,omitempty"`
	// ColoCity is Colo's city ("Frankfurt"), when known (ColoOf).
	ColoCity string   `json:"colo_city,omitempty"`
	Latency  string   `json:"latency,omitempty"`
	Lines    []string `json:"lines"`
}

// Info returns what the engine's log said, with its last lines.
func (e *Engine) Info() Info {
	e.infoMu.Lock()
	defer e.infoMu.Unlock()
	out := e.info
	out.Lines = append([]string{}, e.info.Lines...)
	return out
}

// ClearLines forgets the engine's log lines (the app's WARP page clears
// them); what was read from them stays.
func (e *Engine) ClearLines() {
	e.infoMu.Lock()
	e.info.Lines = nil
	e.infoMu.Unlock()
}

func (e *Engine) noteLine(at time.Time, msg string) {
	e.infoMu.Lock()
	defer e.infoMu.Unlock()
	if i := strings.Index(msg, "using cloudflare edge "); i >= 0 {
		e.info.Gateway = strings.TrimSpace(msg[i+len("using cloudflare edge "):])
	}
	if i := strings.Index(msg, "masque exit: "); i >= 0 {
		rest := msg[i+len("masque exit: "):]
		if j := strings.Index(rest, ", "); j >= 0 {
			rest = rest[j+2:] // the address is WARP's, not the user's exit
		}
		e.info.Exit = rest
		// "IR via FRA, 384ms to cloudflare, warp on"
		for _, part := range strings.Split(rest, ", ") {
			if _, colo, ok := strings.Cut(part, " via "); ok {
				e.info.Colo = strings.TrimSpace(colo)
				e.info.ColoCity = ""
				if c, ok := ColoOf(e.info.Colo); ok {
					e.info.ColoCity = c.City
				}
			}
			if ms, ok := strings.CutSuffix(part, " to cloudflare"); ok {
				e.info.Latency = strings.TrimSpace(ms)
			}
		}
	}
	e.info.Lines = append(e.info.Lines, at.Format("15:04:05")+" "+msg)
	if len(e.info.Lines) > keptLines {
		e.info.Lines = e.info.Lines[len(e.info.Lines)-keptLines:]
	}
}

// Default is the process's engine.
var Default = &Engine{}

// onReady runs, in its own goroutine, each time the engine has a tunnel
// (SetOnReady).
var onReady atomic.Pointer[func()]

// networkLost counts the times the network went away (NoteNetworkLost).
var networkLost atomic.Uint64

// NoteNetworkLost says the network went away: a search that found no
// gateway meanwhile does not move on to the next way, which would then be
// kept for a network it does not fit.
func NoteNetworkLost() { networkLost.Add(1) }

// SetOnReady sets what runs each time the engine has a tunnel: the core
// keeps the gateway that worked for the network's operator then.
func SetOnReady(f func()) { onReady.Store(&f) }

// Way is the name of the way the engine reaches WARP's gateways now
// (evasion.Tunnel.Name).
func (e *Engine) Way() string {
	ways := e.ways.Load()
	if ways == nil {
		return ""
	}
	return (*ways)[e.way.Load()].Name
}

// Start is StartWith the first way.
func (e *Engine) Start(dir string) (string, error) { return e.StartWith(dir, "", "") }

// StartWith runs the engine with its data in dir, unless it already runs
// there, and returns its SOCKS5 address at once; Ready says when it
// carries traffic. It starts with the way named first (one that worked on
// this network's operator before; "" for the lightest), and goes on to the
// next ways when no gateway answers. network names the operator, for the
// server name kept per operator ("" for none). The engine is restarted
// when it exits, until Stop.
func (e *Engine) StartWith(dir, network, first string) (string, error) {
	e.mu.Lock()
	defer e.mu.Unlock()
	if e.cancel != nil && e.dir == dir {
		return e.addr, nil
	}
	if e.cancel != nil {
		e.stopLocked()
	}
	bin, ok := Binary()
	if !ok {
		return "", errors.New("the WARP engine is not part of this build")
	}
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return "", err
	}
	addr, err := pickPort()
	if err != nil {
		return "", err
	}
	ctx, cancel := context.WithCancel(context.Background())
	e.dir, e.addr, e.cancel = dir, addr, cancel
	e.network.Store(&network)
	e.done = make(chan struct{})
	e.readyCh = make(chan struct{})
	e.ready.Store(false)
	opts := e.options()
	ways := opts.apply(evasion.Tunnels())
	start := wayIndex(ways, first)
	e.ways.Store(&ways)
	e.way.Store(int32(start))
	go e.supervise(ctx, bin, dir, addr, ways, start, e.done, e.readyCh)
	if s := opts.String(); s != "" {
		logx.Info("WARP: set by hand %s", s)
	}
	if start > 0 {
		logx.Info("WARP: starting the engine socks=%s way=%s", addr, ways[start].Name)
	} else {
		logx.Info("WARP: starting the engine socks=%s", addr)
	}
	return addr, nil
}

// Stop ends the engine and waits for it to exit.
func (e *Engine) Stop() {
	e.mu.Lock()
	defer e.mu.Unlock()
	e.stopLocked()
}

func (e *Engine) stopLocked() {
	if e.cancel == nil {
		return
	}
	e.cancel()
	<-e.done
	e.cancel, e.addr, e.dir = nil, "", ""
	e.ready.Store(false)
	logx.Info("WARP: engine stopped")
}

// Address is the engine's SOCKS5 address while it runs; "" otherwise.
func (e *Engine) Address() string {
	e.mu.Lock()
	defer e.mu.Unlock()
	return e.addr
}

// Ready reports whether the engine has a working tunnel now.
func (e *Engine) Ready() bool { return e.ready.Load() }

// WaitReady waits until the engine has a working tunnel, or ctx ends.
func (e *Engine) WaitReady(ctx context.Context) error {
	e.mu.Lock()
	ch := e.readyCh
	e.mu.Unlock()
	if ch == nil {
		return errors.New("the WARP engine is not running")
	}
	select {
	case <-ch:
		return nil
	case <-ctx.Done():
		return ctx.Err()
	}
}

// supervise runs the engine, again after each exit, until ctx ends. When
// no gateway answers one way, or its tunnels are cut soon after they come
// up (a filter that lets the handshake through and then kills the
// connection), the next way is tried at once; when none works, the round
// starts again after a wait.
func (e *Engine) supervise(ctx context.Context, bin, dir, addr string, ways []evasion.Tunnel, way int, done, readyCh chan struct{}) {
	defer close(done)
	var once sync.Once
	markReady := func() { once.Do(func() { close(readyCh) }) }
	tried := 0 // ways tried in this round without a gateway
	for attempt := 0; ctx.Err() == nil; attempt++ {
		e.way.Store(int32(way))
		started := time.Now()
		lost := networkLost.Load()
		end, err := e.run(ctx, bin, dir, addr, ways[way], markReady)
		e.ready.Store(false)
		if ctx.Err() != nil {
			return
		}
		if end.ready && !end.cutShort {
			tried = 0
		}
		if (end.noGateway || end.cutShort) && (networkLost.Load() != lost || netstate.ReportedDown()) {
			// The network went away during the search: no gateway could
			// answer any way, and this one is tried again.
			wait := restartSteps[min(attempt, len(restartSteps)-1)]
			logx.Warn("WARP: no gateway answered while the network was away; trying way=%s again in %s", ways[way].Name, wait)
			select {
			case <-ctx.Done():
				return
			case <-time.After(wait):
			}
			continue
		}
		if end.noGateway || end.cutShort {
			tried++
			next := (way + 1) % len(ways)
			if tried < len(ways) {
				if end.cutShort {
					logx.Warn("WARP: the tunnels of way=%s are cut soon after they come up; trying way=%s", ways[way].Name, ways[next].Name)
				} else {
					logx.Warn("WARP: no gateway answers way=%s; trying way=%s", ways[way].Name, ways[next].Name)
				}
				way, attempt = next, -1
				continue
			}
			tried, way = 0, next
			wait := restartSteps[min(attempt, len(restartSteps)-1)]
			logx.Warn("WARP: no gateway answers any way; trying again in %s", wait)
			select {
			case <-ctx.Done():
				return
			case <-time.After(wait):
			}
			continue
		}
		if time.Since(started) > 5*time.Minute {
			attempt = 0 // it ran for a while: start over from the quick steps
		}
		wait := restartSteps[min(attempt, len(restartSteps)-1)]
		logx.Warn("WARP: the engine exited; starting it again in %s err=%s", wait, logx.Err(err))
		select {
		case <-ctx.Done():
			return
		case <-time.After(wait):
		}
	}
}

// engineTuning is how every run of the engine is set:
//   - the last gateway that worked is tried first, without a scan;
//   - a scan stops at the first gateway that answers ("turbo", 45 s at
//     most), not at a 120 s deadline to pick the fastest of several: after a
//     lost tunnel the connections wait for it, and a way that finds nothing
//     gives the next way its turn sooner (measured: 25 and 34 s to a tunnel
//     against 33 and 68 s).
//
// The keepalive keeps the engine's own timing (15 s, 20 s for the answer):
// a shorter one (10 s, 15 s) ended tunnels on Irancell every 20-30 s.
var engineTuning = []string{
	"AETHER_QUICK_RECONNECT=1",
	"AETHER_SCAN=turbo",
	// The tunnel's inner MTU: 1280, the least IPv6 allows, which fits
	// inside a path with smaller packets than usual (a mobile network, a
	// PPPoE line) where the engine's 1500 over HTTP/2 would be split.
	"AETHER_MASQUE_MTU=1280",
}

// runEnd is how one run of the engine ended.
type runEnd struct {
	// ready: it had a tunnel at some point.
	ready bool
	// noGateway: a whole scan found no gateway, and the run was ended to
	// try the next way.
	noGateway bool
	// cutShort: tunnels came up but were cut soon after, cutShortTunnels
	// times in a row, and the run was ended to try the next way.
	cutShort bool
}

const (
	// A tunnel that ends within shortTunnel of coming up, or before it is
	// validated, was cut short; cutShortTunnels in a row end the way: a
	// filter that knows the way's server name lets the handshake through
	// and kills the connection some 20 s later (Irancell, 2026-12-07, the
	// default name on IPv4), and the engine would find a new gateway and
	// lose it again forever.
	shortTunnel     = time.Minute
	cutShortTunnels = 3
)

// run runs the engine once, the way w, and returns when it exits, or once
// a scan found no gateway that answers (which ends it).
func (e *Engine) run(ctx context.Context, bin, dir, addr string, w evasion.Tunnel, markReady func()) (runEnd, error) {
	runCtx, cancel := context.WithCancel(ctx)
	defer cancel()
	// HTTP/2 over TCP unless set by hand: networks that block Mozilla's
	// servers tend to block QUIC too (on a home line in Iran, 2026-12-08,
	// no HTTP/3 tunnel carried traffic on any gateway, port, or noise). The
	// last gateway that worked is tried first.
	args := append([]string{"--masque", e.options().transportArg(), "--bind", addr}, w.Args...)
	wayEnv, sni, err := e.chooseSNI(runCtx, dir, w)
	e.sni.Store(&sni)
	if err != nil {
		// Every name is blocked: the way would find nothing.
		return runEnd{noGateway: true}, nil
	}
	e.checkGateways(runCtx, dir, w, sni)
	cmd := exec.CommandContext(runCtx, bin, args...)
	cmd.Dir = dir
	// The settings made by hand last: they win over the way's own.
	env := append(append(append([]string{}, engineTuning...), wayEnv...), e.options().env()...)
	cmd.Env = engineEnv(bin, env...)
	hideWindow(cmd)
	out, err := cmd.StdoutPipe()
	if err != nil {
		return runEnd{}, err
	}
	cmd.Stderr = cmd.Stdout
	if err := cmd.Start(); err != nil {
		return runEnd{}, fmt.Errorf("starting %s: %w", filepath.Base(bin), err)
	}
	// Its own process: a log that ends here shows where a phone that ends
	// apps with child processes ended this one.
	logx.Info("WARP: engine process started pid=%d way=%s", cmd.Process.Pid, w.Name)
	var end runEnd
	e.follow(out, func() {
		end.ready = true
		rememberSNI(dir, e.networkKey(), sni)
		markReady()
	}, func() {
		end.noGateway = true
		cancel()
	}, func() {
		end.cutShort = true
		cancel()
	})
	err = cmd.Wait()
	if end.noGateway || end.cutShort {
		err = nil
	}
	return end, err
}

// engineEnv is the environment the engine runs in, with extra.
func engineEnv(bin string, extra ...string) []string {
	env := append(os.Environ(), "NO_COLOR=1")
	if runtime.GOOS == "android" {
		// libaether.so needs libc++_shared.so from the same folder.
		env = append(env, "LD_LIBRARY_PATH="+filepath.Dir(bin))
	}
	return append(env, extra...)
}

// follow reads the engine's log until it ends: the lines that say what
// happened go to the core's log, the rest to the verbose one.
func (e *Engine) follow(r io.Reader, markReady, noGateway, cutShort func()) {
	scanner := bufio.NewScanner(r)
	scanner.Buffer(make([]byte, 64*1024), 1024*1024)
	var upAt time.Time // when the tunnel came up; zero while it is down
	short := 0         // tunnels cut short in a row
	for scanner.Scan() {
		line := strings.TrimSpace(stripANSI(scanner.Text()))
		if line == "" {
			continue
		}
		msg := engineMessage(line)
		e.noteLine(time.Now(), msg)
		// The core's log gets what matters: ready, the gateway, WARP's exit,
		// a lost tunnel, and errors. The rest (every address a search
		// tries) is on the app's WARP page and in the verbose log.
		switch {
		case strings.Contains(line, "socks5 server listening"):
			upAt = time.Now()
			e.ready.Store(true)
			markReady()
			if w := e.Way(); e.way.Load() > 0 {
				logx.Info("WARP: ready way=%s %s", w, msg)
			} else {
				logx.Info("WARP: ready %s", msg)
			}
			if f := onReady.Load(); f != nil && *f != nil {
				go (*f)()
			}
		case strings.Contains(msg, noGatewayLine):
			logx.Warn("WARP: %s", msg)
			noGateway()
		case strings.Contains(line, "tunnel ended"), strings.Contains(line, "reconnecting"):
			e.ready.Store(false)
			logx.Warn("WARP: %s", msg)
			if strings.Contains(line, "tunnel ended") {
				if upAt.IsZero() || time.Since(upAt) < shortTunnel {
					short++
				} else {
					short = 0
				}
				upAt = time.Time{}
				if short >= cutShortTunnels {
					cutShort()
				}
			}
		case strings.Contains(line, " ERROR "),
			strings.Contains(msg, "no usable"), strings.Contains(msg, "deadline reached"):
			logx.Warn("WARP: %s", msg)
		case strings.Contains(msg, "selected MASQUE gateway"), strings.Contains(msg, "masque exit:"),
			strings.Contains(msg, "still works; skipping scan"):
			logx.Info("WARP: %s", msg)
		default:
			logx.Debug("WARP: %s", msg)
		}
	}
}

// engineMessage drops the engine's own timestamp and module from a line:
// "[2026-11-30T17:05:05Z INFO  aether::socks] [+] socks5 ..." is "[+] socks5 ...".
func engineMessage(line string) string {
	if strings.HasPrefix(line, "[") {
		if i := strings.Index(line, "] "); i > 0 {
			return strings.TrimSpace(line[i+2:])
		}
	}
	return line
}

// stripANSI drops terminal colour codes.
func stripANSI(s string) string {
	if !strings.Contains(s, "\x1b[") {
		return s
	}
	var b strings.Builder
	for i := 0; i < len(s); i++ {
		if s[i] == 0x1b && i+1 < len(s) && s[i+1] == '[' {
			j := i + 2
			for j < len(s) && (s[j] < '@' || s[j] > '~') {
				j++
			}
			i = j
			continue
		}
		b.WriteByte(s[i])
	}
	return b.String()
}

// pickPort picks DefaultPort on loopback when it is free, another free
// port otherwise.
func pickPort() (string, error) {
	for _, addr := range []string{fmt.Sprintf("127.0.0.1:%d", DefaultPort), "127.0.0.1:0"} {
		ln, err := net.Listen("tcp", addr)
		if err != nil {
			continue
		}
		addr = ln.Addr().String()
		_ = ln.Close()
		return addr, nil
	}
	return "", errors.New("no free port on loopback for the WARP engine")
}
