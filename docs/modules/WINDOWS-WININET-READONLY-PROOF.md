# Windows WinINet observation: QA-only scope

The detached `[wininet-readonly-proof-514]` job uses the Windows 2025 x64 hosted runner to make exactly three local WinINet LAN queries. It requires two identical complete runtime snapshots (effective flags, manual proxy string, bypass string and PAC URL). The optional UI flags observation distinguishes agreement, disagreement and unsupported/error. It reports no proxy values, PAC URL, bypass data, usernames, hashes or registry dumps. No app, installer, proxy request, Internet session, WinINet write, or state recovery is performed.

This answers whether the documented, user-level WinINet LAN observation primitive works on the exact CI environment. A match on a default runner is not proof of restoration, ownership, atomicity or app behavior. Separately qualify manual proxy/PAC/auto-detect and externally changed states, RAS, system policy, registry fallback, process exit/crash/restart and network transitions in an authorized disposable Windows fixture before expanding any recovery behavior. Do not equate WinINet LAN settings with WinHTTP, firewall, DNS, IPv6 or route ownership.

Reference: [Microsoft WinINet option handling and memory ownership](https://learn.microsoft.com/en-us/windows/win32/wininet/setting-and-retrieving-internet-options).
