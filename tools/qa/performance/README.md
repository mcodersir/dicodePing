# Offline development-fixture performance checks

No signed release, physical hardware, live VPN, UI frame pacing, or battery
certification is implied. Collect comparable results with matching build, host,
ABI, sample count and case. No personal profiles, route reports, or fixture logs
are retained. The checked in harness was reconstructed from the prior tested
design; copied measurements below retain that historical provenance.

## Desktop (Linux headless)

Build the existing Release `DicodeUi.Smoke.dll`. Python 3.11+, Linux user/network
namespaces and dotnet are required:

```sh
python3 tools/qa/performance/offline.py desktop --fixture /path/to/DicodeUi.Smoke.dll --runs 3
python3 tools/qa/performance/offline.py desktop --fixture /path/to/DicodeUi.Smoke.dll --runs 1 --trace-network
```

The child starts with a fresh temporary profile and verifies a new network
namespace with only loopback before opening the fixture. The optional strace
lane counts IPv4/IPv6 address-bearing connect/send syscalls, including
loopback. Raw fixture or trace messages are not retained. Do not compare
traced and untraced timings. The namespace blocks direct external networking
even when ptrace is unavailable; this is not proof of zero attempts.

The first PASS time is process launch to the first **headless assertion**, not
production first draw. Whole fixture time, aggregate child CPU time and sampled
peak RSS/process counts include wrappers. Sampling can miss short spikes. The
default `--desktop-busy-cues` checks static loading, progress and compact 320px
LTR/RTL layout behavior. `--desktop-513` checks offline theme/settings controls.

## Android (disposable offline emulator)

No accounts, existing DicodePing or saved inputs. Use an explicitly named local
x86_64 AVD (API 28, 29 or 36), boot complete, all non-loopback interfaces down
and preferably host egress blocked. Airplane mode alone is insufficient.
Use an APK of the matching ABI/API. No signer or upgrade claim is made by
the script; compare the reported hash to any separate signing proof.

```sh
python3 tools/qa/performance/offline.py android --serial emulator-5554 \
  --apk /path/to/disposable-compatible.apk --aapt2 /path/to/aapt2 --runs 3
```

The guard refuses personal devices, previously installed data and any detected
non-loopback interface/address/default route. Only numeric isolation counts,
launch/process/memory/CPU aggregates and package identity are reported.
`am start -W` is not a measurement of frame/input responsiveness. Process CPU
ticks are optional when the platform permits reading this fixture process.

## Previously observed desktop baseline

Linux x86_64 headless `--desktop-busy-cues`, source base
`6454c8b74b1bf431e588fd14119bd8f65168c4fb`, fixture SHA-256
`c6ff6193e1068a7c3e96a21d0551b7d1aa6b74a83f5dcda3d8455cd89483ef74`.
Each run emitted three PASS markers and measured one process in the isolated
network namespace:

| Run | First assertion ms | Whole run ms | User CPU ms | System CPU ms | Peak RSS KiB |
|---|---:|---:|---:|---:|---:|
| 1 | 4165.8 | 5489.5 | 5073.0 | 774.8 | 242932 |
| 2 | 3526.3 | 4790.6 | 4949.4 | 270.0 | 243208 |
| 3 | 3459.6 | 4778.0 | 4913.0 | 366.5 | 242452 |

Median first assertion was 3526.3 ms. Optional address syscall tracing was
unavailable on that host (ptrace denied). Android's local ARM64 debug fixture
was statically verified as `ir.dicode.ping.fdroid`, version `5.1.3-dev`,
code `55100300`, min API 29 / target 36, SHA-256
`2560ff27ab9ba2f180bfeb2df3e39963ff74a200e9b263caba8d238913b5fa`.
No ADB emulator test or battery measurements were available; there are no
Android performance numbers here.
