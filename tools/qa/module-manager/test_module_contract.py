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
