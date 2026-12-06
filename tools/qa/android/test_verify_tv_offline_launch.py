#!/usr/bin/env python3
"""Offline shell fixture; never connects to real ADB, a device or a network."""

import os
import pathlib
import subprocess
import unittest

GUARD = pathlib.Path(__file__).with_name("verify_tv_offline_launch.sh").read_text()
WRAPPER = pathlib.Path(__file__).with_name("run_tv_isolated_emulator.sh").read_text()
WORKER = pathlib.Path(__file__).with_name("run_tv_isolated_worker.sh").read_text()
FAKE = r'''
test_case=$1
shift
digest=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
package=ir.dicode.ping.tv
expected_component=$package/com.v2ray.ang.ui.main.MainActivity
file=DicodePing-5.1.4-tv-universal.apk
path=/data/app/~~stuff/ir.dicode.ping.tv-hash==/base.apk
exec 8>&2
ANDROID_SERIAL=emulator-5556
ANDROID_AVD_HOME=/fixture/avd
ANDROID_HOME=/fixture/sdk
DICODE_HOST_NETNS='net:[101]'
DICODE_TV_PROOF_NONCE=0123456789abcdef0123456789abcdef
if [[ "$test_case" == "missing-namespace" ]]; then unset DICODE_HOST_NETNS; fi
if [[ "$test_case" == "forged-token" ]]; then DICODE_HOST_NETNS='passed'; fi
readlink() {
  [[ "$1" == /proc/self/ns/net ]] || return 2
  if [[ "$test_case" == "same-namespace" ]]; then echo 'net:[101]'; else echo 'net:[102]'; fi
}
ip() {
  case "$*" in
    "-o link show")
      echo '1: lo: <LOOPBACK,UP,LOWER_UP> mtu 65536 state UNKNOWN'
      if [[ "$test_case" == "extra-link" ]]; then echo '2: eth0: <BROADCAST,UP> mtu 1500'; fi ;;
    "-4 route show table all")
      echo 'local 127.0.0.0/8 dev lo table local proto kernel scope host'
      if [[ "$test_case" == "bad-route" ]]; then echo '169.254.0.0/16 dev eth0 scope link'; fi ;;
    "-6 route show table all")
      echo 'local ::1 dev lo table local proto kernel metric 0'
      if [[ "$test_case" == "ipv6-route" ]]; then echo 'default via fe80::1 dev eth0 metric 1'; fi ;;
    *) return 2 ;;
  esac
}
[[ "$test_case" != "physical" ]] || ANDROID_SERIAL=1234-device
FAKE_ELAPSED=0
sleep() { FAKE_ELAPSED=$((FAKE_ELAPSED + 1)); }
timeout() { shift; "$@"; }
cat() {
  if [[ "$*" == "-- /fixture/avd/dicode-tv-514.avd/config.ini" ]]; then
    [[ "$test_case" != "host-missing" ]] || return 2
    if [[ "$test_case" == "host-tag" ]]; then echo tag.id=google_apis; else echo 'tag.id = android-tv'; fi
    if [[ "$test_case" == "host-profile" ]]; then echo hw.device.name=pixel; else echo hw.device.name=tv_1080p; fi
    if [[ "$test_case" == "host-image" ]]; then
      echo image.sysdir.1=system-images/android-36/google_apis/x86_64/
    elif [[ "$test_case" == "absolute-image" ]]; then
      echo image.sysdir.1=/fixture/sdk/system-images/android-36/android-tv/x86_64/
    else
      echo image.sysdir.1=system-images/android-36/android-tv/x86_64/
    fi
    if [[ "$test_case" == "ambiguous-config" ]]; then echo tag.id=android-tv; fi
    return 0
  fi
  test "$1" = tv-expected.sha256 || return 2
  echo "$digest  $file"
}
sha256sum() {
  [[ "$*" == "--strict -c tv-expected.sha256" ]] || return 2
  echo "$file: OK"
}
adb() {
  [[ "$1 $2" == '-P 5039' ]] || return 2
  shift 2
  echo "FAKE ADB: $*" >&8
  case "$*" in
    "shell getprop ro.boot.qemu") echo 1 ;;
    "shell getprop ro.build.version.sdk") echo 36 ;;
    "shell getprop ro.product.cpu.abi") echo x86_64 ;;
    "emu avd name")
      if [[ "$test_case" == "stale-console" ]]; then printf 'phone\nOK\n'; else printf 'dicode-tv-514\nOK\n'; fi ;;
    "shell getprop ro.build.characteristics")
      case "$test_case" in
        empty-property) : ;;
        old-tv-property) echo 'tv,emulator' ;;
        *) echo television ;;
      esac ;;
    "shell dumpsys uimode")
      case "$test_case" in
        phone) echo ' mCurUiMode=0x11 mUiModeLocked=false' ;;
        bad-mode) echo ' mCurUiMode=0x14 mUiModeLocked=false'; echo ' mCurUiMode=0x24' ;;
        *) echo ' mCurUiMode=0x24 mUiModeLocked=false' ;;
      esac ;;
    "shell pm list features")
      if [[ "$test_case" != "no-feature" ]]; then echo feature:android.software.leanback; fi ;;
    "shell cmd connectivity airplane-mode enable") : ;;
    "shell settings get global airplane_mode_on") echo 1 ;;
    "shell dumpsys connectivity")
      if [[ "$test_case" == "synthetic-ethernet" ]]; then echo 'Active default network: 100'; else echo 'Active default network: none'; fi ;;
    "shell pm list packages --user 0 $package")
      if [[ "$test_case" == "baseline" ]]; then echo "package:$package"; fi ;;
    "install --no-streaming $file") echo Success ;;
    "shell pm path --user 0 $package")
      echo "package:$path"
      if [[ "$test_case" == "split" ]]; then echo 'package:/data/app/test/split_x86.apk'; fi ;;
    "shell sha256sum $path")
      if [[ "$test_case" == "wrong-bytes" ]]; then echo "bad  $path"; else echo "$digest  $path"; fi ;;
    "shell dumpsys package $package") printf '  versionCode=55100400 minSdk=29 targetSdk=36\n  versionName=5.1.4\n' ;;
    "shell cmd package resolve-activity --brief --user 0 -a android.intent.action.MAIN -c android.intent.category.LEANBACK_LAUNCHER -p $package")
      case "$test_case" in
        empty-resolver) : ;;
        wrong-activity) printf 'priority=0\n%s\n' "$package/com.v2ray.ang.ui.OtherActivity" ;;
        no-resolver) echo 'No activity found' ;;
        *) printf 'priority=0\n%s\n' "$expected_component" ;;
      esac ;;
    "shell am start -W --user 0 -a android.intent.action.MAIN -c android.intent.category.LEANBACK_LAUNCHER -n $expected_component")
      case "$test_case" in
        launch-timeout) echo 'Status: timeout' ;;
        launch-denied) echo 'Error: Permission Denial PRIVATE_FIELD_NOT_FOR_LOGS' >&2; return 7 ;;
        launch-unresolved) echo 'Error: Activity not started, unable to resolve PRIVATE_FIELD_NOT_FOR_LOGS'; return 1 ;;
        ambiguous-status) printf 'Status: ok\nStatus: timeout\n' ;;
        *) echo 'Status: ok' ;;
      esac ;;
    "shell pidof $package") if [[ "$test_case" != "missing-process" ]]; then echo 14205; fi ;;
    "shell dumpsys activity top-resumed")
      echo 'ACTIVITY MANAGER TOP-RESUMED (dumpsys activity top-resumed)'
      current_pkg=$package
      current_component=$expected_component
      current_state=RESUMED
      if [[ "$test_case" == "background" || ("$test_case" == "delay" && "$FAKE_ELAPSED" -lt 2) ||
            ("$test_case" == "background-after-key" && "$stage" == after-dpad) ]]; then
        current_pkg=com.android.tv.launcher
        current_component=com.android.tv.launcher/.HomeActivity
      fi
      if [[ "$test_case" == "wrong-component" ]]; then current_component="$package/com.v2ray.ang.ui.OtherActivity"; fi
      if [[ "$test_case" == "paused" ]]; then current_state=PAUSED; fi
      printf 'packageName=%s processName=%s\n' "$current_pkg" "$current_pkg"
      printf 'mActivityComponent=%s\n' "$current_component"
      printf 'state=%s delayedResume=false finishing=false\n' "$current_state"
      echo 'intent=PRIVATE_FIELD_MUST_NOT_LEAK'
      if [[ "$test_case" == "ambiguous-resumed" ]]; then echo "state=RESUMED delayedResume=false finishing=false"; fi ;;
    "shell input keyevent KEYCODE_DPAD_"*) : ;;
    "uninstall $package") echo Success ;;
    *) echo "Unexpected command: $*" >&2; return 2 ;;
  esac
}
'''


