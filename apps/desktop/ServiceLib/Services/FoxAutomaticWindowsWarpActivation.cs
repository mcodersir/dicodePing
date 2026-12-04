using Microsoft.Win32;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace ServiceLib.Services;

/// <summary>Authority catalog is held only in the same process as the trusted Fox helper consumer.</summary>
public static class FoxAutomaticWindowsWarpActivation
{
    private const int MaxLocations = 2048, MaxIdentitySize = 32 * 1024, MaxProviderSize = 64 * 1024 * 1024;
    private const long MaxAgeMs = 30 * 60 * 1000;
    private const string PinKey = "DicodeFoxOwnedProviderSha256";
    // Existing Inno AppId. Require installed (admin-registered) build, not a ZIP portable.
    private const string InstallerKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{4B2D3F4A-2204-4F7C-B2C0-7B6606B587B2}_is1";
    private const string UserKey = @"Software\DicodePing\Fox";
    private const string WarpOption = "AutomaticWarp";
    private static volatile Catalog? catalog;

    private sealed record Catalog(long SavedTicks, IReadOnlyDictionary<string, HashSet<string>> Entries);
    private sealed record Qualified(string Install, string UserRoot, byte[] Pin, uint Interface, HashSet<string> Authorities);
    internal sealed record EnrollmentPackage(string Install, string UserRoot, byte[] Pin);

    /// <summary>Only use the successful result of the trusted private helper's live locations operation.</summary>
    public static void RememberTrustedLocations(JsonObject result)
    {
        if (!OperatingSystem.IsWindows() || result["ok"] is not JsonValue ok ||
            !ok.TryGetValue<bool>(out var success) || !success || result["locations"] is not JsonArray list) return;
        var entries = ParseLocations(list);
        // A fresh successful response with no valid entries revokes any prior catalog.
        catalog = entries.Count == 0 ? null : new Catalog(Environment.TickCount64, entries);
    }

    internal static IReadOnlyDictionary<string, HashSet<string>> ParseLocations(JsonArray list)
    {
        var entries = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (list.Count is < 1 or > MaxLocations) return entries;
        foreach (var node in list)
        {
            if (node is not JsonObject item || ReadString(item, "country_code") is not { } code || !ValidCountry(code) ||
                ReadString(item, "host") is not { Length: >= 3 and <= 253 } host ||
                item["port"] is not JsonValue value || !value.TryGetValue<int>(out int port) || port is not (443 or 2499))
                continue;
            var authority = host + (port == 443 ? ":443" : ":2499");
            try { FoxOwnedWindowsProvider.ValidateAuthority(authority); }
            catch (IOException) { continue; }
            if (!entries.TryGetValue(code, out var peers)) entries.Add(code, peers = new HashSet<string>(StringComparer.Ordinal));
            peers.Add(authority);
        }
        return entries;
    }

    internal static bool ValidCountry(string code) =>
        code == "REC" || code.Length == 2 && code.All(c => c is >= 'A' and <= 'Z');

    private static string? ReadString(JsonObject value, string name) =>
        value[name] is JsonValue entry && entry.TryGetValue<string>(out string? text) ? text : null;

    internal static uint ChooseInterface(IEnumerable<(string Name, uint Index)> uplinks, string? configuredName)
    {
        var matching = uplinks.Where(v => v.Index is > 0 and <= 0x00ff_ffff &&
            (string.IsNullOrEmpty(configuredName) || string.Equals(v.Name, configuredName, StringComparison.Ordinal))).ToArray();
        return matching.Length == 1 ? matching[0].Index : 0;
    }

