package proxy

import (
	"context"
	"errors"
	"io"
	"net"
	"net/url"
	"syscall"
	"time"
)

// OwnedEntryTarget is derived from the exact selected authenticated Mozilla
// record. Address is ready for the platform owner to bind without DNS.
type OwnedEntryTarget struct {
	Authority string
	Address   string
}

// OwnedAppChannel is a once-only, platform-verified provider generation.
// It is created only after the parent and child checked socket ownership.
type OwnedAppChannel struct {
	pipe *ownedEntryPipe
}

func (s *OwnedAppChannel) Close() error {
	if s != nil && s.pipe != nil {
		s.pipe.close()
	}
	return nil
}

// AutomaticFoxConnection serves only its verified route for the session.
// A WARP carrier is not a second egress and never answers readiness itself.
type AutomaticFoxConnection struct {
	Route  string
	opener tunnelOpener
	routed *RoutedOpener
	closer io.Closer
	direct *Controller
}

func (a *AutomaticFoxConnection) Close() error {
	if a.routed != nil {
		a.routed.Close()
	}
	return a.closer.Close()
}
func (a *AutomaticFoxConnection) DirectController() *Controller { return a.direct }
func (a *AutomaticFoxConnection) OwnedEntryAlive() bool {
	if owned, ok := a.opener.(*ownedVerifiedFoxEntry); ok {
		return owned.IsAlive()
	}
	return true
}

func (a *AutomaticFoxConnection) Server() *SOCKSServer {
	upstream := a.opener
	if a.routed != nil {
		upstream = a.routed
	}
	server := NewSOCKSServer(upstream, 15*time.Second, 5*time.Minute, 512)
	if a.direct != nil {
		server.Transport = a.direct.Transport
	}
	return server
}

// ConnectAutomaticFox is the explicit opted-in path. An ordinary stock Fox
// caller should still use the unchanged existing controller selection loop.
func ConnectAutomaticFox(life, setup context.Context, cfg ControllerConfig, selected Candidate, authenticated []Candidate,
	verifyDirect func(context.Context, *Controller) bool,
	owner func(context.Context, context.Context, OwnedEntryTarget) (*OwnedAppChannel, error),
) (*AutomaticFoxConnection, error) {
	if cfg.Pass == nil || cfg.ProxyURL == nil || verifyDirect == nil || cfg.ProxyURL.Scheme != "https" ||
		cfg.ProxyURL.Host != selected.Addr || !ownedPipeAuthority(selected.Addr) {
		return nil, errEntryNotReady
	}
	// The phase can be timed out by setup without ending the active data route
	// when setup is later released. Each connector receives life separately.
	var stagedDirect *Controller
	conn, route, err := selectAutomaticOwnedEntryWithSetup(life, setup, true,
		func(_, attempt context.Context) (io.Closer, error) {
			cfg.UseH1 = false
			cfg.UseH3 = false
			cfg.ownedDirect = true
			cfg.Sessions = 1
			cfg.Timeout = 5 * time.Second
			if deadline, ok := attempt.Deadline(); ok && time.Until(deadline) < cfg.Timeout {
				cfg.Timeout = time.Until(deadline)
			}
			if cfg.Timeout <= 0 {
				return nil, attempt.Err()
			}
			current, e := NewController(cfg)
			if e != nil {
				if canTryOwnedCarrier(e) {
					return nil, errInitialEntryReachableOnly
				}
				return nil, e
			}
			if !verifyDirect(attempt, current) {
				_ = current.Close()
				// A health failure can be a refusal, certificate error or
				// malformed reply. It must not be reclassified as reachability.
				return nil, errEntryNotReady
			}
			stagedDirect = current
			return current, nil
		},
		func(lifetime, attempt context.Context) (io.Closer, error) {
			if owner == nil {
				return nil, errMissingOwnedProvider
			}
			target, e := prepareOwnedFoxTarget(attempt, selected, authenticated)
			if e != nil {
				return nil, e
			}
			owned, e := owner(lifetime, attempt, OwnedEntryTarget{Authority: target.authority, Address: target.address.Addr().String()})
			if e != nil {
				return nil, e
			}
			if owned == nil || owned.pipe == nil {
				return nil, errMissingOwnedProvider
			}
			entry, e := openVerifiedOwnedFox(lifetime, attempt, &url.URL{Scheme: "https", Host: target.authority},
				cfg.Pass, 10*time.Second, func(routeSetup context.Context, authority string) (net.Conn, error) {
					if authority != target.authority {
						return nil, errUnverifiedFoxTarget
					}
					return owned.pipe.dial(routeSetup, lifetime, authority)
				})
			if e != nil {
				_ = owned.Close()
				return nil, e
			}
			return entry, nil
		}, 6*time.Second, 28*time.Second)
	if err != nil {
		return nil, err
	}
	opener, ok := conn.(tunnelOpener)
	if !ok {
		_ = conn.Close()
		return nil, errEntryNotReady
	}
	var routed *RoutedOpener
	if stagedDirect != nil && opener == stagedDirect {
		routed = NewRoutedOpener(opener)
	}
	return &AutomaticFoxConnection{Route: string(route), opener: opener, routed: routed, closer: conn, direct: stagedDirect}, nil
}

func canTryOwnedCarrier(e error) bool {
	if certificateRejected(e) {
		return false
	}
	var tlsFailure *upstreamHandshakeError
	if errors.As(e, &tlsFailure) {
		// In the TLS phase, a socket refusal/RST is not known to be
		// a TCP-dial refusal. Only a genuine typed setup timeout qualifies.
		return errors.Is(e, context.DeadlineExceeded)
	}
	return errors.Is(e, context.DeadlineExceeded) || errors.Is(e, syscall.ENETUNREACH) ||
		errors.Is(e, syscall.EHOSTUNREACH) || errors.Is(e, syscall.ECONNREFUSED)
}