def run(case):
    return subprocess.run(
        ["bash", "-s", "--", case, "."],
        input=FAKE + GUARD,
        capture_output=True, text=True, timeout=10,
    )


class TvLaunchFixture(unittest.TestCase):
    def test_exact_package_leanback_start_and_four_dpad_inputs(self):
        for case in ("ok", "absolute-image", "old-tv-property", "empty-property", "synthetic-ethernet", "delay"):
            with self.subTest(case=case):
                r = run(case)
                self.assertEqual(r.returncode, 0, r.stderr)
                self.assertIn("PASS Android 16 TV emulator", r.stdout)
                self.assertEqual(r.stderr.count("input keyevent KEYCODE_DPAD"), 4)
                self.assertIn("LEANBACK_LAUNCHER", r.stderr)

    def test_non_tv_or_networked_target_fails_before_install(self):
        for case in (
            "physical", "phone", "no-feature", "baseline", "stale-console",
            "host-missing", "host-tag", "host-image", "host-profile", "bad-mode", "ambiguous-config",
        ):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertNotIn("install --no-streaming", r.stderr)
                if case == "physical":
                    self.assertNotIn("FAKE ADB", r.stderr)

    def test_namespace_guard_fails_before_using_adb(self):
        for case in ("missing-namespace", "forged-token", "same-namespace", "extra-link", "bad-route", "ipv6-route"):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertIn("loopback-only host network namespace", r.stderr)
                self.assertNotIn("FAKE ADB", r.stderr)

    def test_wrong_bytes_split_or_intent_fails_before_launch(self):
        for case in ("wrong-bytes", "split", "wrong-activity", "empty-resolver", "no-resolver"):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertNotIn("am start -W", r.stderr)

    def test_wrong_or_ambiguous_resumed_state_fails_closed(self):
        for case in ("background", "missing-process", "wrong-component", "paused", "ambiguous-resumed"):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertNotIn("input keyevent", r.stderr)
                self.assertIn("TV did not stay top-resumed during initial-launch", r.stderr)
                self.assertNotIn("DICODE_TV_QA_RECEIPT_V1", r.stdout)
                self.assertNotIn("PRIVATE_FIELD_MUST_NOT_LEAK", r.stdout + r.stderr)

    def test_dpad_background_and_launcher_timeout_do_not_pass(self):
        r = run("background-after-key")
        self.assertNotEqual(r.returncode, 0)
        self.assertEqual(r.stderr.count("input keyevent KEYCODE_DPAD"), 4)
        self.assertIn("TV did not stay top-resumed during after-dpad", r.stderr)
        self.assertNotIn("DICODE_TV_QA_RECEIPT_V1", r.stdout)
        r = run("launch-timeout")
        self.assertNotEqual(r.returncode, 0)
        self.assertIn("selected Leanback component did not launch successfully", r.stderr)
        self.assertIn("exit=0 result=status-timeout", r.stdout)
        self.assertNotIn("dumpsys activity top-resumed", r.stderr)

    def test_selected_component_only_and_categorical_failure(self):
        r = run("ok")
        self.assertIn("-c android.intent.category.LEANBACK_LAUNCHER -n ir.dicode.ping.tv/com.v2ray.ang.ui.main.MainActivity", r.stderr)
        self.assertEqual(r.stderr.count("am start -W"), 1)
        for case, classification in (
            ("launch-denied", "exit=7 result=permission-denied"),
            ("launch-unresolved", "exit=1 result=intent-not-resolved"),
            ("ambiguous-status", "exit=0 result=status-ok"),
        ):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertIn(classification, r.stdout)
                self.assertEqual(r.stderr.count("am start -W"), 1)
                self.assertNotIn("PRIVATE_FIELD_NOT_FOR_LOGS", r.stdout + r.stderr)
                self.assertNotIn("DICODE_TV_QA_RECEIPT_V1", r.stdout)



