# 5.1.97

**تغییرات:** ارتقای هسته‌های `Xray` (`26.12.27`)، `sing-box` (`1.14.12`) و قوانین `Iran-v2ray-rules` (`202612301210`)؛ سخت‌گیری صریح تراز صفحه‌های ۱۶ کیلوبایتی در ساخت کتابخانهٔ روباه اندروید (`stage-fox.py`) و گسترش بررسی نصب CI روی Android 13، Android 16 (16KB) و Android 17؛ پیشنهاد `arm64-v8a.apk` کنار `universal.apk` در صفحهٔ دانلود؛ رفع پیام اشتباه WebView2 روی macOS با تلاش مجدد `WKWebView` و دکمهٔ مرورگر بیرونی؛ چیدمان `/Applications` و راهنمای دوزبانهٔ Gatekeeper در DMG؛ اصلاح پس‌زمینهٔ شفاف `CheckUpdateView` و خطای مسیر دادهٔ WebView2 در `LocationSimulationWindow`؛ و بررسی اولیهٔ نسخه و خطای سطح بالا در Windows Legacy. [یادداشت انتشار کامل و جدول دانلود](docs/RELEASE-5.1.97.md).

# 5.1.96

**تغییرات:** ارتقای هسته‌ها و Geo، کاهش کار اضافی پس‌زمینه و تخصیص حافظه بدون تغییر تنظیمات اتصال، Windows Legacy مستقل x86/x64، اصلاح نشست روباه و WARP، کش پروفایل و لغو آزمون اندروید، حفظ تنظیمات و نشست دسکتاپ و EntryHop، حذف ثبت تکراری لاگ هسته و پوشاندن داده‌های حساس، اصلاح نصب و ارتقای RouterOS و به‌روزرسانی وابستگی‌ها. [یادداشت انتشار کامل و جدول دانلود](docs/RELEASE-5.1.96.md).

# 5.1.93

**قابلیت‌های جدید:** ارتقای `Xray-core` دسکتاپ به `v26.12.14`، `Usque` به `v5.0.0`، `Mihomo` به `v1.19.35` و قوانین Geo ایران به `202612131926`؛ افزودن اتصال مستقل به **WARP خالی (Bare WARP)** و زنجیرهٔ خروج/پروتون همراه با انتخابگر سریع SNIهای معتبر ایرانسل/همراه اول (`chatgpt.com`، `grok.com`، `android.chat.openai.com`)؛ دانلود و نصب خودکار `WebView2` / `WebKitGTK` برای مرورگر ورود موزیلا؛ ارتقای جامع **MikroTik RouterOS** (`dicode-router tune`/`route`/`doctor`، درگاه شفاف `10812` ضد خطای SSL و اسکریپت ارتقای درجا)؛ و اعمال اصلاحات بالادستی (`PattN`، `PattNG`، `v2rayN 8.0.5`، `v2rayNG 2.4.6`، `Arman`).
**رفع باگ‌ها:** رفع شکست ثبت‌نام و اتصال مستقیم WARP/Usque/Aether در دسکتاپ (`Program Files` read-only و `--register`) و اندروید ۱۶ (`SSL_CERT_DIR`)؛ رفع قطع سریع اتصال در اینترنت موبایل در گزارش‌های تشخیصی؛ رفع `-1` در تست پینگ، خطاهای واردسازی قوانین/QR و اشتراک کامادار اندروید؛ محافظت کامل SQLite و `.srs`؛ و اصلاح RTL پیام مرورگر ورود. [جزئیات](docs/RELEASE-5.1.93.md).

# 5.1.92

**قابلیت‌های جدید:** ارتقای هستهٔ WARP/MASQUE به `Aether 2.5.0` (`--h3`، `--handshake-via`، `--gool` + `--nat64`، `--opener stun/quic-v2`) همراه با ویزارد سادهٔ گام‌به‌گام و زنجیره‌سازی واقعی **مسیر ورودی + روباه** در دسکتاپ و اندروید؛ و جعل واقعی موقعیت مکانی در **Google Maps** با سرویس پیش‌زمینه و `Fused Location` در اندروید و مرورگر ایزولهٔ `CDP` در دسکتاپ.
**رفع باگ‌ها:** رفع خطای `EntryHop` («مسیر ورودی ناموفق بود»)، رفع خطای `-version` هستهٔ Aether، رفع کرش سرویس تست پینگ اندروید (`RealPingWorkerService`)، رفع گیرکردن نوار پیشرفت `GeoIP/GeoSite`، رفع اسپم خطای فرایند محلی `Xray` و `SSDP`، اصلاح نوتیفیکیشن‌ها، منوها، چیدمان `[SOCKS]` راست‌به‌چپ، پنجره‌های اشتراک/تنظیمات و ترجمهٔ پیام `FinalMask`. [جزئیات](docs/RELEASE-5.1.92.md).

# 5.1.91

