#!/usr/bin/env python3
"""Offline shell fixture; never connects to real ADB, a device or a network."""

import pathlib
import subprocess
import unittest

GUARD = pathlib.Path(__file__).with_name("verify_tv_offline_launch.sh").read_text()
FAKE = r'''
test_case=$1
shift
digest=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
package=ir.dicode.ping.tv
component=$package/com.v2ray.ang.ui.main.MainActivity
file=DicodePing-5.1.4-tv-universal.apk
path=/data/app/~~stuff/ir.dicode.ping.tv-hash==/base.apk
ANDROID_SERIAL=emulator-5554
[[ "$test_case" != "physical" ]] || ANDROID_SERIAL=1234-device
sleep() { :; }
cat() {
  test "$1" = tv-expected.sha256 || return 2
  echo "$digest  $file"
}
sha256sum() {
  [[ "$*" == "--strict -c tv-expected.sha256" ]] || return 2
  echo "$file: OK"
}
adb() {
  echo "FAKE ADB: $*" >&2
  case "$*" in
    "shell getprop ro.boot.qemu") echo 1 ;;
    "shell getprop ro.build.version.sdk") echo 36 ;;
    "shell getprop ro.product.cpu.abi") echo x86_64 ;;
    "shell getprop ro.build.characteristics")
      if [[ "$test_case" == "phone" ]]; then echo default; else echo tv; fi ;;
    "shell pm list features")
      if [[ "$test_case" != "no-feature" ]]; then echo feature:android.software.leanback; fi ;;
    "shell cmd connectivity airplane-mode enable") : ;;
    "shell settings get global airplane_mode_on") echo 1 ;;
    "shell dumpsys connectivity")
      if [[ "$test_case" == "network" ]]; then echo 'Active default network: 100'; else echo 'Active default network: none'; fi ;;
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
      if [[ "$test_case" == "wrong-activity" ]]; then echo 'No activity found'; else printf 'priority=0\n%s\n' "$component"; fi ;;
    "shell am start -W --user 0 -a android.intent.action.MAIN -c android.intent.category.LEANBACK_LAUNCHER -p $package") echo 'Status: ok' ;;
    "shell pidof $package") echo 14205 ;;
    "shell dumpsys activity activities")
      if [[ "$test_case" != "background" ]]; then echo "topResumedActivity= ActivityRecord{... $component t10}"; fi ;;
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
        r = run("ok")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("PASS Android 16 TV emulator", r.stdout)
        self.assertEqual(r.stderr.count("input keyevent KEYCODE_DPAD"), 4)
        self.assertIn("LEANBACK_LAUNCHER", r.stderr)

    def test_non_tv_or_networked_target_fails_before_install(self):
        for case in ("physical", "phone", "no-feature", "network", "baseline"):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertNotIn("install --no-streaming", r.stderr)
                if case == "physical":
                    self.assertNotIn("FAKE ADB", r.stderr)

    def test_wrong_bytes_split_or_intent_fails_before_launch(self):
        for case in ("wrong-bytes", "split", "wrong-activity"):
            with self.subTest(case=case):
                r = run(case)
                self.assertNotEqual(r.returncode, 0)
                self.assertNotIn("am start -W", r.stderr)

    def test_background_activity_is_not_success(self):
        r = run("background")
        self.assertNotEqual(r.returncode, 0)
        self.assertNotIn("input keyevent", r.stderr)
        self.assertNotIn("PASS Android 16 TV emulator", r.stdout)


if __name__ == "__main__":
    unittest.main()