WORKER_FAKE = r'''
test_case=$1
shift
exec 3>&2
DICODE_HOST_NETNS='net:[101]'
readlink() { echo 'net:[102]'; }
id() { echo 1234; }
adb() {
  echo "WORKER ADB: $*" >&3
  case "$*" in
    "-P 5039 start-server")
      [[ "$test_case" != "server-fails" ]] ;;
    "-P 5039 shell getprop sys.boot_completed")
      if [[ "$test_case" == "quick-boot" ]]; then echo 1; elif [[ "$test_case" == "timeout" ]]; then echo 0; fi ;;
    "-P 5039 emu kill"|"-P 5039 kill-server") : ;;
    "-P 5039 shell input keyevent 82")
      command cat >/dev/null
      echo "WORKER input keyevent consumed stdin" >&3 ;;
    *) return 2 ;;
  esac
}
timeout() {
  shift
  if [[ "$test_case" == "timeout" && "$*" == *sys.boot_completed ]]; then
    # Called via capture: not sufficient to update parent's $SECONDS.
    echo "WORKER boot not complete" >&2
  fi
  "$@"
}
sleep() {
  if [[ "$1" == 2 ]]; then SECONDS=$((SECONDS + 301)); fi
}
emulator() {
  if [[ "$test_case" == "boot-fails" ]]; then return 14; fi
  # The worker must terminate a guest that does not honor 'adb emu kill'.
  exec /bin/sleep 100
}
bash() {
  echo "WORKER QA: $*" >&2
  test "$test_case" = "quick-boot"
}
'''