**قابلیت‌های جدید:** اعمال واقعی و هم‌زمان ماژول‌ها روی `Xray`، `sing-box`، `TUN`، `Fox/EntryHop` و `Mihomo` همراه با توضیحات ساده و کاربردی، جعل واقعی موقعیت مکانی (`GPS Spoofing`) در دو حالت تطبیق با IP خروج و شهر دلخواه، تغییر زندهٔ اندازهٔ فونت در اندروید و دسکتاپ، مودال تفکیک‌شدهٔ تغییرات نسخه، و تکمیل صددرصدی ترجمهٔ همهٔ زبان‌های دسکتاپ و اندروید.
**رفع باگ‌ها:** رفع خطای دسترسی پوشهٔ `WebView2` (`EBWebView`) در `Program Files`، رفع خطای `0.0.0` و نارسایی دانلود/نصب در بخش آپدیت هسته‌ها و برنامه، اصلاح فاصله و هم‌ترازی نوتیفیکیشن‌ها و متون راست‌به‌چپ (`RTL` و اعداد حجم/سرعت)، رفع خطای نمایش اشتباه «وضعیت قانون تأیید نشد» در ماژول‌ها و حذف برچسب‌های `(بتا)`. [جزئیات](docs/RELEASE-5.1.91.md).

# 5.1.9

افزودن هستهٔ `Usque (MASQUE H3/H2)` و یکپارچه‌سازی `Aether` و `WARP` در بسته‌های اصلی دسکتاپ و اندروید، حالت Chain با Psiphon و عبور از اختلال مخابرات/ایرانسل، رفع باگ قفل‌شدن IP ایران روی روباه و خاکستری‌شدن ماژول‌های دسکتاپ، بازگرداندن پراکسی سیستم در ماژول‌ها، ویجت و کاشی سریع اندروید، بخش جدید بروزرسانی مستقل هسته‌ها زیر ماژول‌ها و راهنمای گام‌به‌گام آپدیت برنامه، پشتیبانی از اندروید ۷ تا ۹ (`ARM64` و `32-bit ARM`) و ویندوز ۳۲بیتی/۷+، اصلاح تغییر سایز پنجره و نوتیفیکیشن دسکتاپ، و ارتقای `Xray 26.12.8` و `sing-box 1.14.9`. [جزئیات](docs/RELEASE-5.1.9.md).

# 5.1.5

فعال‌شدن پیش‌فرض پینگ و لوکیشن پس از اتصال در دسکتاپ و اندروید، رفع باگ نمایش‌ندادن لوکیشن در دسکتاپ به همراه دکمهٔ رفرش پینگ/لوکیشن و کارت مصرف ثبت‌شدهٔ پروفایل، بازطراحی مینیمال و دسته‌بندی‌شدهٔ ماژول‌ها با ۴ ماژول مسیریابی جدید، و به‌روزرسانی هستهٔ `sing-box` به `1.14.8` و دیتابیس‌های Geo. [جزئیات](docs/RELEASE-5.1.5.md).

# 5.1.4

مدیریت ماژول‌ها، Smart Engine بازگشت‌پذیر، تاریخچهٔ محدود بررسی مسیر با حذف امن بدون قطع ماژول‌های فعال، بازگردانی پراکسی ویندوز هنگام ازدست‌رفتن مالکیت، بسته‌های بهینهٔ دسکتاپ و اندروید، و بستهٔ جداگانهٔ اندروید ۹ (ARM64). [جزئیات](docs/RELEASE-5.1.4.md).

# 4.9.6

اصلاح نصب ۱۶ کیلوبایتی اندروید، راه‌اندازی غیرمسدودکنندهٔ VPN، پینگ پیش‌فرض‌های قدیمی، مرتب‌سازی زنده، آماده‌سازی ۷۰ ثانیه‌ای و تبلیغ کوچک پس از اتصال. [جزئیات](docs/RELEASE-4.9.6.md).

# 4.9.5

پایداری روباه، TLS fragmentation، MTU و تحمل وقفهٔ موبایل؛ تست اولیه حداکثر ۹۰ کانفیگ در دسته‌های ۱۵تایی؛ هسته‌های جدید و تبلیغات قابل کنترل. [جزئیات](docs/RELEASE-4.9.5.md).

# 4.9.4

- Fox: fix SOCKS admission stalls after 64 live connections, isolate background pass refresh from active connections, detect unresponsive HTTP/2 uplinks, bound CONNECT establishment without killing established streams, and distinguish request throttling from confirmed quota exhaustion.
- Preserve Android signing identity and advance all APKs to versionCode 45940000.

## 4.9.3

Independent bounded latency and exit-location diagnostics, preserved successful samples, measured throughput with provider fallback, Android upload/download test and one-time Persian upgrade default. Signed APK installation and 4.9.2 upgrade gates. See docs/RELEASE-4.9.3.md.

## 4.9.2

- Restore checksum-verified Android Geo databases required by the default routing rules; copy assets atomically.
- Fix the Android regression that stopped a healthy VPN when a test URL failed.
- Separate tunnel readiness from Internet reachability on desktop and CLI; retain strict real HTTP latency tests.
- Resolve copied localhost Fox links only for an unambiguous local account; reject absent local SOCKS upstreams before desktop tunnel startup.
- Exercise production Android VPN startup, HTTP traffic and manual disconnect with both tunnel modes and an unreachable test endpoint.

# 4.9.1

Home disconnect targets the active session and cancels pending Best, Fox, pool, restart and recovery requests. Best rechecks HTTP reachability on the current network. HTTP errors, redirects and captive-portal responses no longer count as successful connectivity probes. Android removes the direct TCP preflight, updates its native runtime and HEV 2.19.0, and builds strict response checks into the native measurement path. Fox adds secure edge DNS bootstrap with verified TLS identities and one bounded proxy-pass renewal.

