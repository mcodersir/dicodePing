# Manual built-in filter exceptions

A selected exception omits precisely one **existing** app-owned ad/tracker
domain family, including its subdomains, from the matching module's next
compatible generated configuration. It is not a custom allow rule or a change
to the connection's routing mode. Other configured filters may still block
that family; traffic not blocked by this module follows the user's existing
routing. Do not promise that it will be passed, tunneled, or isolated. Do not
claim an exception changes filtering of in-stream video advertising.

## Storage and qualification

- Only the two fixed lists in the [family fixture](fixtures/managed-filter-families.v1.json)
  may be selected. Keep bits 0–7 for ads and 8–13 for trackers in the exact
  stored order; never reinterpret an old bit by reordering the list. Validate
  range, default empty for old settings, and do not accept pasted destinations,
  arbitrary suffixes, URLs, glob/regex expressions or network-fed lists.
- Save with explicit review and a fresh settings/scope check. Keep one bounded
  app-private setting, render the resulting rules from an immutable snapshot,
  and allow manual clear or exact-revision undo. Do not reconnect when saving.
  Do not advertise a guarantee that only manually connecting can ever consume
  the new saved value if an owned configuration rebuild can also consume it.
- Do not apply to imported/raw JSON, custom full templates, independently
  managed routing, proxy chains/groups, Fox or unsupported modes. Do not add a
  direct/allow/proxy action to route, DNS, geosite, or generic domain-filter
  rules. Unrelated existing routing and the mandatory UDP/443 policy are
  untouched. Existing four-switch checkpoint saves/restores only those
  switches, not this separate choice.
- Filter the original built-in families before constructing the same rule and
  related Android DNS null entries. When a module list is empty, omit that rule
  rather than writing an empty domain matcher.

## Evidence required

Test each emitted configuration with and without a selection: matching family
and DNS entries removed where applicable; neighboring families, unrelated
rules, existing default route, imported/template/Fox paths and UDP/443
unchanged. Check unknown bits, stale saves, undo/clear and every family removed.
Use fixtures, not a connection to any listed domain. A generated-config
assertion is not a real-world claim about ad delivery.
