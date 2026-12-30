# DicodePing RouterOS / MikroTik: prerequisites, WinBox, manual install and upgrade

The DicodePing gateway is a Linux container managed by RouterOS, not a RouterOS NPK.

## 1. Prerequisites

- Make a private router export and backup, plan a maintenance window, and use WinBox Safe Mode for network edits; network configuration, firewall, NAT or package changes may interrupt connections. Never assume example LAN addresses match the router.
- RouterOS 7, architecture x86_64 (64-bit CHR/x86) or arm64, and matching Container package. RouterOS 6, 32-bit x86 and other architectures are unsupported by these images. As of December 26, 2026 the official stable changelog lists 7.25.3 (released December 9); our real test used 7.25.3 x86_64. Choose supported stable or long-term rather than beta. Other versions and arm64 hardware need separate testing.
- CHR free license is fine for installation testing but imposes a bandwidth limit; a paid license is an administrator's independent choice. Do not automatically purchase, renew or change a license.
- Use persistent storage with supported file system, preferably ext4, with free space for TAR, extraction, temporary files, persistent data and both images during upgrade. A 1 GB empty disposable ext4 disk was sufficient for the test image, not a universal minimum. Prefer at least 1–2 GB free and more for future versions; check actual sizes. Avoid RAM or small internal flash.
- Working WAN route, approved static or DHCP-provided DNS, and accurate date/time. Current RouterOS refuses container start without default DNS unless an explicit DNS override is configured. Installer refuses empty DNS and does not choose public resolvers for you.
- Confirm WAN interface list, LAN bridge/interface and LAN subnet. Make sure container subnet 172.30.91.0/24 does not overlap another network; if occupied, adapt all addresses/rules consistently first.
- Authorized Firefox account and separate strong LAN proxy username/password. Enter credentials interactively in container only. Never embed them in .rsc scripts, share account tokens/fox-state.json/gateway.json/foxy-cache.json, or use Telnet for account credentials.

Inspect router:

```routeros
/system/resource/print
/system/package/print
/system/device-mode/print
/disk/print detail without-paging
/file/print without-paging
/interface/print without-paging
/interface/list/print
/interface/list/member/print
/ip/address/print without-paging
/ip/route/print where dst-address=0.0.0.0/0
/ip/dns/print
/system/clock/print
/system/ntp/client/print
```

Download the Container NPK for exact RouterOS version and architecture from official MikroTik site (CHR x86_64 uses x86 package). Upload NPK into Files root, reboot, then verify both package versions:

```routeros
/system/package/print where name=routeros or name=container
/system/device-mode/print
```

If authorized administrator finds container mode disabled:

```routeros
/system/device-mode/update container=yes
```

Follow the router's physical confirmation/cold-power-cycle prompt within timeout. A normal software reboot cancels the device-mode change on current RouterOS. On CHR, stop and start the VM. Verify container=yes afterward. Do not weaken unrelated device security.

Format only a verified empty disposable disk when specifically intended (destroys existing data). Example for test disk:

```routeros
/disk/print detail
/disk/format sata1 file-system=ext4
/disk/print detail
/file/print
```

Actual disk names differ (disk1, sata1, NVMe, etc.). Files must list mounted device with type disk. RSC selects only mounted disk containing matching TAR, or accepts explicit storage override. Verify NTP synced; configure approved NTP and DNS as needed. Scripts enable NTP client without overriding servers. Fix WAN/DNS/clock/certificate issues first.

## 2. Verify release files

- DicodePing-5.1.97-routeros-x86_64.tar or DicodePing-5.1.97-routeros-arm64.tar
- DicodePing-5.1.97-WinBox.rsc (fresh)
- DicodePing-5.1.97-WinBox-Upgrade.rsc (existing install)

Verify whole TAR SHA-256 against matching published release checksum before uploading. PowerShell `Get-FileHash -Algorithm SHA256 <path-to-file>` or Linux `sha256sum <path-to-file>`. Do not rely on filename alone. Upload TAR to mounted disk and scripts to Files. Verify whole expected uploaded TAR size and digest when possible. Do not interrupt large writes or immediately power off the router; it may still be flushing to disk. A truncated TAR cannot reliably extract. Test-only archive made for verification is NOT an official release image.

## 3. Fresh installation using WinBox

1. Connect target router, check prerequisites, make backups. Upload matching verified TAR to mounted disk and fresh RSC to Files.
2. Edit initial variables if needed: storage (empty auto-detects), existing WAN interface list (default WAN), existing LAN interface (default bridge), LAN subnet (default 192.168.88.0/24). Avoid overlapping container subnet.
3. New Terminal syntax-only dry-run:

```routeros
/import file-name=DicodePing-5.1.97-WinBox.rsc verbose=yes dry-run
```