# 4.9.0

Serialized connection lifecycle and Best selection, independent Windows TUN adapter generations, physical uplink binding alongside other VPN routes, runtime-bound desktop traffic statistics, and explicit Android Best connection with stale network callback protection. See [release notes](docs/RELEASE-4.9.0.md).

# 4.8.0

Windows Xray connections use the sing-box TUN bridge with native route readiness; profile connection buttons start the connection; Fox tests own their helper; primary Xray traffic metrics bypass system proxy. Desktop Xray pinned to v26.10.13, as bundled by the new PattN release. See [release notes](docs/RELEASE-4.8.0.md).

# 4.7.2

Fix Fox country dropdown recycling, native SOCKS integration and Windows TUN initialization/readiness. See [release notes](docs/RELEASE-4.7.2.md).

# 4.7.1

Firefox tunnel lifetime, REC, TUN bridge, custom-profile metrics and live subscription allowance fixes. See [release notes](docs/RELEASE-4.7.1.md).

# 4.7.0

Guided Fox login, Guardian activation recovery, consistent Persian/English UI and CLI, and refreshed responsive downloads. See [release notes](docs/RELEASE-4.7.0.md).

## 4.4.0 — Verified routes and simpler connections

- Optional automatic real-latency testing and sorting when the default subscription exists and is enabled, on startup and manual refresh. Desktop preparation reports real progress and locations before Home; skip/cancellation is bounded.
- Best/selected desktop connection uses the requested server and awaits the actual core start. Failed or untested profiles cannot be selected as best.
- Isolated Xray/sing-box custom-profile probes retain outbound chains and leave the original configuration file intact. Android custom probes exclude conflicting service/TUN inbounds.
- Integrate PattNG 2.3.10-P63 source and transactional profile/subscription persistence, request IDs, focus indicators and TV remote activation. Ship a signed Universal APK.
- PattN 7.25.5-P32 has no desktop C#/resource changes from the integrated P31 base; update its runtime dependencies and apply Dicode-specific DIRECT process priority and desktop page persistence.
- Managed desktop Aether/Psiphon entry hops, scoped to one profile, one subscription or all; real SOCKS traffic validation, first/best policies, network-scoped winning mode, bounded scans, logs, lifecycle cleanup and configurable recovery threshold. Aether→Psiphon/Tor presets and existing local SOCKS mode are available.
- Android Aether/Psiphon uses P63 native profiles/chains; optional transport discovery on selected Aether profiles with first/best policies, real traffic tests, network cache and manual rescan. Custom command lines are preserved and not rewritten.
- FinalMask discovery for individual TLS/Xray profiles on both platforms persists a candidate only after two successful real probes. No unsupported Desync switch is advertised.
- Opt-in SNI import preset uses unsafe ClientHello fingerprint, supported TCP fragmentation and cipher suites without disabling certificate verification or overwriting an existing mask/cipher list.
- Runtime pins: desktop Xray v26.10.9; AndroidLibXrayLite v26.10.10; sing-box v1.14.3; Mihomo v1.19.32 (latest unchanged); Aether v2.3.0. SHA-256 pins are checked before packaging.
- Updated responsive bilingual 4.4 download page, including Universal APK.

Compatibility: managed desktop entry hops reject custom JSON rather than guessing a chain. Aether is unavailable on Android x86; it is included on arm64-v8a, armeabi-v7a and x86_64. UDP depends on the selected helper/transport. Android discovery is applied before a user starts an Aether profile and can be rerun manually; it does not reconfigure a running VPN's helper automatically. Desync is not implemented by the pinned Xray fork.

## 4.3.0 — Refresh, diagnostics and subscription reliability

- Desktop refresh downloads the selected subscription (or all subscriptions), shows status, cancels diagnostics before profile replacement, and preserves the active connection.
- Compact responsive server rows, a dedicated subscription selector, and completed/total progress for latency, speed, location, security and reachability with cancellation.
- Deleted built-in subscriptions remain absent on existing installations; opening the pool does not recreate its group. Android preserves an empty list after deleting the final subscription.
- Merged subscriptions deduplicate connection identities while preserving distinct credentials and TLS settings.
- Desktop Reports receives persistent log events and retains paused events. Android loads logs on opening and correctly selects app/core tags across its processes.
- Desktop Xray 26.10.8 and Android libv2ray 26.10.9, pinned with SHA-256. Updated 4.3.0 downloads and release highlights.

## 4.2.2 — Desktop interface redesign

- Compact, bounded profile workspace with numbered rows, country icons, aligned diagnostics and consistent line icons.
- Reactive active-server selection and security-test busy state preserved across refreshes.
- Compact connection panel, updated light/dark palettes and no continuous power animation.
- Responsive download cards; synchronized binary, installer and Android versions.
- Headless desktop layout previews in RTL/LTR and both themes; web checks on desktop and mobile.

# Changelog

## 4.2.0 (stable)

- Virtualized profile cards, independent metric skeletons and concurrent diagnostic lanes.
- Serialized temporary-core allocation and readiness checks prevent port collisions.
- AppData bundle migration and canonical Mihomo selection repair upgrades on existing installs.
- Complete Persian resource coverage, format-parameter checks and consistent desktop forms.
- Android bounded concurrency, concurrent subscription fetches and diagnostic-safe cleanup.
- Four signed Android APK architectures; refreshed bilingual responsive download page.
- Validate exact bundled core versions and include runtime-versions.json in desktop packages.


