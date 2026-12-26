# Windows compatibility review (unreleased; 5.1.95 base)

## Root cause and evidence
- The current Directory.Build.props targets .NET 10. A self-contained x86 publish is still .NET 10; the Inno Setup minimum of Windows 7 SP1 did not make it compatible.
- NativeWebView 12.1.5.1 exposes net10.0/net11.0 assemblies; Avalonia.Win32 12.2.1 exposes net8.0/net10.0. Merely overriding TargetFramework to net6.0 cannot produce a compatible build. Microsoft identifies .NET 6 as the last .NET release for Windows 7 SP1, and its support has ended.
- The repository already stages the pinned current sing-box legacy Windows 7 binary. The Go 1.27 Xray/Fox helpers are not equivalent legacy builds. The existing managed fallback to sing-box only executes after the desktop runtime has started.
- On the Windows 11 x64 development machine, the self-contained win-x86 build completed. The PE architecture of the EXE and all five native DLLs was x86. An isolated x86 process successfully opened actual Avalonia onboarding in default and software rendering modes. This exercises the real App, native Win32 window, startup config and SQLite in a disposable profile; it does not prove a full installed launch, 32-bit OS, or Windows 7.
- The installer now guards the modern package rather than permitting a misleading installation. The draft download page no longer claims the modern package runs on Windows 7. Nothing has been published.

## Further Windows 7 work
The remaining compatibility target needs a separate legacy desktop front end/runtime (including x86 and x64) and the existing verified legacy sing-box core in System Proxy mode. Keep the .NET 10 modern build unchanged. Port or isolate NativeWebView (no reliance on unsupported WebView2 for initial launch), audit TLS and native imports, and don't advertise TUN/modern-only modules until proven on the old OS. Use a disposable licensed Windows 7 SP1 VM with required security prerequisites to test both architectures, install/uninstall, window launch, profile import, local proxy loopback and system proxy restoration without modifying the user's existing state. Do not silently downgrade the current network security stack to an unsupported version.

Sources:
- https://learn.microsoft.com/en-us/dotnet/core/install/windows
- https://v11.docs.avaloniaui.net/docs/overview/supported-platforms/
