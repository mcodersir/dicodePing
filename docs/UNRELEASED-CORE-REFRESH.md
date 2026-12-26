# Unreleased core refresh, December 26

| Core | Previous | Current candidate | Local evidence |
|---|---|---|---|
| patterniha/Xray-core | 26.12.15 | 26.12.25 | official Windows x86/x64 SHA/version checks, upstream compatibility patch applies, patched x64 source build and legacy outbound test, three Serverless config tests with new Geo data |
| AndroidLibXrayLite | 26.12.15 | 26.12.25 | pinned wrapper commit and existing health patch apply; official AAR fixture SHA verified; full FdroidDebug app+unit Android tests compiled and passed; release AAR must still be source-built with local patches |
| sing-box | 1.14.9 | 1.14.11 | official modern x64 and legacy x86 SHA/version + native localhost SOCKS/HTTP passed; legacy x64 official SHA verified and both final Legacy packages tested |
| Mihomo | 1.19.35 | 1.19.36 | x64 official SHA/version passed; edition availability unchanged |
| Aether | 2.5.2 | 2.5.4 | x64 official SHA/version passed; upstream archive uses unchanged verified Lyrebird/Psiphon dependencies |
| Usque | 5.0.0 | 5.0.0 | still latest stable |
| hev-socks5-tunnel | 2.21.0 | 2.21.0 | still latest stable |
| Wintun | 0.14.1 | 0.14.1 | current official release; keep the driver from verified Xray archives |
| Fox | own source | own source | FoxyVPN v2.0.5 reference audited: existing scanner already validates data plane and certificates; custom SNI is optional feature, not a required patch |
| GeoIP/GeoSite Iran | 202612160039 | 202612261113 | both downloaded digests verified; config validation passed |
| CN private geoip | 202612111518 | 202612240016 | official release digest pinned |
| PattNG native wrapper reference | 2.4.6-P83 | 2.4.9-P86 | tag commit and required submodules verified; app behavior port tracked separately |
| RouterOS sing-box build | 1.14.9 | 1.14.11 | exact source pin updated; CI build not run |

Lyrebird has a newer upstream module but Aether 2.5.4 builds the dependency from the same existing commit; retain Aether's verified transport set rather than mixing incompatible helper variants. Psiphon fork has no new stable release; its pinned source is unchanged in the new Aether. Serverless v68 differs from v65 only in labels; keep v65 regression fixtures. No release, tag, or push.

Additional validation: full FdroidDebug app+unit fixture compile passed; patched native Android wrapper source health patch applies but Go module download stalled locally. Do not ship the unpatched test AAR. Windows source-built Xray x86 and x64 accepted all three existing Serverless profiles. Runtime cache-key tests 5 passed. POSIX Linux/macOS packaging-mode tests need their target OS; the Windows filesystem cannot preserve POSIX execute bits.
