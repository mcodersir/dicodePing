package proxy

import (
	"testing"
	"time"
)

func TestUnobservedTrafficMeterDoesNotSample(t *testing.T) {
	m := newTrafficMeter()
	defer m.close()
	m.up.Add(123)
	time.Sleep(1100 * time.Millisecond)
	m.mu.Lock()
	filled := m.filled
	m.mu.Unlock()
	if filled != 0 {
		t.Fatalf("unobserved traffic meter sampled %d times", filled)
	}
	if got := m.traffic().Up; got != 123 {
		t.Fatalf("byte accounting changed: %d", got)
	}
	m.startSampling()
	deadline := time.Now().Add(2 * time.Second)
	for time.Now().Before(deadline) {
		m.mu.Lock()
		filled = m.filled
		m.mu.Unlock()
		if filled > 0 {
			return
		}
		time.Sleep(20 * time.Millisecond)
	}
	t.Fatal("observed meter did not begin sampling")
}
