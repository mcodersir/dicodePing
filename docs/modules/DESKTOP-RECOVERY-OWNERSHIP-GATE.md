# Desktop unexpected-exit recovery: ownership gate

Development source reviewed: `41f4e40ed39b47fec73852ca3918b61691bb55f6`. This
is a source trace and a regression-test plan, not an installed-app test
result. No current recovery behavior is changed by this note.

## Unsafe interleaving

1. A ready primary exits and delivers the existing integer callback.
   `MainWindowViewModel.RecoverUnexpectedCoreExitAsync` admits it and waits.
2. While the core is stopped, `ProfilesViewModel.SetDefaultServer` can
   select profile B through `ConfigHandler.SetDefaultServerIndex`, without
   scheduling reload. It does not publish a new connection intent.
3. The old callback still has a matching intent version. Its ordinary reload
   resolves the selection again and can start B. If the selection is
   missing, default profile resolution can use another profile.
4. Adding only a last-minute comparison is inadequate: Windows reset and
   active config generation have awaits, the launch method can write configs
   again, and system proxy work starts after the core lifecycle lease ends.

A dead process is not proof of an owned, ready primary. Startup, helper and
bridge exits must not grant a retry lease. The existing EntryHop rescan
uses the same callback but is a separate, explicitly authorized operation.

## Required boundary

- Capture an immutable ready-primary receipt with process owner, session,
  intent, selection identity and generation. Publish invalidation on user
  stop and profile/core changes, including while disconnected.
- Separate staged side-effect-free compilation from active commit. Validate
  exact candidate bytes and only use those bytes. Never use default
  selection or regenerate implicitly for a stale callback.
- Serialize ownership and invalidation through active config promotion,
  process launch and system proxy application. After an invalidation, stop
  or roll back only resources owned by the retired lease. Do not hold a UI
  lock through process startup or defer a user's disconnect.
- Preserve the existing one-retry budget; preserve EntryHop as a separate
  path with its own prerequisites. Never treat a completed preflight as
  proof of an active healthy tunnel.

## Proof criteria

Use deterministic barriers at receipt admission, post-delay,
pre-promotion, pre-launch and pre-proxy application. With a paused old
callback, test selecting B while A is down, A→B→A, editing A, removing A,
stop/reconnect, duplicate callbacks, and stale bridge/startup exits.
Assert no active writes, process launch, or proxy changes from an already
stale receipt. If interruption races a side effect that has already started,
assert owner-specific cleanup and no takeover after invalidation. In the
valid case verify one restart of the exact owned ready generation. Exercise
EntryHop independently. Check OS mutations only on a disposable test host.
