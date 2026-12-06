package proxy

import (
	"context"
	"errors"
	"net/netip"
	"testing"
)

func TestOwnedFoxCandidateKeepsOnlyAuthenticatedSelectedExit(t *testing.T) {
	selected := Candidate{Addr: "regional.example.com:2499", CountryCode: "US"}
	alt := Candidate{Addr: "other.example.com:443", CountryCode: "DE"}
	lookups := 0
	result, err := resolveOwnedFoxTarget(t.Context(), selected, []Candidate{alt, selected},
		func(_ context.Context, host string) ([]netip.Addr, error) {
			lookups++
			if host != "regional.example.com" {
				t.Fatal("wrong hostname")
			}
			return []netip.Addr{netip.MustParseAddr("100.64.0.1"), netip.MustParseAddr("127.0.0.1"),
				netip.MustParseAddr("192.0.2.1"), netip.MustParseAddr("1.1.1.1")}, nil
		})
	if err != nil || result.authority != selected.Addr || result.address.String() != "1.1.1.1:2499" || lookups != 1 {
		t.Fatalf("selected endpoint lost: %v %v", result, err)
	}
	for _, bad := range []Candidate{
		{Addr: selected.Addr, CountryCode: "DE"},
		{Addr: "regional.example.com:443", CountryCode: selected.CountryCode},
		alt,
	} {
		_, err := resolveOwnedFoxTarget(t.Context(), bad, []Candidate{selected},
			func(context.Context, string) ([]netip.Addr, error) {
				t.Fatal("unapproved endpoint resolved")
				return nil, nil
			})
		if !errors.Is(err, errUnverifiedFoxTarget) {
			t.Fatalf("unapproved endpoint: %v", err)
		}
	}
}

func TestOwnedFoxCandidateRefusesNonPublicIdentities(t *testing.T) {
	for _, raw := range []string{"::", "127.0.0.1", "10.0.0.1", "100.127.1.1", "169.254.1.1",
		"198.18.0.1", "224.0.0.1", "192.0.2.1", "240.0.0.1", "fe80::a%test", "2001:db8::1",
		"fc00::1", "::ffff:1.1.1.1", "3fff::1", "2002::1"} {
		if approvedOwnedFoxIP(netip.MustParseAddr(raw)) {
			t.Errorf("accepted %q", raw)
		}
	}
	for _, raw := range []string{"1.1.1.1", "2606:4700:4700::1111"} {
		if !approvedOwnedFoxIP(netip.MustParseAddr(raw)) {
			t.Errorf("rejected public %q", raw)
		}
	}
}