Dry-run is a bare switch, not dry-run=yes. Continue only on No syntax errors found. Dry-run checks syntax, not every missing runtime object. Then:

```routeros
/import file-name=DicodePing-5.1.97-WinBox.rsc verbose=yes
/container/print detail without-paging
/container/mounts/print detail without-paging
/log/print where topics~"container"
```

Script verifies prerequisites, creates bridge/veth, scoped LAN/WAN access rules, private /data mount, container; waits for extraction, starts, requires running, enables start-on-boot. Current flags E downloading/extracting, S stopped, R running, F failed. Do NOT treat extraction/stopped as readiness or use deprecated /container/get ... status on current RouterOS.

4. Open exact gateway shell (numeric indexes change):

```routeros
/container/shell [find where interface="dicode-fox-veth"]
```

Inside Linux shell:

```sh
dicode-router status
dicode-router login
dicode-router status
dicode-router doctor
dicode-router monitor --probe
```

Login prompts for account, verification where necessary and separate authenticated LAN credentials. Running but unconfigured status correctly returns login instruction. Status checks required local listeners only. Optional monitor makes one small HTTPS 204 request through Fox and never silently falls back to direct; run only when network/account testing authorized.

## 4. Manual installation (without RSC)

Use same prerequisites and backups. Substitute your actual interface/list, subnet, archive, disk. Do not rerun additions over existing gateway. Inspect conflicts; preserve current firewall. These examples do NOT enable transparent routing automatically.

```routeros
/interface/bridge/add name=dicode-fox-bridge comment=dicodeping-510
/ip/address/add address=172.30.91.1/24 interface=dicode-fox-bridge comment=dicodeping-510
/interface/veth/add name=dicode-fox-veth address=172.30.91.2/24 gateway=172.30.91.1 comment=dicodeping-510
/interface/bridge/port/add bridge=dicode-fox-bridge interface=dicode-fox-veth
/ip/firewall/nat/add chain=srcnat src-address=172.30.91.0/24 out-interface-list=WAN action=masquerade comment=dicodeping-510
```

Before exposing ports, install scoped rules. Allow TCP 10810/10812 only from expected LAN and subnet; drop other forwards. In WinBox IP > Firewall > Filter Rules put scoped accept/drop ahead of broad accept/fasttrack, LAN accept preceding drop. Keep existing protective rules. For multiple authorized isolated LANs, design exact additional rules rather than permit all sources.

```routeros
/ip/firewall/filter/add chain=forward in-interface=bridge src-address=192.168.88.0/24 dst-address=172.30.91.2 protocol=tcp dst-port=10810,10812 action=accept comment=dicodeping-510
/ip/firewall/filter/add chain=forward dst-address=172.30.91.2 protocol=tcp dst-port=10810,10812 action=drop comment=dicodeping-510
```

Use actual mounted disk, here sata1:

```routeros
/container/mounts/add list=dicode-fox-data src=sata1/dicode-fox-data dst=/data
/container/add file=sata1/DicodePing-5.1.97-routeros-x86_64.tar interface=dicode-fox-veth root-dir=sata1/dicode-fox-root mountlists=dicode-fox-data logging=yes start-on-boot=yes comment=dicodeping-510
/container/print detail
```

When extraction finishes and specific container is stopped:

```routeros
/container/start [find where interface="dicode-fox-veth" and stopped=yes]
/container/print detail
```

Wait for R/running, use shell login/status/doctor/monitor procedure above. Do not add WAN port-forward or expose proxy to untrusted clients.

## 5. Safe upgrade and data persistence

1. Record current package version, architecture, root-dir, image name, data mount and firewall/interface state. Save RouterOS export, router backup, previous release TAR and an out-of-band backup of whole private data directory; restrict access. Stop old gateway safely before copying data if consistent backup is necessary. A router export alone does not back up container data.
2. Verify replacement TAR and upload it in full. Preserve existing dicode-fox-data mount at /data, even when new TAR stored on different disk. Do not put persistent mount inside old container root. Leave room for extraction.
3. In New Terminal check syntax then import:

```routeros
/import file-name=DicodePing-5.1.97-WinBox-Upgrade.rsc verbose=yes dry-run
/import file-name=DicodePing-5.1.97-WinBox-Upgrade.rsc verbose=yes
/container/print detail without-paging
/container/mounts/print detail without-paging
/log/print where topics~"container"
```

RSC confirms architecture, mounted archive, package/device mode, DNS, exactly one old gateway and valid private /data mount; stops original safely, waits for removal, imports into new root, reuses same mount, starts replacement and requires running. Script normalizes one leading slash in RouterOS mount-source path for exact Files lookup, without changing configured source. If mount missing/ambiguous, do not bypass guard; check backup/mount paths first.

