# Fox entry adapter: local-only experiment

This module is outside both applications' build graphs. Nothing here provisions WARP, contacts an external destination, alters Fox, or exposes a setting. It tests a **TCP-only seam** using a synthetic TLS server and an in-process fake SOCKS5 provider. The only address the adapter itself dials is the declared literal loopback listener. It passes exact allowlisted DNS names through SOCKS and has no API for a fallback dialer.

## Intended integration seam, not yet wired

Source reviewed: Dicode 5.1.3 development commit `5baa32e9329753c5fbc4f3a442bb7dcf3a243976`.

1. Before a controller starts, a verified provider supervisor would establish one immutable entry mode and a trusted per-session endpoint. The TCP handshakes for H1 and H2 share `internal/proxy/upstream_tls.go` (`upstreamHandshake`, called by `dialUpstreamTLSFor`). The exclusive provider dial belongs at the socket-opening seam *before* Mozilla TLS. Both the Firefox and Go TLS retry paths must use the same provider; credential, SNI, ALPN and certificate logic remain unchanged. Review the current resolver's Happy Eyeballs and route helpers rather than layering a fallback on top.
2. Select only audited TCP transports for a WARP-entry controller. Treat `internal/proxy/upstream_h3.go` (direct UDP/QUIC) and any QUIC probe as unavailable for that controller until they have an equivalent exclusive path; don't relabel a downgrade or silently switch mode. Account/login/renewal, browse handoff, health egress, regional retry, DNS/DoH, and user-authenticated relay are separate; each must either be deliberately left out with accurate disclosure and no scope leakage, or get an exclusive provider policy. In particular `internal/controlplane/client.go` has independent QuickTransport and direct HTTP/2 paths. A controller-local dialer does not move those calls.
3. `Ready` and `Done` are promises from the real trusted supervisor, not evidence supplied by a port scan or child stdout. SOCKS5 user authentication authenticates the **client to the provider** only. Production must separately prove provider ownership with a private inherited listener/channel or equivalent authenticated process IPC and an exclusive through-provider readiness probe. Retain the Aether fail-closed gateway TLS work and the existing Mozilla TLS policy; no stage can fail open. No account data, keys or raw reply content should be logged.
4. Provider death or owner cancellation ends this generation and tears down all associated sockets. Do not retry on direct: any same-mode restart needs a new generation bound to the same user's selected route. Show selected and actual path separately.

## Test

`GOPROXY=off GOSUMDB=off go test -race -v -count=3 ./...`

The fixture covers correct and incorrect TLS trust and hostname, an inactive provider, an unlisted authority, wrong port, non-TCP, remote provider refusal, SOCKS auth downgrade refusal, cancellation during a stalled setup, provider death during setup, and revocation of an established TLS socket. No real credentials or remote servers are used.

## Remaining proof

- Linux: prove a provider lifecycle using pinned, locally validated native packages; preserve bind-interface/TUN routing and exclude unrelated system DNS/TCP/UDP. The Go test was run on Linux, not a Linux VPN session.
- Windows: verify private provider ownership and lifecycle under the service/user boundary, process cleanup, loopback and WFP/TUN route changes, and signed native packaging.
- Android: verify APK ABI support and signing, child process ownership/cleanup, all provider sockets protected through the owning VPN service without direct traffic leakage or self-loop, plus foreground/background and network changes on real hardware. TCP-only adapter testing says nothing about QUIC or UDP.
- Telecom and actual WARP: a source test cannot establish gateway availability or service reachability; leave unavailable until the verified native implementation passes and the user explicitly tests on the affected network. No production or release action is warranted from this module alone.
