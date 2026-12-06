#!/usr/bin/env bash
# Synthetic package only; no production app, official signer, or network endpoints.
set -euo pipefail

mode=${1:-run}
case "$mode" in
  run|build-only|consent) ;;
  *) echo 'Usage: android-optional-split-runtime.sh [run|build-only|consent]' >&2; exit 2 ;;
esac
android_home=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-/usr/local/lib/android/sdk}}
tools=${DICODE_TEST_ANDROID_TOOLS:-"$android_home/build-tools/37.0.0"}
platform=${DICODE_TEST_ANDROID_JAR:-"$android_home/platforms/android-37.0/android.jar"}
work=$(mktemp -d)
fixture_source="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/android-optional-split-runtime/ConsentActivity.java.in"
# Unique, unshared package ID: no prerequisite uninstall and cleanup only our own fixture.
package="ir.dicode.fixture.split.p$(python3 -c 'import secrets; print(secrets.token_hex(8))')"
split=dicode_fixture_engine
installed=0
serial=''
device() { adb -s "$serial" "$@"; }
cleanup() {
  if [[ "$installed" == 1 ]]; then
    device shell rm -f "/sdcard/$package-window.xml" >/dev/null 2>&1 || true
    device uninstall "$package" >/dev/null 2>&1 || true
  fi
  rm -rf -- "$work"
}
trap cleanup EXIT

if [[ "$mode" != build-only ]]; then
  serial=${ANDROID_SERIAL:-$(adb devices | awk '/^emulator-[0-9]+[[:space:]]+device([[:space:]]|$)/ { print $1 }')}
  [[ "$serial" =~ ^emulator-[0-9]+$ ]]
  [[ "$(device shell getprop ro.kernel.qemu | tr -d '\r')" == 1 ]]
  api=$(device shell getprop ro.build.version.sdk | tr -d '\r')
  [[ "$api" == 28 || "$api" == 29 || "$api" == 36 ]]
  abi=$(device shell getprop ro.product.cpu.abi | tr -d '\r')
  [[ "$abi" == x86_64 ]]
fi

# Interpreter matches Android's x86_64 loader; no C library, calls or imports.
# These fixtures return distinct constants and never open sockets or files.
cat >"$work/fixture.S" <<'ASM'
.text
.global _start
.type _start,@function
_start:
    mov $60, %eax
    mov $FIXTURE_EXIT, %edi
    syscall
.size _start, .-_start
.section .note.GNU-stack,"",@progbits
ASM
make_elf() {
  cc -nostdlib -pie -Wl,--dynamic-linker=/system/bin/linker64 -Wl,-z,max-page-size=16384 \
    -DFIXTURE_EXIT="$1" "$work/fixture.S" -o "$2"
}
make_elf 21 "$work/libfixturebase.so"
make_elf 45 "$work/libfixtureengine.so"
readelf -l "$work/libfixtureengine.so" | grep -q '/system/bin/linker64'

cat >"$work/Probe.java" <<EOFJ
package $package;

import android.app.Instrumentation;
import android.content.Context;
import android.content.pm.PackageInfo;
import android.os.Bundle;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.concurrent.TimeUnit;

public final class Probe extends Instrumentation {
    private Bundle parameters;
    @Override public void onCreate(Bundle args) { super.onCreate(args); parameters = args; start(); }

