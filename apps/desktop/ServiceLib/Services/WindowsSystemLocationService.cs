using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ServiceLib.Services;

public sealed record SystemLocationApplyResult(
    bool DefaultLocationApplied,
    int FirefoxProfilesUpdated,
    bool ElevationRequired,
    bool ConsentAllowed,
    string? ErrorMessage = null);

public sealed record SystemLocationConsentStatus(
    bool Supported,
    bool UserConsentAllowed,
    bool SystemConsentAllowed,
    bool ServiceRunning,
    bool IsAdministrator);

public static class WindowsSystemLocationService
{
    private const string ConsentSubKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
    private const string ManagedStartMarker = "// BEGIN DICODEPING GPS OVERRIDE";
    private const string ManagedEndMarker = "// END DICODEPING GPS OVERRIDE";
    private static readonly Guid ClsidDefaultLocation = new("8B7FBFE0-5CD7-494A-AF8C-283A65707506");
    private static readonly Guid ReportTypeLatLong = new("7FED806D-0EF8-4F07-80AC-36A0BEAE3134");

    public static SystemLocationConsentStatus GetConsentStatus()
    {
        if (!OperatingSystem.IsWindows())
            return new SystemLocationConsentStatus(false, true, true, true, false);

        var userAllowed = ReadConsentValue(Registry.CurrentUser);
        var systemAllowed = ReadConsentValue(Registry.LocalMachine);
        var serviceRunning = IsLocationServiceRunning();
        return new SystemLocationConsentStatus(true, userAllowed, systemAllowed, serviceRunning, Utils.IsAdministrator());
    }

    public static async Task<SystemLocationConsentStatus> RequestLocationAccessAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return new SystemLocationConsentStatus(false, true, true, true, false);

        try
        {
            using var cu = Registry.CurrentUser.CreateSubKey(ConsentSubKey, writable: true);
            cu?.SetValue("Value", "Allow", RegistryValueKind.String);
        }
        catch { }

        if (Utils.IsAdministrator())
        {
            try
            {
                using var lm = Registry.LocalMachine.CreateSubKey(ConsentSubKey, writable: true);
                lm?.SetValue("Value", "Allow", RegistryValueKind.String);
            }
            catch { }
        }

