#!/usr/bin/env python3
"""Run only disposable offline DicodePing QA fixtures; emit aggregate measurements."""
import argparse, hashlib, json, os, re, resource, selectors, shutil, signal
import statistics, subprocess, sys, tempfile, time
from pathlib import Path

PACKAGE = "ir.dicode.ping.fdroid"
ACTIVITY = f"{PACKAGE}/com.v2ray.ang.ui.main.MainActivity"
CASES = ("--desktop-busy-cues", "--desktop-513")
INET = re.compile(rb"\bsa_family=AF_INET6?\b")

def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()

def executable(path, fallback):
    found = Path(path or shutil.which(fallback) or "")
    if not found.is_file() or not os.access(found, os.X_OK):
        raise RuntimeError("Required executable unavailable")
    return str(found.resolve())

def namespace_guard(parent, executable_and_arguments):
    names = {line.split(":")[0].strip() for line in Path("/proc/net/dev").read_text().splitlines()[2:]}
    if os.readlink("/proc/self/ns/net") == parent or names != {"lo"}:
        return 21
    print("OFFLINE_NAMESPACE_OK", flush=True)
    os.execv(executable_and_arguments[0], executable_and_arguments)

def process_sample(root):
    todo, seen, rss = [root], set(), 0
    while todo and len(seen) < 64:
        pid = todo.pop()
        if pid <= 0 or pid in seen:
            continue
        proc = Path("/proc") / str(pid)
        try:
            status = (proc / "status").read_bytes()
            threads = list((proc / "task").iterdir())[:128]
        except OSError:
            continue
        seen.add(pid)
        metric = re.search(rb"^VmRSS:\s+(\d+) kB$", status, re.M)
        if metric:
            rss += int(metric[1])
        for thread in threads:
            try:
                todo += [int(p) for p in (thread / "children").read_bytes().split()[:64]]
            except OSError:
                pass
    return len(seen), rss

