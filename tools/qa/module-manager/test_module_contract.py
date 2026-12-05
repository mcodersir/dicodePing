import copy
import unittest

from module_contract import Contract, Context, HealthBudget, Snapshot, load, validate_catalog


class ModuleContractTest(unittest.TestCase):
    def setUp(self):
        self.contract = Contract()
        self.windows = Context("windows", "system_proxy", "generated", "xray", frozenset({"generated_route_editor", "route_measurement_ready"}))
        self.snapshot = Snapshot(5, frozenset())

    def test_exact_matrix_distinguishes_existing_managed_and_custom(self):
        for platform in ("windows", "linux", "macos"):
            for core in ("xray", "sing_box"):
                with self.subTest(platform=platform, core=core):
                    ctx = Context(platform, "system_proxy", "generated", core, frozenset({"generated_route_editor"}))
                    self.assertEqual(self.contract.support("ad_block", ctx).state, "code_backed")
                    self.assertEqual(self.contract.support("ad_block", ctx).reconnect, "next_connection")
                    tun = Context(platform, "tun", "generated", core, frozenset({"tun_permission"}))
                    self.assertEqual(self.contract.support("udp_443_block", tun).state, "already_enforced")
        managed_fox = Context("android","tun","managed_fox_bridge","xray",frozenset({"generated_route_editor","tun_permission"}))
        raw_json = Context("android","tun","imported_json","xray",managed_fox.capabilities)
        chain = Context("windows","system_proxy","proxy_chain","xray",self.windows.capabilities)
        self.assertEqual(self.contract.support("ad_block", managed_fox).state, "code_backed")
        for ctx in (raw_json, chain):
            self.assertEqual(self.contract.support("ad_block", ctx).reason, "configuration_not_app_owned")
        self.assertEqual(self.contract.support("connection_route_check", chain).state, "code_backed")
        self.assertEqual(self.contract.support("kill_switch", managed_fox).state, "unqualified")
        self.assertEqual(self.contract.support("ad_block", Context("android","tun","generated","sing_box",managed_fox.capabilities)).reason, "unsupported_path")
        self.assertEqual(self.contract.support("ad_block", Context("android","tun","generated","xray")).reason, "required_capability_missing")

    def test_transaction_preserves_opaque_config_and_allows_express_partial(self):
        proposed = {"kill_switch": True, "ad_block": True}
        plan = self.contract.plan(self.snapshot, self.windows, proposed)
        with self.assertRaisesRegex(ValueError, "compatible subset"):
            self.contract.commit_model(self.snapshot, plan, self.windows)
        updated = self.contract.commit_model(self.snapshot, plan, self.windows, confirm_partial=True)
        self.assertEqual(updated, Snapshot(6, frozenset({"ad_block"})))
        self.assertEqual(proposed, {"kill_switch": True, "ad_block": True})
        self.assertEqual(self.snapshot, Snapshot(5, frozenset()))
        with self.assertRaisesRegex(ValueError, "stale"):
            self.contract.commit_model(updated, plan, self.windows, confirm_partial=True)
        with self.assertRaisesRegex(ValueError, "stale"):
            self.contract.commit_model(self.snapshot, plan, Context("linux", "tun", "generated", "xray"), confirm_partial=True)
        # Reconnect is an explicit planner output, never a side effect.
        self.assertEqual(dict(plan.decisions)["ad_block"].reconnect, "next_connection")
        with self.assertRaisesRegex(ValueError, "invalid"):
            self.contract.plan(self.snapshot, self.windows, {"ad_block": 1})

    def test_catalog_rejects_cycles_asymmetric_conflicts_and_overlaps(self):
        catalog = load()
        for mutation in ("cycle", "conflict", "overlap"):
            with self.subTest(mutation=mutation):
                data = copy.deepcopy(catalog)
                modules = {m["id"]: m for m in data["modules"]}
                if mutation == "cycle":
                    modules["ad_block"]["dependencies"] = ["anti_tracking"]
                    modules["anti_tracking"]["dependencies"] = ["ad_block"]
                elif mutation == "conflict":
                    modules["ad_block"]["conflicts"] = ["anti_tracking"]
                else:
                    modules["ad_block"]["support"].append(modules["ad_block"]["support"][0])
                with self.assertRaises(ValueError):
                    validate_catalog(data)

    def test_catalog_rejects_bad_schema_v1_labels_and_lists(self):
        catalog = load()
        for field, value, reason in (
            ("category", "routing", "category/effect"),
            ("category", ["security"], "category/effect"),
            ("effect", "managed_route", "category/effect"),
            ("effect", None, "category/effect"),
            ("permissions", "tun_permission", "permissions"),
            ("permissions", ["administrator"], "permissions"),
            ("permissions", [{"tun_permission": True}], "permissions"),
            ("permissions", ["tun_permission", "tun_permission"], "permissions"),
            ("dependencies", ["ad_block", "ad_block"], "dependencies/conflicts"),
            ("conflicts", "ad_block", "dependencies/conflicts"),
            ("support", {}, "support rules"),
        ):
            with self.subTest(field=field, value=value):
                data = copy.deepcopy(catalog)
                row = next(m for m in data["modules"] if m["id"] == "ad_block")
                row[field] = value
                with self.assertRaisesRegex(ValueError, reason):
                    validate_catalog(data)

    def test_unimplemented_candidate_cannot_claim_support_or_reconnect(self):
        catalog = load()
        for change in (
            {"effect": "unimplemented"},
            {"effect": "unimplemented", "support": [], "verification": "none",
             "reconnect": "next_connection"},
        ):
            with self.subTest(change=change):
                data = copy.deepcopy(catalog)
                row = next(m for m in data["modules"] if m["id"] == "ad_block")
                row.update(change)
                with self.assertRaisesRegex(ValueError, "unimplemented module"):
                    validate_catalog(data)

    def test_managed_route_rules_must_explicitly_narrow_ownership(self):
        catalog = load()
        for ownership in (None, ["imported_json"], ["generated", "proxy_chain"],
                          ["measurement"], ["generated", "generated"], "*"):
            with self.subTest(ownership=ownership):
                data = copy.deepcopy(catalog)
                row = next(m for m in data["modules"] if m["id"] == "ad_block")
                row["support"][0]["ownership"] = ownership
                with self.assertRaisesRegex(ValueError, "(app-owned configuration|matrix axis)"):
                    Contract(data)

    def test_support_rules_require_unique_axis_and_known_evidence(self):
        catalog = load()
        for field, value, reason in (
            ("reason", "verified_everywhere", "support evidence"),
            ("reason", ["existing_narrow_scope"], "support evidence"),
            ("capabilities", ["generated_route_editor", "generated_route_editor"], "support evidence"),
            ("capabilities", ["not_a_real_capability"], "support evidence"),
            ("platform", ["windows", "windows"], "support matrix axis"),
            ("core", "xray", "support matrix axis"),
            ("mode", [], "support matrix axis"),
        ):
            with self.subTest(field=field, value=value):
                data = copy.deepcopy(catalog)
                row = next(m for m in data["modules"] if m["id"] == "ad_block")
                row["support"][0][field] = value
                with self.assertRaisesRegex(ValueError, reason):
                    validate_catalog(data)

    def test_no_touch_planning_still_allows_independent_measurement(self):
        for ownership in ("imported_json", "proxy_chain"):
            with self.subTest(ownership=ownership):
                ctx = Context("windows", "system_proxy", ownership, "xray", self.windows.capabilities)
                plan = self.contract.plan(self.snapshot, ctx, {
                    "ad_block": True, "anti_tracking": True, "udp_443_block": True,
                    "connection_route_check": True,
                })
                self.assertEqual(plan.allowed, (("connection_route_check", True),))
                for module in ("ad_block", "anti_tracking", "udp_443_block"):
                    self.assertEqual(dict(plan.decisions)[module].reason, "configuration_not_app_owned")
                applied = self.contract.commit_model(self.snapshot, plan, ctx, confirm_partial=True)
                self.assertEqual(applied.enabled, frozenset({"connection_route_check"}))

    def test_dependencies_conflict_and_disable_guard_without_auto_start(self):
        data = load()
        entries = {m["id"]: m for m in data["modules"]}
        entries["ad_block"]["dependencies"] = ["connection_route_check"]
        entries["ad_block"]["conflicts"].append("anti_tracking")
        entries["anti_tracking"]["conflicts"].append("ad_block")
        c = Contract(data)
        self.assertEqual(dict(c.plan(self.snapshot, self.windows, {"ad_block":True}).decisions)["ad_block"].reason, "dependency_not_enabled")
        both = c.plan(self.snapshot, self.windows, {"connection_route_check":True, "ad_block":True})
        active = c.commit_model(self.snapshot, both, self.windows)
        self.assertEqual(dict(c.plan(active, self.windows, {"connection_route_check":False}).decisions)["connection_route_check"].reason, "dependent_module_enabled")
        self.assertEqual(dict(c.plan(active, self.windows, {"anti_tracking":True}).decisions)["anti_tracking"].reason, "conflicting_module")

    def test_bounded_coordinator_deduplicates_and_drops_stale_generation(self):
        budget = HealthBudget(self.contract.policy)
        self.assertTrue(budget.reset_generation(10))
        self.assertEqual(budget.request(10, "dns", 200), "start")
        self.assertEqual(budget.request(10, "tcp", 200), "start")
        self.assertEqual(budget.request(10, "core", 200), "queued")
        self.assertEqual(budget.request(10, "core", 200), "duplicate")
        self.assertEqual(budget.finish(10, "dns", "fail", 200), "core")
        self.assertEqual(budget.request(10, "dns", 209), "cooldown")
        self.assertTrue(budget.reset_generation(11))
        self.assertIsNone(budget.finish(10, "tcp", "pass", 10000))
        self.assertEqual(budget.request(11, "tcp", 200), "start")
        for generation in range(12, 150):
            budget.reset_generation(generation)
            budget.request(generation, "dns", 1)
            budget.finish(generation, "dns", "unknown", 1)
        self.assertEqual(len(budget.history), 100)
        self.assertEqual(budget.history[-1], (149, "dns", "unknown"))


if __name__ == "__main__":
    unittest.main()
