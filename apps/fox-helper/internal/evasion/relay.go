package evasion

import (
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"net/url"
	"strconv"
	"strings"
	"sync"
	"time"
)

// relayKey is stamped in by the official build and is written in no
// repository:
//
//	-ldflags "-X dicodeping/fox/internal/evasion.relayKey=<hex>"
//
// 64 hex characters, as the key file holds them. A build without it
// authorizes nothing, so it simply does not use shared endpoints.
var relayKey string

// GuardianAlternateAddress is resolved at dial time.
func (builtin) GuardianAlternateAddress() string { return "mozilla.map.fastly.net:443" }

var key struct {
	sync.Once
	raw []byte
}

// decoded is the key material, or nil when this build has none or carries a
// malformed one. Preparing it once keeps the per-request cost to a single
// hash.
//
// The key is used as the hex *text*, not the bytes it decodes to, because
// that is what every relay backend does: a Worker feeds the binding through
// TextEncoder, PHP passes the string straight to hash_hmac. Decoding it here
// instead produced a token none of them accepted. The format is still
// checked, so a truncated or mistyped key is refused rather than silently
// used.
func decoded() []byte {
	key.Do(func() {
		text := strings.TrimSpace(relayKey)
		if raw, err := hex.DecodeString(text); err != nil || len(raw) != sha256.Size {
			return
		}
		key.raw = []byte(text)
	})
	return key.raw
}

// Authorize proves to a shared endpoint that this build may use it, for one
// request and one moment only. The proof covers the method and the exact
// target, so a copy of it is useless for anything else, and it stops being
// accepted within minutes.
func (builtin) Authorize(method, target string) url.Values {
	raw := decoded()
	if raw == nil {
		return nil
	}
	stamp := strconv.FormatInt(time.Now().Unix(), 10)
	mac := hmac.New(sha256.New, raw)
	mac.Write([]byte(stamp + "\n" + strings.ToUpper(method) + "\n" + target))
	return url.Values{
		"ts": {stamp},
		"t":  {hex.EncodeToString(mac.Sum(nil))},
	}
}
