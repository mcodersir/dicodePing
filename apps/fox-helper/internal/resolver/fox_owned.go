package resolver

import (
	"errors"
	"net/http"
)

// NewFoxOwnedDoH resolves opted-in Fox candidates with dedicated HTTPS-only
// endpoints. System fallback and HTTP redirects are intentionally disabled.
// Stock resolver behavior is unaffected.
func NewFoxOwnedDoH() (*Resolver, error) {
	r, err := New([]string{"https://9.9.9.9/dns-query", "https://149.112.112.112/dns-query"}, false)
	if err != nil {
		return nil, err
	}
	if len(r.servers) != 2 {
		return nil, errors.New("Fox entry requires both reviewed DNS resolvers")
	}
	for _, endpoint := range r.servers {
		doh, ok := endpoint.(*dohServer)
		if !ok || doh.client == nil {
			return nil, errors.New("Fox entry requires trusted HTTPS DNS")
		}
		client := *doh.client
		client.CheckRedirect = func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }
		doh.client = &client
	}
	return r, nil
}
