#!/usr/bin/env python3
"""Run DicodePing Fox as an authenticated LAN proxy and transparent RouterOS gateway."""
import fcntl
import getpass
import ipaddress
import json
import os
from pathlib import Path
import queue
import re
import secrets
import shutil
import socket
import signal
import ssl
import subprocess
import sys
import tempfile
import threading
import time

DATA = Path("/data")
STATE = DATA / "fox-state.json"
SETTINGS = DATA / "gateway.json"
STOP = threading.Event()
DOMAIN_RE = re.compile(r"^\.?[A-Za-z0-9](?:[A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$")


def default_routes():
    return {
        "mode": "both",
        "iran_direct": False,
        "block_quic": True,
        "direct_domains": [],
        "direct_cidrs": [],
        "proxy_domains": [],
        "block_domains": [],
    }


def normalize_routes(raw):
    routes = default_routes()
    if not isinstance(raw, dict):
        return routes
    if raw.get("mode") in ("proxy", "transparent", "both"):
        routes["mode"] = raw["mode"]
    for flag in ("iran_direct", "block_quic"):
        if isinstance(raw.get(flag), bool):
            routes[flag] = raw[flag]
    for key in ("direct_domains", "proxy_domains", "block_domains"):
        if isinstance(raw.get(key), list):
            routes[key] = [normalize_domain(x) for x in raw[key] if is_valid_domain(x)]
    if isinstance(raw.get("direct_cidrs"), list):
        routes["direct_cidrs"] = [normalize_cidr(x) for x in raw["direct_cidrs"] if is_valid_cidr(x)]
    return routes


def normalize_domain(value):
    return str(value).strip().lower().lstrip(".")


def is_valid_domain(value):
    if not isinstance(value, str):
        return False
    cleaned = value.strip()
    return bool(cleaned and "." in cleaned.lstrip(".") and DOMAIN_RE.fullmatch(cleaned))


def normalize_cidr(value):
    return str(ipaddress.ip_network(str(value).strip(), strict=False))


def is_valid_cidr(value):
    if not isinstance(value, str):
        return False
    try:
        ipaddress.ip_network(value.strip(), strict=False)
        return True
    except ValueError:
        return False


def build_singbox_config(settings):
    routes = normalize_routes(settings.get("routes"))
    inbounds = []
    if routes["mode"] in ("proxy", "both"):
        inbounds.append({
            "type": "mixed",
            "tag": "mixed-in",
            "listen": "0.0.0.0",
            "listen_port": 10810,
            "users": [{"username": settings["user"], "password": settings["password"]}],
        })
    if routes["mode"] in ("transparent", "both"):
        inbounds.append({
            "type": "redirect",
            "tag": "redirect-in",
            "listen": "0.0.0.0",
            "listen_port": 10812,
        })
    rules = [{"action": "sniff"}]
    if routes["block_quic"]:
        rules.append({"protocol": ["quic"], "action": "reject"})
        rules.append({"port": [443], "network": ["udp"], "action": "reject"})
    if routes["block_domains"]:
        rules.append({"domain_suffix": routes["block_domains"], "action": "reject"})
    rules.append({"ip_is_private": True, "outbound": "direct"})
    if routes["proxy_domains"]:
        rules.append({"domain_suffix": routes["proxy_domains"], "outbound": "fox"})
    if routes["direct_domains"]:
        rules.append({"domain_suffix": routes["direct_domains"], "outbound": "direct"})
    if routes["direct_cidrs"]:
        rules.append({"ip_cidr": routes["direct_cidrs"], "outbound": "direct"})
    if routes["iran_direct"]:
        rules.append({"domain_suffix": [".ir"], "outbound": "direct"})
    return {
        "log": {"level": "warn"},
        "inbounds": inbounds,
        "outbounds": [
            {"type": "socks", "tag": "fox", "server": "127.0.0.1", "server_port": 10809, "version": "5", "network": "tcp"},
            {"type": "direct", "tag": "direct"},
        ],
        "route": {"rules": rules, "final": "fox"},
    }


