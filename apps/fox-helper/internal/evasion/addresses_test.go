package evasion

import (
	"net/netip"
	"testing"
)

// The pool, the spares, the last resort and the cities' other addresses do
// not overlap, and every spare is in the pool: a spare outside it could move
// the user's exit.
func TestAddresses(t *testing.T) {
	p := builtin{}
	pool, sample, want := p.SpareCandidates()
	if len(pool) != 213 || sample != 32 || want != 8 {
		t.Fatalf("pool %d, sample %d, want %d", len(pool), sample, want)
	}
	inPool := map[netip.Addr]bool{}
	for _, a := range pool {
		inPool[a] = true
	}
	for _, a := range p.Spares() {
		if !inPool[a] {
			t.Fatalf("spare %s outside the pool", a)
		}
	}
	for _, a := range p.LastResort() {
		if inPool[a] {
			t.Fatalf("last resort %s inside the pool", a)
		}
	}
	for _, host := range []string{"us.m1.fastly-masque.net", "ca.m1.fastly-masque.net"} {
		got := p.OtherAddresses(host)
		if len(got) == 0 {
			t.Fatalf("%s has none", host)
		}
		for _, a := range got {
			if inPool[a] {
				t.Fatalf("%s's %s inside the pool", host, a)
			}
		}
	}
	if got := p.OtherAddresses("muc139.m1.fastly-masque.net"); len(got) != 0 {
		t.Fatalf("a single-address city has others: %v", got)
	}
}
