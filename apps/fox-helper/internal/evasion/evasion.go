// Package evasion holds the client's connection profile: the knobs the
// transport layer consults when a network refuses ordinary traffic. The
// built-in profile (this package's other files) has all of them and is
// what this repository builds and ships. A build may still register a
// profile of its own at startup (Register), kept out of this repository:
// what it has replaces the built-in profile's, and the built-in profile
// answers for the rest, which keeps profile choices out of the transport
// code and out of user settings.
package evasion

import (
	"context"
	"net/netip"
	"net/url"
)

// Profile is a connection profile. Only its name is required; each of the
// other methods the accessors below look for (Authorize, Spares, Tunnels,
// NetworkStart, Prepare, ...) is used when the profile has it, and taken
// from the built-in profile when it does not. The methods take and return
// plain types, so a profile from another module needs no import of this
// one.
type Profile interface {
	// Name identifies the active profile. The daemon logs it at startup so
	// a build plainly reports which profile it is running.
	Name() string
}

// builtin is the profile compiled from this repository.
type builtin struct{}

func (builtin) Name() string { return "base" }

var active Profile = builtin{}

// from is the active profile when it has the methods of T, else the
// built-in profile, which has all of them.
func from[T any]() T {
	if p, ok := active.(T); ok {
		return p
	}
	return any(builtin{}).(T)
}

// Register installs a profile in place of the built-in one, or restores the
// built-in one when given nil. It is called from an init during startup,
// before any connection is made.
func Register(p Profile) {
	if p == nil {
		active = builtin{}
		return
	}
	active = p
}

// Active returns the profile in force.
func Active() Profile { return active }

// Name is the active profile's identifier.
func Name() string { return active.Name() }

// Authorize asks the active profile to authorize one request for a shared
// endpoint. A nil result means this build does not use them: it has no
// key (relayKey).
func Authorize(method, target string) url.Values {
	return from[interface {
		Authorize(method, target string) url.Values
	}]().Authorize(method, target)
}

// GuardianAlternateAddress returns an optional TCP address for Guardian.
func GuardianAlternateAddress() string {
	return from[interface{ GuardianAlternateAddress() string }]().GuardianAlternateAddress()
}

// Addresses are other addresses at which the servers this build connects to
// may answer, tried when a server's own address does not (addresses.go).
type Addresses struct {
	// Spares are tried for the recommended location before a search found
	// spares of its own.
	Spares []netip.Addr
	// Candidates are what a search for the recommended location's spares
	// picks from: Sample of them at most, keeping the first Want that
	// answer. None means no search.
	Candidates   []netip.Addr
	Sample, Want int
	// LastResort are tried for the recommended location after its spares.
	LastResort []netip.Addr
	// Others are a server's other addresses, by its name.
	Others func(host string) []netip.Addr
}

// ServerAddresses returns what the active profile knows of the servers'
// other addresses.
func ServerAddresses() Addresses {
	var a Addresses
	a.Spares = from[interface{ Spares() []netip.Addr }]().Spares()
	a.Candidates, a.Sample, a.Want = from[interface {
		SpareCandidates() ([]netip.Addr, int, int)
	}]().SpareCandidates()
	a.LastResort = from[interface{ LastResort() []netip.Addr }]().LastResort()
	a.Others = from[interface {
		OtherAddresses(host string) []netip.Addr
	}]().OtherAddresses
	return a
}

// Tunnel is how the WARP engine reaches its gateways: a name, and the
// arguments and environment it runs with beside its own.
type Tunnel struct {
	Name string
	Args []string
	Env  []string
}

// Tunnels are the ways the WARP engine reaches its gateways, in the order
// they are tried when none answers; the engine's own way alone when the
// profile lists none.
func Tunnels() []Tunnel {
	var out []Tunnel
	for _, t := range from[interface {
		Tunnels() []struct {
			Name      string
			Args, Env []string
		}
	}]().Tunnels() {
		out = append(out, Tunnel{Name: t.Name, Args: t.Args, Env: t.Env})
	}
	if len(out) == 0 {
		return []Tunnel{{Name: "plain"}}
	}
	return out
}

// Fetch gets a URL directly, outside any tunnel; for Networks.Operator.
type Fetch func(ctx context.Context, url string) ([]byte, error)

// Networks is what the active profile keeps of the networks the WARP
// engine ran on, in the engine's folder dir, by a key that names the
// network (warp.go).
type Networks interface {
	// Operator is the network's operator: the key it is kept by, a name
	// for people, and its country; empty when it cannot tell.
	Operator(ctx context.Context, fetch Fetch) (key, name, country string)
	// Strikes is how many connections in a row lately did not get through
	// to Mozilla directly on the network, but did through the engine; 0 for
	// none, or long ago.
	Strikes(dir, key string) int
	// Note records how a direct connection went: one that got through
	// forgets the strikes, one that did not adds one.
	Note(dir, key string, direct bool)
	// Start readies the engine's folder for the network before it starts,
	// and returns the tunnel (Tunnel.Name) to start with; "" for the first.
	Start(dir, key string) string
	// Ready keeps what the engine works with now, which tunnel included.
	Ready(dir, key, tunnel string)
	// Gateways are the gateways that worked on the network, the latest
	// first, for a check before the engine starts.
	Gateways(dir, key string) []string
	// Checked puts the gateways that answered the check (answered, the
	// best first) in front of the engine, and counts one against those
	// that did not (silent).
	Checked(dir, key string, answered, silent []string)
}

// networkProfile is Networks as a profile carries it, with plain types.
type networkProfile interface {
	NetworkOperator(ctx context.Context, fetch func(ctx context.Context, url string) ([]byte, error)) (string, string, string)
	NetworkStrikes(dir, key string) int
	NetworkNote(dir, key string, direct bool)
	NetworkStart(dir, key string) string
	NetworkReady(dir, key, tunnel string)
	NetworkGateways(dir, key string) []string
	NetworkChecked(dir, key string, answered, silent []string)
}

type profileNetworks struct{ p networkProfile }

func (n profileNetworks) Operator(ctx context.Context, fetch Fetch) (string, string, string) {
	return n.p.NetworkOperator(ctx, fetch)
}
func (n profileNetworks) Strikes(dir, key string) int       { return n.p.NetworkStrikes(dir, key) }
func (n profileNetworks) Note(dir, key string, direct bool) { n.p.NetworkNote(dir, key, direct) }
func (n profileNetworks) Start(dir, key string) string      { return n.p.NetworkStart(dir, key) }
func (n profileNetworks) Ready(dir, key, tunnel string)     { n.p.NetworkReady(dir, key, tunnel) }
func (n profileNetworks) Gateways(dir, key string) []string { return n.p.NetworkGateways(dir, key) }
func (n profileNetworks) Checked(dir, key string, answered, silent []string) {
	n.p.NetworkChecked(dir, key, answered, silent)
}

// NetworkMemory returns what the active profile keeps of the networks.
func NetworkMemory() Networks { return profileNetworks{from[networkProfile]()} }

// Prepare readies the WARP engine ahead of time, while the connections go
// another way, through the active profile: register is the engine's
// registration, through the proxy URL upstream when one is given, and
// upstream the proxy the program offers now ("" when none). It returns how
// it went and an error.
func Prepare(ctx context.Context, register func(ctx context.Context, upstream string) error, upstream string) (string, error) {
	return from[interface {
		Prepare(ctx context.Context, register func(ctx context.Context, upstream string) error, upstream string) (string, error)
	}]().Prepare(ctx, register, upstream)
}
