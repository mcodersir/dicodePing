# Native gateway socket prerequisite

The gateway factory creates only TCP and UDP sockets to literal, prevalidated addresses. It never uses system DNS, and the platform owner must accept the live descriptor synchronously before a connection is attempted or the socket returned. A denial or missing callback ends the operation. Tests use synthetic callbacks and local server sockets only. This is not a call to Android's real `VpnService.protect`, a WARP gateway or a Fox exit.

## Provider integration audit

The independent provider referenced by Arman v1.0.22 is Aether v2.4.0-1. The Arman service couples it through separately launched loopback SOCKS, and decides readiness from its logs/listener. That is not equivalent to an owned private channel with an authenticated, end-to-end readiness path.

At exact Aether source `f129cc45ae1a190ea3546d4a571a3db4a52babfe`, the relevant boundary is:

- `aether/src/egress.rs`: raw TCP and UDP setup centralizes `egress::apply`, but it applies a mark, not Android VPN descriptor ownership. `tcp_connect_host` also calls the system resolver before that check.
- `aether/src/quic.rs`: additional raw UDP socket instantiation can use the egress helper. Do not infer descriptor protection merely from host DNS or a loopback proxy being correct.
- `aether/src/prober.rs` and `aether/src/socks.rs`: separate discovery/local forwarding/DNS entry points must be scoped or removed from the owned provider binary. Do not treat applying a hook to one helper as coverage of every actual path.
- `aether/src/modes/masque.rs` and `aether/src/netstack.rs`: the established tunnel owns a userspace `StackHandle`. A private relay should feed only authorized Fox jobs into that stack, not publish or discover a generic SOCKS port. Existing stock CLI binds a TCP listener before selecting its transport.
- Registration, secure name resolution, refresh, health probes and throughput verification are separate lifecycles; require protected/generated gateway sockets and preserve real Mozilla hostname verification over the authenticated provider. Neither the prototype nor stock Aether proves these requirements.

Before exposing a setting, load only a pinned verified provider, enforce exclusive gateway socket creation, install platform protection before the first packet, and test that disabling it or rejecting a descriptor leaves no traffic. Independently validate a real provider route, captive network recovery and the unchanged Mozilla exit.
