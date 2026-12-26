# DicodePing 5.1.96 · Stable

<div dir="rtl">

نسخهٔ **۵.۱.۹۶** با تمرکز بر پایداری اتصال، مصرف بهینه‌تر منابع، سازگاری مسیریابی و پشتیبانی از سیستم‌های قدیمی‌تر آماده شده است. این انتشار نتیجهٔ بررسی گزارش کاربران، بازبینی تغییرات بالادستی، آزمون مسیرهای محلی و بازبینی گستردهٔ اندروید، دسکتاپ و RouterOS است.

## تازه‌ها و بهبودها

- **هسته‌ها و قوانین مسیریابی:** هسته‌های ارتباطی Xray، sing-box، Mihomo و Aether و داده‌های Geo به‌روز شدند. تغییرات مرتبط PattN 8.0.6-P52 و PattNG 2.4.9-P86 بررسی و به‌صورت انتخابی ادغام شده‌اند.
- **نسخهٔ مستقل Windows Legacy:** بسته‌های پرتابل x86 و x64 با رابط سادهٔ .NET Framework 4.8، sing-box و روش روباه (ورود مستقیم حساب و کد تأیید) برای Windows 7 SP1 / 8.1 ساخته شده‌اند. امکانات این نسخه با نسخهٔ مدرن یکسان نیست؛ TUN، WARP و ورود تعبیه‌شدهٔ مرورگر ندارد. برای Windows 10/11 نسخهٔ مدرن توصیه می‌شود.
- **مصرف باتری، رم و CPU ([#173](https://github.com/mcodersir/dicodePing/issues/173)):** کاهش نمونه‌برداری غیرضروری رابط هنگام خاموشی صفحه، حذف پیام‌های آماری یکسان، توقف به‌روزرسانی تبلیغاتِ صفحهٔ پنهان، کاهش رمزگذاری/بازنویسی دادهٔ سهمیهٔ بدون تغییر، نمونه‌برداری تنبل در Fox، آزادسازی منابع رابط و شبکه و کاهش تخصیص حافظهٔ پردازش آمار. زمان‌بندی نگه‌داری اتصال، پروتکل‌ها، بافرهای ترافیک و قابلیت‌های اتصال برای این بهینه‌سازی‌ها کاهش داده نشده‌اند. میزان صرفه‌جویی واقعی باتری به گوشی و شرایط استفاده وابسته است.
- **RouterOS / MikroTik:** اصلاح نصب تازه، ارتقا، راه‌اندازی پس از بوت، اعتبارسنجی پیش‌نیاز DNS و دیسک، حفظ داده‌های خصوصی، پایش مجزا برای آمادگی پورت و دسترسی بالادستی و بازگشت کنترل‌شده پس از خطا. راهنمای دستی و WinBox بازنویسی شده: [راهنمای نصب، ارتقا و عیب‌یابی](https://mcodersir.github.io/dicodePing/routeros.html).
- **کیفیت و امنیت انتشار:** ادغام محلی به‌روزرسانی‌های وابستگی مرتبط با پنج PR (#168–#172) و اصلاح YamlDotNet به 18.1.2 برای رفع هشدار امنیتی شناخته‌شده. گردش‌کارهای قدیمی GitHub Actions به نسخه‌های سازگار با Node 24 منتقل شده‌اند؛ کلید امضا و سازوکار بررسی صحت بسته‌ها حفظ شده است.

## باگ‌های برطرف‌شده

**دسکتاپ**
- رفع مشکلات ساخت و آغاز اجرای x86 مدرن؛ اصلاح تشخیص خطای راه‌اندازی و گزینهٔ رندر نرم‌افزاری.
- جلوگیری از جایگزینی بی‌اطلاع تنظیمات خراب با مقادیر پیش‌فرض و رفع اشکالات آغاز برنامه با تنظیمات قدیمی.
- اصلاح انتخاب هسته و پروفایل هنگام تغییر اتصال، نمایش نشست فعال واقعی و جلوگیری از باقی‌ماندن نشست پیشین برای پروفایل جدید؛ حفظ مسیر سالم قبلی هنگام نامعتبر بودن درخواست تازه.
- اصلاح EntryHop: نتایج اسکن قدیمی، تنظیمات تازهٔ کاربر را بازنویسی نمی‌کنند؛ کمک‌برنامهٔ ناسازگار با تنظیمات جدید مجدداً استفاده نمی‌شود.
- اصلاح تخصیص حافظه در پردازش آمار، آزادسازی پاسخ‌های موقت HTTP و منابع QR؛ حفظ داده‌ها در پشتیبان‌گیری.
- حذف ثبت تکراری هر خط از لاگ هسته و پوشاندن داده‌های حساس در گزارش؛ حفظ شدت اصلی پیام‌ها و اطلاعات آمادگی اتصال. هشدار قابل‌بازیابی Xray دربارهٔ نیافتن نام فرایند از خطای قطعی تفکیک می‌شود؛ قوانین مسیر تغییر نمی‌کنند.
- اصلاح اعتبارسنجی زنجیرهٔ گواهی، نام‌های معادل میزبان، مسیرهای امن فایل پیکربندی، پاک‌سازی Wintun، قواعد DNS/TUN، قواعد مرکب sing-box، تنظیمات PAC و قواعد مسیریابی؛ تنظیمات اختصاصی کاربر بدون بازنویسی خودسرانه حفظ می‌شوند.

**اندروید**
- رفع وضعیت اشتباه روش روباه پس از بازگشت به صفحه؛ نشست فعال در سرویس مالک نشست ثبت می‌شود.
- جلوگیری از ثبت‌نام تکراری WARP، اصلاح دسته‌بندی خطاهای Fox و تلاش مجدد برای ذخیرهٔ ناقص سهمیه.
- اصلاح حافظهٔ پروفایل: ویرایش، حذف یا جابه‌جایی، نتایج قدیمی نشان نمی‌دهد؛ ترتیب گروه‌ها و داده‌های جدید حفظ می‌شوند.
- جلوگیری از اثر نتایج آزمون لغوشده بر تست جدید یا انتخاب خودکار مسیر.
- اصلاح مسیریابی محدود به پروفایل/برنامه، تنظیمات multiplex نامعتبر، قواعد مسدودسازی، ورودی نامعتبر و تشخیص خرابی محل ذخیره‌سازی.
- آماده‌سازی بررسی سخت‌گیرانهٔ نصب و ارتقا برای اندروید جدید، بررسی ساختار بسته و امضا، بدون تغییر هویت نصب. نصب واقعی روی دستگاه Android 17 هنوز تأیید نشده است؛ اگر خطای نصب دارید ابتدا از داده‌ها پشتیبان بگیرید و برنامهٔ فعلی را حذف نکنید.

**روباه و روتر**
- حفظ سطح درست پیام‌های Fox، کاهش هشدارهای تکراری محدودیت پورت سرویس‌دهنده و تفکیک خطای واقعی اتصال؛ بدون استفاده از مسیر مستقیم جایگزین.
- اصلاح ثبت هویت مشترک WARP در هر اسکن و لغو محدودشدهٔ عملیات فرعی.
- RouterOS: اصلاح تنظیمات جدید sing-box، وضعیت واقعی کانتینر و مسیر دیسک، کنترل خطا قبل از ایجاد تغییر و حفظ داده‌های کاربر هنگام ارتقا. پورت 10810 پراکسی HTTP/SOCKS5 با احراز هویت است؛ پورت 10812 ورودی redirect است، نه پراکسی SOCKS. استفاده از مسیر transparent به آزمون مستقل شبکه نیاز دارد.

</div>

## Download for your system · دانلود براساس سیستم‌عامل

Choose the package for your operating system and architecture. If unsure on Android 10+, start with the phone Universal APK. برای اندروید ۷ تا ۹ از فایل‌های جداگانهٔ قدیمی استفاده کنید؛ فایل تلویزیون با گوشی متفاوت است. برای نصب روی نسخهٔ قبلی، نوع بسته و منبع نصب را حفظ کرده و پیش از ارتقا از داده‌ها پشتیبان بگیرید.

| System / سیستم | Download / دریافت |
| --- | --- |
| Android 10+ · Phone / Tablet · گوشی و تبلت | [![APK · UNIVERSAL](https://img.shields.io/badge/APK-UNIVERSAL-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-universal.apk)<br>[![APK · ARM64-v8a](https://img.shields.io/badge/APK-ARM64--v8a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-arm64-v8a.apk)<br>[![APK · ARMEABI-v7a](https://img.shields.io/badge/APK-ARMEABI--v7a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-armeabi-v7a.apk)<br>[![APK · X86_64](https://img.shields.io/badge/APK-X86_64-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-x86_64.apk)<br>[![APK · X86](https://img.shields.io/badge/APK-X86-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-x86.apk) |
| Android 7–9 · Legacy · قدیمی | [![APK · ARM64-v8a](https://img.shields.io/badge/APK-ARM64--v8a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-android9-optimized-arm64-v8a.apk)<br>[![APK · ARMEABI-v7a](https://img.shields.io/badge/APK-ARMEABI--v7a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-android9-optimized-armeabi-v7a.apk) |
| Android TV 10+ | [![TV APK · UNIVERSAL](https://img.shields.io/badge/TV%20APK-UNIVERSAL-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-tv-universal.apk)<br>[![TV APK · ARM64-v8a](https://img.shields.io/badge/TV%20APK-ARM64--v8a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-tv-arm64-v8a.apk)<br>[![TV APK · ARMEABI-v7a](https://img.shields.io/badge/TV%20APK-ARMEABI--v7a-2563EB?style=for-the-badge&logo=android&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-tv-armeabi-v7a.apk) |
| Windows 10/11 · x64 / x86 | [![EXE Installer · x64](https://img.shields.io/badge/EXE%20Installer-x64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x64-installer.exe)<br>[![EXE Installer · x86](https://img.shields.io/badge/EXE%20Installer-x86-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x86-installer.exe)<br>[![Portable ZIP · x64](https://img.shields.io/badge/Portable%20ZIP-x64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x64-portable.zip)<br>[![Portable ZIP · x86](https://img.shields.io/badge/Portable%20ZIP-x86-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x86-portable.zip)<br>[![Core pack · x64](https://img.shields.io/badge/Core%20pack-x64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x64-optional-cores.zip)<br>[![Core pack · x86](https://img.shields.io/badge/Core%20pack-x86-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x86-optional-cores.zip) |
| Windows Legacy · Win7 SP1 / 8.1+<br>(.NET Framework 4.8; reduced features) | [![Legacy ZIP · x64](https://img.shields.io/badge/Legacy%20ZIP-x64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-legacy-x64-portable.zip)<br>[![Legacy ZIP · x86](https://img.shields.io/badge/Legacy%20ZIP-x86-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-legacy-x86-portable.zip) |
| macOS 12+ · Apple Silicon / Intel | [![DMG · APPLE SILICON](https://img.shields.io/badge/DMG-APPLE%20SILICON-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-arm64.dmg)<br>[![DMG · INTEL x64](https://img.shields.io/badge/DMG-INTEL%20x64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-x64.dmg)<br>[![Portable ZIP · ARM64](https://img.shields.io/badge/Portable%20ZIP-ARM64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-arm64-portable.zip)<br>[![Portable ZIP · X64](https://img.shields.io/badge/Portable%20ZIP-X64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-x64-portable.zip)<br>[![Core pack · ARM64](https://img.shields.io/badge/Core%20pack-ARM64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-arm64-optional-cores.zip)<br>[![Core pack · X64](https://img.shields.io/badge/Core%20pack-X64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-x64-optional-cores.zip) |
| Linux x64 | [![DEB · DEBIAN · UBUNTU](https://img.shields.io/badge/DEB-DEBIAN%20%C2%B7%20UBUNTU-2563EB?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64.deb)<br>[![AppImage · X64](https://img.shields.io/badge/AppImage-X64-2563EB?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64.AppImage)<br>[![Portable ZIP · X64](https://img.shields.io/badge/Portable%20ZIP-X64-2563EB?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64-portable.zip)<br>[![Update metadata · ZSYNC](https://img.shields.io/badge/Update%20metadata-ZSYNC-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64.AppImage.zsync)<br>[![Core pack · X64](https://img.shields.io/badge/Core%20pack-X64-2563EB?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64-optional-cores.zip) |
| CLI · Windows / macOS / Linux · خط فرمان | [![CLI ZIP · WINDOWS x64](https://img.shields.io/badge/CLI%20ZIP-WINDOWS%20x64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x64-cli.zip)<br>[![CLI ZIP · WINDOWS x86](https://img.shields.io/badge/CLI%20ZIP-WINDOWS%20x86-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-windows-x86-cli.zip)<br>[![CLI ZIP · LINUX x64](https://img.shields.io/badge/CLI%20ZIP-LINUX%20x64-2563EB?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-linux-x64-cli.zip)<br>[![CLI ZIP · MAC ARM64](https://img.shields.io/badge/CLI%20ZIP-MAC%20ARM64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-arm64-cli.zip)<br>[![CLI ZIP · MAC x64](https://img.shields.io/badge/CLI%20ZIP-MAC%20x64-2563EB?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-macos-x64-cli.zip) |
| RouterOS 7 · Container (beta) · روتر | [![TAR · ARM64](https://img.shields.io/badge/TAR-ARM64-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-routeros-arm64.tar)<br>[![TAR · x86_64 / CHR](https://img.shields.io/badge/TAR-x86_64%20%2F%20CHR-2563EB?style=for-the-badge)](https://github.com/mcodersir/dicodePing/releases/download/v5.1.96/DicodePing-5.1.96-routeros-x86_64.tar) |

**[صفحهٔ دانلود رسمی / Download page](https://mcodersir.github.io/dicodePing/#download)** · **[همهٔ فایل‌ها و SHA-256 / Full assets & checksums](https://github.com/mcodersir/dicodePing/releases/tag/v5.1.96)** · **[راهنمای روتر / RouterOS guide](https://mcodersir.github.io/dicodePing/routeros.html)**

Windows Legacy: install the appropriate .NET Framework 4.8 prerequisites on a supported, updated host. It is not a full replacement for the modern client. Windows 7 SP1 execution has not been tested on an actual Windows 7 installation. macOS: choose Apple Silicon or Intel according to your Mac.

## Runtime updates · نسخهٔ هسته‌ها

| Component | 5.1.95 → 5.1.96 |
| --- | --- |
| Xray / AndroidLibXrayLite | 26.12.15 → **26.12.25** |
| sing-box | 1.14.9 → **1.14.11** |
| Mihomo | 1.19.35 → **1.19.36** |
| Aether | 2.5.2 → **2.5.4** |
| hev-socks5-tunnel | **2.21.0** (unchanged) |
| Usque | **5.0.0** (unchanged) |
| Wintun | **0.14.1** (unchanged) |
| GeoIP/GeoSite Iran | 202612160039 → **202612261113** |
| CN private GeoIP | 202612111518 → **202612240016** |
| Reviewed Android upstream | PattNG **2.4.9-P86** |
| Reviewed desktop upstream | PattN **8.0.6-P52** |

## English summary

**5.1.96** focuses on reliability and lower unnecessary background work, while preserving connection features and settings.

- Desktop: improved startup/configuration preservation, correct active profile and prepared-core identity, safer switching and EntryHop state reuse, routing/configuration validation, single redacted core-log reporting with preserved readiness, and more efficient resource disposal.
- Android: retained Fox active-session state after navigation, repaired profile/cache and diagnostic cancellation races, validated native Xray multiplex options, fixed bounded WARP registration and log severity, reduced redundant telemetry and quota writes.
- Separate Windows Legacy portable x86/x64 builds target Windows 7 SP1/8.1 with .NET Framework 4.8, sing-box and direct Fox login/verification-code support. Legacy does not include TUN/WARP or embedded browser sign-in.
- Updated runtime pins and selected relevant PattN/PattNG behavior; updated verified desktop dependencies and YamlDotNet security fix. Migrated old owned workflow actions to Node 24 without weakening signature or release checks.
- RouterOS: fixed container installation/upgrade and auto-start, safe storage and DNS checks, routing configuration and listener health; documented both manual and WinBox setup. Transparent end-to-end NAT and real provider authentication remain distinct from listener readiness.
- Battery/resource improvements address [issue #173](https://github.com/mcodersir/dicodePing/issues/173). No protocol, buffer or connection-keepalive settings were reduced to produce these savings. Whole-device battery life gains have not been measured.

## Validation & known limits · نتیجهٔ بررسی و محدودیت‌ها

- Desktop regression: **691 tests passed**, 16 intentionally skipped, 0 failed; **22 native core checks** and **6 desktop UI scenarios** passed on an isolated Windows host.
- Android regression: **1,140 tests passed**, 2 intentionally skipped, 0 failed; all five phone debug APK architecture variants assembled using a verified official, unpatched AAR fixture. Those debug APKs are not release assets. Production signing, source-built native Android core and release-install gates remain separate.
- Windows x86 modern launch and both x86/x64 Legacy loopback/UI tests exercised on Windows 11; actual Win7 installation not verified. Both versioned Legacy packages passed 8 app tests and Go fixtures.
- RouterOS 7.25.3 x86_64 in isolated QEMU: **14/14** regression checks on a test-only image, authenticated loopback traffic, successful fresh install/upgrade/reboot and persistent-data check. This result is not proof of actual arm64 hardware performance, transparent NAT traffic or real account authentication.
- Two actual subprocess tests passed for structured log redaction and duplicate elimination.
- No live user-account credentials or personal VPN settings were used in these tests. No whole-device RAM or battery percentage claim is made. Network quality and provider availability depend on the chosen route and the user's network.

For installation problems, report the exact OS version, architecture, full package filename and exact error (redact private subscription links, tokens and addresses). Verify the published SHA-256 manifests before installing.

**[Report an issue / گزارش مشکل](https://github.com/mcodersir/dicodePing/issues)** · **[Telegram / کانال](https://t.me/dicodeping)**
