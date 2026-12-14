#!/usr/bin/env python3
"""Exercise RouterOS status with isolated local state, not a provider account."""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

source = Path(__file__).resolve().parents[1] / "apps/router/dicode-router.py"
spec = importlib.util.spec_from_file_location("dicode_router", source)
router = importlib.util.module_from_spec(spec)
spec.loader.exec_module(router)


class RouterStatusTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        data = Path(directory.name)
        self.enterContext(patch.multiple(router, DATA=data, STATE=data / "fox-state.json", SETTINGS=data / "gateway.json"))
        self.enterContext(patch.object(router.shutil, "which", return_value="/test/runtime"))
        self.output = self.enterContext(contextlib.redirect_stdout(io.StringIO()))

    def configure(self):
        (router.DATA / "state.lock").touch()
        router.STATE.write_text(json.dumps({"access_token": "private-token-sentinel"}))
        router.SETTINGS.write_text(json.dumps({
            "password": "private-pass-sentinel", "user": "test", "generation": "new", "country": "REC",
        }))

    def test_missing_account_has_login_instruction(self):
        with patch.object(router.socket, "create_connection") as connect:
            self.assertEqual(router.status(), 1)
            connect.assert_not_called()
        self.assertIn("dicode-router login", self.output.getvalue())
        self.assertFalse((router.DATA / "state.lock").exists())

    def test_corrupt_state_does_not_open_socket_or_leak_data(self):
        self.configure()
        router.STATE.write_text("invalid private-token-sentinel")
        with patch.object(router.socket, "create_connection") as connect:
            self.assertEqual(router.status(), 1)
            connect.assert_not_called()
        self.assertNotIn("sentinel", self.output.getvalue())

    def test_listener_down_is_distinct_from_missing_account(self):
        self.configure()
        with patch.object(router.socket, "create_connection", side_effect=ConnectionRefusedError):
            self.assertEqual(router.status(), 1)
        self.assertIn("configured", self.output.getvalue())

    def test_listener_up_is_local_only_and_keeps_state(self):
        self.configure()
        original = (router.STATE.read_bytes(), router.SETTINGS.read_bytes())
        with patch.object(router.socket, "create_connection", return_value=contextlib.nullcontext()) as connect:
            self.assertEqual(router.status(), 0)
            connect.assert_called_once_with(("127.0.0.1", 10810), timeout=1)
        self.assertIn("Upstream traffic has not been tested", self.output.getvalue())
        self.assertNotIn("sentinel", self.output.getvalue())
        self.assertEqual(original, (router.STATE.read_bytes(), router.SETTINGS.read_bytes()))

    def test_login_saves_password_without_echoing_it(self):
        password = "local-proxy-fixture-only"
        with (
            patch("builtins.input", side_effect=["test@example.invalid", "", "test"]),
            patch.object(router.getpass, "getpass", side_effect=["account-fixture", password]),
            patch.object(router, "call_fox", return_value={"state": {"access_token": "fixture-only"}}),
        ):
            router.login()
        self.assertEqual(json.loads(router.SETTINGS.read_text())["password"], password)
        self.assertNotIn(password, self.output.getvalue())
        self.assertNotIn("fixture-only", self.output.getvalue())

    def test_provider_error_does_not_repeat_provider_text(self):
        result = router.subprocess.CompletedProcess([], 1, '{"ok":false,"error":"provider-private-fixture"}', "")
        with patch.object(router.subprocess, "run", return_value=result):
            with self.assertRaisesRegex(RuntimeError, "^Fox sign-in or verification failed") as raised:
                router.call_fox("login")
        self.assertNotIn("provider-private-fixture", str(raised.exception))

    def test_missing_runtime_exits_with_distinct_status(self):
        with patch.object(router.shutil, "which", return_value=None):
            self.assertEqual(router.status(), 2)

    def test_route_and_tune_build_transparent_and_ssl_safe_singbox_config(self):
        self.configure()
        router.route_command(["add-direct", "bank.ir"])
        router.route_command(["add-direct", "192.168.50.0/24"])
        router.tune_command(["--country", "DE", "--mode", "both", "--iran-direct", "on", "--block-quic", "on", "--warp", "on"])
        saved = json.loads(router.SETTINGS.read_text())
        self.assertEqual(saved["country"], "DE")
        self.assertTrue(saved["warp_auto"])
        self.assertIn("bank.ir", saved["routes"]["direct_domains"])
        self.assertIn("192.168.50.0/24", saved["routes"]["direct_cidrs"])
        cfg = router.build_singbox_config(saved)
        inbounds = {item["type"]: item["listen_port"] for item in cfg["inbounds"]}
        self.assertEqual(inbounds, {"mixed": 10810, "redirect": 10812})
        self.assertTrue(any(r.get("protocol") == ["quic"] and r.get("outbound") == "block" for r in cfg["route"]["rules"]))
        self.assertTrue(any(r.get("domain_suffix") == [".ir"] and r.get("outbound") == "direct" for r in cfg["route"]["rules"]))
        self.assertNotIn("sentinel", self.output.getvalue())


if __name__ == "__main__":
    unittest.main()
