package resolver

import (
	"errors"
	"net/http"
	"testing"
)

func TestFoxOwnedDoHForbidsRedirectAndSystemFallback(t *testing.T) {
	r, err := NewFoxOwnedDoH()
	if err != nil {
		t.Fatal(err)
	}
	if r.System() || r.fallback || len(r.servers) != 2 {
		t.Fatal("strict DNS policy missing")
	}
	for _, raw := range r.servers {
		s, ok := raw.(*dohServer)
		if !ok || !errors.Is(s.client.CheckRedirect(nil, nil), http.ErrUseLastResponse) {
			t.Fatal("DoH redirect unexpectedly allowed")
		}
	}
}
