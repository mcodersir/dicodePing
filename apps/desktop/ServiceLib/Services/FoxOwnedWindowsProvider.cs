using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace ServiceLib.Services;

/// <summary>Dormant registered-provider launch. The package and network owners supply all trust inputs.</summary>
internal static class FoxOwnedWindowsProvider
{
    [SupportedOSPlatform("windows")]
    internal static async Task<FoxOwnedWindowsSession> StartAsync(
        string trustedInstalledRoot, string privateAppRoot, byte[] pinnedExecutableSha256,
        uint trustedInterfaceIndex, IPAddress warpEdge, string foxAuthority, IPAddress foxAddress,
        CancellationToken lifetime)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        lifetime.ThrowIfCancellationRequested();
        // The dedicated Winsock carrier accepts only a selected IPv4 uplink.
        if (pinnedExecutableSha256?.Length != 32 || trustedInterfaceIndex is 0 or > 0x00ff_ffff ||
                warpEdge?.AddressFamily != AddressFamily.InterNetwork)
            throw InvalidLaunch();
        byte[] expected = (byte[])pinnedExecutableSha256.Clone();
        int foxPort = ValidateAuthority(foxAuthority);
        string literalEdge = PublicLiteral(warpEdge, 443);
        string literalFox = PublicLiteral(foxAddress, foxPort);
        if (!InterfaceStillPresent(trustedInterfaceIndex, warpEdge.AddressFamily)) throw InvalidLaunch();

        string installation = CanonicalLocalPath(trustedInstalledRoot);
        if (!InsideProgramFiles(installation)) throw InvalidLaunch();
        string state = Path.Combine(CanonicalLocalPath(privateAppRoot), "fox-warp-entry");
        string identity = Path.Combine(state, "masque.toml");
        string provider = Path.Combine(installation, "bin", "fox", "dicode-fox-owned-provider.exe");
        RejectReparseAncestors(provider);
        RejectReparseAncestors(identity);

        FileStream? nativeLock = null, identityLock = null;
        try
        {
            // Held until exit. A replacement/write can't race the digest and
            // Windows loading the image, or swap the identity for another file.
            nativeLock = new FileStream(provider, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] actual = await SHA256.HashDataAsync(nativeLock, lifetime).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected)) throw InvalidLaunch();

            identityLock = new FileStream(identity, FileMode.Open, FileAccess.Read, FileShare.Read);
            using (var user = WindowsIdentity.GetCurrent())
            {
                var sid = user.User ?? throw InvalidLaunch();
                RequirePrivate(new DirectoryInfo(state).GetAccessControl(), sid);
                RequirePrivate(new FileInfo(identity).GetAccessControl(), sid);
            }
            RejectReparseAncestors(provider);
            RejectReparseAncestors(identity);
            lifetime.ThrowIfCancellationRequested();

            var start = new ProcessStartInfo(provider)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(provider)!,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment.Clear();
            start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (string arg in new[]
            {
                trustedInterfaceIndex.ToString(CultureInfo.InvariantCulture),
                Environment.ProcessId.ToString(CultureInfo.InvariantCulture), literalEdge,
                identity, foxAuthority, literalFox,
            }) start.ArgumentList.Add(arg);

            var providerChild = Process.Start(start) ?? throw InvalidLaunch();
            var imageLease = nativeLock;
            var identityLease = identityLock;
            nativeLock = null;
            identityLock = null;
            // InitializeAsync owns the process and both leases on success or failure.
            return await FoxOwnedWindowsSession.InitializeAsync(
                providerChild, imageLease, identityLease, lifetime).ConfigureAwait(false);
        }
        finally
        {
            nativeLock?.Dispose();
            identityLock?.Dispose();
        }
    }

    private static string CanonicalLocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
                path[2] != '\\' || path.AsSpan(2).Contains(':'))
            throw InvalidLaunch();
        string canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!string.Equals(canonical, Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase))
            throw InvalidLaunch();
        return canonical;
    }

    private static bool InsideProgramFiles(string canonical)
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            string root = Environment.GetFolderPath(folder);
            if (root.Length > 0 && canonical.StartsWith(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static void RejectReparseAncestors(string path)
    {
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
        {
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw InvalidLaunch();
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RequirePrivate(FileSystemSecurity acl, SecurityIdentifier user)
    {
        if (!acl.AreAccessRulesProtected || !user.Equals(acl.GetOwner(typeof(SecurityIdentifier))))
            throw InvalidLaunch();
        bool ownAccess = false;
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            if (!user.Equals(rule.IdentityReference)) throw InvalidLaunch();
            ownAccess = true;
        }
        if (!ownAccess) throw InvalidLaunch();
    }

    private static bool InterfaceStillPresent(uint index, AddressFamily family)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Loopback) continue;
            try
            {
                var properties = nic.GetIPProperties();
                int candidate = (family == AddressFamily.InterNetworkV6
                    ? properties.GetIPv6Properties()?.Index
                    : properties.GetIPv4Properties()?.Index) ?? -1;
                if (candidate > 0 && (uint)candidate == index) return true;
            }
            catch (NetworkInformationException) { }
        }
        return false;
    }

    internal static int ValidateAuthority(string authority)
    {
        if (string.IsNullOrEmpty(authority) || authority.Length > 260) throw InvalidLaunch();
        int colon = authority.LastIndexOf(':');
        if (colon < 1) throw InvalidLaunch();
        string host = authority[..colon];
        int port = authority[(colon + 1)..] switch { "443" => 443, "2499" => 2499, _ => 0 };
        if (port == 0 || !host.Contains('.') || host.Length > 253 || IPAddress.TryParse(host, out _))
            throw InvalidLaunch();
        bool named = false;
        foreach (string label in host.Split('.'))
        {
            if (label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-') throw InvalidLaunch();
            foreach (char c in label)
            {
                if (c is >= 'a' and <= 'z') named = true;
                else if (!(c is >= '0' and <= '9' or '-')) throw InvalidLaunch();
            }
        }
        return named ? port : throw InvalidLaunch();
    }

    internal static string PublicLiteral(IPAddress address, int port)
    {
        if (address == null || IPAddress.IsLoopback(address)) throw InvalidLaunch();
        byte[] b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            if (b[0] is 0 or 10 or >= 224 || b[0] == 169 && b[1] == 254 ||
                    b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 ||
                    b[0] == 100 && b[1] is >= 64 and <= 127) throw InvalidLaunch();
            return new IPAddress(b) + ":" + port.ToString(CultureInfo.InvariantCulture);
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0 ||
            address.IsIPv4MappedToIPv6 || (b[0] & 0xE0) != 0x20)
            throw InvalidLaunch();
        return "[" + new IPAddress(b) + "]:" + port.ToString(CultureInfo.InvariantCulture);
    }

    private static IOException InvalidLaunch() => new("Invalid protected Fox provider launch");
}