    @SuppressWarnings("deprecation")
    @Override public void onStart() {
        Bundle report = new Bundle();
        try {
            Context context = getTargetContext();
            PackageInfo app = context.getPackageManager().getPackageInfo(context.getPackageName(), 0);
            String phase = parameters.getString("phase");
            String marker = "fixture-config-retained:" + context.getPackageName();
            File config = new File(context.getFilesDir(), "sample-config.txt");
            if ("init".equals(phase)) {
                if (config.exists()) throw new AssertionError("fixture package collided");
                Files.write(config.toPath(), marker.getBytes(StandardCharsets.US_ASCII));
            }
            if (!Files.isRegularFile(config.toPath()) || !marker.equals(
                new String(Files.readAllBytes(config.toPath()), StandardCharsets.US_ASCII)))
                throw new AssertionError("saved fixture config was not retained");

            boolean installed = app.splitNames != null && Arrays.asList(app.splitNames).contains("$split");
            boolean expected = "installed".equals(phase);
            if (installed != expected) throw new AssertionError("unexpected installed split state");
            int version = Integer.parseInt(parameters.getString("version"));
            if (app.versionCode != version) throw new AssertionError("unexpected base version");
            File nativeDir = new File(context.getApplicationInfo().nativeLibraryDir).getCanonicalFile();
            File baseApk = new File(context.getApplicationInfo().sourceDir).getCanonicalFile();
            if (!nativeDir.toPath().startsWith(baseApk.getParentFile().toPath()) ||
                nativeDir.toPath().startsWith(context.getFilesDir().toPath()))
                throw new AssertionError("native dir is not package-owned install storage");
            verify(nativeDir, "libfixturebase.so", 21);
            File optional = new File(nativeDir, "libfixtureengine.so");
            if (expected) {
                verify(nativeDir, "libfixtureengine.so", 45);
                try (java.io.InputStream asset = context.getAssets().open("fixture-engine.txt")) {
                    if (asset.read() != 'F') throw new AssertionError("split asset not visible");
                }
            } else if (optional.exists()) throw new AssertionError("removed split native payload remains");
            report.putString("stream", "PASS_SPLIT_RUNTIME:" + phase + ":" + version + "\n");
            finish(-1, report);
        } catch (Exception | AssertionError error) {
            report.putString("stream", "FAIL_SPLIT_RUNTIME:" + error + "\n");
            finish(1, report);
        }
    }

    private static void verify(File nativeDir, String name, int expected) throws Exception {
        File executable = new File(nativeDir, name);
        if (!executable.getCanonicalFile().equals(executable) || !executable.isFile() ||
            !executable.canExecute()) throw new AssertionError("no package extracted executable: " + name);
        Process child = new ProcessBuilder(executable.getPath()).start();
        try {
            if (!child.waitFor(5, TimeUnit.SECONDS) || child.exitValue() != expected)
                throw new AssertionError("package executable did not return expected result: " + name);
        } finally { child.destroyForcibly(); }
    }
}
EOFJ

mkdir "$work/classes" "$work/dex"
sed "s/@PACKAGE@/$package/g" "$fixture_source" >"$work/ConsentActivity.java"
javac --release 11 -Werror -cp "$platform" -d "$work/classes" "$work/Probe.java" "$work/ConsentActivity.java"
find "$work/classes" -name '*.class' -print0 | xargs -0 "$tools/d8" --min-api 28 --lib "$platform" --output "$work/dex"

for role in trusted foreign; do
  keytool -genkeypair -keystore "$work/$role.p12" -storepass fixture-only -keypass fixture-only \
    -alias fixture -keyalg RSA -keysize 2048 -validity 10 -dname "CN=Disposable $role Split Probe" >/dev/null 2>&1
done

make_apk() {
  local kind=$1 version=$2 role=$3 name=$4 attrs app instrumentation library permission
  case "$kind" in
    base)
      attrs=''
      app="android:hasCode=\"true\" android:extractNativeLibs=\"true\" android:allowBackup=\"false\" android:label=\"Offline Dicode Split Test\""
      app="$app><activity android:name=\"$package.ConsentActivity\" android:exported=\"true\"/></application"
      permission="<uses-permission android:name=\"android.permission.REQUEST_INSTALL_PACKAGES\"/>"
      permission="$permission<permission android:name=\"$package.PRIVATE_FIXTURE_INSTALL_CALLBACK\" android:protectionLevel=\"signature\"/>"
      permission="$permission<uses-permission android:name=\"$package.PRIVATE_FIXTURE_INSTALL_CALLBACK\"/>"
      instrumentation="<instrumentation android:name=\"$package.Probe\" android:targetPackage=\"$package\"/>"
      library=libfixturebase.so
      ;;
    split)
      attrs="split=\"$split\" android:isFeatureSplit=\"true\""
      app='android:hasCode="false"'
      instrumentation=''
      permission=''
      library=libfixtureengine.so
      ;;
    *) return 2 ;;
  esac
  local close_app='/>'
  [[ "$kind" != base ]] || close_app='>'
  cat >"$work/AndroidManifest.xml" <<EOFM
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="$package"
    android:versionCode="$version" android:versionName="$version.0" $attrs>
    <uses-sdk android:minSdkVersion="28" android:targetSdkVersion="36"/>
    $permission
    <application $app$close_app
    $instrumentation
</manifest>
EOFM
  "$tools/aapt2" link -I "$platform" --manifest "$work/AndroidManifest.xml" -o "$work/$name.raw.apk"
  python3 - "$work" "$name" "$kind" "$library" <<'PY'
