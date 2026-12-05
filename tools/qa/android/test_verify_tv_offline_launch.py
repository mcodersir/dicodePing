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
ANDROID_SERIAL=emulator-5556
ANDROID_AVD_HOME=/fixture/avd
ANDROID_HOME=/fixture/sdk
[[ "$test_case" != "physical" ]] || ANDROID_SERIAL=1234-device
sleep() { :; }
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
  echo "FAKE ADB: $*" >&2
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
        for case in ("ok", "absolute-image", "old-tv-property", "empty-property"):
            with self.subTest(case=case):
                r = run(case)
                self.assertEqual(r.returncode, 0, r.stderr)
                self.assertIn("PASS Android 16 TV emulator", r.stdout)
                self.assertEqual(r.stderr.count("input keyevent KEYCODE_DPAD"), 4)
                self.assertIn("LEANBACK_LAUNCHER", r.stderr)

    def test_non_tv_or_networked_target_fails_before_install(self):
        for case in (
            "physical", "phone", "no-feature", "network", "baseline", "stale-console",
            "host-missing", "host-tag", "host-image", "host-profile", "bad-mode", "ambiguous-config",
        ):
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
