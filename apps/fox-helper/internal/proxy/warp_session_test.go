package proxy

import (
	"errors"
	"testing"
)

// A tunnel WARP did not open is WARP's failure, not Mozilla's or the
// network's; with no WARP up, the session says so at once.
func TestWarpSessionFailures(t *testing.T) {
	warpDial.Store(nil)
	_, err := warpSession{}.OpenTunnel("example.com:443")
	var we *WarpError
	if !errors.As(err, &we) || !errors.Is(err, errWarpNotReady) {
		t.Fatalf("err %v", err)
	}
	if got := FailureCode(err); got != FailureWarp {
		t.Fatalf("code %q", got)
	}
}

// The connections one WARP outage fails share a reason, whatever their
// destination and local port, so the log collapses them.
func TestWarpErrorReason(t *testing.T) {
	a := &WarpError{errors.New("socks connect tcp 127.0.0.1:10830->149.154.167.91:443: read tcp 127.0.0.1:40082->127.0.0.1:10830: i/o timeout")}
	b := &WarpError{errors.New("socks connect tcp 127.0.0.1:10830->g.whatsapp.net:80: read tcp 127.0.0.1:40114->127.0.0.1:10830: i/o timeout")}
	if a.Reason() != b.Reason() {
		t.Fatalf("%q != %q", a.Reason(), b.Reason())
	}
	c := &WarpError{errors.New("socks connect tcp 127.0.0.1:10830->graph.facebook.com:443: unknown error general SOCKS server failure")}
	d := &WarpError{errors.New("socks connect tcp 127.0.0.1:10830->www.google.com:443: unknown error general SOCKS server failure")}
	if c.Reason() != d.Reason() || c.Reason() == a.Reason() {
		t.Fatalf("%q, %q", c.Reason(), d.Reason())
	}
}