Manual upgrade: preserve same data mount, stop and wait for S, confirm backup, remove only old specific gateway (not its data mount, interfaces or firewall), wait until removal finishes, then add verified image into new empty root with mountlists=dicode-fox-data and start-on-boot=yes. Start when ready. Select objects by IDs/unique interface rather than assuming index 0. If installation fails, inspect container/log rather than repeatedly running installer; partially created objects are not automatically rolled back.

After upgrade check status, existing account state and routes, then conduct an approved reboot test: after router returns, gateway should become R automatically and original data directory still attached. Real login/session must be verified independently by account owner.

Rollback: keep previous official image and private /data backup. If replacement fails, re-create previous image with previous known-good configuration on empty root, pointing at preserved data mount. If data format incompatible or contents altered, restore separately verified backup to exact data path with container stopped. Never remove private data directory or format storage to recover an image failure. Do not rely on old root remaining after /container/remove. Seek administrator approval before restoring network-wide backup or resetting device.

## 6. Connections and troubleshooting

- TCP 10810 at 172.30.91.2: authenticated mixed HTTP/SOCKS5 proxy. Set protocol and credentials appropriately. On trusted LAN test an authorized client; curl prompts for password rather than putting it in history:

```sh
curl --proxy socks5h://172.30.91.2:10810 --proxy-user YOUR_PROXY_USER https://example.com/
```

- TCP 10812: redirect inbound, NOT HTTP/SOCKS proxy. It requires original destination to survive actual transparent routing mechanism. RouterOS DNAT toward separate container network namespace can lose original destination. Opening 10812, or probing via plain TCP, is not proof of working transparent proxy; do not redirect live clients until actual router/client traffic path is verified. Explicit authenticated proxy mode safer starting point. Do not redirect normal internet 443 traffic into port 10810.
- Use dicode-router route show, dicode-router tune, dicode-router route to manage routing; dicode-router import-routes /data/routes.json loads routing JSON only. Example:

```json
{"mode":"both","block_quic":true,"direct_domains":["example.org"],"direct_cidrs":[],"proxy_domains":[],"block_domains":[],"iran_direct":false}
```

Installed core validates imported rules before saving. Arbitrary raw sing-box JSON not accepted; it could bypass authenticated ingress/gateway constraints. Invalid files do not overwrite existing routing or login.

- Local status alone is not end-to-end reachability. If unavailable, inspect container flags and /log print where topics~"container", DNS, WAN masquerade and clock. Do not share account tokens, raw config, passwords or private logs with support; redact first. Gateway retries with bounded backoff instead of tight reconnect loops; real account/service fault may still require provider-side remediation.
- If S/F inspect logs before restarting. No DNS, wrong architecture, incomplete TAR, missing storage or unsupported config are distinct faults. If extracting (E), wait; do not restart repeatedly. Upstream probe failures can reflect real network or provider issues and do not mean port failed to bind.

## 7. Verification evidence and limitations

Actual alternate test on separate cloud computer: QEMU 10.0.13 software emulation, official MikroTik CHR 7.25.3 x86_64, one vCPU, restricted networking, official matching NPK installed and rebooted. Empty disposable virtual SATA storage formatted ext4 and mounted as sata1. No physical network, production router, user data or real Firefox account used.

Pre-release test of the 5.1.95 development candidate used exact router Python entrypoint and Linux Fox candidate plus verified official sing-box 1.14.11 stock binary, with signed Debian Python 3.13 runtime substituted because Docker/Alpine build unavailable. This was not an exact 5.1.96 production archive and is not the release Dockerfile's Alpine Python 3.14 image. Actual test passed 14/14 regressions inside RouterOS container incl native Linux locking and authenticated HTTP/SOCKS5 loopback; synthetic config bound actual ports 10810/10812. Corrected fresh and upgrade RSC passed RouterOS syntax checks, actual fresh install and upgrade succeeded, DNS missing and duplicate install guard rejected before changes, upgrade preserved separate /data fixture, post-upgrade reboot auto-started container with fixture data intact. Transparent original-destination NAT and real provider authentication remain explicitly unverified; no arm64 hardware test and no production deployment occurred.

Official references:
- https://mikrotik.com/download/changelogs?channelFilter=stable
- https://manual.mikrotik.com/docs/getting-started/installation-and-upgrade/install/chr-installation/
- https://manual.mikrotik.com/docs/containers/
- https://manual.mikrotik.com/docs/hardware/disks/
- https://manual.mikrotik.com/docs/getting-started/configuration-management/
- https://manual.mikrotik.com/docs/cli-reference/container/
- https://sing-box.sagernet.org/en/docs/migration/