package evasion

import (
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"strconv"
	"sync"
	"testing"
	"time"
)

func reset(t *testing.T, value string) {
	t.Helper()
	relayKey = value
	key.Once = sync.Once{}
	key.raw = nil
}

func TestAuthorizeNeedsAKey(t *testing.T) {
	for _, bad := range []string{"", "   ", "nothex", "abcd"} {
		reset(t, bad)
		if got := (builtin{}).Authorize("GET", "https://example.test/x"); got != nil {
			t.Fatalf("key %q authorized anyway: %v", bad, got)
		}
	}
}

func TestAuthorizeBindsMethodAndTarget(t *testing.T) {
	raw := make([]byte, 32)
	for i := range raw {
		raw[i] = byte(i)
	}
	text := hex.EncodeToString(raw)
	reset(t, text)

	target := "https://vpn.mozilla.org/api/v1/fpn/token"
	// Every relay backend keys the HMAC with the hex text, not the decoded
	// bytes; this asserts the client agrees with them.
	got := (builtin{}).Authorize("post", target)
	if got == nil {
		t.Fatal("a valid key must authorize")
	}
	stamp := got.Get("ts")
	if n, err := strconv.ParseInt(stamp, 10, 64); err != nil || time.Since(time.Unix(n, 0)) > time.Minute {
		t.Fatalf("timestamp %q is not current", stamp)
	}
	mac := hmac.New(sha256.New, []byte(text))
	// The method must be upper-cased, as the relays compute it.
	mac.Write([]byte(stamp + "\nPOST\n" + target))
	if want := hex.EncodeToString(mac.Sum(nil)); got.Get("t") != want {
		t.Fatalf("token %s, want %s", got.Get("t"), want)
	}
	// A different target must not produce the same proof.
	other := (builtin{}).Authorize("POST", target+"?x=1")
	if other.Get("ts") == stamp && other.Get("t") == got.Get("t") {
		t.Fatal("the proof does not depend on the target")
	}
}