from pathlib import Path
import sys
from zipfile import ZipFile, ZIP_STORED
work, name, kind, library = Path(sys.argv[1]), *sys.argv[2:]
with ZipFile(work / (name + ".raw.apk"), "a", compression=ZIP_STORED) as apk:
    apk.write(work / library, "lib/x86_64/" + library)
    if kind == "base":
        apk.write(work / "dex/classes.dex", "classes.dex")
        version = name.removeprefix("base")
        apk.write(work / ("split" + version + ".apk"), "assets/signed-fixture-split.apk")
    else:
        apk.writestr("assets/fixture-engine.txt", "FIXTURE")
PY
  "$tools/zipalign" -P 16 -f 4 "$work/$name.raw.apk" "$work/$name.aligned.apk"
  "$tools/apksigner" sign --ks "$work/$role.p12" --ks-pass pass:fixture-only \
    --v1-signing-enabled false --v2-signing-enabled true --v3-signing-enabled true \
    --out "$work/$name.apk" "$work/$name.aligned.apk"
  "$tools/zipalign" -c -P 16 4 "$work/$name.apk"
  "$tools/apksigner" verify --min-sdk-version 28 "$work/$name.apk"
  "$tools/aapt2" dump badging "$work/$name.apk" >"$work/$name.badging"
  grep -Fq "package: name='$package' versionCode='$version'" "$work/$name.badging"
  grep -Fxq "native-code: 'x86_64'" "$work/$name.badging"
  grep -Fxq "minSdkVersion:'28'" "$work/$name.badging"
  if [[ "$kind" == split ]]; then
    grep -Fq "split='$split'" "$work/$name.badging"
  fi
}
make_apk split 1 trusted split1
make_apk split 2 trusted split2
make_apk base 1 trusted base1
make_apk base 2 trusted base2
make_apk split 1 foreign wrong-signer
cert_digest() {
  "$tools/apksigner" verify --min-sdk-version 28 --print-certs "$1" |
    awk '/certificate SHA-256 digest:/ { print $NF }' | sort -u
}
[[ "$(cert_digest "$work/base1.apk")" == "$(cert_digest "$work/split1.apk")" ]]
[[ "$(cert_digest "$work/base1.apk")" != "$(cert_digest "$work/wrong-signer.apk")" ]]
echo "PASS synthetic Android split package metadata, independent signer, and 16 KiB package alignment"
if [[ "$mode" == build-only ]]; then exit 0; fi

probe() {
  local phase=$1 version=$2
  device shell am force-stop "$package"
  local result
  result=$(device shell am instrument -w -e phase "$phase" -e version "$version" "$package/$package.Probe")
  printf '%s\n' "$result"
  grep -Fq "PASS_SPLIT_RUNTIME:$phase:$version" <<<"$result"
  ! grep -Fq 'FAIL_SPLIT_RUNTIME' <<<"$result"
}
with_split() { device install-multiple -r -p "$package" "$1"; }
rejected() {
  local apk=$1 hint=$2 result
  if result=$(with_split "$apk" 2>&1); then
    printf 'Unexpected partial install success: %s\n' "$result" >&2
    return 1
  fi
  printf '%s\n' "$result"
  grep -Eiq "$hint" <<<"$result"
}
remove_split() {
  local result
  result=$(device shell pm uninstall "$package" "$split")
  grep -Fq "Success" <<<"$result"
}
consent_logs() {
  device logcat -d -s DicodeSplitConsent:I '*:S' | tr -d '\r' | grep -F "$package $1 " || true
}

wait_consent_log() {
  local attempt=$1 marker=$2 logs i
  for ((i=0; i<55; i++)); do
    logs=$(consent_logs "$attempt")
    if grep -Fq 'FAIL_' <<<"$logs"; then printf '%s\n' "$logs" >&2; return 1; fi
    if grep -Fq "$package $attempt $marker" <<<"$logs"; then
      printf '%s\n' "$logs"
      return 0
    fi
    sleep 1
  done
  printf '%s\n' "$logs" >&2
  echo "Timed out waiting for $marker" >&2
  return 1
}

split_exists() {
  device shell pm path "$package" | grep -q "split_$split.apk"
}

