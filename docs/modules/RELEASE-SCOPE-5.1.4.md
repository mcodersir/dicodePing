# DicodePing 5.1.4 release scope: 20 capabilities

This decision supersedes the earlier requirement to ship all 47 together. It does not declare any feature ready, skip existing security or signing gates, or remove the remaining 27 from the backlog.

## Existing narrow code paths to complete and qualify (13)

- `ad_block`
- `anti_tracking`
- `udp_443_block`
- `secure_dns`
- `routing_rules`
- `troubleshooter`
- `config_validator`
- `core_health_monitor`
- `connection_quality_history`
- `diagnostic_report`
- `settings_recovery`
- `connection_route_check`
- `location_fixture`

For filters, verify supported generated routes and do not claim first-party video ads can all be blocked. For routing and secure DNS, distinguish configured settings from observed packet behavior. For history, reports and the GPS lab preserve the local/opt-in protections; a synthetic location is never an OS/IP location claim.

## Additional targets (7)

| Target | Minimum truthful release proof |
|---|---|
| `smart_engine` | Explicit Apply, cancel and undo on eligible app-owned paths; settings are active only after appropriate successful generation/connection; show why unsupported. Android and Desktop required. No hidden adaptive switch. |
| `split_tunneling` | Android VPN selected/bypass-app cases and replacement/stop; no empty allowlist widening. Do not claim unsupported OS or ProxyOnly enforcement. |
| `local_network_access` | Android existing force/auto/disable settings, observable generated route decisions, navigation and controlled behavior. Not a firewall, sharing or bypass of lockdown. |
| `battery_saver` | Opt-in/OS-aware suppression and pacing of qualified periodic optional work with explicit status; manual testing and protective features remain unaffected. |
| `iran_smart_routing` | Verify explicit owned direct rules and exceptions for designated traffic with unchanged default/imported JSON and no unintended direct route. |
| `smart_core_selection` | Actually use capability-based core selection for eligible ordinary profiles; provide reason/not supported and preserve explicit overrides. Do not claim automatic rerouting or best performance without evidence. |
| `kill_switch` | Android OS-managed Always-on VPN with lockdown, explicitly enabled by user, only supported API/mode. Verify actual controlled traffic blocking when the app VPN cannot carry it; a read-only flags receipt, ProxyOnly, or Android 9 is not proof. No Desktop claims. |

## Deferred, retained in backlog (27)

- `successful_connection_memory`
- `last_known_good`
- `dns_leak_protection`
- `ipv6_leak_protection`
- `threat_protection`
- `internal_firewall`
- `public_wifi_protection`
- `privacy_leak_test`
- `adaptive_optimizer`
- `smart_auto_reconnect`
- `smart_failover`
- `smart_load_balancing`
- `adaptive_mtu`
- `smart_udp_management`
- `adaptive_ip_stack`
- `network_handover`
- `banking_mode`
- `isp_profiles`
- `internet_disruption_detection`
- `gaming_mode`
- `streaming_mode`
- `per_app_traffic_stats`
- `data_usage_limit`
- `connection_sharing`
- `scheduled_connection`
- `self_healing`
- `network_lab`

No new UI promises, default settings, runtime qualification or release-note claims for deferred modules. Preserve experimental work separately. Standard 5.1.4 polish, Android TV/9 checks, upgrade/install, warnings/security, official signing, stable packaging and verified website update remain release requirements. Incomplete translations and agreed real-network field checks stay nonblocking. Follow the user's sequence: complete and locally check the 20; freeze an exact source and run the integrated matrix once; complete signed packaging/upgrade; publish stable; verify and update the download site.
