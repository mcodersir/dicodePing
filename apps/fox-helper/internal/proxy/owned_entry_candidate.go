package proxy

import (
	"context"
	"errors"
	"net"
	"net/netip"
	"slices"
	"strconv"

	"dicodeping/fox/internal/resolver"
)

var errUnverifiedFoxTarget = errors.New("no verified endpoint for the selected Fox exit")

type ownedFoxTarget struct {
	authority string
	address   netip.AddrPort
}

// prepareOwnedFoxTarget is only for an opted-in entry and takes candidates from
// the authenticated Mozilla server list used for the ordinary Fox attempt.
// It cannot invent a port or fall back to another country, a raw profile, or
// the system resolver. TLS still authenticates the exact same hostname later.
func prepareOwnedFoxTarget(ctx context.Context, selected Candidate, authenticated []Candidate) (ownedFoxTarget, error) {
	return resolveOwnedFoxTarget(ctx, selected, authenticated, func(ctx context.Context, hostname string) ([]netip.Addr, error) {
		// Isolate from the stock resolver's permitted system fallback. Both
		// endpoints are the same fixed CA-authenticated DoH IPs stock Fox uses.
		r, err := resolver.NewFoxOwnedDoH()
		if err != nil {
			return nil, err
		}
		result, err := r.Lookup(ctx, hostname)
		return result.Addrs, err
	})
}

func resolveOwnedFoxTarget(ctx context.Context, selected Candidate, authenticated []Candidate,
	lookup func(context.Context, string) ([]netip.Addr, error)) (ownedFoxTarget, error) {
	if lookup == nil || !ownedPipeAuthority(selected.Addr) || selected.CountryCode == "" ||
		!slices.ContainsFunc(authenticated, func(v Candidate) bool {
			return v.Addr == selected.Addr && v.CountryCode == selected.CountryCode
		}) {
		return ownedFoxTarget{}, errUnverifiedFoxTarget
	}
	host, portText, err := net.SplitHostPort(selected.Addr)
	if err != nil {
		return ownedFoxTarget{}, errUnverifiedFoxTarget
	}
	if err = ctx.Err(); err != nil {
		return ownedFoxTarget{}, err
	}
	port, _ := strconv.ParseUint(portText, 10, 16)
	addresses, err := lookup(ctx, host)
	if canceled := ctx.Err(); canceled != nil {
		return ownedFoxTarget{}, canceled
	}
	if err != nil {
		return ownedFoxTarget{}, errUnverifiedFoxTarget
	}
	for _, ip := range addresses {
		if approvedOwnedFoxIP(ip) {
			return ownedFoxTarget{authority: selected.Addr, address: netip.AddrPortFrom(ip, uint16(port))}, nil
		}
	}
	return ownedFoxTarget{}, errUnverifiedFoxTarget
}

var carrierSpecial = []netip.Prefix{
	netip.MustParsePrefix("0.0.0.0/8"), netip.MustParsePrefix("100.64.0.0/10"),
	netip.MustParsePrefix("192.0.0.0/24"), netip.MustParsePrefix("192.0.2.0/24"),
	netip.MustParsePrefix("198.18.0.0/15"), netip.MustParsePrefix("198.51.100.0/24"),
	netip.MustParsePrefix("203.0.113.0/24"), netip.MustParsePrefix("240.0.0.0/4"),
	netip.MustParsePrefix("2001::/23"), netip.MustParsePrefix("2001:db8::/32"),
	netip.MustParsePrefix("2002::/16"), netip.MustParsePrefix("3fff::/20"),
}
var globalV6Owned = netip.MustParsePrefix("2000::/3")

func approvedOwnedFoxIP(ip netip.Addr) bool {
	if !ip.IsValid() || ip.Zone() != "" || ip.Is4In6() || !ip.IsGlobalUnicast() || ip.IsPrivate() || resolver.IsBlockPage(ip) ||
		(ip.Is6() && !globalV6Owned.Contains(ip)) {
		return false
	}
	return !slices.ContainsFunc(carrierSpecial, func(p netip.Prefix) bool { return p.Contains(ip) })
}