click_system_button() {
  local system_app=$1 action=$2 coordinates i x y xml="/sdcard/$package-window.xml"
  for ((i=0; i<12; i++)); do
    device shell rm -f "$xml" >/dev/null
    if ! device shell uiautomator dump "$xml" >/dev/null 2>&1 ||
        ! device exec-out cat "$xml" >"$work/current-window.xml"; then
      sleep 1
      continue
    fi
    if coordinates=$(python3 - "$work/current-window.xml" "$system_app" "$action" <<'PYUI'
import re
import sys
import xml.etree.ElementTree as ET
path, system_app, action = sys.argv[1:]
root = ET.parse(path).getroot()
matches = []
buttons = {"install": {"ok_button", "install_button", "confirm_button", "button1"},
           "cancel": {"cancel_button", "button2"}}
labels = {"install": {"install", "update"}, "cancel": {"cancel"}}
for node in root.iter("node"):
    if (node.get("package") != system_app or node.get("enabled") != "true" or
            node.get("clickable") != "true" or
            node.get("resource-id", "").rsplit("/", 1)[-1] not in buttons[action] or
            node.get("text", "").strip().lower() not in labels[action]):
        continue
    bounds = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", node.get("bounds", ""))
    if bounds:
        x1, y1, x2, y2 = map(int, bounds.groups())
        if x1 < x2 and y1 < y2:
            matches.append(((x1+x2)//2, (y1+y2)//2))
if len(matches) != 1:
    raise SystemExit(1)
print(*matches[0])
PYUI
    ); then
      read -r x y <<<"$coordinates"
      device shell input tap "$x" "$y"
      echo "PASS framework installer displayed and $action was selected ($system_app)"
      return 0
    fi
    sleep 1
  done
  echo "No confirmed $action button from foreground system installer $system_app" >&2
  return 1
}

exercise_consent() {
  local action=$1 attempt logs system_app i
  attempt=$(python3 -c 'import secrets; print(secrets.token_hex(16))')
  device shell am start -W -n "$package/.ConsentActivity" --es fixture-attempt "$attempt"
  logs=$(wait_consent_log "$attempt" PENDING_SYSTEM)
  printf '%s\n' "$logs"
  system_app=$(awk -v prefix="$package $attempt PENDING_SYSTEM" 'index($0, prefix) {print $NF}' <<<"$logs")
  [[ "$system_app" =~ ^[a-zA-Z0-9._]+$ && "$system_app" != "$package" ]]
  if split_exists; then echo 'Split materialized before user confirmed' >&2; return 1; fi
  click_system_button "$system_app" "$action"
  if [[ "$action" == cancel ]]; then
    wait_consent_log "$attempt" DECLINED
    if split_exists; then echo 'Decline still installed split' >&2; return 1; fi
    probe absent 1
  else
    # Installing a split can kill its host package. Commit plus next-launch
    # metadata, owned executable and saved config is definitive; a live
    # STATUS_SUCCESS receiver is not required on that replaced process.
    for ((i=0; i<55; i++)); do
      if split_exists; then probe installed 1; return 0; fi
      logs=$(consent_logs "$attempt")
      if grep -Fq 'FAIL_' <<<"$logs"; then printf '%s\n' "$logs" >&2; return 1; fi
      sleep 1
    done
    echo 'Approved installation did not produce the package-owned split' >&2
    return 1
  fi
}

device install "$work/base1.apk"
installed=1
probe init 1
if [[ "$mode" == consent ]]; then
  # Only the disposable test app can bypass the separate unknown-source
  # settings screen; PackageInstaller still requires the real system button.
  device shell appops set "$package" REQUEST_INSTALL_PACKAGES allow
  exercise_consent cancel
  exercise_consent install
  echo "PASS Android API $api offline in-app PackageInstaller cancel/accept; config and native retained"
  exit 0
fi
rejected "$work/wrong-signer.apk" 'signature|certificate|signing'
probe absent 1
rejected "$work/split2.apk" 'version'
probe absent 1
with_split "$work/split1.apk"
probe installed 1
# Force-stop and instrumentation reentry prove a second clean process sees both config and split.
probe installed 1
remove_split
probe absent 1
with_split "$work/split1.apk"
probe installed 1
# Updating to the next normal monolithic APK removes incompatible older feature splits.
device install -r "$work/base2.apk"
probe absent 2
rejected "$work/split1.apk" 'version'
with_split "$work/split2.apk"
probe installed 2
echo "PASS Android API $api package install/restart/remove/upgrade; adb only, not installer consent UI"
