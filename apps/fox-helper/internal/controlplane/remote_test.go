package controlplane

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"io"
	"net"
	"net/http"
	"strings"
	"testing"
)

type remoteRoundTrip func(*http.Request) (*http.Response, error)

func (f remoteRoundTrip) RoundTrip(r *http.Request) (*http.Response, error) { return f(r) }
func remoteFixture(t *testing.T, f remoteRoundTrip) {
	t.Helper()
	previous := activeRemote.Load()
	previousDirectOnly := localDirectOnly.Load()
	SetDirectOnly(false)
	transport := client.Transport
	c, e := parseRemote(defaultConfig)
	if e != nil {
		t.Fatal(e)
	}
	activeRemote.Store(c)
	client.Transport = f
	t.Cleanup(func() { activeRemote.Store(previous); client.Transport = transport; SetDirectOnly(previousDirectOnly) })
}
func TestRemoteRetriesBlockedControlPlaneWithReplayableBody(t *testing.T) {
	calls := 0
	remoteFixture(t, func(r *http.Request) (*http.Response, error) {
		calls++
		body, _ := io.ReadAll(r.Body)
		if string(body) != "grant=private" {
			t.Fatal("body lost")
		}
		status := 406
		if calls == 2 {
			status = 200
			if r.URL.Query().Get("url") != "https://api.accounts.firefox.com/v1/oauth/token" {
				t.Fatal("wrong relay target")
			}
			if r.Header.Get("Authorization") != "secret" {
				t.Fatal("authorization lost")
			}
		}
		return &http.Response{StatusCode: status, Body: io.NopCloser(strings.NewReader("{}")), Header: make(http.Header), Request: r}, nil
	})
	req, _ := http.NewRequest("POST", "https://api.accounts.firefox.com/v1/oauth/token", strings.NewReader("grant=private"))
	req.Header.Set("Authorization", "secret")
	resp, e := remoteDo(req)
	if e != nil {
		t.Fatal(e)
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 || calls != 2 {
		t.Fatalf("status=%d calls=%d", resp.StatusCode, calls)
	}
}
func TestRemoteDoesNotReplayAcceptedOrAuthenticationFailure(t *testing.T) {
	for _, status := range []int{200, 401, 403, 429, 500} {
		t.Run(http.StatusText(status), func(t *testing.T) {
			calls := 0
			remoteFixture(t, func(r *http.Request) (*http.Response, error) {
				calls++
				return &http.Response{StatusCode: status, Body: io.NopCloser(strings.NewReader("")), Header: make(http.Header), Request: r}, nil
			})
			req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
			resp, e := remoteDo(req)
			if e != nil {
				t.Fatal(e)
			}
			resp.Body.Close()
			if calls != 1 {
				t.Fatal("accepted request replayed")
			}
		})
	}
}
func TestRemoteCancellationNeverStartsRelay(t *testing.T) {
	calls := 0
	remoteFixture(t, func(r *http.Request) (*http.Response, error) { calls++; return nil, context.Canceled })
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	req, _ := http.NewRequestWithContext(ctx, "GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
	_, e := remoteDo(req)
	if e != context.Canceled || calls != 0 {
		t.Fatal("canceled request retried")
	}
}
func TestRemoteRejectsUnexpectedRelayAndMalformedCache(t *testing.T) {
	for _, data := range []string{`{}`, `{"version":10,"relayers":{"bad":"http://relayer.foxyvpn.workers.dev"}}`, `{"version":10,"relayers":{"bad":"https://attacker.example"}}`} {
		if _, e := parseRemote([]byte(data)); e == nil {
			t.Fatal("invalid config accepted")
		}
	}
}

func TestRemoteDirectOnlySkipsRelays(t *testing.T) {
	calls := 0
	remoteFixture(t, func(r *http.Request) (*http.Response, error) {
		calls++
		if r.URL.Host != "vpn.mozilla.org" {
			t.Fatal("default route is not direct")
		}
		return &http.Response{StatusCode: 406, Body: io.NopCloser(strings.NewReader("")), Header: make(http.Header), Request: r}, nil
	})
	SetDirectOnly(true)
	req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
	resp, err := remoteDo(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if calls != 1 || resp.StatusCode != 406 {
		t.Fatalf("default direct request changed: calls=%d, status=%d", calls, resp.StatusCode)
	}
}

func TestRemoteEndpointIsRestrictedToItsMozillaOrigin(t *testing.T) {
	c, err := parseRemote(defaultConfig)
	if err != nil {
		t.Fatal(err)
	}
	req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token?version=1", nil)
	for _, target := range []string{
		"https://vpn.mozilla.org/api/v1/fpn/token2",
		"https://api.accounts.firefox.com/token2",
		"https://example.org/token2",
		"http://vpn.mozilla.org/token2",
	} {
		c.Endpoints.Guardian["token"] = target
		got := applyRemoteEndpoint(req, c)
		if strings.HasPrefix(target, "https://vpn.mozilla.org/") {
			if got.URL.Path != "/api/v1/fpn/token2" || got.URL.Query().Get("version") != "1" {
				t.Fatal("same-origin endpoint update or request query was lost")
			}
		} else if got != req {
			t.Fatal("the built-in Mozilla endpoint should be retained")
		}
	}
}

func TestControlRedirectKeepsMozillaOrigin(t *testing.T) {
	req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
	allowed, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v2/fpn/token", nil)
	other, _ := http.NewRequest("GET", "https://example.org/token", nil)
	if err := checkControlRedirect(allowed, []*http.Request{req}); err != nil {
		t.Fatal("same-origin redirect rejected")
	}
	if err := checkControlRedirect(other, []*http.Request{req}); err != http.ErrUseLastResponse {
		t.Fatal("external redirect should not be followed")
	}
}

func TestRemoteNetworkFailureUsesPinnedRelay(t *testing.T) {
	calls := 0
	remoteFixture(t, func(r *http.Request) (*http.Response, error) {
		calls++
		if calls == 1 {
			if r.URL.Host != "vpn.mozilla.org" {
				t.Fatal("Mozilla should be tried first")
			}
			return nil, &net.DNSError{Err: "timed out", IsTimeout: true}
		}
		if r.URL.Host != "relayer.foxyvpn.workers.dev" {
			t.Fatal("fallback should use the pinned provider")
		}
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader("{}")), Header: make(http.Header), Request: r}, nil
	})
	req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
	resp, err := remoteDo(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if calls != 2 || resp.StatusCode != 200 {
		t.Fatalf("fallback calls=%d status=%d", calls, resp.StatusCode)
	}
}

func TestRemoteCertificateFailureNeverUsesRelay(t *testing.T) {
	calls := 0
	remoteFixture(t, func(r *http.Request) (*http.Response, error) {
		calls++
		return nil, &tls.CertificateVerificationError{Err: x509.UnknownAuthorityError{}}
	})
	req, _ := http.NewRequest("GET", "https://vpn.mozilla.org/api/v1/fpn/token", nil)
	_, err := remoteDo(req)
	if !certificateFailure(err) || calls != 1 {
		t.Fatal("certificate failure must not be relayed")
	}
}
