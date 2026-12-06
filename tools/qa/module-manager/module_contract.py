"""Offline v1 reference contract. Performs no network, OS, profile or config I/O."""

from collections import deque
from dataclasses import dataclass
from threading import Lock
from pathlib import Path
import json
import re

CATALOG = Path(__file__).resolve().parents[3] / "docs/modules/module-manager-catalog.v1.json"
PLATFORMS = {"windows", "linux", "macos", "android", "other"}
MODES = {"tun", "system_proxy", "proxy_only", "local_lab", "root_tproxy"}
OWNERSHIP = {"generated", "managed_fox_bridge", "imported_json", "proxy_chain", "measurement"}
CORES = {"xray", "sing_box", "mihomo", "aether", "fox", "other", "none"}
CAPABILITIES = {"generated_route_editor", "tun_permission", "route_measurement_ready",
                "embedded_local_browser", "developer_mock_location_permission",
                "private_report_writer", "explicit_report_export", "module_checkpoint_ready",
                "offline_structure_checker", "explicit_module_action", "owned_primary_lifecycle",
                "qualified_route_history", "android_active_optional_check_receipt",
                "selected_route_readiness", "android_offline_route_preflight",
                "existing_manual_routing_editor", "owned_manual_routing_generation",
                "existing_dns_editor", "owned_encrypted_dns_generation",
                "existing_desktop_core_resolver", "desktop_selected_saved_iran_rules",
                "owned_desktop_smart_review", "android_owned_route_smart_review", "android_saved_lan_preference"}
ID = re.compile(r"[a-z][a-z0-9_]{0,62}\Z")
RECONNECT = {"none", "next_connection"}
SUPPORT = {"code_backed", "already_enforced"}
CATEGORIES = {"smart_engine", "security", "stability", "iran", "traffic",
              "diagnostics", "network_lab", "experimental"}
EFFECTS = {"unimplemented", "managed_routing", "measurement", "local_lab"}
PERMISSIONS = {"tun_permission", "developer_mock_location_permission"}
SUPPORT_REASONS = {"existing_narrow_scope", "desktop_tun_udp443_already_blocked",
                   "offline_browser_only", "developer_mock_location_only", "local_private_report_only",
                   "local_module_checkpoint_only", "offline_json_structure_only", "local_primary_lifecycle_only",
                   "existing_sanitized_check_results", "android_current_generation_optional_check_only",
                   "local_troubleshooting_only", "android_selected_route_preflight_only",
                   "local_manual_routing_editor_only", "local_dns_configuration_only",
                   "local_existing_core_selection_only", "android_power_saver_optional_check_only", "local_saved_iran_policy_only",
                   "local_reviewed_smart_preferences_only", "android_reviewed_route_smart_only",
                   "android_lan_preference_only"}
APP_OWNED_ROUTING = {"generated", "managed_fox_bridge"}

@dataclass(frozen=True)
class Context:
    platform: str
    mode: str
    ownership: str
    core: str
    capabilities: frozenset[str] = frozenset()

    def __post_init__(self):
        if (self.platform not in PLATFORMS or self.mode not in MODES or self.ownership not in OWNERSHIP
            or self.core not in CORES or not isinstance(self.capabilities, frozenset)
            or not self.capabilities <= CAPABILITIES):
            raise ValueError("invalid capability context")

@dataclass(frozen=True)
class Decision:
    state: str
    reason: str
    reconnect: str = "none"

@dataclass(frozen=True)
class Snapshot:
    revision: int
    enabled: frozenset[str]

    def __post_init__(self):
        if type(self.revision) is not int or self.revision < 0 or not isinstance(self.enabled, frozenset):
            raise ValueError("invalid snapshot")

@dataclass(frozen=True)
class Plan:
    expected_revision: int
    context: Context
    requested: tuple[tuple[str, bool], ...]
    allowed: tuple[tuple[str, bool], ...]
    decisions: tuple[tuple[str, Decision], ...]

def dictionaries_overlap(a, b):
    return all(a[k] is None or b[k] is None or bool(set(a[k]) & set(b[k]))
               for k in ("platform", "mode", "ownership", "core"))

def load(path=CATALOG):
    with open(path, encoding="utf-8") as file:
        catalog = json.load(file)
    validate_catalog(catalog)
    return catalog

def is_enum(value, allowed):
    return isinstance(value, str) and value in allowed


def is_unique_string_list(values, predicate):
    return (isinstance(values, list)
            and all(isinstance(value, str) and predicate(value) for value in values)
            and len(values) == len(set(values)))


