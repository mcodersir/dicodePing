import unittest

from android_core_editions import APP_ABIS, OWNED_WARP_NATIVE, PRIMARY_OPTIONAL, PRIMARY_REQUIRED, is_optional_entry


class AndroidCoreEditions(unittest.TestCase):
    def test_primary_keeps_base_paths_and_fallback_for_every_abi(self):
        for abi in APP_ABIS:
            for name in PRIMARY_REQUIRED | {OWNED_WARP_NATIVE}:
                self.assertFalse(is_optional_entry(f"lib/{abi}/{name}", primary=True), (abi, name))
            for name in PRIMARY_OPTIONAL:
                self.assertTrue(is_optional_entry(f"lib/{abi}/{name}", primary=True), (abi, name))

    def test_primary_does_not_remove_merely_similar_assets(self):
        self.assertTrue(is_optional_entry("assets/psiphon_servers.txt", primary=True))
        self.assertFalse(is_optional_entry("assets/psiphon_servers.txt/other", primary=True))
        self.assertFalse(is_optional_entry("assets/mozilla_roots.pem", primary=True))
        self.assertFalse(is_optional_entry("assets/dicode/fox-owned-entry/allowlist-v1.json", primary=True))
        self.assertFalse(is_optional_entry("assets/singbox/country.dat", primary=True))

    def test_legacy_trial_is_explicitly_different(self):
        abi = "arm64-v8a"
        self.assertTrue(is_optional_entry(f"lib/{abi}/libsingbox.so", primary=False))
        self.assertFalse(is_optional_entry(f"lib/{abi}/libsingbox.so", primary=True))
        for ver in ("5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97"):
            self.assertFalse(is_optional_entry(f"lib/{abi}/libaether.so", primary=True, version=ver))
            self.assertFalse(is_optional_entry("assets/psiphon_servers.txt", primary=True, version=ver))


if __name__ == "__main__":
    unittest.main()