def check_config(config):
    """Validate using the installed core before committing any update."""
    with tempfile.TemporaryDirectory() as temporary:
        path = Path(temporary) / "proxy.json"
        write_private(path, config)
        result = subprocess.run(["sing-box", "check", "-c", str(path)],
                                capture_output=True, timeout=15, check=False)
        if result.returncode:
            raise RuntimeError("The installed sing-box rejected the gateway configuration; no settings changed.")


def write_private(path, value):
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", dir=path.parent, delete=False) as stream:
            temporary = Path(stream.name)
            json.dump(value, stream)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)


def call_fox(operation, **fields):
    result = subprocess.run(
        ["dicode-fox"], input=json.dumps({"operation": operation, **fields}) + "\n",
        capture_output=True, text=True, timeout=180, check=False,
    )
    reply = json.loads(result.stdout.splitlines()[-1]) if result.stdout.strip() else {}
    if not reply.get("ok"):
        raise RuntimeError("Fox sign-in or verification failed. Check your account and connection, then try again.")
    return reply


def login():
    email = input("Firefox Account email: ").strip()
    country = input("Country code (Enter for recommended): ").strip().upper() or "REC"
    if country != "REC" and not re.fullmatch(r"[A-Z]{2}", country):
        raise ValueError("Enter a two-letter country code.")
    response = call_fox("login", email=email, password=getpass.getpass("Firefox Account password: "))
    if response.get("needs_verification"):
        response = call_fox("verify", state=response["state"], code=getpass.getpass("Verification code: "))
    if not response.get("state", {}).get("access_token"):
        raise RuntimeError("Firefox Account sign-in did not return a usable session.")
    proxy_user = input("LAN proxy username: ").strip()
    if not re.fullmatch(r"[A-Za-z0-9_.-]{1,64}", proxy_user):
        raise ValueError("Use 1–64 letters, digits, dots, underscores or hyphens.")
    password = getpass.getpass("LAN proxy password (required, 16–128 bytes): ")
    if len(password.encode()) < 16 or len(password.encode()) > 128:
        raise ValueError("Use a LAN proxy password between 16 and 128 bytes.")
    settings = {
        "user": proxy_user, "password": password, "country": country,
        "generation": secrets.token_hex(16), "warp_auto": False, "routes": default_routes(),
    }
    check_config(build_singbox_config(settings))
    with (DATA / "state.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        write_private(STATE, response["state"])
        write_private(SETTINGS, settings)
    print("LAN proxy credentials saved.")


def stop_process(child):
    if child is None or child.poll() is not None:
        return
    child.terminate()
    try:
        child.wait(timeout=4)
    except subprocess.TimeoutExpired:
        child.kill()
        child.wait()


def read_replies(stream, replies):
    for line in stream:
        try:
            replies.put(json.loads(line))
        except ValueError:
            continue
    replies.put(None)


def gateway_session():
    with (DATA / "state.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        try:
            settings = json.loads(SETTINGS.read_text())
            state = json.loads(STATE.read_text())
        except FileNotFoundError:
            return
        finally:
            fcntl.flock(lock, fcntl.LOCK_UN)

        generated = build_singbox_config(settings)
        check_config(generated)
        fox = subprocess.Popen(
            ["dicode-fox"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL, text=True,
        )
        proxy = None
        try:
            fox_req = {
                "operation": "serve", "state": state, "country": settings["country"],
                "config_cache": str(DATA / "foxy-cache.json"), "listen": "127.0.0.1:10809",
            }
            if settings.get("warp_auto"):
                fox_req["automatic_warp"] = True
            fox.stdin.write(json.dumps(fox_req) + "\n")
            fox.stdin.flush()
            replies = queue.Queue()
            threading.Thread(target=read_replies, args=(fox.stdout, replies), daemon=True).start()
            with tempfile.TemporaryDirectory() as temporary:
                config = Path(temporary) / "proxy.json"
                while not STOP.is_set() and (proxy is None or proxy.poll() is None):
                    fcntl.flock(lock, fcntl.LOCK_EX)
                    current = json.loads(SETTINGS.read_text())
                    fcntl.flock(lock, fcntl.LOCK_UN)
                    if current["generation"] != settings["generation"]:
                        break
                    try:
                        reply = replies.get(timeout=0.8)
                    except queue.Empty:
                        continue
                    if not reply or not reply.get("ok"):
                        break
                    if reply.get("state"):
                        fcntl.flock(lock, fcntl.LOCK_EX)
                        if json.loads(SETTINGS.read_text())["generation"] == settings["generation"]:
                            write_private(STATE, reply["state"])
                        fcntl.flock(lock, fcntl.LOCK_UN)
                    if reply.get("event") != "ready" or proxy is not None:
                        continue
                    write_private(config, generated)
                    proxy = subprocess.Popen(["sing-box", "run", "-c", str(config)])
                    routes = normalize_routes(settings.get("routes"))
                    for _ in range(20):
                        if proxy.poll() is not None:
                            break
                        if all(port_ready(port) for port in required_ports(routes)):
                            print("Gateway listeners ready: " + ", ".join(map(str, required_ports(routes))), flush=True)
                            break
                        if STOP.wait(0.25):
                            break
        finally:
            stop_process(proxy)
            stop_process(fox)
            fox.stdin.close()
            fox.stdout.close()



def required_ports(routes):
    return {"proxy": [10810], "transparent": [10812], "both": [10810, 10812]}[routes["mode"]]


def port_ready(port):
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=1):
            return True
    except OSError:
        return False


def status():
    """Report local readiness without printing account state or proxy credentials."""
    if not shutil.which("dicode-fox") or not shutil.which("sing-box"):
        print("Gateway runtime is incomplete.")
        return 2
    try:
        # A status check never changes private state or makes an upstream request.
        with (DATA / "state.lock").open("rb") as lock:
            fcntl.flock(lock, fcntl.LOCK_SH | fcntl.LOCK_NB)
            settings = json.loads(SETTINGS.read_text())
            state = json.loads(STATE.read_text())
    except FileNotFoundError:
        print("Gateway is not configured. Run: dicode-router login")
        return 1
    except BlockingIOError:
        print("Gateway configuration is being updated. Check again in a moment.")
        return 1
    except (OSError, ValueError):
        print("Gateway configuration could not be read.")
        return 1
    if (not isinstance(settings, dict) or not isinstance(state, dict)
            or not all(isinstance(settings.get(key), str) and settings[key] for key in
                       ("user", "password", "country", "generation"))
            or not isinstance(state.get("access_token"), str) or not state["access_token"]):
        print("Gateway configuration is incomplete. Run: dicode-router login")
        return 1
    ports = required_ports(normalize_routes(settings.get("routes")))
    down = []
    for port in ports:
        if port_ready(port):
            print(f"[OK] Local listener TCP {port}")
        else:
            down.append(port)
            print(f"[WAIT] Gateway configured; TCP {port} is not listening.")
    print("Upstream traffic has not been tested; use dicode-router monitor --probe for a real connection check.")
    return 1 if down else 0


def probe_upstream():
    """Explicit HTTPS check through the Fox loopback SOCKS, never a direct fallback."""
    try:
        with socket.create_connection(("127.0.0.1", 10809), timeout=5) as conn:
            conn.settimeout(8)
            def receive(count):
                data = b""
                while len(data) < count:
                    part = conn.recv(count - len(data))
                    if not part:
                        raise OSError("SOCKS closed")
                    data += part
                return data
            conn.sendall(bytes([5, 1, 0]))
            if receive(2) != bytes([5, 0]):
                return False
            host = b"www.gstatic.com"
            conn.sendall(bytes([5, 1, 0, 3, len(host)]) + host + bytes([1, 187]))
            response = receive(4)
            if response[:2] != bytes([5, 0]):
                return False
            length = {1: 4, 4: 16}.get(response[3])
            if response[3] == 3:
                length = receive(1)[0]
            if length is None:
                return False
            receive(length + 2)
            with ssl.create_default_context().wrap_socket(conn, server_hostname=host.decode()) as tls:
                tls.sendall(b"GET /generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\nConnection: close\r\n\r\n")
                with tls.makefile("rb") as stream:
                    return stream.readline(1024).split()[1:2] == [b"204"]
    except (OSError, ValueError):
        return False


def monitor(probe=False):
    """Single bounded measurement; suitable for repeated monitoring."""
    result = status()
    if probe and result == 0:
        if not probe_upstream():
            print("[FAIL] Authenticated upstream HTTPS probe failed. Local ports may still listen.")
            return 1
        print("[OK] Authenticated upstream HTTPS probe succeeded via Fox.")
    return result


def import_routes(path):
    raw = json.loads(Path(path).read_text(encoding="utf-8"))
    if not isinstance(raw, dict) or set(raw) - set(default_routes()):
        raise ValueError("Import accepts only a routing JSON object; arbitrary sing-box configs are not supported.")
    normalized = normalize_routes(raw)
    for key, value in raw.items():
        if isinstance(value, list):
            if not isinstance(normalized[key], list) or len(value) != len(normalized[key]):
                raise ValueError("Invalid routing list entry.")
        elif type(value) is not type(normalized[key]) or value != normalized[key]:
            raise ValueError("Invalid routing setting.")
    settings = load_settings_for_update()
    settings["routes"] = normalized
    save_settings_bump(settings)
    print("Routing configuration validated and saved.")



def load_settings_for_update():
    with (DATA / "state.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if not SETTINGS.is_file():
            raise RuntimeError("Gateway is not configured. Run: dicode-router login")
        settings = json.loads(SETTINGS.read_text())
        settings["routes"] = normalize_routes(settings.get("routes"))
        return settings


def save_settings_bump(settings):
    settings["routes"] = normalize_routes(settings.get("routes"))
    check_config(build_singbox_config(settings))
    settings["generation"] = secrets.token_hex(16)
    with (DATA / "state.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        write_private(SETTINGS, settings)


def parse_bool_token(value):
    token = str(value).strip().lower()
    if token in ("1", "true", "on", "yes", "enable"):
        return True
    if token in ("0", "false", "off", "no", "disable"):
        return False
    raise ValueError("Expected on or off.")


def print_routes(settings):
    routes = normalize_routes(settings.get("routes"))
    print(f"Country: {settings.get('country', 'REC')}")
    print(f"Mode: {routes['mode']} (proxy=10810, transparent-redirect=10812)")
    print(f"Auto WARP fallback: {'on' if settings.get('warp_auto') else 'off'}")
    print(f"Direct .ir domains: {'on' if routes['iran_direct'] else 'off'}")
    print(f"Block UDP/QUIC 443 (recommended for SSL stability): {'on' if routes['block_quic'] else 'off'}")
    print("Direct domains:", ", ".join(routes["direct_domains"]) or "(none)")
    print("Direct CIDRs:", ", ".join(routes["direct_cidrs"]) or "(none)")
    print("Proxy domains:", ", ".join(routes["proxy_domains"]) or "(none)")
    print("Blocked domains:", ", ".join(routes["block_domains"]) or "(none)")


def route_command(args):
    settings = load_settings_for_update()
    routes = settings["routes"]
    if not args or args == ["show"]:
        print_routes(settings)
        return 0
    action = args[0]
    rest = args[1:]
    if action == "mode" and len(rest) == 1 and rest[0] in ("proxy", "transparent", "both"):
        routes["mode"] = rest[0]
    elif action == "iran" and len(rest) == 1:
        routes["iran_direct"] = parse_bool_token(rest[0])
    elif action == "quic" and len(rest) == 1:
        routes["block_quic"] = parse_bool_token(rest[0])
    elif action == "add-direct" and len(rest) == 1:
        target = rest[0]
        if is_valid_cidr(target):
            cidr = normalize_cidr(target)
            if cidr not in routes["direct_cidrs"]:
                routes["direct_cidrs"].append(cidr)
        elif is_valid_domain(target):
            dom = normalize_domain(target)
            if dom not in routes["direct_domains"]:
                routes["direct_domains"].append(dom)
        else:
            raise ValueError("Enter a valid domain or IP/CIDR.")
    elif action == "add-proxy" and len(rest) == 1:
        if not is_valid_domain(rest[0]):
            raise ValueError("Enter a valid domain.")
        dom = normalize_domain(rest[0])
        if dom not in routes["proxy_domains"]:
            routes["proxy_domains"].append(dom)
    elif action == "add-block" and len(rest) == 1:
        if not is_valid_domain(rest[0]):
            raise ValueError("Enter a valid domain.")
        dom = normalize_domain(rest[0])
        if dom not in routes["block_domains"]:
            routes["block_domains"].append(dom)
    elif action == "remove" and len(rest) == 1:
        target = rest[0].strip().lower()
        dom = target.lstrip(".")
        for key in ("direct_domains", "proxy_domains", "block_domains"):
            routes[key] = [x for x in routes[key] if x != dom]
        if is_valid_cidr(target):
            cidr = normalize_cidr(target)
            routes["direct_cidrs"] = [x for x in routes["direct_cidrs"] if x != cidr]
    elif action in ("clear", "reset") and not rest:
        settings["routes"] = default_routes()
    else:
        raise ValueError("Usage: dicode-router route [show | mode proxy|transparent|both | iran on|off | quic on|off | add-direct <domain|cidr> | add-proxy <domain> | add-block <domain> | remove <item> | reset]")
    save_settings_bump(settings)
    print("Routing updated and live reload signaled.")
    print_routes(settings)
    return 0


def tune_command(args):
    settings = load_settings_for_update()
    routes = settings["routes"]
    if not args:
        country = input(f"Country code [{settings.get('country', 'REC')}]: ").strip().upper()
        if country:
            if country != "REC" and not re.fullmatch(r"[A-Z]{2}", country):
                raise ValueError("Enter a two-letter country code or REC.")
            settings["country"] = country
        mode = input(f"Gateway mode (proxy / transparent / both) [{routes['mode']}]: ").strip().lower()
        if mode:
            if mode not in ("proxy", "transparent", "both"):
                raise ValueError("Mode must be proxy, transparent, or both.")
            routes["mode"] = mode
        iran = input(f"Bypass .ir domains directly (on/off) [{'on' if routes['iran_direct'] else 'off'}]: ").strip()
        if iran:
            routes["iran_direct"] = parse_bool_token(iran)
        quic = input(f"Block UDP/QUIC 443 to prevent client SSL drops (on/off) [{'on' if routes['block_quic'] else 'off'}]: ").strip()
        if quic:
            routes["block_quic"] = parse_bool_token(quic)
        warp = input(f"Automatic WARP fallback on stalled lines (on/off) [{'on' if settings.get('warp_auto') else 'off'}]: ").strip()
        if warp:
            settings["warp_auto"] = parse_bool_token(warp)
    else:
        i = 0
        while i < len(args):
            flag = args[i]
            if i + 1 >= len(args):
                raise ValueError(f"Missing value for {flag}")
            val = args[i + 1]
            i += 2
            if flag == "--country":
                code = val.strip().upper()
                if code != "REC" and not re.fullmatch(r"[A-Z]{2}", code):
                    raise ValueError("Enter a two-letter country code or REC.")
                settings["country"] = code
            elif flag == "--mode":
                m = val.strip().lower()
                if m not in ("proxy", "transparent", "both"):
                    raise ValueError("Mode must be proxy, transparent, or both.")
                routes["mode"] = m
            elif flag == "--iran-direct":
                routes["iran_direct"] = parse_bool_token(val)
            elif flag == "--block-quic":
                routes["block_quic"] = parse_bool_token(val)
            elif flag == "--warp":
                settings["warp_auto"] = parse_bool_token(val)
            else:
                raise ValueError(f"Unknown option: {flag}")
    save_settings_bump(settings)
    print("Gateway tuned and live reload signaled.")
    print_routes(settings)
    return 0


def doctor():
    issues = 0
    year = time.gmtime().tm_year
    if year < 2026:
        print(f"[WARN] Container UTC year is {year}; enable RouterOS NTP (/system ntp client) or SSL/TLS certificates will fail.")
        issues += 1
    else:
        print(f"[OK] System clock year: {year}")
    for tool in ("dicode-fox", "sing-box"):
        if shutil.which(tool):
            print(f"[OK] Runtime present: {tool}")
        else:
            print(f"[FAIL] Missing runtime: {tool}")
            issues += 1
    if STATE.is_file() and SETTINGS.is_file():
        print("[OK] Gateway credentials and settings present.")
        routes = default_routes()
        try:
            routes = normalize_routes(json.loads(SETTINGS.read_text()).get("routes"))
        except (OSError, ValueError):
            pass
        for port in required_ports(routes):
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=1):
                    print(f"[OK] Listening on TCP {port}")
            except OSError:
                print(f"[WARN] Port TCP {port} is not listening right now.")
                issues += 1
    else:
        print("[WARN] Gateway not signed in yet. Run: dicode-router login")
    try:
        ctx = ssl.create_default_context()
        with socket.create_connection(("1.1.1.1", 443), timeout=3) as raw:
            with ctx.wrap_socket(raw, server_hostname="cloudflare-dns.com"):
                print("[OK] Container TLS certificate chain validated.")
    except (OSError, ssl.SSLError):
        print("[WARN] Outbound TLS check to 1.1.1.1:443 failed (check RouterOS WAN masquerade, DNS, or clock).")
        issues += 1
    return 0 if issues == 0 else 1


def upgrade_info():
    print("To upgrade the RouterOS container without losing login or routes:")
    print("1. Preserve the existing /data mount; disk names differ on RouterOS devices.")
    print("2. Download the matching 5.1.96 TAR + DicodePing-5.1.96-WinBox-Upgrade.rsc from the site.")
    print("3. First run /import file-name=DicodePing-5.1.96-WinBox-Upgrade.rsc verbose=yes dry-run, then import in Safe Mode, or stop the old container, recreate it pointing to the same dicode-fox-veth + dicode-fox-data mount, and start it.")
    return 0


def reload_gateway():
    settings = load_settings_for_update()
    save_settings_bump(settings)
    print("Gateway reload triggered cleanly.")
    return 0


def main():
    os.umask(0o077)
    usage = "Usage: dicode-router run | login | status | monitor [--probe] | import-routes FILE | tune | route | doctor | reload | upgrade"
    args = sys.argv[1:]
    if args in (["--help"], ["-h"]):
        print(usage)
        return 0
    if args == ["status"]:
        return status()
    if args in (["monitor"], ["monitor", "--probe"]):
        return monitor("--probe" in args)
    if len(args) == 2 and args[0] == "import-routes":
        import_routes(args[1])
        return 0
    if args == ["doctor"]:
        return doctor()
    if args == ["upgrade"]:
        return upgrade_info()
    DATA.mkdir(exist_ok=True)
    if args == ["login"]:
        login()
        return 0
    if args == ["reload"]:
        return reload_gateway()
    if args and args[0] == "tune":
        return tune_command(args[1:])
    if args and args[0] == "route":
        return route_command(args[1:])
    if args != ["run"]:
        raise SystemExit(usage)
    for signum in (signal.SIGINT, signal.SIGTERM):
        signal.signal(signum, lambda *_: STOP.set())
    retry = 5
    while not STOP.is_set():
        started = time.monotonic()
        try:
            gateway_session()
        except (OSError, ValueError, KeyError, RuntimeError, subprocess.TimeoutExpired):
            print("Gateway is waiting for a valid configuration or connection.", flush=True)
        # Prevent tight sign-in/reconnect loops during provider outages; reset after stable sessions.
        retry = 5 if time.monotonic() - started >= 60 or not SETTINGS.is_file() else min(retry * 2, 60)
        STOP.wait(retry)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (RuntimeError, ValueError, OSError, subprocess.TimeoutExpired) as failure:
        sys.exit(str(failure) if isinstance(failure, (RuntimeError, ValueError)) else "Gateway setup failed.")