def validate_catalog(catalog):
    if type(catalog["schema_version"]) is not int or catalog["schema_version"] != 1 or catalog["profiles"] != [
        "performance", "balanced", "security", "stability", "custom"]:
        raise ValueError("unsupported schema/profiles")
    policy = catalog["policy"]
    limits = {"max_requested_modules": (1, 64), "max_health_work": (1, 2),
              "max_health_queue": (1, 8), "decision_history_max": (1, 100),
              "min_probe_interval_seconds": (30, 600), "health_timeout_seconds": (1, 5),
              "max_reconnect_attempts": (1, 3), "automatic_changes_per_tunnel_generation": (1, 1)}
    if policy["default_adaptive_mode"] != "manual" or any(
        type(policy[key]) is not int or not low <= policy[key] <= high
        for key, (low, high) in limits.items()):
        raise ValueError("invalid resource policy")
    modules = {}
    for entry in catalog["modules"]:
        key = entry["id"]
        if (not isinstance(key, str) or not ID.fullmatch(key) or key in modules
            or type(entry["version"]) is not int or entry["version"] < 1):
            raise ValueError("invalid/duplicate module ID or version")
        modules[key] = entry
        activation = entry.get("activation", "preference")
        if not is_enum(activation, {"preference", "explicit_action"}):
            raise ValueError("invalid module activation")
        if activation == "explicit_action" and (entry["reconnect"] != "none" or entry["effect"] != "local_lab"):
            raise ValueError("an explicit local action cannot change the active route")
        if (not is_enum(entry["reconnect"], RECONNECT) or entry["lifecycle"] != "lazy"
            or not is_enum(entry["verification"], {"none", "source_inventory"})):
            raise ValueError("invalid module state/evidence")
        if not is_enum(entry["category"], CATEGORIES) or not is_enum(entry["effect"], EFFECTS):
            raise ValueError("invalid module category/effect")
        if not is_unique_string_list(entry["permissions"], PERMISSIONS.__contains__):
            raise ValueError("invalid module permissions")
        for key_list in ("dependencies", "conflicts"):
            if not is_unique_string_list(entry[key_list], ID.fullmatch):
                raise ValueError("invalid module dependencies/conflicts")
        if entry["settings"] != {"enabled": {"type": "boolean", "default": False}}:
            raise ValueError("unsupported v1 settings")
        rules = entry["support"]
        if not isinstance(rules, list) or not all(isinstance(rule, dict) for rule in rules):
            raise ValueError("invalid support rules")
        if bool(rules) != (entry["verification"] == "source_inventory"):
            raise ValueError("unqualified capability claim")
        if entry["effect"] == "unimplemented" and (rules or entry["reconnect"] != "none"):
            raise ValueError("unimplemented module cannot claim support or reconnect")
        for index, support in enumerate(rules):
            if (not is_enum(support["result"], SUPPORT) or not is_enum(support["reason"], SUPPORT_REASONS)
                or not is_unique_string_list(support["capabilities"], CAPABILITIES.__contains__)):
                raise ValueError("invalid support evidence")
            for column, valid in (("platform", PLATFORMS), ("mode", MODES), ("ownership", OWNERSHIP), ("core", CORES)):
                val = support[column]
                if val is not None and (not val or not is_unique_string_list(val, valid.__contains__)):
                    raise ValueError("invalid support matrix axis")
            if entry["effect"] == "managed_routing":
                ownership = support["ownership"]
                if ownership is None or not set(ownership) <= APP_OWNED_ROUTING:
                    raise ValueError("managed routing requires explicit app-owned configuration")
            if any(dictionaries_overlap(support, other) for other in rules[:index]):
                raise ValueError("ambiguous support matrix")
    visiting = set()
    visited = set()
    def visit(key):
        if key in visiting:
            raise ValueError("dependency cycle")
        if key in visited:
            return
        visiting.add(key)
        for dependency in modules[key]["dependencies"]:
            if dependency not in modules or dependency in modules[key]["conflicts"]:
                raise ValueError("invalid dependency")
            visit(dependency)
        visiting.remove(key)
        visited.add(key)
    for k, module in modules.items():
        visit(k)
        for conflict in module["conflicts"]:
            if conflict == k or conflict not in modules or k not in modules[conflict]["conflicts"]:
                raise ValueError("invalid/unbalanced conflict")
    return modules

