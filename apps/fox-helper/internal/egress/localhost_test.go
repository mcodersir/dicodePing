package egress

import (
	"context"
	"testing"
)

// localhost and the names under it are this computer, answered without a
// DNS server, so they resolve whatever the network's servers say.
func TestLocalhost(t *testing.T) {
	for host, want := range map[string]bool{
		"localhost": true, "LocalHost.": true, "app.localhost": true,
		"localhost.example": false, "notlocalhost": false, "": false,
	} {
		if got := isLocalhost(host); got != want {
			t.Errorf("%q: %t", host, got)
		}
	}
	addrs, err := LookupNetIP(context.Background(), "localhost")
	if err != nil || len(addrs) != 2 || !addrs[0].Is4() || !addrs[0].IsLoopback() || !addrs[1].IsLoopback() {
		t.Fatalf("%v %v", addrs, err)
	}
}