    private static uint PhysicalInterface(string? configuredName)
    {
        var uplinks = new List<(string, uint)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = nic.GetIPProperties();
            if (!PhysicalUplink.IsCandidate(nic.Name, nic.Description, nic.NetworkInterfaceType, nic.OperationalStatus,
                properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any) && !IPAddress.IsLoopback(g.Address)))) continue;
            if (properties.GetIPv4Properties()?.Index is int index && index > 0) uplinks.Add((nic.Name, (uint)index));
        }
        return ChooseInterface(uplinks, configuredName);
    }

    public static bool IsAvailable(string country, string? configuredName) =>
        OperatingSystem.IsWindows() && Qualify(country, configuredName) is not null;

    public static bool IsOptedIn()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UserKey, false);
            return key?.GetValue(WarpOption) is int value && value == 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    public static bool SetOptIn(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserKey, writable: true);
            key.SetValue(WarpOption, enabled ? 1 : 0, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    internal static FoxAutomaticWindowsWarpOwner? OwnerForServe(string country, string? configuredName)
    {
        if (!OperatingSystem.IsWindows() || !IsOptedIn() || Qualify(country, configuredName) is not { } candidate) return null;
        // Pinned upstream regular MASQUE gateway seed (already reviewed), never user/DNS supplied.
        var edge = new IPAddress(new byte[] { 162, 159, 198, 1 });
        return FoxAutomaticWindowsWarpOwner.Create(candidate.Install, candidate.UserRoot, candidate.Pin,
            candidate.Interface, edge, candidate.Authorities);
    }

    [SupportedOSPlatform("windows")]
    private static Qualified? Qualify(string country, string? configuredName)
    {
        try
        {
            var snapshot = catalog;
            var now = Environment.TickCount64;
            if (!ValidCountry(country) || snapshot is null || now < snapshot.SavedTicks ||
                now - snapshot.SavedTicks > MaxAgeMs || !snapshot.Entries.TryGetValue(country, out var authorities)) return null;
            if (ReadEnrollmentPackage() is not { } package || !ValidPrivateIdentity(package.UserRoot)) return null;
            var index = PhysicalInterface(configuredName);
            return index == 0 ? null : new Qualified(package.Install, package.UserRoot, package.Pin, index, authorities);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            NetworkInformationException or ArgumentException or CryptographicException or NotSupportedException) { return null; }
    }

    public static bool CanPrepareIdentity()
    {
        if (!OperatingSystem.IsWindows() || ReadEnrollmentPackage() is not { } package) return false;
        try { return !ValidPrivateIdentity(package.UserRoot); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { return true; }
    }

    [SupportedOSPlatform("windows")]
    internal static EnrollmentPackage? ReadEnrollmentPackage()
    {
        try
        {
            var pins = typeof(FoxAutomaticWindowsWarpActivation).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Where(a => string.Equals(a.Key, PinKey, StringComparison.Ordinal)).ToArray();
            if (pins is not [var declared] || declared.Value is not { Length: 64 } pin ||
                pin.Any(c => c is not (>= 'a' and <= 'f' or >= '0' and <= '9'))) return null;
            var bytes = Convert.FromHexString(pin);
            var appRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            if (!RegisteredProgramFilesInstall(appRoot)) return null;
            string foxDirectory = Path.Combine(appRoot, "bin", "fox");
            string sidecar = Path.Combine(foxDirectory, "owned-warp.sha256");
            string provider = Path.Combine(foxDirectory, "dicode-fox-owned-provider.exe");
            CheckLocalAncestors(sidecar);
            CheckLocalAncestors(provider);
            if (new FileInfo(sidecar).Length != 65 ||
                !File.ReadAllBytes(sidecar).AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(pin + "\n"))) return null;
            using (var file = new FileStream(provider, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length is <= 0 or > MaxProviderSize ||
                    !CryptographicOperations.FixedTimeEquals(SHA256.HashData(file), bytes)) return null;
            }
            var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DicodePing");

            return new EnrollmentPackage(appRoot, userRoot, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            ArgumentException or CryptographicException or NotSupportedException) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static bool RegisteredProgramFilesInstall(string directory)
    {
        if (!new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath).Where(p => p.Length != 0)
            .Any(p => directory.StartsWith(Path.TrimEndingDirectorySeparator(p) + @"\", StringComparison.OrdinalIgnoreCase))) return false;
        CheckLocalAncestors(directory);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var installation = machine.OpenSubKey(InstallerKey, false);
        return installation?.GetValue("InstallLocation") is string location &&
            string.Equals(Path.TrimEndingDirectorySeparator(location), directory, StringComparison.OrdinalIgnoreCase);
    }

    private static void CheckLocalAncestors(string path)
    {
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw new IOException("Unqualified Fox path");
    }

    [SupportedOSPlatform("windows")]
    private static bool ValidPrivateIdentity(string userRoot)
    {
        var state = Path.Combine(userRoot, "fox-warp-entry");
        var identity = Path.Combine(state, "masque.toml");
        CheckLocalAncestors(identity);
        using var current = WindowsIdentity.GetCurrent();
        if (current.User is not { } sid ||
            !PrivateAcl(new DirectoryInfo(state).GetAccessControl(), sid) ||
            !PrivateAcl(new FileInfo(identity).GetAccessControl(), sid)) return false;
        using var file = new FileStream(identity, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > MaxIdentitySize) return false;
        var bytes = new byte[(int)file.Length];
        try
        {
            file.ReadExactly(bytes);
            return file.ReadByte() == -1 && FoxOwnedWindowsEnrollmentStore.ValidIdentity(bytes, DateTimeOffset.UtcNow);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    [SupportedOSPlatform("windows")]
    private static bool PrivateAcl(FileSystemSecurity acl, SecurityIdentifier sid)
    {
        bool allowOwner = false;
        if (!acl.AreAccessRulesProtected || !sid.Equals(acl.GetOwner(typeof(SecurityIdentifier)))) return false;
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            if (!sid.Equals(rule.IdentityReference)) return false;
            allowOwner = true;
        }
        return allowOwner;
    }
}


// Keeps an owner obtained before the helper exists from leaking on account/helper startup errors.
internal sealed class PendingWarpOwner(FoxAutomaticWindowsWarpOwner? owner) : IAsyncDisposable
{
    internal FoxAutomaticWindowsWarpOwner? Owner { get; private set; } = owner;
    internal void Transfer() => Owner = null;
    public ValueTask DisposeAsync() => Owner?.DisposeAsync() ?? ValueTask.CompletedTask;
}
