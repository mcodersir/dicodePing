package evasion

import "net/netip"

// Other addresses of Mozilla's MASQUE servers.
//
// Mozilla's servers share Fastly's addresses 23.235.42.0/24 (November
// 2026), and any of them answers for any server's name on port 2499 with
// the server's certificate, but the address decides where the traffic
// leaves. All 254 were mapped on 2026-11-26, a real connection through each
// from Iran, and the Fastly site each reaches (x-served-by) from Iran and
// from a server in Germany:
//
//   - each address from .1 to .41 but .3 and .11 leads to one city, the same
//     from both places (.8 Munich, .9 Paris, .10 London, .41 Hong Kong, ...).
//     Only two cities have more than one: Newark (.1, .4) and Vancouver
//     (.2, .5, .13). Chicago (.6), Los Angeles (.7) and Hong Kong (.41) are
//     on no server of Mozilla's list;
//   - .3, .11 (the recommended server's own) and .42 to .254 lead to the
//     Fastly site nearest the user: from Iran Rotterdam or Brussels, from
//     Germany Munich. That is what the recommended location does, so any of
//     them may stand in for it, wherever the user is.
//
// Measured on a good line in Iran: the pool about 340 ms for a whole
// connection test, Newark 590-970 ms, Los Angeles 790, Chicago 1340, Hong
// Kong 860, Vancouver 980-1600. The full map is kept outside the
// repository.

// spares are tried for the recommended location before a search on the
// device found its own: three of the pool, each tested to leave where the
// recommended location does.
var spares = []string{"23.235.42.141", "23.235.42.200", "23.235.42.50"}

// lastResort are tried for the recommended location after its spares: the
// United States (Newark, Los Angeles), farther than the pool but outside
// it, so they may still answer on a network that blocks the pool. Where the
// user connects matters less than connecting (the user's call, 2026-11-26).
var lastResort = []string{"23.235.42.1", "23.235.42.7"}

// others are the other addresses of the cities that have more than one, by
// their server's name.
var others = map[string][]string{
	"us.m1.fastly-masque.net": {"23.235.42.4"},
	"ca.m1.fastly-masque.net": {"23.235.42.5", "23.235.42.13"},
}

// The search for the recommended location's spares: the pool from .42 up
// (.3 and .11 are left to the server itself), a random sample of
// searchSample, keeping the first searchWant that answer.
var (
	poolFirst = netip.MustParseAddr("23.235.42.42")
	poolLast  = netip.MustParseAddr("23.235.42.254")
)

const (
	searchSample = 32
	searchWant   = 8
)

func parse(list []string) []netip.Addr {
	out := make([]netip.Addr, 0, len(list))
	for _, s := range list {
		out = append(out, netip.MustParseAddr(s))
	}
	return out
}

// Spares are the recommended location's addresses to try before a search
// found any.
func (builtin) Spares() []netip.Addr { return parse(spares) }

// LastResort are the recommended location's addresses to try after its
// spares.
func (builtin) LastResort() []netip.Addr { return parse(lastResort) }

// SpareCandidates are what a search for the recommended location's spares
// picks from, how many it tries at most, and how many it keeps.
func (builtin) SpareCandidates() ([]netip.Addr, int, int) {
	var out []netip.Addr
	for a := poolFirst; a.IsValid() && a.Compare(poolLast) <= 0; a = a.Next() {
		out = append(out, a)
	}
	return out, searchSample, searchWant
}

// OtherAddresses are a server's other addresses, by its name.
func (builtin) OtherAddresses(host string) []netip.Addr {
	return parse(others[host])
}
