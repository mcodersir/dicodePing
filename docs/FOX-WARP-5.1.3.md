# مسیر اختیاری روباه برای اینترنت مخابرات

وضعیت: **در بررسی توسعه؛ نه قابلیت تأییدشدهٔ مخابرات و نه انتشار عمومی**.

[Arman v1.0.21](https://github.com/armanlife/arman-vpn-client/releases/tag/v1.0.21) WARP را به‌عنوان مسیر پشتیبان معرفی کرد و [v1.0.22](https://github.com/armanlife/arman-vpn-client/releases/tag/v1.0.22) نسخهٔ مرجع این گزارش است. حالت «ورود از WARP به روباه» با «فقط WARP» فرق دارد: اولی باید همچنان خروجی Mozilla را حفظ کند. رفتار دومی به‌جای روباه به کاربر عرضه نمی‌شود.

| آزمون ضروری | وضعیت |
| --- | --- |
| حالت فعلی پیش‌فرض بماند؛ گزینهٔ اضافه فقط با انتخاب خود کاربر روشن شود و مسیر واقعی قابل دیدن باشد | باز |
| هستهٔ ورودی با نسخهٔ مشخص و اعتبارسنجی گواهی؛ گواهی نامعتبر و مسیر خارج از گزینهٔ انتخاب‌شده رد شوند | باز؛ رفتار پیش‌فرض upstream مبنای امن این قابلیت نیست |
| ورود حساب، فهرست کشور، انقضای نشست، اتصال و جداکردن خطای احراز هویت از خطای شبکه؛ رمزها هرگز در لاگ نیایند | باز برای مسیر تازه؛ رفتار فعلی روباه از قبل جدا تست شده |
| ترافیک آزمایشی DNS، IPv4، IPv6 و برنامه، IP خروجی Mozilla؛ WARP فقط مسیر ورودی باشد | باز |
| قطع و وصل شبکه، کرش هسته، لغو اتصال یا توقف؛ کاربر از تغییر مسیر آگاه باشد و وضعیت اشتباه «متصل» نمایش داده نشود | باز |
| پوشش حالت TUN، System Proxy، برنامه‌های جدا و Dual Messenger، TV و رابط پنجرهٔ باریک | باز؛ مناسب بودن مسیر به پلتفرم و حالت اتصال وابسته است |
| ویندوز و اندروید ARM64 روی شبکهٔ واقعی مخابرات: ورود، انتخاب کشور، اتصال، تأخیر، پایداری ده‌دقیقه‌ای و قطع تمیز | باز؛ دسترسی به شبکهٔ گزارش‌شده لازم است |

## مانع فعلی

در Aether پین‌شده، روشن‌کردن پرچم بررسی TLS به‌تنهایی کافی نیست: اگر گواهی پین‌شدهٔ مناسب برای درگاه موجود نباشد، پیاده‌سازی فعلی به حالت بدون اعتبارسنجی می‌افتد. حالت H2 نیز بررسی نام میزبان را غیرفعال می‌کند. تا وقتی نسخهٔ ایمنِ هسته، آزمون رد گواهی و حفاظت مسیر سوکت در Android VPN تأیید نشوند، گزینهٔ اتصال WARP در رابط اضافه نمی‌شود. حضور گزینه بدون مسیر فعال و تست‌شده گمراه‌کننده است.

نمونهٔ دفاعی مستقل در `tools/qa/fox-warp` برای صحت‌سنجی در برابر نسخهٔ دقیق Arman Aether اضافه شد. [هر دو آزمون واقعی Rust/BoringSSL](https://github.com/mcodersir/dicodePing/actions/runs/47265915083) روی پین نامعتبر و تطبیق نام گواهی پاس شدند. این نمونه در باینری روباه، تنظیمات، بسته‌بندی یا مسیر اتصال فعال وارد نشده است.

[نمونهٔ جداگانهٔ مسیر TCP محلی](experiments/fox-entry-loopback/README.md) نیز سه بار با race checker پاس شده: احراز هویت SOCKS، رد مسیر مجازنشده و بستن سوکت‌ها با توقف ارائه‌دهنده. این نمونه فقط ارائه‌دهندهٔ ساختگی دارد. مالکیت فرایند واقعی و مسیرهای مستقل DNS، کنترل حساب و QUIC هنوز اثبات نشده‌اند.

## گزارش‌های مرجع

- [عدم اتصال فیبر مخابرات #113](https://github.com/armanlife/arman-vpn-client/issues/113)، [خطای پینگ #143](https://github.com/armanlife/arman-vpn-client/issues/143)، [عدم اتصال #144](https://github.com/armanlife/arman-vpn-client/issues/144)، [افت سرعت #139](https://github.com/armanlife/arman-vpn-client/issues/139) و [قطع داده بعد از اتصال #120](https://github.com/armanlife/arman-vpn-client/issues/120): موفقیت ورود یا پینگ به تنهایی معادل عبور داده نیست.
- [خروج ترافیک از WARP #162](https://github.com/armanlife/arman-vpn-client/issues/162)، [پوشش ناقص ترافیک #132](https://github.com/armanlife/arman-vpn-client/issues/132)، [قطع مسیر و تغییر IP در Windows #136](https://github.com/armanlife/arman-vpn-client/issues/136) و [رفتار ترافیک بعد از قطع #111](https://github.com/armanlife/arman-vpn-client/issues/111): هویت خروجی و تغییر مسیر باید جداگانه اندازه‌گیری شوند.
- [Dual Messenger #161](https://github.com/armanlife/arman-vpn-client/issues/161)، [حالت TUN #151](https://github.com/armanlife/arman-vpn-client/issues/151)، [TUN لینوکس #107](https://github.com/armanlife/arman-vpn-client/issues/107)، [Android TV #106](https://github.com/armanlife/arman-vpn-client/issues/106) و [پنجره باریک #154](https://github.com/armanlife/arman-vpn-client/issues/154): کنار مسیر اصلی، آزمون رگرسیون پلتفرم دارند.
- [شروع معلق روی Wayland #125](https://github.com/armanlife/arman-vpn-client/issues/125)، [کرش هسته #109](https://github.com/armanlife/arman-vpn-client/issues/109)، [دسترسی به Mozilla #137](https://github.com/armanlife/arman-vpn-client/issues/137) و [فهرست سرور #110](https://github.com/armanlife/arman-vpn-client/issues/110): سازوکار آماده‌شدن، زمان انتظار و پیام خطا جداگانه بررسی شوند.

[فهرست کامل آرمان](https://github.com/armanlife/arman-vpn-client/issues): در زمان بررسی ۱۵۲ Issue در API (۱۳ باز) دیده شد. این صفحه گزارش‌های دارای سناریوی مستقیم برای روباه و WARP را اولویت می‌دهد؛ بسته یا باز بودن Issue بالادست به معنی رفع یا وجود قطعی آن در دیکد پینگ نیست. هیچ لاگ کاربر، آدرس خصوصی یا اطلاعات حساب در این چک‌لیست بازنشر نشده است.
