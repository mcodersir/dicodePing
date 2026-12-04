using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Asn1;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace ServiceLib.Services;

/// <summary>Dormant pre-VPN-only provisioning. The app supplies package trust and an exclusive lease.</summary>
internal static class FoxOwnedWindowsEnrollmentStore
{
    private const int MaxCa = 2 * 1024 * 1024, MaxIdentity = 32 * 1024, MaxImage = 64 * 1024 * 1024;

    [SupportedOSPlatform("windows")]
    internal static async Task<bool> ProvisionAsync(string trustedInstalledRoot, string privateAppRoot,
        byte[] reviewedExecutableSha256, byte[] reviewedCaPem, Func<bool> holdsExclusivePreVpnLease,
        CancellationToken cancellation)
    {
        if (!OperatingSystem.IsWindows() || reviewedExecutableSha256?.Length != 32 ||
            reviewedCaPem?.Length is not (>= 1 and <= MaxCa) || holdsExclusivePreVpnLease == null)
            return false;
        cancellation.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(85));
        var expected = (byte[])reviewedExecutableSha256.Clone();
        var roots = (byte[])reviewedCaPem.Clone();
        byte[]? body = null;
        Process? child = null;
        Task? watchdog = null;
        bool Permitted() => holdsExclusivePreVpnLease() && !limit.IsCancellationRequested;
        try
        {
            if (!Permitted()) return false;
            string install = CanonicalFixedPath(trustedInstalledRoot);
            if (!new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath).Where(p => p.Length != 0)
                .Any(p => install.StartsWith(Path.TrimEndingDirectorySeparator(p) + "\\", StringComparison.OrdinalIgnoreCase)))
                return false;
            string imagePath = Path.Combine(install, "bin", "fox", "dicode-fox-owned-provider.exe");
            CheckAncestors(imagePath);
            using var image = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                32768, FileOptions.Asynchronous);
            CheckSingleFile(image, MaxImage);
            var actual = await SHA256.HashDataAsync(image, limit.Token).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected)) return false;
            CheckAncestors(imagePath);

            string root = CanonicalFixedPath(privateAppRoot);
            CheckAncestors(root);
            if ((File.GetAttributes(root) & FileAttributes.Directory) == 0) return false;
            string state = Path.Combine(root, "fox-warp-entry");
            string target = Path.Combine(state, "masque.toml");
            using var current = WindowsIdentity.GetCurrent();
            SecurityIdentifier sid = current.User ?? throw Rejected();
            var directory = new DirectoryInfo(state);
            if (!directory.Exists)
            {
                var security = new DirectorySecurity();
                SetPrivate(security, sid);
                directory.Create(security);
            }
            CheckAncestors(state);
            RequirePrivate(directory.GetAccessControl(), sid);
            CheckTarget(target, sid);

            if (!Permitted()) return false;
            var start = new ProcessStartInfo(imagePath)
            {
                UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(imagePath)!,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            start.Environment.Clear();
            start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            start.ArgumentList.Add("--enroll");
            watchdog = WatchLeaseAsync(holdsExclusivePreVpnLease, limit);
            if (!Permitted()) return false;
            child = Process.Start(start) ?? throw Rejected();
            using var killOnCancel = limit.Token.Register(() => TryKill(child));
            // No stderr is decoded, retained or forwarded.
            var discard = child.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
            try
            {
                body = await ExchangeAsync(child.StandardInput.BaseStream, child.StandardOutput.BaseStream,
                    roots, async token =>
                    {
                        await child.WaitForExitAsync(token).ConfigureAwait(false);
                        return child.ExitCode;
                    }, limit.Token).ConfigureAwait(false);
                await discard.ConfigureAwait(false);
            }
            finally
            {
                TryKill(child);
                try { await discard.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
                catch { }
            }
            if (!ValidIdentity(body, DateTimeOffset.UtcNow) || !Permitted()) return false;
            return Promote(state, target, sid, body, Permitted);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.ComponentModel.Win32Exception or CryptographicException
            or OperationCanceledException or System.Security.SecurityException)
        { return false; }
        finally
        {
            TryKill(child);
            child?.Dispose();
            await limit.CancelAsync().ConfigureAwait(false);
            if (watchdog != null) await watchdog.ConfigureAwait(false);
            if (body != null) CryptographicOperations.ZeroMemory(body);
        }
    }

    private static async Task WatchLeaseAsync(Func<bool> lease, CancellationTokenSource stop)
    {
        try
        {
            while (lease())
                await Task.Delay(TimeSpan.FromMilliseconds(100), stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch { }
        await stop.CancelAsync().ConfigureAwait(false);
    }

    private static void TryKill(Process? child)
    {
        try { child?.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
            or AggregateException or NotSupportedException) { }
    }

    internal static async Task<byte[]> ExchangeAsync(Stream input, Stream output, byte[] ca,
        Func<CancellationToken, Task<int>> exit, CancellationToken token)
    {
        if (ca.Length is < 1 or > MaxCa) throw Rejected();
        byte[] header = new byte[8];
        "DFE1"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), ca.Length);
        await input.WriteAsync(header, token).ConfigureAwait(false);
        await input.WriteAsync(ca, token).ConfigureAwait(false);
        await input.FlushAsync(token).ConfigureAwait(false);
        // Keep stdin open through final success; native treats EOF as cancellation.
        await output.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
        if (!header.AsSpan(0, 4).SequenceEqual("DFI1"u8) || size is < 1 or > MaxIdentity) throw Rejected();
        byte[] body = new byte[size];
        try
        {
            await output.ReadExactlyAsync(body, token).ConfigureAwait(false);
            if (await output.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false) != 0 ||
                await exit(token).ConfigureAwait(false) != 0)
                throw Rejected();
            return body;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(body);
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool Promote(string state, string target, SecurityIdentifier sid, byte[] body, Func<bool> permitted)
    {
        string temporary = Path.Combine(state, ".masque-" + Guid.NewGuid().ToString("N") + ".stage");
        bool created = false;
        try
        {
            CheckAncestors(state);
            RequirePrivate(new DirectoryInfo(state).GetAccessControl(), sid);
            var security = new FileSecurity();
            SetPrivate(security, sid);
            using (var stage = new FileInfo(temporary).Create(FileMode.CreateNew,
                FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.WriteThrough, security))
            {
                created = true;
                RequirePrivate(stage.GetAccessControl(), sid);
                stage.Write(body);
                stage.Flush(flushToDisk: true);
                CheckSingleFile(stage, MaxIdentity);
            }
            CheckTarget(target, sid);
            CheckAncestors(temporary);
            RequirePrivate(new DirectoryInfo(state).GetAccessControl(), sid);
            if (!permitted()) return false;
            // Same-directory rename on a fixed NTFS volume, deliberately no backup.
            File.Move(temporary, target, overwrite: true);
            created = false;
            return true;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void SetPrivate(FileSystemSecurity security, SecurityIdentifier sid)
    {
        security.SetOwner(sid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
    }

    [SupportedOSPlatform("windows")]
    private static void RequirePrivate(FileSystemSecurity security, SecurityIdentifier sid)
    {
        if (!security.AreAccessRulesProtected || !sid.Equals(security.GetOwner(typeof(SecurityIdentifier))))
            throw Rejected();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
        if (rules.Count != 1 || rules[0] is not FileSystemAccessRule rule || rule.IsInherited ||
            rule.PropagationFlags != PropagationFlags.None ||
            rule.AccessControlType != AccessControlType.Allow || !sid.Equals(rule.IdentityReference) ||
            (rule.FileSystemRights & FileSystemRights.FullControl) != FileSystemRights.FullControl)
            throw Rejected();
    }

    [SupportedOSPlatform("windows")]
    private static void CheckTarget(string path, SecurityIdentifier sid)
    {
        try
        {
            CheckAncestors(path);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            RequirePrivate(file.GetAccessControl(), sid);
            CheckSingleFile(file, MaxIdentity);
        }
        catch (FileNotFoundException) { }
    }

    private static string CanonicalFixedPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 4 || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || path[2] != '\\' || path.AsSpan(3).ContainsAny('/', ':'))
            throw Rejected();
        string trimmed = Path.TrimEndingDirectorySeparator(path);
        if (!Path.GetFullPath(trimmed).Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
            trimmed[3..].Split('\\').Any(s => s.Length == 0 || s.EndsWith('.') || s.EndsWith(' ')))
            throw Rejected();
        var drive = new DriveInfo(trimmed[..3]);
        if (drive.DriveType != DriveType.Fixed || !drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw Rejected();
        return trimmed;
    }

    private static void CheckAncestors(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw Rejected();
    }

    private static void CheckSingleFile(FileStream stream, int max)
    {
        if (!GetFileInformationByHandle(stream.SafeFileHandle, out var info) || info.NumberOfLinks != 1 ||
            (info.Attributes & ((uint)FileAttributes.Directory | (uint)FileAttributes.ReparsePoint)) != 0 ||
            stream.Length is < 1 || stream.Length > max)
            throw Rejected();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        internal uint Attributes, CreateLow, CreateHigh, OpenLow, OpenHigh, WriteLow, WriteHigh,
            VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoByHandle info);

    private static IOException Rejected() => new("Protected Fox enrollment rejected");

    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "device_id", "access_token", "cert_pem", "key_pem", "cert_issued_at", "ipv4", "ipv6",
        "wg_private_key", "wg_peer_public_key", "client_id", "organization", "gateway_proxy", "assigned_endpoint",
    };

    internal static bool ValidIdentity(byte[] bytes, DateTimeOffset now)
    {
        try
        {
            if (bytes.Length is < 1 or > MaxIdentity || bytes.Any(b => b != 10 && b is < 32 or > 126)) return false;
            string[] lines = Encoding.ASCII.GetString(bytes).Split('\n');
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0 && i == lines.Length - 1) break;
                int at = line.IndexOf(" = ", StringComparison.Ordinal);
                if (at < 1 || !Fields.Contains(line[..at])) return false;
                string key = line[..at], raw = line[(at + 3)..];
                if (key == "cert_issued_at")
                {
                    if (!Regex.IsMatch(raw, @"\A[1-9][0-9]{0,18}\z", RegexOptions.CultureInvariant)) return false;
                }
                else if (raw is "\"\"\"" or "'''")
                {
                    if (key is not ("cert_pem" or "key_pem")) return false;
                    var value = new StringBuilder();
                    while (++i < lines.Length && lines[i] != raw)
                    {
                        if (lines[i].Contains(raw, StringComparison.Ordinal)) return false;
                        value.Append(lines[i]).Append('\n');
                    }
                    if (i == lines.Length) return false;
                    raw = value.ToString();
                }
                else raw = DecodeValue(raw);
                if (!fields.TryAdd(key, raw)) return false;
            }
            if (fields.Count != Fields.Count ||
                !Regex.IsMatch(fields["device_id"], @"\A[A-Za-z0-9_-]{1,128}\z", RegexOptions.CultureInvariant) ||
                fields["access_token"].Length is < 1 or > 8192 ||
                fields["access_token"].Any(c => c is < '!' or > '~') ||
                fields["organization"].Length != 0 || fields["gateway_proxy"].Length != 0 ||
                fields["assigned_endpoint"].Length != 0 ||
                fields["wg_private_key"] != Convert.ToBase64String(new byte[32]) ||
                fields["wg_peer_public_key"] != Convert.ToBase64String(new byte[32]) ||
                fields["client_id"] != "AAAA" ||
                !ValidAddress(fields["ipv4"], ipv6: false) ||
                (fields["ipv6"].Length != 0 && !ValidAddress(fields["ipv6"], ipv6: true)))
                return false;
            var issued = DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields["cert_issued_at"], CultureInfo.InvariantCulture));
            return issued != DateTimeOffset.UnixEpoch && issued <= now &&
                now - issued < TimeSpan.FromDays(358) && ValidateKeys(fields["cert_pem"], fields["key_pem"], issued, now);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or FormatException or OverflowException
            or CryptographicException or AsnContentException or InvalidOperationException)
        { return false; }
    }

    private static string DecodeValue(string raw)
    {
        if (raw.Length < 2) throw Rejected();
        if (raw[0] == '\'' && raw[^1] == '\'' && !raw.AsSpan(1, raw.Length - 2).Contains('\''))
            return raw[1..^1];
        if (raw[0] != '"' || raw[^1] != '"') throw Rejected();
        var result = new StringBuilder();
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c == '"') throw Rejected();
            if (c == '\\')
            {
                if (++i >= raw.Length - 1) throw Rejected();
                c = raw[i] switch { 'n' => '\n', '"' => '"', '\\' => '\\', _ => throw Rejected() };
            }
            result.Append(c);
        }
        return result.ToString();
    }

    private static bool ValidAddress(string text, bool ipv6)
    {
        string[] fields = text.Split('/');
        if (fields.Length > 2 || (fields.Length == 2 &&
            (!Regex.IsMatch(fields[1], @"\A[0-9]{1,3}\z", RegexOptions.CultureInvariant) ||
            int.Parse(fields[1], CultureInfo.InvariantCulture) is < 1 ||
            int.Parse(fields[1], CultureInfo.InvariantCulture) > (ipv6 ? 128 : 32))))
            return false;
        string address = fields[0];
        if (!IPAddress.TryParse(address, out var ip) || IPAddress.IsLoopback(ip)) return false;
        if (ipv6)
            return Regex.IsMatch(address, @"\A[0-9A-Fa-f:]+\z", RegexOptions.CultureInvariant) &&
                ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.IsIPv4MappedToIPv6 &&
                !ip.IsIPv6Multicast && !ip.IsIPv6LinkLocal && !ip.Equals(IPAddress.IPv6Any);
        byte[] b = ip.GetAddressBytes();
        return ip.AddressFamily == AddressFamily.InterNetwork && address == ip.ToString() &&
            b[0] != 0 && b[0] is not (>= 224 and <= 239) &&
            !(b[0] == 169 && b[1] == 254) && !b.All(v => v == 255);
    }

    private static byte[] StrictPem(string text, string label)
    {
        if (!PemEncoding.TryFind(text, out var p) || !text.AsSpan(p.Label).SequenceEqual(label) ||
            p.Location.Start.GetOffset(text.Length) != 0 ||
            text.AsSpan(p.Location.End.GetOffset(text.Length)).Trim('\n').Length != 0 ||
            p.DecodedDataLength is < 1 or > 4096)
            throw Rejected();
        return Convert.FromBase64String(text[p.Base64Data]);
    }

    private static bool ValidateKeys(string certPem, string keyPem, DateTimeOffset issued, DateTimeOffset now)
    {
        byte[] cert = StrictPem(certPem, "CERTIFICATE"), key = StrictPem(keyPem, "PRIVATE KEY");
        try
        {
            var root = new AsnReader(cert, AsnEncodingRules.DER);
            var certificate = root.ReadSequence();
            root.ThrowIfNotEmpty();
            var tbs = certificate.ReadEncodedValue();
            var input = new AsnReader(tbs, AsnEncodingRules.DER);
            var info = input.ReadSequence();
            input.ThrowIfNotEmpty();
            var version = info.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true));
            if (version.ReadInteger() != 2 || info.ReadInteger() != 0) return false;
            version.ThrowIfNotEmpty();
            ReadSignatureAlgorithm(info);
            info.ReadSequence().ThrowIfNotEmpty(); // pinned provider empty issuer
            var times = info.ReadSequence();
            var start = ReadTime(times);
            var end = ReadTime(times);
            times.ThrowIfNotEmpty();
            if (start > issued || issued - start > TimeSpan.FromMinutes(5) || start > now ||
                end - now <= TimeSpan.FromDays(7) || end - start > TimeSpan.FromDays(366)) return false;
            info.ReadSequence().ThrowIfNotEmpty(); // pinned provider empty subject
            var spki = info.ReadEncodedValue();
            info.ThrowIfNotEmpty();
            ReadSignatureAlgorithm(certificate);
            byte[] signature = certificate.ReadBitString(out int unused);
            certificate.ThrowIfNotEmpty();
            if (unused != 0) return false;

            using var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(spki.Span, out int usedPublic);
            using var privateKey = ECDsa.Create();
            privateKey.ImportPkcs8PrivateKey(key, out int usedPrivate);
            const string p256 = "1.2.840.10045.3.1.7";
            ReadOnlySpan<byte> challenge = "dicode-fox-owned-enrollment-key-match-v1"u8;
            return usedPublic == spki.Length && usedPrivate == key.Length &&
                publicKey.ExportParameters(false).Curve.Oid.Value == p256 &&
                privateKey.ExportParameters(false).Curve.Oid.Value == p256 &&
                CryptographicOperations.FixedTimeEquals(publicKey.ExportSubjectPublicKeyInfo(),
                    privateKey.ExportSubjectPublicKeyInfo()) &&
                publicKey.VerifyData(challenge, privateKey.SignData(challenge, HashAlgorithmName.SHA256),
                    HashAlgorithmName.SHA256) &&
                publicKey.VerifyData(tbs.Span, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static DateTimeOffset ReadTime(AsnReader input) =>
        input.PeekTag().HasSameClassAndValue(new Asn1Tag(UniversalTagNumber.UtcTime))
            ? input.ReadUtcTime(2049) : input.ReadGeneralizedTime();

    private static void ReadSignatureAlgorithm(AsnReader input)
    {
        var alg = input.ReadSequence();
        if (alg.ReadObjectIdentifier() != "1.2.840.10045.4.3.2") throw Rejected();
        alg.ThrowIfNotEmpty();
    }
}