def desktop_trial(fixture, dotnet, case, timeout, trace):
    with tempfile.TemporaryDirectory(prefix="dicode-offline-perf-") as home:
        env = {key: home for key in ("HOME", "TMPDIR", "XDG_CONFIG_HOME", "XDG_CACHE_HOME", "XDG_DATA_HOME")}
        env.update(PATH="/usr/bin:/bin", LANG="C.UTF-8", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
        run = [dotnet, str(fixture), case]
        r, w = os.pipe() if trace else (None, None)
        if trace:
            run = [executable(None, "strace"), "-f", "-qq", "-s", "0", "-o", f"/proc/self/fd/{w}",
                   "-e", "trace=connect,sendto,sendmsg,sendmmsg", *run]
        command = [executable(None, "unshare"), "-Urn", "--", sys.executable, str(Path(__file__).resolve()),
                   "_namespace_guard", os.readlink("/proc/self/ns/net"), *run]
        origin = time.monotonic()
        cpu = resource.getrusage(resource.RUSAGE_CHILDREN)
        child = None
        first = None
        rss = count = hits = samples = 0
        isolated = False
        ip_calls = 0 if trace else None
        try:
            child = subprocess.Popen(command, cwd=home, env=env, stdout=subprocess.PIPE,
                                     stderr=subprocess.DEVNULL, start_new_session=True,
                                     pass_fds=(w,) if w is not None else ())
            if w is not None:
                os.close(w)
                w = None
            with selectors.DefaultSelector() as selector:
                selector.register(child.stdout, selectors.EVENT_READ, "app")
                if r is not None:
                    selector.register(r, selectors.EVENT_READ, "trace")
                scratch, next_sample = {}, origin
                while selector.get_map() or child.poll() is None:
                    now = time.monotonic()
                    if now - origin > timeout:
                        raise RuntimeError("Offline fixture timed out")
                    if now >= next_sample:
                        processes, bytes_kib = process_sample(child.pid)
                        count, rss = max(count, processes), max(rss, bytes_kib)
                        samples += 1
                        next_sample = now + 0.10
                    for entry, _ in selector.select(0.05):
                        data = os.read(entry.fd, 16384)
                        if not data:
                            selector.unregister(entry.fd)
                            continue
                        lines = (scratch.pop(entry.fd, b"") + data).split(b"\n")
                        scratch[entry.fd] = lines.pop()[-4096:]
                        for line in lines:
                            if entry.data == "trace":
                                ip_calls += bool(INET.search(line))
                            elif line == b"OFFLINE_NAMESPACE_OK":
                                isolated = True
                            elif line.startswith(b"PASS "):
                                hits += 1
                                if first is None:
                                    first = time.monotonic()
            if child.wait(timeout=1) or not isolated or first is None:
                raise RuntimeError("Namespace or fixture did not validate")
            end = resource.getrusage(resource.RUSAGE_CHILDREN)
            return dict(first_pass_ms=round((first-origin)*1000,1), wall_ms=round((time.monotonic()-origin)*1000,1),
                cpu_user_ms=round((end.ru_utime-cpu.ru_utime)*1000,1), cpu_system_ms=round((end.ru_stime-cpu.ru_stime)*1000,1),
                sampled_peak_rss_kib=rss, sampled_peak_processes_including_wrappers=count, proc_samples=samples,
                offline_assertions_pass_markers=hits, network_namespace="isolated", ip_address_syscalls_observed=ip_calls)
        finally:
            if child is not None:
                try:
                    os.killpg(child.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                child.wait()
                child.stdout.close()
            for fd in (r, w):
                if fd is not None:
                    os.close(fd)

def desktop(args):
    if sys.platform != "linux":
        raise RuntimeError("Desktop proof requires Linux namespace isolation")
    fixture = args.fixture.resolve(strict=True)
    if fixture.name != "DicodeUi.Smoke.dll":
        raise RuntimeError("Unsupported desktop fixture")
    dotnet = executable(args.dotnet, "dotnet")
    runs = [desktop_trial(fixture, dotnet, args.case, args.timeout, args.trace_network) for _ in range(args.runs)]
    return dict(platform="desktop-linux-headless", case=args.case, fixture_sha256=sha(fixture),
        dependency_artifact_sha256={n: sha(fixture.with_name(n)) for n in ("ServiceLib.dll", "DicodePing.dll") if fixture.with_name(n).is_file()},
        runs=runs, first_pass_median_ms=statistics.median(r["first_pass_ms"] for r in runs))

def approved_serial(serial):
    return bool(re.fullmatch(r"emulator-[0-9]{4,6}", serial))

def timings(output):
    if not re.search(r"^Status: ok$", output, re.M) or not re.search(r"^Activity: [^\r\n]+$", output, re.M):
        raise RuntimeError("Android launch not confirmed")
    return {k: int(match[1]) for k, label in (("os_total_ms","TotalTime"),("os_wait_ms","WaitTime"),("os_this_ms","ThisTime"))
            if (match := re.search(rf"^{label}: (\d+)$", output, re.M))}

def memory(output):
    return {k: int(match[1].replace(",","")) for k, label in (("total_pss_kib","TOTAL PSS"),("total_rss_kib","TOTAL RSS"))
            if (match := re.search(rf"\b{label}:\s+([0-9,]+)", output))}

def cpu_ticks(stat):
    fields = stat.rsplit(") ", 1)[-1].split()
    if len(fields) >= 13 and all(n.isdigit() for n in fields[11:13]):
        return int(fields[11]) + int(fields[12])
    return None

def android(args):
    if not approved_serial(args.serial):
        raise RuntimeError("An explicit disposable emulator serial is required")
    apk = args.apk.resolve(strict=True)
    if apk.suffix != ".apk":
        raise RuntimeError("A matching disposable APK is required")
    metadata = subprocess.check_output([executable(args.aapt2,"aapt2"),"dump","badging",str(apk)], text=True,
                                       stderr=subprocess.DEVNULL, timeout=30)
    pkg = re.search(r"^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'",metadata,re.M)
    if not pkg or pkg[1] != PACKAGE:
        raise RuntimeError("Unsupported Android fixture")
    adb = executable(args.adb, "adb")
    def device(*commands, timeout=20):
        return subprocess.check_output([adb,"-s",args.serial,*commands], text=True, stderr=subprocess.DEVNULL,
                                       timeout=timeout).replace("\r", "")
    def offline():
        check = ("set -o pipefail; ip -o addr show scope global | wc -l || exit 91; "
                 "ip route show default | wc -l || exit 92; ip -6 route show default | wc -l || exit 93; "
                 "ip -o link show up | awk '$2 !~ /^lo:$/ { n++ } END { print n+0 }'")
        if device("shell",check).split() != ["0"] * 4:
            raise RuntimeError("The emulator is not isolated")
    def cpu(pid):
        try:
            return cpu_ticks(device("shell","cat",f"/proc/{pid}/stat"))
        except subprocess.SubprocessError:
            return None
    if device("shell","getprop","ro.kernel.qemu").strip() != "1":
        raise RuntimeError("Physical or personal devices are not eligible")
    api = device("shell","getprop","ro.build.version.sdk").strip()
    if api not in {"28","29","36"} or device("shell","getprop","sys.boot_completed").strip() != "1":
        raise RuntimeError("An eligible emulator must finish booting first")
    if "package:" + PACKAGE in device("shell","pm","list","packages",PACKAGE).splitlines():
        raise RuntimeError("Fixture already installed; existing data will not be touched")
    offline()
    installed, runs = False, []
    try:
        installed = "Success" in device("install",str(apk),timeout=100)
        if not installed:
            raise RuntimeError("Fixture installation failed")
        for _ in range(args.runs):
            offline()
            device("shell","am","force-stop",PACKAGE)
            start = time.monotonic()
            result = timings(device("shell","am","start","-W","-n",ACTIVITY,timeout=30))
            host_ms = round((time.monotonic()-start)*1000,1)
            if not result:
                raise RuntimeError("No numeric startup measurement")
            resident = memory(device("shell","dumpsys","meminfo",PACKAGE,timeout=30))
            pids = device("shell","pidof",PACKAGE).split()
            if not pids or not all(p.isdigit() for p in pids):
                raise RuntimeError("Fixture process not running")
            idle = time.monotonic()
            first = cpu(pids[0]) if len(pids) == 1 else None
            last = None
            if first is not None:
                time.sleep(0.50)
                last = cpu(pids[0])
            idle_ms = round((time.monotonic()-idle)*1000,1)
            offline()
            runs.append(dict(host_wall_ms=host_ms, **result, **resident, app_main_process_count=len(pids),
                             idle_cpu_ticks=last-first if last is not None and last >= first else None,
                             idle_cpu_sample_wall_ms=idle_ms if last is not None else None))
        return dict(platform="android-disposable-emulator-offline", api=int(api), version=pkg[3], version_code=int(pkg[2]),
                    apk_sha256=sha(apk), runs=runs, ui_responsiveness="not_measured_by_am_start",
                    analyzed_external_request_count=None)
    finally:
        if installed:
            device("uninstall",PACKAGE,timeout=30)

def main(argv):
    if argv and argv[0] == "_namespace_guard":
        return namespace_guard(argv[1], argv[2:])
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="mode", required=True)
    d = commands.add_parser("desktop")
    d.add_argument("--fixture",type=Path,required=True); d.add_argument("--dotnet")
    d.add_argument("--case",choices=CASES,default=CASES[0])
    d.add_argument("--trace-network",action="store_true")
    d.add_argument("--timeout",type=int,choices=range(5,121),default=60,metavar="5..120")
    a = commands.add_parser("android")
    a.add_argument("--serial",required=True); a.add_argument("--apk",type=Path,required=True)
    a.add_argument("--adb"); a.add_argument("--aapt2")
    for mode in (d,a):
        mode.add_argument("--runs",type=int,choices=range(1,8),default=3,metavar="1..7")
    args = parser.parse_args(argv)
    print(json.dumps(desktop(args) if args.mode == "desktop" else android(args), indent=2, sort_keys=True))
    return 0

if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (OSError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"Offline performance proof failed ({type(error).__name__})", file=sys.stderr)
        sys.exit(1)