class TvNamespaceWorkerFixture(unittest.TestCase):
    def worker(self, case):
        worker = WORKER.split("\nboot)\n", 1)[1].split("\n  ;;\n", 1)[0]
        # Replace only the emulator log location, avoiding filesystem writes.
        worker = worker.replace('>"$input/tv-emulator.log"', '>/dev/null')
        worker = worker.replace('tail -n 40 "$input/tv-emulator.log" >&2', 'true')
        return subprocess.run(
            ["bash", "-c", WORKER_FAKE + worker, "worker-test", case, ".", "."],
            input="stdin that the fake ADB command can consume\n",
            capture_output=True, text=True, timeout=10,
        )

    def test_worker_bootstrap_and_cleanup(self):
        r = self.worker("quick-boot")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("WORKER QA:", r.stderr)
        self.assertIn("input keyevent consumed stdin", r.stderr)
        self.assertIn("5039 emu kill", r.stderr)
        self.assertIn("5039 kill-server", r.stderr)

    def test_worker_cleans_up_without_qa_on_fail_or_timeout(self):
        for case in ("server-fails", "boot-fails", "timeout"):
            with self.subTest(case=case):
                r = self.worker(case)
                self.assertNotEqual(r.returncode, 0, r.stderr)
                self.assertNotIn("WORKER QA:", r.stderr)
                self.assertIn("5039 kill-server", r.stderr)
                if case != "server-fails":
                    self.assertIn("isolated emulator did not boot", r.stderr)
                    self.assertIn("5039 emu kill", r.stderr)

class TvReceiptFixture(unittest.TestCase):
    def test_outer_requires_one_exact_current_receipt(self):
        challenge = "DICODE_TV_QA_RECEIPT_V1 " + "1" * 32 + " " + "2" * 64
        forged = "DICODE_TV_QA_RECEIPT_V1 " + "f" * 32 + " " + "2" * 64
        wrong_digest = "DICODE_TV_QA_RECEIPT_V1 " + "1" * 32 + " " + "e" * 64
        body = WRAPPER.split("# Successful emulator boot", 1)[1].split("\n", 1)[1]
        cases = {
            "missing": ("booted\n", False), "forged": (forged + "\n", False),
            "wrong-digest": (wrong_digest + "\n", False),
            "duplicate": ((challenge + "\n") * 2, False),
            "mixed": (challenge + "\n" + forged + "\n", False),
            "exact": ("booted\n" + challenge + "\n", True),
        }
        for label, (content, passed) in cases.items():
            with self.subTest(case=label):
                fd = os.memfd_create("virtual-tv-proof")
                try:
                    os.write(fd, content.encode())
                    os.lseek(fd, 0, os.SEEK_SET)
                    r = subprocess.run(
                        ["bash", "-c", 'receipt="$1"; evidence="$2"; set -euo pipefail\n' + body,
                         "receipt-test", challenge, f"/proc/self/fd/{fd}"],
                        capture_output=True, text=True, timeout=10, pass_fds=(fd,),
                    )
                    self.assertEqual(r.returncode == 0, passed, r.stderr)
                    self.assertEqual("receipt verified" in r.stdout, passed)
                finally:
                    os.close(fd)


if __name__ == "__main__":
    unittest.main()
