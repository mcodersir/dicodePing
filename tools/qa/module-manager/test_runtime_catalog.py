"""Contract parity, not a substitute for platform module lifecycle tests."""
import copy
import hashlib
import json
import re
import unittest

from generate_runtime_catalog import projection, render
from module_contract import Context, Contract, Snapshot, load, validate_catalog


class RuntimeCatalog(unittest.TestCase):
    def setUp(self):
        self.catalog = load()

    def test_exact_runtime_projection_and_identity(self):
        embedded = []
        for path, code in render(self.catalog):
            literal = re.search(r'Json(?:: String)? = ("[^\n]*")', code)[1]
            raw = json.loads(literal.replace(r"\$", "$"))
            self.assertIn(hashlib.sha256(raw.encode("ascii")).hexdigest(), code, path)
            embedded.append(raw)
        self.assertEqual(len(embedded), 2)
        self.assertEqual(embedded[0], embedded[1])
        self.assertEqual(json.loads(embedded[0]), projection(self.catalog))

    def test_unqualified_entries_do_not_claim_handlers_or_support(self):
        records = {row["id"]: row for row in projection(self.catalog)["modules"]}
        self.assertTrue({"kill_switch", "dns_leak_protection"} <= set(records))
        for row in records.values():
            if row["verification"] == "none":
                self.assertEqual(row["support"], [])
                self.assertEqual(row["effect"], "unimplemented")
                self.assertFalse(row["settings"]["enabled"]["default"])

    def test_matrix_requires_real_permission_and_no_mutation_for_imported_routes(self):
        contract = Contract(projection(self.catalog))
        owned_proxy = Context("windows", "system_proxy", "generated", "xray",
                              frozenset({"generated_route_editor"}))
        raw_tun = Context("android", "tun", "imported_json", "xray",
                          frozenset({"generated_route_editor", "tun_permission", "route_measurement_ready"}))
        revoked = Context("android", "tun", "generated", "xray", frozenset({"generated_route_editor"}))
        self.assertEqual(contract.support("ad_block", owned_proxy).state, "code_backed")
        self.assertEqual(contract.support("ad_block", raw_tun).reason, "configuration_not_app_owned")
        self.assertEqual(contract.support("ad_block", revoked).reason, "required_capability_missing")
        self.assertEqual(contract.support("connection_route_check", raw_tun).state, "code_backed")

    def test_private_export_is_an_explicit_action_not_a_toggle(self):
        contract = Contract(projection(self.catalog))
        enabled = frozenset({"private_report_writer", "explicit_report_export"})
        for platform in ("windows", "linux", "macos", "android"):
            with self.subTest(platform=platform):
                local_action = Context(platform, "local_lab", "imported_json", "none", enabled)
                no_consent = Context(platform, "local_lab", "imported_json", "none",
                                     frozenset({"private_report_writer"}))
                self.assertEqual(contract.support("diagnostic_report", local_action).state, "code_backed")
                self.assertEqual(contract.support("diagnostic_report", no_consent).reason,
                                 "required_capability_missing")
                plan = contract.plan(Snapshot(0, frozenset()), local_action, {"diagnostic_report": True})
                self.assertFalse(plan.allowed)
                self.assertEqual(dict(plan.decisions)["diagnostic_report"].reason, "explicit_user_action_required")

    def test_checkpoint_and_structure_checker_require_explicit_local_action(self):
        contract = Contract(projection(self.catalog))
        actions = {"settings_recovery": ("module_checkpoint_ready", "local_module_checkpoint_only"),
                   "config_validator": ("offline_structure_checker", "offline_json_structure_only")}
        for platform in ("windows", "linux", "macos", "android"):
            for module, (cap, reason) in actions.items():
                with self.subTest(platform=platform, module=module):
                    local = Context(platform, "local_lab", "measurement", "none",
                                    frozenset({cap, "explicit_module_action"}))
                    not_requested = Context(platform, "local_lab", "measurement", "none", frozenset({cap}))
                    wrong_mode = Context(platform, "tun", "generated", "xray", local.capabilities)
                    self.assertEqual(contract.support(module, local).reason, reason)
                    self.assertEqual(contract.support(module, not_requested).reason, "required_capability_missing")
                    self.assertEqual(contract.support(module, wrong_mode).reason, "unsupported_path")
                    plan = contract.plan(Snapshot(0, frozenset()), local, {module: True})
                    self.assertFalse(plan.allowed)
                    self.assertEqual(dict(plan.decisions)[module].reason, "explicit_user_action_required")

    def test_core_health_is_an_explicit_desktop_lifecycle_observation(self):
        contract = Contract(projection(self.catalog))
        requested = frozenset({"owned_primary_lifecycle", "explicit_module_action"})
        for platform in ("windows", "linux", "macos"):
            with self.subTest(platform=platform):
                local = Context(platform, "local_lab", "measurement", "none", requested)
                background = Context(platform, "local_lab", "measurement", "none",
                                     frozenset({"owned_primary_lifecycle"}))
                network = Context(platform, "tun", "generated", "xray", requested)
                decision = contract.support("core_health_monitor", local)
                self.assertEqual((decision.state, decision.reason, decision.reconnect),
                                 ("code_backed", "local_primary_lifecycle_only", "none"))
                self.assertEqual(contract.support("core_health_monitor", background).reason,
                                 "required_capability_missing")
                self.assertEqual(contract.support("core_health_monitor", network).reason,
                                 "unsupported_path")
                plan = contract.plan(Snapshot(0, frozenset()), local, {"core_health_monitor": True})
                self.assertFalse(plan.allowed)
                self.assertEqual(dict(plan.decisions)["core_health_monitor"].reason,
                                 "explicit_user_action_required")
        android = Context("android", "local_lab", "measurement", "none", requested)
        self.assertEqual(contract.support("core_health_monitor", android).reason, "unsupported_path")

    def test_history_is_local_explicit_and_uses_platform_specific_evidence(self):
        contract = Contract(projection(self.catalog))
        desktop = frozenset({"qualified_route_history", "explicit_module_action"})
        android = frozenset({"android_active_optional_check_receipt"})
        cases = [
            ("windows", desktop, android, "existing_sanitized_check_results"),
            ("linux", desktop, android, "existing_sanitized_check_results"),
            ("macos", desktop, android, "existing_sanitized_check_results"),
            ("android", android, desktop, "android_current_generation_optional_check_only"),
        ]
        for platform, correct, wrong, reason in cases:
            with self.subTest(platform=platform):
                local = Context(platform, "local_lab", "measurement", "none", correct)
                wrong_claim = Context(platform, "local_lab", "measurement", "none", wrong)
                network = Context(platform, "tun", "generated", "xray", correct)
                decision = contract.support("connection_quality_history", local)
                self.assertEqual((decision.state, decision.reason, decision.reconnect),
                                 ("code_backed", reason, "none"))
                self.assertEqual(contract.support("connection_quality_history", wrong_claim).reason,
                                 "required_capability_missing")
                self.assertEqual(contract.support("connection_quality_history", network).reason,
                                 "unsupported_path")
                plan = contract.plan(Snapshot(0, frozenset()), local, {"connection_quality_history": True})
                self.assertFalse(plan.allowed)
                self.assertEqual(dict(plan.decisions)["connection_quality_history"].reason,
                                 "explicit_user_action_required")

    def test_troubleshooting_is_platform_specific_and_never_automatic(self):
        contract = Contract(projection(self.catalog))
        desktop = frozenset({"owned_primary_lifecycle", "selected_route_readiness", "explicit_module_action"})
        android = frozenset({"android_offline_route_preflight"})
        for platform, correct, wrong, reason in [
            ("windows", desktop, android, "local_troubleshooting_only"),
            ("linux", desktop, android, "local_troubleshooting_only"),
            ("macos", desktop, android, "local_troubleshooting_only"),
            ("android", android, desktop, "android_selected_route_preflight_only"),
        ]:
            with self.subTest(platform=platform):
                local = Context(platform, "local_lab", "measurement", "none", correct)
                wrong_claim = Context(platform, "local_lab", "measurement", "none", wrong)
                network = Context(platform, "tun", "generated", "xray", correct)
                decision = contract.support("troubleshooter", local)
                self.assertEqual((decision.state, decision.reason, decision.reconnect), ("code_backed", reason, "none"))
                self.assertEqual(contract.support("troubleshooter", wrong_claim).reason, "required_capability_missing")
                self.assertEqual(contract.support("troubleshooter", network).reason, "unsupported_path")
                plan = contract.plan(Snapshot(0, frozenset()), local, {"troubleshooter": True})
                self.assertFalse(plan.allowed)
                self.assertEqual(dict(plan.decisions)["troubleshooter"].reason, "explicit_user_action_required")

    def test_routing_editor_admission_is_desktop_local_only(self):
        contract = Contract(projection(self.catalog))
        caps = frozenset({"existing_manual_routing_editor", "owned_manual_routing_generation", "explicit_module_action"})
        for platform in ("windows", "linux", "macos"):
            local = Context(platform, "local_lab", "measurement", "none", caps)
            self.assertEqual(contract.support("routing_rules", local).reason, "local_manual_routing_editor_only")
            system = Context(platform, "system_proxy", "generated", "xray", caps)
            self.assertEqual(contract.support("routing_rules", system).reason, "unsupported_path")
            plan = contract.plan(Snapshot(0, frozenset()), local, {"routing_rules": True})
            self.assertEqual(dict(plan.decisions)["routing_rules"].reason, "explicit_user_action_required")
        android = Context("android", "local_lab", "measurement", "none", caps)
        self.assertEqual(contract.support("routing_rules", android).reason, "unsupported_path")

    def test_smart_core_preview_is_explicit_local_observation_not_health_probe(self):
        contract = Contract(projection(self.catalog))
        caps = frozenset({"existing_desktop_core_resolver", "explicit_module_action"})
        for platform in ("windows", "linux", "macos"):
            local = Context(platform, "local_lab", "measurement", "none", caps)
            self.assertEqual(contract.support("smart_core_selection", local).reason,
                             "local_existing_core_selection_only")
            plan = contract.plan(Snapshot(0, frozenset()), local, {"smart_core_selection": True})
            self.assertEqual(dict(plan.decisions)["smart_core_selection"].reason,
                             "explicit_user_action_required")
        android = Context("android", "local_lab", "measurement", "none", caps)
        self.assertEqual(contract.support("smart_core_selection", android).reason, "unsupported_path")

    def test_saved_iran_policy_is_desktop_read_only_not_tunnel_or_permission(self):
        contract = Contract(projection(self.catalog))
        caps = frozenset({"desktop_selected_saved_iran_rules", "explicit_module_action"})
        selected = Context("windows", "local_lab", "measurement", "none", caps)
        self.assertEqual(contract.support("iran_smart_routing", selected).reason,
                         "local_saved_iran_policy_only")
        for blocked in (Context("android", "local_lab", "measurement", "none", caps),
                        Context("windows", "tun", "generated", "xray", caps)):
            self.assertEqual(contract.support("iran_smart_routing", blocked).reason, "unsupported_path")
        plan = contract.plan(Snapshot(0, frozenset()), selected, {"iran_smart_routing": True})
        self.assertEqual(dict(plan.decisions)["iran_smart_routing"].reason, "explicit_user_action_required")

    def test_smart_and_lan_routes_never_auto_apply_explicit_review(self):
        contract = Contract(projection(self.catalog))
        desktop = Context("windows", "local_lab", "measurement", "none",
                          frozenset({"owned_desktop_smart_review", "explicit_module_action"}))
        mobile = Context("android", "local_lab", "measurement", "none",
                         frozenset({"android_owned_route_smart_review", "explicit_module_action"}))
        lan = Context("android", "local_lab", "measurement", "none",
                      frozenset({"android_saved_lan_preference", "explicit_module_action"}))
        for module, context in (("smart_engine", desktop), ("smart_engine", mobile),
                                ("local_network_access", lan)):
            self.assertEqual(contract.support(module, context).state, "code_backed")
            plan = contract.plan(Snapshot(0, frozenset()), context, {module: True})
            self.assertFalse(plan.allowed)
            self.assertEqual(dict(plan.decisions)[module].reason, "explicit_user_action_required")
        self.assertEqual(contract.support("local_network_access", desktop).reason, "unsupported_path")

    def test_invalid_module_cannot_enter_either_projection(self):
        broken = copy.deepcopy(self.catalog)
        broken["modules"].append(broken["modules"][0])
        with self.assertRaises(ValueError):
            validate_catalog(broken)

    def test_no_default_enable_or_automatic_reconnect_policy(self):
        p = projection(self.catalog)
        self.assertEqual(p["policy"]["default_adaptive_mode"], "manual")
        self.assertTrue(all(not row["settings"]["enabled"]["default"] for row in p["modules"]))


if __name__ == "__main__":
    unittest.main()