class Contract:
    def __init__(self, catalog=None):
        data = load() if catalog is None else catalog
        self.modules = validate_catalog(data)
        self.policy = data["policy"]

    def support(self, module, ctx):
        if module not in self.modules:
            return Decision("incompatible", "unknown_module")
        row = self.modules[module]
        if not row["support"]:
            return Decision("unqualified", "adapter_not_qualified")
        if row["effect"] == "managed_routing" and ctx.ownership not in APP_OWNED_ROUTING:
            return Decision("incompatible", "configuration_not_app_owned")
        for rule in row["support"]:
            if any(rule[k] is not None and getattr(ctx, k) not in rule[k]
                   for k in ("platform", "mode", "ownership", "core")):
                continue
            if set(rule["capabilities"]) - ctx.capabilities:
                return Decision("incompatible", "required_capability_missing")
            return Decision(rule["result"], rule["reason"], row["reconnect"] if rule["result"] == "code_backed" else "none")
        return Decision("incompatible", "unsupported_path")

    def plan(self, snapshot, context, requested):
        if (not isinstance(requested, dict) or len(requested) > self.policy["max_requested_modules"]
            or any(not isinstance(key, str) or not ID.fullmatch(key) or type(val) is not bool
                   for key, val in requested.items())):
            raise ValueError("invalid proposed changes")
        if not snapshot.enabled <= set(self.modules):
            raise ValueError("unknown module in snapshot")
        decisions, eligible = {}, {}
        for module, enabled in sorted(requested.items()):
            if module not in self.modules:
                decisions[module] = Decision("incompatible", "unknown_module")
            elif enabled and self.modules[module].get("activation") == "explicit_action":
                decisions[module] = Decision("incompatible", "explicit_user_action_required")
            elif enabled == (module in snapshot.enabled):
                decisions[module] = Decision("unchanged", "already_requested")
            elif not enabled:
                # A stale saved selection can be removed even when paths changed.
                eligible[module] = enabled
            else:
                verdict = self.support(module, context)
                if verdict.state == "code_backed":
                    eligible[module] = enabled
                else:
                    decisions[module] = verdict
        while True:
            future = (snapshot.enabled - {m for m, on in eligible.items() if not on}) | {m for m, on in eligible.items() if on}
            rejected = {}
            for m, on in eligible.items():
                entry = self.modules[m]
                if on and set(entry["dependencies"]) - future:
                    rejected[m] = "dependency_not_enabled"
                elif on and set(entry["conflicts"]) & future:
                    rejected[m] = "conflicting_module"
                elif not on and any(m in self.modules[d]["dependencies"] for d in future):
                    rejected[m] = "dependent_module_enabled"
            if not rejected:
                break
            for m, reason in rejected.items():
                decisions[m] = Decision("incompatible", reason)
                del eligible[m]
        for m, on in eligible.items():
            support = self.support(m, context)
            reconnect = support.reconnect if support.state == "code_backed" else "none"
            decisions[m] = Decision("planned", "apply_on_reconnect" if reconnect != "none" else "requires_runtime_adapter", reconnect)
        return Plan(snapshot.revision, context, tuple(sorted(requested.items())), tuple(sorted(eligible.items())), tuple(sorted(decisions.items())))

    def commit_model(self, snapshot, plan, context, *, confirm_partial=False):
        """Reference compare-and-swap only. A production adapter must stage + verify externally."""
        if plan.expected_revision != snapshot.revision or plan.context != context:
            raise ValueError("stale transaction or changed context")
        if plan != self.plan(snapshot, context, dict(plan.requested)):
            raise ValueError("modified plan")
        if not confirm_partial and any(d.state in {"incompatible","unqualified"} for _, d in plan.decisions):
            raise ValueError("review blocked changes or explicitly choose compatible subset")
        enabled = (snapshot.enabled - {m for m, on in plan.allowed if not on}) | {m for m, on in plan.allowed if on}
        return Snapshot(snapshot.revision + (enabled != snapshot.enabled), frozenset(enabled))

class HealthBudget:
    """Reference admission and counters only: no threads, sleeping or measurements."""
    def __init__(self, policy):
        self.policy = policy
        self.active = set()
        self.pending = {}
        self.last = {}
        self.history = deque(maxlen=policy["decision_history_max"])
        self.generation = -1
        self.lock = Lock()

    def reset_generation(self, generation):
        with self.lock:
            if generation <= self.generation:
                return False
            self.generation = generation
            self.active.clear()
            self.pending.clear()
            self.last.clear()
            return True

    def request(self, generation, kind, now):
        with self.lock:
            if generation != self.generation:
                return "stale"
            if kind not in {"route","dns","tcp","tls","udp","tun","core","ipv6","mtu"}:
                return "unknown_kind"
            if kind in self.active or kind in self.pending:
                return "duplicate"
            if kind in self.last and now < self.last[kind] + self.policy["min_probe_interval_seconds"]:
                return "cooldown"
            if len(self.active) < self.policy["max_health_work"]:
                self.active.add(kind)
                self.last[kind] = now
                return "start"
            if len(self.pending) >= self.policy["max_health_queue"]:
                return "busy"
            self.pending[kind] = None
            return "queued"

    def finish(self, generation, kind, outcome, now):
        with self.lock:
            if generation != self.generation or kind not in self.active or outcome not in {"pass","fail","timeout","cancelled","unknown"}:
                return None
            self.active.remove(kind)
            self.history.append((generation, kind, outcome))
            if self.pending:
                next_kind = next(iter(self.pending))
                del self.pending[next_kind]
                self.active.add(next_kind)
                self.last[next_kind] = now
                return next_kind
            return None