        var status = GetConsentStatus();
        if (!status.SystemConsentAllowed || !status.UserConsentAllowed)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true });
            }
            catch { }
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return GetConsentStatus();
    }

    public static async Task<SystemLocationApplyResult> ApplyCoordinatesAsync(
        double latitude,
        double longitude,
        double accuracyMeters,
        bool promptElevationIfNeeded = false,
        CancellationToken ct = default)
    {
        var lat = Math.Clamp(double.IsFinite(latitude) ? latitude : 35.6892, -90, 90);
        var lon = Math.Clamp(double.IsFinite(longitude) ? longitude : 51.3890, -180, 180);
        var acc = Math.Clamp(double.IsFinite(accuracyMeters) && accuracyMeters > 0 ? accuracyMeters : 25, 1, 10000);

        var firefoxUpdated = ApplyFirefoxGeolocationOverride(lat, lon, acc);
        var consent = GetConsentStatus();

        if (!OperatingSystem.IsWindows())
            return new SystemLocationApplyResult(false, firefoxUpdated, false, true);

        if (TrySetWindowsDefaultLocationInProcess(lat, lon, acc, out var error))
            return new SystemLocationApplyResult(true, firefoxUpdated, false, consent.UserConsentAllowed && consent.SystemConsentAllowed);

        if (promptElevationIfNeeded && !Utils.IsAdministrator() && TryRunElevatedCommand($"--apply-system-gps {lat.ToString("0.######", CultureInfo.InvariantCulture)} {lon.ToString("0.######", CultureInfo.InvariantCulture)} {acc.ToString("0.##", CultureInfo.InvariantCulture)}", ct))
            return new SystemLocationApplyResult(true, firefoxUpdated, false, consent.UserConsentAllowed && consent.SystemConsentAllowed);

        return new SystemLocationApplyResult(false, firefoxUpdated, !Utils.IsAdministrator(), consent.UserConsentAllowed && consent.SystemConsentAllowed, error);
    }

    public static SystemLocationApplyResult ClearOverrides(bool promptElevationIfNeeded = false)
    {
        var firefoxUpdated = ClearFirefoxGeolocationOverride();
        var consent = GetConsentStatus();
        if (!OperatingSystem.IsWindows())
            return new SystemLocationApplyResult(true, firefoxUpdated, false, true);

        if (TryClearWindowsDefaultLocationInProcess(out var error))
            return new SystemLocationApplyResult(true, firefoxUpdated, false, consent.UserConsentAllowed && consent.SystemConsentAllowed);

        if (promptElevationIfNeeded && !Utils.IsAdministrator() && TryRunElevatedCommand("--clear-system-gps", CancellationToken.None))
            return new SystemLocationApplyResult(true, firefoxUpdated, false, consent.UserConsentAllowed && consent.SystemConsentAllowed);

        return new SystemLocationApplyResult(false, firefoxUpdated, !Utils.IsAdministrator(), consent.UserConsentAllowed && consent.SystemConsentAllowed, error);
    }

    public static bool TryHandleCommandLineArgs(string[] args)
    {
        if (args.Length >= 4 && string.Equals(args[0], "--apply-system-gps", StringComparison.Ordinal))
        {
            if (double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
                double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) &&
                double.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var acc) &&
                OperatingSystem.IsWindows())
            {
                try
                {
                    using var cu = Registry.CurrentUser.CreateSubKey(ConsentSubKey, writable: true);
                    cu?.SetValue("Value", "Allow", RegistryValueKind.String);
                    using var lm = Registry.LocalMachine.CreateSubKey(ConsentSubKey, writable: true);
                    lm?.SetValue("Value", "Allow", RegistryValueKind.String);
                }
                catch { }
                Environment.ExitCode = TrySetWindowsDefaultLocationInProcess(lat, lon, acc, out _) ? 0 : 1;
            }
            else
            {
                Environment.ExitCode = 2;
            }
            return true;
        }

        if (args.Length >= 1 && string.Equals(args[0], "--clear-system-gps", StringComparison.Ordinal))
        {
            if (OperatingSystem.IsWindows())
                Environment.ExitCode = TryClearWindowsDefaultLocationInProcess(out _) ? 0 : 1;
            return true;
        }

        return false;
    }

    internal static string BuildFirefoxUserJsBlock(double latitude, double longitude, double accuracyMeters)
    {
        var lat = Math.Clamp(latitude, -90, 90).ToString("0.######", CultureInfo.InvariantCulture);
        var lon = Math.Clamp(longitude, -180, 180).ToString("0.######", CultureInfo.InvariantCulture);
        var acc = Math.Clamp(accuracyMeters, 1, 10000).ToString("0.##", CultureInfo.InvariantCulture);
        var providerUri = $"data:application/json,{{\"location\":{{\"lat\":{lat},\"lng\":{lon}}},\"accuracy\":{acc}}}";
        return $"{ManagedStartMarker}\nuser_pref(\"geo.provider.testing\", true);\nuser_pref(\"geo.provider.network.url\", \"{providerUri}\");\n{ManagedEndMarker}\n";
    }

    internal static string StripManagedBlock(string content)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        var pattern = $"{Regex.Escape(ManagedStartMarker)}[\\s\\S]*?{Regex.Escape(ManagedEndMarker)}\\r?\\n?";
        return Regex.Replace(content, pattern, string.Empty, RegexOptions.CultureInvariant).TrimEnd() + (content.Contains('\n') ? "\n" : "");
    }

    internal static int ApplyFirefoxGeolocationOverride(double latitude, double longitude, double accuracyMeters)
    {
        var updated = 0;
        var block = BuildFirefoxUserJsBlock(latitude, longitude, accuracyMeters);
        foreach (var profileDir in EnumerateFirefoxProfileDirectories())
        {
            try
            {
                var userJs = Path.Combine(profileDir, "user.js");
                var existing = File.Exists(userJs) ? File.ReadAllText(userJs) : string.Empty;
                var stripped = StripManagedBlock(existing).TrimEnd();
                var next = stripped.Length == 0 ? block : stripped + "\n\n" + block;
                File.WriteAllText(userJs, next, Encoding.UTF8);
                updated++;
            }
            catch { }
        }
        return updated;
    }

    internal static int ClearFirefoxGeolocationOverride()
    {
        var cleared = 0;
        foreach (var profileDir in EnumerateFirefoxProfileDirectories())
        {
            try
            {
                var userJs = Path.Combine(profileDir, "user.js");
                if (!File.Exists(userJs)) continue;
                var existing = File.ReadAllText(userJs);
                if (!existing.Contains(ManagedStartMarker, StringComparison.Ordinal)) continue;
                var stripped = StripManagedBlock(existing).Trim();
                if (string.IsNullOrEmpty(stripped))
                    File.Delete(userJs);
                else
                    File.WriteAllText(userJs, stripped + "\n", Encoding.UTF8);
                cleared++;
            }
            catch { }
        }
        return cleared;
    }

    private static IEnumerable<string> EnumerateFirefoxProfileDirectories()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox", "Profiles"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Firefox", "Profiles"));
        }
        else
        {
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mozilla", "firefox"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "snap", "firefox", "common", ".mozilla", "firefox"));
        }

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch { continue; }
            foreach (var dir in dirs)
            {
                if (File.Exists(Path.Combine(dir, "prefs.js")) || File.Exists(Path.Combine(dir, "user.js")))
                    yield return dir;
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool ReadConsentValue(RegistryKey hive)
    {
        try
        {
            using var key = hive.OpenSubKey(ConsentSubKey, writable: false);
            return string.Equals(key?.GetValue("Value")?.ToString(), "Allow", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsLocationServiceRunning()
    {
        var scm = OpenSCManager(null, null, 0x0001);
        if (scm == IntPtr.Zero) return false;
        try
        {
            var svc = OpenService(scm, "lfsvc", 0x0004);
            if (svc == IntPtr.Zero) return false;
            try
            {
                return QueryServiceStatus(svc, out var status) && status.CurrentState == 4;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr hScManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr hService, out ServiceStatus serviceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr hScObject);

    [SupportedOSPlatform("windows")]
    private static bool TrySetWindowsDefaultLocationInProcess(double lat, double lon, double accuracyMeters, out string? error)
    {
        error = null;
        try
        {
            var comType = Type.GetTypeFromCLSID(ClsidDefaultLocation);
            if (comType is null) { error = "LocationApi COM unavailable"; return false; }
            var obj = (IDefaultLocation?)Activator.CreateInstance(comType);
            if (obj is null) { error = "IDefaultLocation creation failed"; return false; }
            var reportType = ReportTypeLatLong;
            var hr = obj.SetReport(ref reportType, new ManagedLatLongReport(lat, lon, accuracyMeters));
            if (hr != 0) { error = $"HRESULT 0x{hr:X8}"; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryClearWindowsDefaultLocationInProcess(out string? error)
    {
        error = null;
        try
        {
            var comType = Type.GetTypeFromCLSID(ClsidDefaultLocation);
            if (comType is null) return false;
            var obj = (IDefaultLocation?)Activator.CreateInstance(comType);
            if (obj is null) return false;
            var reportType = ReportTypeLatLong;
            var hr = obj.SetReport(ref reportType, null);
            if (hr != 0) { error = $"HRESULT 0x{hr:X8}"; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryRunElevatedCommand(string arguments, CancellationToken ct)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            using var proc = Process.Start(new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (proc is null) return false;
            proc.WaitForExit(15000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Vt, W1, W2, W3;
        public IntPtr P1, P2;
    }

    [ComImport, Guid("C8B7F7EE-75D0-4DB9-B62D-7A0F369CA456"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILocationReport
    {
        [PreserveSig] int GetSensorID(out Guid pSensorID);
        [PreserveSig] int GetTimestamp(out SystemTime pCreationTime);
        [PreserveSig] int GetValue([In] ref PropertyKey pKey, out PropVariant pValue);
    }

    [ComImport, Guid("7FED806D-0EF8-4F07-80AC-36A0BEAE3134"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILatLongReport : ILocationReport
    {
        [PreserveSig] new int GetSensorID(out Guid pSensorID);
        [PreserveSig] new int GetTimestamp(out SystemTime pCreationTime);
        [PreserveSig] new int GetValue([In] ref PropertyKey pKey, out PropVariant pValue);
        [PreserveSig] int GetLatitude(out double pLatitude);
        [PreserveSig] int GetLongitude(out double pLongitude);
        [PreserveSig] int GetErrorRadius(out double pErrorRadius);
        [PreserveSig] int GetAltitude(out double pAltitude);
        [PreserveSig] int GetAltitudeError(out double pAltitudeError);
    }

    [ComImport, Guid("A65AF77E-969A-4A2E-8ACA-33BB7CBB1235"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDefaultLocation
    {
        [PreserveSig] int SetReport([In] ref Guid reportType, [In, MarshalAs(UnmanagedType.Interface)] ILocationReport? pLocationReport);
        [PreserveSig] int GetReport([In] ref Guid reportType, [Out, MarshalAs(UnmanagedType.Interface)] out ILocationReport? ppLocationReport);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class ManagedLatLongReport(double lat, double lon, double errorRadius) : ILatLongReport, ILocationReport
    {
        private readonly Guid _sensorId = Guid.NewGuid();
        public int GetSensorID(out Guid pSensorID) { pSensorID = _sensorId; return 0; }
        public int GetTimestamp(out SystemTime pCreationTime)
        {
            var now = DateTime.UtcNow;
            pCreationTime = new SystemTime
            {
                Year = (ushort)now.Year, Month = (ushort)now.Month, DayOfWeek = (ushort)now.DayOfWeek,
                Day = (ushort)now.Day, Hour = (ushort)now.Hour, Minute = (ushort)now.Minute,
                Second = (ushort)now.Second, Milliseconds = (ushort)now.Millisecond,
            };
            return 0;
        }
        public int GetValue(ref PropertyKey pKey, out PropVariant pValue) { pValue = default; return unchecked((int)0x80070490); }
        public int GetLatitude(out double pLatitude) { pLatitude = lat; return 0; }
        public int GetLongitude(out double pLongitude) { pLongitude = lon; return 0; }
        public int GetErrorRadius(out double pErrorRadius) { pErrorRadius = errorRadius; return 0; }
        public int GetAltitude(out double pAltitude) { pAltitude = 0; return unchecked((int)0x80070490); }
        public int GetAltitudeError(out double pAltitudeError) { pAltitudeError = 0; return unchecked((int)0x80070490); }
    }
}
