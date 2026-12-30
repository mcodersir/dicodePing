'use strict';
const dictionary = {
 foxTutorials:'Fox video tutorials', foxTutorialAndroid:'Fox tutorial for Android', foxTutorialWindows:'Fox tutorial for Windows',
 tvTitle:'For your television',tvDesc:'A separate Android TV app with launcher support and remote-accessible connection controls.',tvDownload:'Download TV APK',
 foxEyebrow:'New connection method · Fox', foxTitle:'Your account. The Fox route.', foxIntro:'Passwords are never saved; account sessions are encrypted. Each account has one managed subscription profile, updated in place when you refresh.', foxLimits:'Unofficial Firefox VPN integration. Mozilla controls eligibility, locations and allowance; unlimited or limited status is displayed as reported by the provider. Supports TCP and encrypted DNS, not arbitrary UDP.', foxGuide:'Fox guide and release notes ↗',

 cli:'Command line', cliDesc:'Import profiles, test real latency and connect from your terminal. Independent packages with the native cores included.', cliGuide:'Extract the archive and run dicodeping --help. CLI data is separate from desktop data.', newSince:'New in 5.1.97', universal:'Universal · All phone architectures', releaseTitle:'Updated engines, Android compatibility and smoother macOS setup', releaseIntro:'Stable 5.1.97 updates core engines, enforces 16 KB page-size ELF checks on Android and fixes macOS, desktop and Windows Legacy issues.', releaseOne:'Engines & rules: Updated Xray (26.12.27), sing-box (1.14.12) and Iran-v2ray-rules (202612301210), with live DicodeNV from Serverless-for-Iran.', releaseTwo:'Android installation: Explicit 16 KB page-size alignment for all 64-bit native libraries, plus a smaller recommended ARM64 APK beside Universal. Real-device Android 17/13 checks still depend on user confirmation.', releaseThree:'macOS & desktop: WKWebView retry and external-browser fallback for Fox on macOS, DMG Applications layout with Gatekeeper guide, opaque update window, WebView2 path fix and clearer Windows Legacy OS guidance.', chooseFile:'Choose your device. Use the Windows installer or the Universal APK for Android phones.', navDownload:'Download', stable:'Stable release', title:'Simple connections.<br>Complete control.', intro:'Organize your connections, measure each route, and connect with confidence. One calm workspace for desktop and Android.', getApp:'Get DicodePing', changes:'Release notes ↗', ready:'Ready to connect', profiles:'Profiles', ping:'Latency', speed:'Speed', location:'Location', security:'Security', route1:'Preferred route', route2:'Backup route', illustration:'Interface illustration · sample values', f1:'Each test, independent', f1desc:'Check latency, speed, location, and reachability separately, with live results and cancellation.', f2:'One connected workspace', f2desc:'A fresh profile list and settings in tabs, with matching light and dark themes.', f3:'Cores included', f3desc:'Required connection cores are included with the app.', downloadEyebrow:'For your device', downloadTitle:'Download DicodePing', allFiles:'All files and SHA-256 ↗', desktop:'Full desktop', android:'Android', windowsDesc:'Windows 10/11, 64-bit. Connection cores included.', installer:'Download installer', portable:'Portable ZIP', linuxDesc:'Graphical desktop client, with a DEB installer and a portable ZIP.', linuxDownload:'Download for Linux', tunPermissions:'TUN mode requires administrator privileges.', macDesc:'Extract the ZIP, move DicodePing.app to Applications, then open it.', recommended:'For most modern phones', androidDesc:'Version 5 · Android 10+ with a 64-bit ARM system. If unsure, choose Universal.', apkDownload:'Download APK · arm64-v8a', otherArchitectures:'Other architectures', otherArchitecturesDesc:'For older phones, Intel devices, and emulators.', downloadNote:'Liquid Glass remains in beta. The optimized Universal APK is the main download for Android phones.', communityTitle:'Help shape DicodePing', communityDesc:'Follow release updates or report problems with details on GitHub.', telegram:'Telegram channel ↗', report:'Report an issue ↗', footer:'Open source · Built by mcoders', privacy:'Privacy'
};
Object.assign(dictionary,{quickLabel:'Quick download',quickTitle:'The right build for your device',quickHint:'Choose your device and download the file directly.',deviceLabel:'Your device',quickAction:'Download directly',downloadNote:'Liquid Glass remains in beta. The optimized Universal APK is the main download for Android phones.'});
Object.assign(dictionary, {
 phoneDownloads: 'Android downloads', phoneCompatibility: 'For phones and tablets running Android 10 or newer. When updating, keep the same edition and download source.',
 universal507: 'Universal · Phone and tablet', arm507: 'ARM64 · 64-bit phone and tablet', other507: 'Other architectures',
 tv507: 'Smaller remote-friendly builds. Check your TV’s supported architecture.',
 nvGuide507: 'Direct connection guide', browserMode507: 'Optional browser profiles · v24',
 browserModeDetails507: 'Separate from the default subscription. On Android it is for compatible browsers and requires your personal certificate.',
 browserModeGuide507: 'Browser profile documentation',
 methods507: 'Connection methods', fox507: 'Fox', foxMethod507: 'Sign in with your Mozilla account and select a country.',
 pool507: 'Server pool', poolMethod507: 'Collect servers and rank them by connection test results.',
 nvMethod507: 'Direct profiles for browsing and video, including YouTube and Instagram on compatible networks. Performance depends on the provider and route.',
 own507: 'Your own subscriptions and profiles', ownMethod507: 'Import a subscription or profile. Choose system proxy or TUN on desktop.'
});
Object.assign(dictionary, {
 optimizedTab: 'Optimized editions', optimizedDesktop: 'Optimized desktop',
 optimizedAndroid: 'Optimized Android', optimizedAndroidIntro: 'Includes Fox and Xray. Install the full signed package from Settings to add other cores and keep your data.', optionalCores: 'Optional core pack',
 optimizedIntro: 'Includes Fox and Xray. Download Aether, mihomo and sing-box in the app’s update panel or from the optional core pack.',
 routerBeta: 'Beta' , routerTitle: 'Fox on your router', routerGuide: 'RouterOS installation guide ↗',
 routerDescription: 'Beta Fox container for an authenticated HTTP and SOCKS5 proxy on your LAN. Requires the RouterOS Container package.',
 ciscoDescription: 'Host the Fox container on Linux on the same LAN as a Cisco router. Native IOS XE App Hosting depends on the device model.',
 ciscoGuide: 'Setup for a Cisco network ↗',
});
Object.assign(dictionary, {
 navTelegram: 'Telegram', navSupport: 'Support',
 androidInstallHelpTitle: 'APK will not install?',
 androidInstallHelp: 'A phone APK ends in <bdi dir="ltr">arm64-v8a.apk</bdi> or <bdi dir="ltr">universal.apk</bdi> and does not have <bdi dir="ltr">-tv-</bdi> in the name. If unsure, get the phone Universal package from this page. If an installed copy conflicts, do not uninstall it. When reporting, include the full APK filename, exact installer error, Android/One UI version and the source of the installed copy.',
 androidPackageTitle: 'Before installing on Android',
 androidPackageNote: 'The main package is optimized and includes essential cores. Get optional cores from Settings. If the upgrade is rejected, do not uninstall: back up your settings and subscriptions first.',
 optimizedAndroidIntro: 'Includes Fox and Xray. Get the signed full edition from Settings if you need more cores.',
 navRouters: 'Routers', desktop: 'Desktop',
 chooseFile: 'Choose your device. Desktop highlights the installer build, and Android highlights the smaller ARM64 APK for modern 64-bit phones.',
 f3desc: 'Main cores come with the app; additional cores are available from Settings.',
 settingsCores: 'Core & rule updates.',
 desktopCoresHelp: 'Core engines come bundled. Check Modules → Core Updates anytime for independent engine/rule updates, or use the manual recovery pack below.',
 androidCoresHelp: 'Essential engines come bundled. Use Modules → Core Updates to refresh routing rules anytime, or install a signed update over your current app to keep data.',
 optimizedZip: 'Download optimized ZIP',
 portableZip: 'Portable · ZIP',
 linuxDebInstaller: 'Download installer · DEB',
 macDmgInstaller: 'Download installer · DMG',
 winOptimized: 'Run the EXE installer to set up DicodePing automatically.',
 winLegacyOptimized:'32-bit installer for Windows 10 and 11. For older systems select the separate Windows Legacy package below.',
 linuxOptimized: 'Graphical installer package. System Proxy mode works without administrator access.',
 macAppleOptimized: 'For Macs with an Apple chip. Open the DMG, drag DicodePing to Applications, and follow First-Run-Guide-macOS.txt (Open Anyway) if Gatekeeper prompts.',
 macIntelOptimized: 'For Intel-based Macs. Open the DMG, drag DicodePing to Applications, and follow First-Run-Guide-macOS.txt (Open Anyway) if Gatekeeper prompts.',
 desktopOther: 'Other formats and manual recovery',
 manualCorePack: 'Optional cores for manual recovery',
 fullInstaller: 'Download installer · EXE', fullPortable: 'Portable ZIP',
 appImageMetadata: 'AppImage update metadata · zsync',
 phoneArm64Recommended: 'Download recommended phone build · ARM64 APK', phoneOptimized: 'Download all architectures · Universal APK', phoneFull: 'Full Universal APK',
 phoneOther: 'Other phone architectures', tvOther: 'Other TV architectures',
 windowsLegacyTitle: 'Older Windows · Windows Legacy',
 windowsLegacyNote: 'Separate portable client with a simple interface, sing-box and Fox sign-in with verification code. Feature set differs from modern builds: no TUN, WARP or embedded browser sign-in. Actual Windows 7 execution has not been verified; on Windows 10/11 use the modern edition.',
 windowsLegacyX86: 'Download Legacy · Windows x86 ZIP',
 windowsLegacyX64: 'Download Legacy · Windows x64 ZIP',
  android9Title: 'Android 7 to 9',
 android9Note: 'Separate signed packages for Android 7–9 devices (choose 64-bit ARM64 or 32-bit ARM). Use the main packages for Android 10 or newer.',
 android9Get: 'Download Android 7–9 · ARM64 APK',
 android9Arm32Get: 'Download Android 7–9 · ARM 32-bit APK',
});
Object.assign(dictionary, {navFoxGuide:'Fox guide', foxTextGuide:'Read the Fox setup guide ↗'});
const elements=[...document.querySelectorAll('[data-i18n]')];
const persian=new Map(elements.map(el=>[el,el.innerHTML]));
const readPreference=(key)=>{try{return localStorage.getItem(key)}catch{return null}};
const savePreference=(key,value)=>{try{localStorage.setItem(key,value)}catch{/* Preferences remain active for this visit. */}};
let language=readPreference('dicode-language')||'fa';
function setLanguage(value){language=value==='en'?'en':'fa';document.documentElement.lang=language;document.documentElement.dir=language==='fa'?'rtl':'ltr';for(const el of elements)el.innerHTML=language==='fa'?persian.get(el):dictionary[el.dataset.i18n]||persian.get(el);document.querySelector('#language').textContent=language==='fa'?'EN':'فارسی';document.querySelector('#platform-tabs').setAttribute('aria-label',language==='fa'?'پلتفرم دانلود':'Download platform');document.querySelector('#theme').setAttribute('aria-label',language==='fa'?'تغییر تم':'Switch theme');document.querySelectorAll('.fox-guide-link').forEach(link=>link.href=language==='fa'?'fox.html':'fox.html#english');document.title=language==='fa'?'DicodePing — اتصال، با کنترل شما':'DicodePing — Connections, under your control';savePreference('dicode-language',language)}
setLanguage(language);document.querySelector('#language').addEventListener('click',()=>setLanguage(language==='fa'?'en':'fa'));
const tablist=document.getElementById('platform-tabs');
const tabs=[...tablist.querySelectorAll('[role=tab]')];
const panels=tabs.map(tab=>document.getElementById(tab.getAttribute('aria-controls')));
function selectTab(tab){
 for(const [i,item] of tabs.entries()){
  const selected=item===tab;
  item.setAttribute('aria-selected',String(selected));
  item.tabIndex=selected?0:-1;
  panels[i].hidden=!selected;
 }
}
for(const [i,tab] of tabs.entries()){
 panels[i].setAttribute('role','tabpanel');
 panels[i].setAttribute('aria-labelledby',tab.id);
 tab.addEventListener('click',()=>selectTab(tab));
 tab.addEventListener('keydown',event=>{
  if(!['ArrowLeft','ArrowRight','Home','End'].includes(event.key))return;
  event.preventDefault();
  const step=(event.key==='ArrowRight')!==(document.documentElement.dir==='rtl')?1:-1;
  const index=event.key==='Home'?0:event.key==='End'?tabs.length-1:(i+step+tabs.length)%tabs.length;
  selectTab(tabs[index]);
  tabs[index].focus();
 });
}
const androidTab=document.getElementById('android-tab');
const isLegacyTarget=()=>location.hash==='#android9';
selectTab(isLegacyTarget()||/Android/i.test(navigator.userAgent)?androidTab:tabs[0]);
document.querySelectorAll('.platform-fallback').forEach(label=>{label.hidden=true});
tablist.hidden=false;
window.addEventListener('hashchange',()=>{if(isLegacyTarget())selectTab(androidTab)});
// Download URLs are pinned. Only the stable website release gate may move them.