## 4.1.1-pre.1

- PattN 7.25.5-P31 desktop core integration with cancellable probes and independent metrics.
- Embedded settings tabs and redesigned profiles workspace.
- Retired DicodeSpo and merged the two official feeds under Dicode Config Checker on desktop and Android.
- PattNG P60 native batch cancellation and refreshed verified geo data.
- Bundle PattN Xray v26.10.7 with SHA-256 verification on all desktop platforms.


## 4.1.0 (stable)

First stable release of the 4.x series. Highlights of everything included since 4.0.0:

### New
- **DicodeSpo sources subscription**: the app's first subscription aggregates free configs from curated public sources — Patterniha Free-Configs (priority #1), 0xRadikal Top100, roosterkid, ermaozi, MatinGhanbari, barry-far, SoliSpirit, Pawdroid, peasoft and Epodonios. Plain and base64 sources are handled, results are deduplicated and capped (500) so it stays light. Available on desktop and Android; individual sources can be disabled or edited from desktop settings, and the server-pool flow now also falls back to DicodeSpo when the Config Checker cache has nothing healthy.
- **Sanctions reachability check**: 22 services with strict-service gating, failed-service names reported, and full per-service management from desktop settings (search, enable-all, add/edit/delete/reset).
- Telegram channel button in About (t.me/dicodeping); in-page tabbed Settings (General / Sanctions / DicodeSpo sources).

### Fixed
- "Core failed to start": geo assets are copied beside every core binary; core stdout/stderr is always captured into the gui log and the Reports page; instant-exit errors include the core's own message.
- TUN connections: the legacy hosts DNS rule (`ip_accept_any`) that sing-box 1.14 rejects was rebuilt as an explicit domains rule — verified with `sing-box check` against the real installed binary; deprecated `independent_cache` removed.
- Reports page now truly fills (compiled-binding + code items source) with colored level badges, live filter, autoscroll.
- Latency/speed/location/sanctions/security tests: instant reset of previous values with a shimmer placeholder, then live per-server results; superseding a running test works.
- `ERR_QUIC_PROTOCOL_ERROR`: QUIC (UDP 443) is rejected in TUN mode so browsers fall back to TCP/TLS.
- Domain filter in TUN mode (URLs and full:/regexp:/geosite:/keyword: entries).
- Persian bidi alignment in mixed-language strings; theme-aware buttons; RTL table headers; toast theming; sidebar navigation and page transitions.

### Cores
- Xray v26.9.30, sing-box v1.14.2, mihomo v1.19.32, PattNG 2.3.10-P60, AndroidLibXrayLite v26.10.4, Loyalsoldier geo 202610042206 — all pinned with SHA-256 in release CI.
- Android versionCode 401000; desktop FileVersion 4.1.0.1.


## 4.0.6 (pre-release)

- **Fix TUN connections**: the generated sing-box DNS config contained the hosts rule `{ ip_accept_any: true }`, which sing-box 1.14 rejects (`FATAL initialize dns router: Response Match Fields ... require match_response to be enabled`) — found in the app's own log and verified with `sing-box check` against the installed binary. The hosts DNS rule is now built from the known hosts domains (full match), and the config validates cleanly.
- Remove the deprecated `independent_cache` DNS option (silences the sing-box 1.14 warning).
- Reports page: the log list items source is now wired both via compiled binding and code, so the page fills in every scenario; core output recording from 4.0.5 continues.
- Theme-styled toasts/alerts: NotificationCard follows the active palette with type-colored borders (info/warning/error/success).
- Latency/speed/location/sanctions/security tests run through the recorded pipeline; a `--` result means the probed proxy itself did not answer (the log shows why).
- Bundled mihomo remains v1.19.32 (latest stable); users on older local cores can update from Settings → Check updates.
- Android versionCode 400601.

## 4.0.5 (pre-release)

- Root-cause the "core failed to start" report by testing the real installed app: Xray exited instantly because it resolved `geosite.dat` next to its own exe while the assets live in `bin/`. Geo files are now copied beside every core binary on launch, and the asset environment variable is verified.
- Always capture core stdout/stderr: every core line is persisted to the gui log (so "see the report" finally has content) and sent to the Reports page; an instant-exit failure now includes the core's own error message.
- Fix the Reports page being empty: the log list was never given its items source. The page now populates from the live message stream and today's log file.
- Settings become an in-page tabbed section: a General tab (existing dialogs) and a Sanctions-check tab embedding the services editor with search, enable-all, add/edit/enable/disable/delete and reset-to-defaults.
- Theme-aware button styling (surface, border and hover follow the active palette), right-aligned DataGrid column headers for the Persian-first tables.
- Home page: the power button uses a line power icon with a soft breathing animation and a green connected state; the location card shows the drawn country flag (Windows cannot render flag emoji) plus a pin icon.
- About page: add a Telegram channel button (t.me/dicodeping).
- Android versionCode 400501; bundled mihomo remains v1.19.32.

## 4.0.4 (pre-release)

