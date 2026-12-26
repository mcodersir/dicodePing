#!/usr/bin/env python3
"""Exercise RouterOS status with isolated local state, not a provider account."""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch, call
import sys
import os
import types
# On Windows the isolated fixture can test all logic except Linux file locking.
if sys.platform == 'win32':
    sys.modules.setdefault('fcntl', types.SimpleNamespace(flock=lambda *_: None, LOCK_EX=2, LOCK_UN=8, LOCK_SH=1, LOCK_NB=4))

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
        self.enterContext(patch.object(router, "check_config"))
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
            connect.assert_has_calls([call(("127.0.0.1", 10810), timeout=1), call(("127.0.0.1", 10812), timeout=1)])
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
        self.assertTrue(any(r.get("protocol") == ["quic"] and r.get("action") == "reject" for r in cfg["route"]["rules"]))
        self.assertTrue(any(r.get("domain_suffix") == [".ir"] and r.get("outbound") == "direct" for r in cfg["route"]["rules"]))
        self.assertNotIn("sentinel", self.output.getvalue())

    def test_transparent_status_checks_10812_only(self):
        self.configure()
        settings = json.loads(router.SETTINGS.read_text())
        settings["routes"] = {"mode": "transparent"}
        router.SETTINGS.write_text(json.dumps(settings))
        with patch.object(router.socket, "create_connection", return_value=contextlib.nullcontext()) as connect:
            self.assertEqual(router.status(), 0)
            connect.assert_called_once_with(("127.0.0.1", 10812), timeout=1)

    def test_monitor_probe_is_opt_in_and_explicit(self):
        with patch.object(router, "status", return_value=0), patch.object(router, "probe_upstream", return_value=False) as probe:
            self.assertEqual(router.monitor(), 0)
            probe.assert_not_called()
            self.assertEqual(router.monitor(True), 1)
            probe.assert_called_once()

    def test_invalid_import_and_validation_failure_do_not_change_settings(self):
        self.configure()
        original = router.SETTINGS.read_bytes()
        path = router.DATA / "routes.json"
        path.write_text('{"direct_domains":["not a domain"]}')
        with self.assertRaises(ValueError):
            router.import_routes(path)
        path.write_text('{"mode":"proxy","direct_domains":["example.org"]}')
        with patch.object(router, "check_config", side_effect=RuntimeError("invalid core config")):
            with self.assertRaises(RuntimeError):
                router.import_routes(path)
        self.assertEqual(router.SETTINGS.read_bytes(), original)
        router.import_routes(path)
        self.assertEqual(json.loads(router.SETTINGS.read_text())["routes"]["mode"], "proxy")

    def test_modern_schema_accepted_by_actual_core(self):
        if not os.environ.get("DICODE_ROUTER_TEST_SINGBOX"):
            self.skipTest("set DICODE_ROUTER_TEST_SINGBOX to native sing-box")
        self.configure()
        settings = json.loads(router.SETTINGS.read_text())
        for mode in ("proxy", "transparent", "both"):
            settings["routes"] = {"mode": mode, "block_domains": ["example.org"], "iran_direct": True}
            config = router.build_singbox_config(settings)
            path = router.DATA / "core.json"
            path.write_text(json.dumps(config))
            run = router.subprocess.run([os.environ["DICODE_ROUTER_TEST_SINGBOX"], "check", "-c", str(path)], capture_output=True, text=True)
            self.assertEqual(run.returncode, 0, run.stderr)

    def test_actual_mixed_http_and_socks_auth_loopback(self):
        if not os.environ.get("DICODE_ROUTER_TEST_SINGBOX"):
            self.skipTest("set DICODE_ROUTER_TEST_SINGBOX to native sing-box")
        import base64
        import http.server
        import socket
        import threading
        import time

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                self.send_response(204)
                self.end_headers()
            def log_message(self, *_):
                pass

        # No external traffic: target and proxy listen only on loopback.
        server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.addCleanup(server.server_close)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        self.addCleanup(server.shutdown)
        with socket.socket() as reserve:
            reserve.bind(("127.0.0.1", 0))
            port = reserve.getsockname()[1]
        target = server.server_address[1]
        cfg = router.build_singbox_config({"user": "test", "password": "fixture-local-password",
                                          "routes": {"mode": "proxy"}})
        cfg["inbounds"][0].update(listen="127.0.0.1", listen_port=port)
        path = router.DATA / "test-mixed.json"
        path.write_text(json.dumps(cfg))
        child = router.subprocess.Popen([os.environ["DICODE_ROUTER_TEST_SINGBOX"], "run", "-c", str(path)],
                                        stdout=router.subprocess.DEVNULL, stderr=router.subprocess.DEVNULL)
        self.addCleanup(router.stop_process, child)
        for _ in range(40):
            if router.port_ready(port):
                break
            self.assertIsNone(child.poll(), "sing-box exited")
            time.sleep(0.05)
        else:
            self.fail("proxy did not start")

        with socket.create_connection(("127.0.0.1", port), timeout=3) as sock:
            request = f"GET http://127.0.0.1:{target}/ HTTP/1.1\r\nHost: 127.0.0.1:{target}\r\nConnection: close\r\n\r\n"
            sock.sendall(request.encode())
            self.assertIn(b"407", sock.recv(4096))
        with socket.create_connection(("127.0.0.1", port), timeout=3) as sock:
            credentials = base64.b64encode(b"test:fixture-local-password").decode()
            request = f"GET http://127.0.0.1:{target}/ HTTP/1.1\r\nHost: 127.0.0.1:{target}\r\nProxy-Authorization: Basic {credentials}\r\nConnection: close\r\n\r\n"
            sock.sendall(request.encode())
            self.assertIn(b"204", sock.recv(4096))
        with socket.create_connection(("127.0.0.1", port), timeout=3) as sock:
            sock.sendall(bytes([5, 1, 2]))
            self.assertEqual(sock.recv(2), bytes([5, 2]))
            user, password = b"test", b"fixture-local-password"
            sock.sendall(bytes([1, len(user)]) + user + bytes([len(password)]) + password)
            self.assertEqual(sock.recv(2), bytes([1, 0]))
            sock.sendall(bytes([5, 1, 0, 1, 127, 0, 0, 1]) + target.to_bytes(2, "big"))
            with sock.makefile("rb") as stream:
                self.assertEqual(stream.read(4)[:2], bytes([5, 0]))
                # sing-box responds with an IPv4 bind address for this loopback connection.
                stream.read(6)
                sock.sendall(b"GET / HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n")
                self.assertIn(b"204", stream.readline(1024))

    def test_installer_boot_and_disk_guards(self):
        web = source.parents[2] / "web"
        for name in ("DicodePing-5.1.96-WinBox.rsc", "DicodePing-5.1.96-WinBox-Upgrade.rsc"):
            script = (web / name).read_text()
            self.assertIn("start-on-boot=yes", script)
            self.assertNotIn(':local storage "disk1"', script)
            self.assertIn('where type="disk"', script)
            self.assertIn('matches != 1', script)
            self.assertIn('DicodePing-5.1.96-routeros-', script)
            self.assertNotIn('DicodePing-5.1.95-routeros-', script)
            self.assertIn('and stopped=yes', script)
            self.assertIn('and running=yes', script)
            self.assertNotRegex(script, r'/container/get\s+\$\w+\s+status')
            self.assertLess(script.index('/ip/dns/get servers'), script.index('/container/add'))
            self.assertIn('/ip/dns/get dynamic-servers', script)
            if 'Upgrade' in name:
                self.assertIn('dicode-fox-root-5.1.96-next', script)
                self.assertLess(script.index('Existing /data directory cannot be verified'), script.index('/container/remove'))

    def test_release_installer_versioned_copy_and_upgrade_help(self):
        for suffix in ('WinBox.rsc', 'WinBox-Upgrade.rsc'):
            web = source.parents[2] / 'web'
            prior = (web / f'DicodePing-5.1.95-{suffix}').read_text()
            current = (web / f'DicodePing-5.1.96-{suffix}').read_text()
            self.assertEqual(current, prior.replace('5.1.95', '5.1.96'))
        self.assertEqual(router.upgrade_info(), 0)
        self.assertIn('DicodePing-5.1.96-WinBox-Upgrade.rsc verbose=yes dry-run', self.output.getvalue())
        self.assertNotIn('5.1.95', self.output.getvalue())


if __name__ == "__main__":
    unittest.main()
