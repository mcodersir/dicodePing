package warp

import (
	"context"
	"errors"
	"slices"
	"testing"
	"time"

	"dicodeping/fox/internal/evasion"
)

// A way that lists several names is one to choose for; one with a single
// name keeps it.
func TestWayNames(t *testing.T) {
	w := evasion.Tunnel{Name: "sni", Env: []string{"A=1", "AETHER_MASQUE_SNI=a.example, b.example ,"}}
	if got := wayNames(w); !slices.Equal(got, []string{"a.example", "b.example"}) {
		t.Fatalf("%q", got)
	}
	if got := wayNames(evasion.Tunnel{Env: []string{"AETHER_MASQUE_SNI=one.example"}}); got != nil {
		t.Fatalf("one name: %q", got)
	}
	if got := withSNI(w.Env, "b.example"); !slices.Equal(got, []string{"A=1", "AETHER_MASQUE_SNI=b.example"}) {
		t.Fatalf("%q", got)
	}
	if got := withSNI(w.Env, ""); !slices.Equal(got, []string{"A=1"}) {
		t.Fatalf("%q", got)
	}
}

// The operator's name first, then the manifest's, then the way's own; each
// once.
func TestSNIOrder(t *testing.T) {
	got := sniOrder("c.example", []string{"a.example", "C.example"}, []string{"b.example", "a.example"})
	if !slices.Equal(got, []string{"c.example", "a.example", "b.example"}) {
		t.Fatalf("%q", got)
	}
}

func fakeProbe(t *testing.T, answers map[string]time.Duration, blocked map[string]bool, reached bool) {
	old := probeSNI
	t.Cleanup(func() { probeSNI = old })
	probeSNI = func(ctx context.Context, _, name string) (bool, error) {
		select {
		case <-time.After(answers[name]):
		case <-ctx.Done():
			return reached, ctx.Err()
		}
		if blocked[name] {
			return reached, errors.New("reset")
		}
		return true, nil
	}
}

// The first name in order that answers, even when a later one answers
// sooner; a blocked first name gives way to the next.
func TestPickSNI(t *testing.T) {
	fakeProbe(t, map[string]time.Duration{"a": 300 * time.Millisecond, "b": 10 * time.Millisecond, "c": 0}, map[string]bool{"a": true}, true)
	if got, err := pickSNI(t.Context(), "gw", []string{"a", "b", "c"}); err != nil || got != "b" {
		t.Fatalf("%q %v", got, err)
	}
	fakeProbe(t, map[string]time.Duration{"a": 100 * time.Millisecond, "b": 0}, nil, true)
	if got, err := pickSNI(t.Context(), "gw", []string{"a", "b"}); err != nil || got != "a" {
		t.Fatalf("waits for the first: %q %v", got, err)
	}
	// A first name that never answers is not waited for to the end.
	fakeProbe(t, map[string]time.Duration{"a": time.Hour, "b": 0}, nil, true)
	start := time.Now()
	if got, err := pickSNI(t.Context(), "gw", []string{"a", "b"}); err != nil || got != "b" || time.Since(start) > sniPreferWait+time.Second {
		t.Fatalf("%q %v in %s", got, err, time.Since(start))
	}
}

// Every name blocked at a gateway that answers: the way is skipped. A
// gateway that does not answer at all tells nothing: the first name.
func TestPickSNIBlocked(t *testing.T) {
	fakeProbe(t, nil, map[string]bool{"a": true, "b": true}, true)
	if _, err := pickSNI(t.Context(), "gw", []string{"a", "b"}); !errors.Is(err, errNoSNI) {
		t.Fatalf("%v", err)
	}
	fakeProbe(t, nil, map[string]bool{"a": true, "b": true}, false)
	if got, err := pickSNI(t.Context(), "gw", []string{"a", "b"}); err != nil || got != "a" {
		t.Fatalf("%q %v", got, err)
	}
}

// The manifest's names are kept, read again only when old, and kept when
// they cannot be read; the name that worked is kept per operator.
func TestSNIListAndMemory(t *testing.T) {
	dir := t.TempDir()
	calls := 0
	fail := false
	SetSNIFetch(func(context.Context) ([]string, error) {
		calls++
		if fail {
			return nil, errors.New("blocked")
		}
		return []string{"m.example"}, nil
	})
	t.Cleanup(func() { sniFetch.Store(nil); sniFetchFailed.Store(0) })

	if got := listedSNI(t.Context(), dir); !slices.Equal(got, []string{"m.example"}) || calls != 1 {
		t.Fatalf("%q calls=%d", got, calls)
	}
	if got := listedSNI(t.Context(), dir); !slices.Equal(got, []string{"m.example"}) || calls != 1 {
		t.Fatalf("fresh: %q calls=%d", got, calls)
	}
	saved := readSNI(dir)
	saved.Fetched = time.Now().Add(-sniFresh - time.Minute)
	writeSNI(dir, saved)
	fail = true
	if got := listedSNI(t.Context(), dir); !slices.Equal(got, []string{"m.example"}) || calls != 2 {
		t.Fatalf("kept: %q calls=%d", got, calls)
	}
	if listedSNI(t.Context(), dir); calls != 2 {
		t.Fatalf("a failed read is not repeated at once: calls=%d", calls)
	}

	rememberSNI(dir, "AS1", "w.example")
	rememberSNI(dir, "", "x.example")
	if got := rememberedSNI(dir, "AS1"); got != "w.example" {
		t.Fatalf("%q", got)
	}
	if got := readSNI(dir).Names; !slices.Equal(got, []string{"m.example"}) {
		t.Fatalf("the list kept beside the memory: %q", got)
	}
}

// A name set by hand: no handshakes, and the way's list goes.
func TestChooseSNIByHand(t *testing.T) {
	var e Engine
	e.SetOptions(Options{SNI: "hand.example"})
	fakeProbe(t, nil, map[string]bool{"hand.example": true}, true)
	env, name, err := e.chooseSNI(t.Context(), t.TempDir(), evasion.Tunnel{Env: []string{"AETHER_MASQUE_SNI=a.example,b.example"}})
	if err != nil || name != "" || len(env) != 0 {
		t.Fatalf("%q %q %v", env, name, err)
	}
}

// The names suggested for one set by hand: the manifest's kept, then the
// way's own; none in a build whose ways list no names.
func TestSNINames(t *testing.T) {
	dir := t.TempDir()
	writeSNI(dir, sniSaved{Names: []string{"m.example"}})
	own := 0
	for _, w := range evasion.Tunnels() {
		own += len(wayNames(w))
	}
	got := SNINames(dir)
	if own == 0 {
		if got != nil {
			t.Fatalf("%q", got)
		}
		return
	}
	if len(got) < 2 || got[0] != "m.example" {
		t.Fatalf("%q", got)
	}
}