- Fix the connection blockers seen in user logs: profiles whose `XHTTP extra`/`Finalmask` JSON from the subscription is invalid no longer produce validation errors that abort the connection — the broken extra is stripped with a warning and the server connects with plain transport.
- Block QUIC (UDP 443) in TUN mode for both Xray and sing-box routing so browsers fall back to TCP/TLS instead of failing with `ERR_QUIC_PROTOCOL_ERROR`.
- Rebuild the Reports page: every event and core output line is now recorded (parsed from the live message stream and today's log file) with colored level badges (INFO/WARN/ERROR/DEBUG), a live regex filter, autoscroll and copy/clear.
- Rewrite the sanctions reachability check: 22 default services (Gemini, Google AI Studio, ChatGPT, OpenAI API, Docker Hub, YouTube, Netflix, Spotify, GitHub, Steam, ...) with strict-service gating, failed-service names reported in the result. The service list is fully manageable from desktop settings (add/edit/enable/disable/delete/reset to defaults) and Android now uses the same richer, stricter logic.
- Fix the domain filter in TUN mode: pasted URLs are reduced to their host and `full:`/`regexp:`/`geosite:`/`keyword:` entries map to their sing-box counterparts instead of silently never matching.
- Fix Persian text alignment in mixed Persian/Latin strings by inserting RTL marks (U+200F) across the Persian resource strings.
- Dark theme now uses the neutral gray ramp requested in feedback: `#141414` page background, `#1F1F1F` surfaces, `#242629` elevated surfaces.
- Android versionCode 400401; bundled mihomo remains v1.19.32 (latest stable).

## 4.0.3 (pre-release)

- Fix the sidebar regression that froze navigation on the Home page: the page-switch event handlers were never wired in 4.0.2. Navigation now also re-triggers on click and lands with a calm slide-fade transition.
- Give the header quick actions (Server pool, Smart connect, Refresh) minimal single-stroke line icons.
- Fully localize the Server Pool window and the pool service progress messages (`DicodePool*` resources, Persian included); the pool window follows the language flow direction (RTL for Persian).
- Add short description headers to every page and give the Reports page the same title card as the others.
- Refine the dark theme palette: clearly dark surfaces with stable borders, never pitch black.
- Android versionCode 400301 with install guidance: pick the universal or arm64-v8a APK, and re-download if a "parse package" error appears (partial downloads break installation).

## 4.0.2 (pre-release)

- Redesign the desktop navigation rail with minimal single-stroke line icons; it renders on the visual right in Persian (RTL) and the visual left in English (LTR), because window flow direction now follows the selected language instead of forcing RTL everywhere.
- Translate the remaining 116 English-only UI strings (DNS pages, routing rules, policy groups, transport/security fields, proxy-chain messages) to Persian in `ResUI.fa.resx`.
- Latency testing no longer refuses work while a previous test is running: the stale loop is superseded automatically, stale delay/location/sanctions values are cleared up front, and rows pulse with a shimmer placeholder until a numeric result arrives.
- Remove false "update available" prompts: unparseable remote tags (alpha releases such as `v1.15.0-alpha.10`) are no longer reported as updates, and the periodic check stays completely silent when everything is already current.
- Android now targets the stable Android 16 (`targetSdk 36`), fixing installer complaints that the app "was designed for an older Android" on stable devices; Android versionCode 400201, desktop FileVersion 4.0.2.1.

## 4.0.1 (pre-release)

- Bump desktop and Android display versions to 4.0.1, with desktop FileVersion 4.0.1.1 and Android versionCode 400101.
- Update bundled desktop runtimes to Xray v26.9.30, sing-box v1.14.2, mihomo v1.19.32 and Loyalsoldier geo data 202610042206 with SHA-256 verification in release CI.
- Update Android native integration to PattNG 2.3.10-P60 and AndroidLibXrayLite/libv2ray v26.10.4 with pinned commit/hash validation.
- Mark the GitHub publication as a pre-release for public validation of the redesigned desktop UI and full English-language coverage.

## 4.0.0 (stable, revision 2)

- Prefer an already working DicodePing proxy regardless of its subscription, then the system route provided by another VPN, before touching the official subscription.
- Validate both the channel list and real Telegram previews on the candidate route; only update/test/connect the official subscription when neither existing path works.
- Keep cached official profiles usable when refresh fails, and request Android VPN permission lazily only if the official-subscription fallback must actually start.
- Keep public version 4.0.0 while using Android versionCode 400001 and desktop FileVersion 4.0.0.1 for an in-place stable update.

## 4.0.0 (stable, revision 1)

- Add pre-run controls for the desired number of successful pool servers (1–200) and real-ping rounds per server (1–10) on desktop and Android.
- Reuse the product's main Real Ping engine in the pool: stabilized SOCKS/HTTP measurements on desktop and the shared TCP-gated native outbound-delay probe on Android.
- Run tests concurrently with bounded workers, show live successful/target counts, and stop scheduling work automatically when the requested target is reached.
- Turn the pool Stop action into a graceful checkpoint during testing: completed successful servers are saved immediately, while hard lifecycle cancellation and zero-result runs preserve the previous pool.
- Ship the accumulated Telegram parser, official-subscription startup, PattNG 2.3.7-P42 and pinned-core fixes as the stable 4.0.0 release without removing user subscriptions or Dicode-specific features.

## 3.9.0 (pre-release, revision 4)

- Accept valid V2Ray links from public Telegram previews even when optional message timestamps or legacy wrapper classes are absent; source order still selects the four newest visible links.
- Send destination-specific HTTP headers, use browser-compatible Telegram requests and retry unusable previews through `telegram.me`; Telegram/MTProto/SOCKS proxies remain excluded.
- Scope automatic startup refresh, real-path ping, ordering and location discovery to the official default subscription on desktop and Android, avoiding aggregate/user-pool native test batches and startup races.
- Preserve cached official profiles when refresh is unavailable. Android versionCode 309003 and desktop FileVersion 3.9.0.4 keep the public version at 3.9.0 while allowing an in-place pre-release upgrade.

## 3.9.0 (pre-release, revision 3)

- Select the newest available link-bearing Telegram messages without the unrequested seven-day/device-clock rejection; show source dates instead of labelling every candidate fresh.
- Handle varied HTML attributes, encoded characters and inline formatting; distinguish unavailable previews from messages without V2Ray links.
- Create and migrate the separate «سرور های استخر» subscription when the pool page opens, before collection succeeds, preserving default subscriptions and saved pool profiles.
- Run both production parsers against real Telegram HTML in release CI, alongside deterministic regression tests. Report empty collection and import failure before the ping stage.
- Preserve the three successful samples at or below 900 ms requirement. Android versionCode 309002, desktop FileVersion 3.9.0.3.

## 3.9.0 (pre-release, revision 2)

- Separate local connection readiness from GitHub source availability; remove the two-second Android source-download health check.
- Await startup, retry source endpoints, and show the actual failing stage without claiming a working VPN is disconnected.
- Add bounded live logs, per-round ping results, progress, copy, follow-scroll and rerun controls on both platforms.
- Keep version 3.9.0 while increasing Android upgrade code and desktop file revision.

## 3.9.0 (pre-release)

- Add the server pool page on desktop and Android: default-subscription bootstrap, current public channel collection, three real probes, and a dedicated validated subscription.
- Reject Telegram proxies, failed probes and any sample above 900 ms; bound concurrent downloads and tests and preserve the previous pool on interruption.
- Integrate PattNG P42 fixes and pin Android/Desktop Xray v26.9.7 with SHA-256 verification while retaining Dicode's custom UI, traffic, filtering and sanctions features.
- Share Android's dynamic proxy port between UI and VPN processes.
- Make CI propagate desktop test failures and run Android unit tests before packaging.

## 3.0.5

- بازنویسی اعمال تم دسکتاپ با تعویض هم‌زمان ThemeVariant و پالت تمام پنجره‌های باز.
- پالت‌های مستقل و خوانا برای Light، Dark، Aquatic، Desert، Dusk و NightSky.
- یکپارچه‌سازی رنگ متن، آیکون، جدول، منو، کارت و نوار وضعیت و بازطراحی مینیمال فاصله‌ها و سطوح.
- رفع صفر ماندن دانلود/آپلود نوار پایین Android با انتقال IPC از پردازهٔ واقعی VPN به رابط.
- نمونه‌برداری یک‌ثانیه‌ای مقاوم در برابر خطای موقت و رفع حلقهٔ زمان‌بندی‌ای که نمونه‌ها را دائماً رد می‌کرد.
- بررسی لاگ گزارش‌شده و تحمل خطاهای TLS، گواهی و timeout شبکه بدون کرش داخلی.

## 3.0.4

- بازسازی منابع رنگ دسکتاپ با پس‌زمینهٔ opaque و تم روشن/تیرهٔ واقعی و خوانا.
- جداسازی فرمان اتصال از reloadهای داخلی؛ قطع دستی دیگر با انتخاب سرور، اشتراک یا تنظیمات لغو نمی‌شود.
- ساده‌سازی جدول و نوار ابزار دسکتاپ و مخفی‌کردن جزئیات کم‌کاربرد در نمای پیش‌فرض.
- تبدیل شمارندهٔ ترافیک اندروید به جریان زنده و مقاوم در برابر خطاهای موقت هسته.
- اصلاح ترتیب و تراز دانلود، آپلود و حجم اشتراک در فارسی و عربی با ایزوله‌سازی LTR.
- بسته‌بندی آخرین Xray موجود (26.7.28) و GeoFile نسخهٔ 202608222215 با اعتبارسنجی SHA-256.

## 3.0.3

- رفع پرش پینگ، سرعت و لوکیشن دسکتاپ و جلوگیری از تغییر انتخاب دستی هنگام تازه‌سازی.
- اصلاح کامل تم روشن/تیره و افزودن Open Sans برای متن انگلیسی در دسکتاپ و اندروید.
- فیلتر دامنهٔ عملیاتی برای کانفیگ‌های عادی، JSON سفارشی و زنجیره‌ای در حالت فقط/استثنا.
- پشتیبانی از ساب‌های Base64 استاندارد، URL-safe و بدون padding و نمایش حجم مصرف‌شده/کل.
- ثبت مصرف زنده و روزانهٔ اندروید به تفکیک سرور و صفحهٔ گزارش کنترل مصرف.
- جلوگیری از تداخل آزمون، بروزرسانی اشتراک و پردازه‌های TUN و مرتب‌سازی لاگ دسکتاپ.
- همگام‌سازی بهبودهای مرتبط نسخه‌های دسکتاپ 7.24.8 و PattNG 2.3.5-P30.

## 3.0.2

- رفع کرش اتصال هوشمند ناشی از شناسه‌های تکراری و اتصال واقعی به بهترین سرور.
- پایدارسازی نتایج پینگ، سرعت و لوکیشن و تفکیک آن‌ها در نوار وضعیت.
- بروزرسانی Xray و Mihomo و افزودن GeoFile تازه و اعتبارسنجی‌شده.
- ساده‌سازی اشتراک، بروزرسانی و تنظیمات دسکتاپ و احیای نمایش گزارش‌ها.

## 3.0.1

- فیلتر دامنهٔ مستقل و اعمال آنی در دسکتاپ و اندروید با حالت Only/Bypass.
- نوار وضعیت مینیمال دسکتاپ با اتصال/قطع، اطلاعات مسیر و مجموع ترافیک؛ گزارش‌ها به مودال تنظیمات منتقل شدند.
- ماندگاری محافظت‌شدهٔ پینگ، سرعت و لوکیشن تا رسیدن نتیجهٔ معتبر جدید.
- مجموع دانلود و آپلود در دسکتاپ، اندروید و اعلان VPN.
- آزمایش امنیت پیکربندی همهٔ سرورها (بتا) و نمایش نتیجه در فهرست.
- اصلاح تم‌های دسکتاپ و فعال‌شدن ضربه روی وضعیت اتصال اندروید.

## 3.0.0

- refresh فهرست desktop اتمیک شد و دیگر هنگام پایان یا هم‌پوشانی تست‌ها کل نتایج چشمک نمی‌زنند یا ناپدید نمی‌شوند.
- فقط ping، speed و location موفق ذخیره می‌شوند؛ پیام‌های تست و خطا هیچ مقدار معتبر قبلی را بازنویسی نمی‌کنند.
- real ping در نخستین اجرای desktop خودکار آغاز می‌شود و Location هرگز latency ذخیره‌شده را تغییر نمی‌دهد.
- اتصال TUN دسکتاپ کنترل زنده و سبزِ متصل/قطع دارد و وضعیت آن مستقیماً از Core خوانده می‌شود.
- FAB اندروید به‌صورت واکنش‌گرا در سمت چپ، بالای نوار وضعیت قرار گرفت؛ لاگ desktop کارت‌بندی و آیکون Location به کرهٔ زمین تبدیل شد.
- مقایسهٔ نسخه اصلاح شد تا نصب‌های Pre12 نسخهٔ پایدار 3.0.0 را به‌درستی به‌عنوان بروزرسانی ببینند.

## 3.0.0-pre.12

- اتصال دستی و هوشمند desktop بازخورد روشن «اتصال/قطع» دارند و انتخاب مسیر پیش از راه‌اندازی اعلام می‌شود.
- مکان‌یابی desktop از latency مستقل شد و با API جایگزین از مسیر همان پراکسی تلاش می‌کند؛ مقدار location دیگر ping را بازنویسی نمی‌کند.
- ذخیرهٔ هم‌زمان ping، سرعت و location در desktop سریالی شد تا نتیجه پس از چند ثانیه ناپدید نشود.
- FAB اتصال دستی Android به نوار پایین متصل شد تا روی فهرست یا وضعیت اتصال قرار نگیرد.
- دعوت کانال رسمی `t.me/dicodeping` حداکثر سه‌بار نخست اجرا نمایش داده می‌شود؛ بررسی update نیز کانال Pre-release خود DicodePing را پیش‌فرض می‌گیرد.

## 3.0.0-pre.11

- بسته‌های desktop اکنون `geosite.dat` و `geoip.dat` را همراه Core دارند؛ TUN و اتصال هوشمند با ruleهای geosite بدون خطای شروع اجرا می‌شوند.
- صف ذخیرهٔ ping، location و speed در desktop thread-safe شد تا با refresh یا اجرای موازی ناپدید نشوند.
- آیکون آزمایش لوکیشن desktop به آیکون برداری قابل‌نمایش تغییر کرد.

## 3.0.0-pre.10

- آزمایش لوکیشن بتا برای همهٔ سرورهای نمایان به‌صورت جدا از latency اجرا و ذخیره می‌شود.
- Android: نمایش لوکیشن/پرچم از پینگ جدا شد، اتصال هوشمند به دکمهٔ کنار جست‌وجو منتقل و FAB دستی فاصلهٔ امن‌تری گرفت.
- Desktop: آزمایش دسته‌ای لوکیشن، تب لوکیشن، پنل پایینی پیش‌فرضِ قابل‌مشاهده و نگه‌داری پینگ‌های ذخیره‌شده تکمیل شد.
- فیلتر دامنهٔ bypass/only-domain کنار مسیریابی برنامه‌ها در هر دو کلاینت باقی و فعال است.

## 3.0.0-pre.6

- مسیر runtime دسکتاپ اصلاح شد: Xray در `bin/xray/` و sing-box در `bin/sing_box/` همراه package قرار می‌گیرند.
- بارگذاری اولیهٔ دسکتاپ ابتدا cache را نمایش می‌دهد و سپس دریافت ساب و تست واقعی را در پس‌زمینه کامل می‌کند.
- تست واقعی و تست سرعت پس از آماده‌شدن runtime با مسیر واقعی proxy اجرا می‌شوند.
- اتصال‌های desktop به دو FAB آیکونی واکنش‌گرا تبدیل شدند و ستون‌های کانفیگ responsive شدند.
- زبان پیش‌فرض Android فارسی شد و متن‌های فنی از چیدمان معکوس RTL خارج شدند.

## 3.0.0-pre.5

- همهٔ آیکون‌های قابل‌نمایش DicodePing در tray، پنجره، اعلان، Quick Settings و launcher یکپارچه شد.
- دریافت ساب پیش‌فرض، تست واقعی مسیر و مرتب‌سازی بهترین‌به‌بدترین در ورود Android و desktop اجرا می‌شود.
- اتصال هوشمند در desktop در نصب تازه ابتدا تست واقعی را کامل می‌کند و سپس بهترین گره را انتخاب و متصل می‌سازد.
- Xray 26.3.27 و sing-box 1.13.19 با کنترل SHA-256 به بسته‌های Windows، Linux و macOS افزوده شدند.
- نام‌های قدیمی از متن‌های قابل‌نمایش و پیام‌های updater حذف شد.

## 3.0.0-pre.4

- خروجی محصول و updater دسکتاپ با نام DicodePing منتشر می‌شود؛ Windows دارای installer و portable مستقل است.
- Android با package id ثابت و امضای release در CI ساخته می‌شود تا مسیر به‌روزرسانی حفظ شود.
- تب‌های Android به «همه» و «Dicode Config Checker» محدود شد؛ گروه Local configs مخفی است و کانفیگ‌های دستی حفظ می‌شوند.
- دو FAB آیکونی در دو سمت صفحه قرار گرفتند، اتصال هوشمند حین تست spinner نشان می‌دهد و Location beta به منوی سه‌نقطه رفت.
- زبان پیش‌فرض و جهت رابط دسکتاپ فارسی/RTL و منوی تبلیغاتی حذف شد.

## 3.0.0-pre.3

- Electron از دسکتاپ حذف و کلاینت مستقل Avalonia/.NET مبتنی بر v2rayN 7.24.7 جایگزین شد.
- نام، آیکن، فونت Vazirmatn و ظاهر دسکتاپ با زبان بصری Android DicodePing یکپارچه شدند.
- اجرای دسکتاپ با دسترسی Administrator اجباری و TUN به تنها مسیر اتصال تبدیل شد.
- Subscription پیش‌فرض DicodePing در شروع دریافت می‌شود، تست واقعی اجرا و لیست سریع‌ترین به کندترین مرتب می‌گردد.
- Android: دو FAB مستقل برای اتصال دستی و اتصال هوشمند، فاصلهٔ امن از پنل وضعیت، Location Test بتا و نمایش پرچم اتصال فعال افزوده شد.
- نام placeholder قدیمی `Default` بدون حذف کانفیگ‌های دستی به `Local configs` مهاجرت یافت.

## 3.0.0-pre.2

- بازطراحی کامل رابط دسکتاپ با گردش‌کار group/profile الهام‌گرفته از v2rayN 7.24.7.
- طراحی مینیمال خطی Dicode برای Windows، Linux، macOS و Android.
- لوگوی رسمی جدید در launcher، پنجره و بسته‌های نصب.
- فونت Vazirmatn در تمام رابط‌های دسکتاپ و Android.
- تجمیع و نمایش همه subscriptionها در تب نخست و همگام‌سازی خودکار دسکتاپ.
- FAB سمت راست برای تست واقعی و اتصال خودکار به بهترین کانفیگ.
- کارت‌های کانفیگ، جست‌وجو، گروه‌های ساب، وضعیت اتصال و نتایج اسکن بازطراحی شدند.
- هیچ تغییری در هستهٔ Xray، منطق ساخت کانفیگ یا موتور real-path scanner انجام نشده است.

## 3.0.0-pre.8

- بازنویسی کامل desktop و core؛ هیچ کد runtime نسخه‌های قبلی ادامه داده نشده است.
- هستهٔ import و subscription چندپروتکلی با منبع پیش‌فرض DicodeConfigChecker.
- تست واقعی SOCKS → TLS → HTTP با median، jitter، loss و score.
- Xray batch isolation و اسکن هم‌زمان bounded.
- UI تازهٔ client/scanner/sources برای desktop.
- Android native مبتنی بر PattNG 2.3.4-P26 با برند و ساب DicodePing.
- pipeline چندسکویی برای Windows، Linux، macOS و Android.
## 3.0.0-pre.8

- زبان پیش‌فرض اندروید و دسکتاپ به فارسی قفل شد و مسیرهای قدیمی چینی از انتخاب زبان حذف شدند.
- بررسی بروزرسانی GitHub با User-Agent، fallback فهرست Release و انتخاب امن APK/ABI پایدار شد؛ نام F-Droid از خروجی‌ها حذف شد.
- پینگ واقعی در دسکتاپ و اندروید هنگام شروع تست پاک نمی‌شود و نتیجه‌ها بلافاصله ذخیره می‌شوند.
- پنل اطلاعات/پروکسی/اتصالات دسکتاپ در چیدمان پیش‌فرض زیر فهرست سرورها نمایش داده می‌شود و لاگ در کارت خوانا قرار گرفت.
- Location beta در هر دو رابط با ذخیرهٔ کشور، پرچم و IP اضافه شد.
- فیلتر دامنهٔ خاموش/عبور مستقیم/فقط VPN برای دامنه‌های مشخص‌شده به تنظیمات مسیریابی اندروید و دسکتاپ اضافه شد.
