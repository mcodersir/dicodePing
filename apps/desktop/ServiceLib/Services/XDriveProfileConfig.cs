using System.Security.AccessControl;
using System.Security.Principal;

namespace ServiceLib.Services;

// Managed private JSON only. XDrive has no credential-safe VLESS link format.
public static class XDriveProfileConfig
{
    public const string Network = "xdrive";
    private const string Prefix = "dicode-xdrive-";
    private const string Suffix = ".json";
    public static string PrivateFileMessage => T("پروفایل XDrive فقط به‌صورت فایل خصوصی قابل انتقال است.", "XDrive can only be transferred as a private configuration file.");

    public sealed class Fields
    {
        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public int Port { get; set; } = 443;
        public string Id { get; set; } = "";
        public string Encryption { get; set; } = "";
        public string Folder { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string ClientSecret { get; set; } = "";
        public string RefreshToken { get; set; } = "";
    }

    private static string T(string fa, string en) => ResUI.Culture?.TwoLetterISOLanguageName == "fa" ? fa : en;

    public static bool IsManaged(ProfileItem? profile) =>
        profile is { ConfigType: EConfigType.Custom, CoreType: ECoreType.Xray, Address: { } file }
        && file.Length == Prefix.Length + 32 + Suffix.Length
        && file.StartsWith(Prefix, StringComparison.Ordinal) && file.EndsWith(Suffix, StringComparison.Ordinal)
        && Guid.TryParseExact(file.AsSpan(Prefix.Length, 32), "N", out _);

    public static string? Validate(Fields value)
    {
        if (string.IsNullOrWhiteSpace(value.Name)) return T("نام پروفایل را وارد کنید.", "Enter a profile name.");
        if (Uri.CheckHostName(value.Address.Trim()) == UriHostNameType.Unknown || value.Port is < 1 or > 65535)
            return T("میزبان و پورت معتبر وارد کنید.", "Enter a valid host and port.");
        if (!Guid.TryParseExact(value.Id.Trim(), "D", out var id) || id == Guid.Empty)
            return T("شناسهٔ معتبر VLESS وارد کنید.", "Enter a valid VLESS UUID.");
        var encryption = value.Encryption.Trim().Split('.');
        if (encryption.Length < 4 || encryption[0] != "mlkem768x25519plus" || encryption.Any(string.IsNullOrWhiteSpace))
            return T("مقدار رمزنگاری VLESS را از مدیر سرور بگیرید.", "Enter the VLESS encryption string provided by the server administrator.");
        if (new[] { value.Folder, value.ClientId, value.ClientSecret, value.RefreshToken }.Any(string.IsNullOrWhiteSpace))
            return T("همهٔ تنظیمات Google Drive را وارد کنید.", "Enter all Google Drive settings.");
        return null;
    }

    public static JsonObject Build(Fields value)
    {
        if (Validate(value) is { } problem) throw new ArgumentException(problem);
        return new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning" },
            ["inbounds"] = new JsonArray(),
            ["outbounds"] = new JsonArray(new JsonObject
            {
                ["tag"] = "proxy", ["protocol"] = "vless",
                ["settings"] = new JsonObject
                {
                    ["address"] = value.Address.Trim(), ["port"] = value.Port,
                    ["id"] = value.Id.Trim(), ["encryption"] = value.Encryption.Trim(),
                    ["multiplex"] = new JsonObject { ["maxInnerConns"] = 8 },
                },
                ["streamSettings"] = new JsonObject
                {
                    ["network"] = Network, ["security"] = "tls",
                    ["xdriveSettings"] = new JsonObject
                    {
                        ["service"] = "google-drive", ["remoteFolder"] = value.Folder.Trim(),
                        ["secrets"] = new JsonArray(value.ClientId.Trim(), value.ClientSecret.Trim(), value.RefreshToken.Trim()),
                    },
                },
            }),
        };
    }

    public static Fields ReadManaged(ProfileItem profile)
    {
        if (!IsManaged(profile)) throw new ArgumentException("Not a managed XDrive profile.");
        var outbound = JsonNode.Parse(File.ReadAllText(Utils.GetConfigPath(profile.Address)))?["outbounds"]?[0];
        var settings = outbound?["settings"];
        var stream = outbound?["streamSettings"];
        var drive = stream?["xdriveSettings"];
        if (outbound?["protocol"]?.ToString() != "vless" || stream?["network"]?.ToString() != Network ||
            drive?["service"]?.ToString() != "google-drive" || drive?["secrets"] is not JsonArray { Count: 3 } secret)
            throw new InvalidDataException("This configuration is not editable in the managed XDrive form.");
        return new Fields
        {
            Name = profile.Remarks, Address = settings?["address"]?.ToString() ?? "",
            Port = settings?["port"]?.GetValue<int>() ?? 443, Id = settings?["id"]?.ToString() ?? "",
            Encryption = settings?["encryption"]?.ToString() ?? "", Folder = drive["remoteFolder"]?.ToString() ?? "",
            ClientId = secret[0]?.ToString() ?? "", ClientSecret = secret[1]?.ToString() ?? "", RefreshToken = secret[2]?.ToString() ?? "",
        };
    }

    private static string NewFile() => $"{Prefix}{Guid.NewGuid():N}{Suffix}";

    public static async Task SaveAsync(Config config, Fields value, ProfileItem? existing, CancellationToken token)
    {
        if (existing is not null && !IsManaged(existing)) throw new ArgumentException("Not a managed XDrive profile.");
        var json = Build(value).ToJsonString();
        var profile = existing is null ? new ProfileItem
        {
            ConfigType = EConfigType.Custom, CoreType = ECoreType.Xray,
            Address = NewFile(), Subid = config.SubIndexId, DisplayLog = false,
        } : JsonUtils.DeepCopy(existing);
        profile.Remarks = value.Name.Trim();
        var target = Utils.GetConfigPath(profile.Address);
        var candidate = Utils.GetConfigPath($".{Guid.NewGuid():N}.xdrive-check.json");
        var backup = Utils.GetConfigPath($".{Guid.NewGuid():N}.xdrive-backup");
        var swapped = false;
        try
        {
            await WritePrivateNewFileAsync(candidate, json, token);
            var binary = CoreInfoManager.Instance.GetCoreExecFile(CoreInfoManager.Instance.GetCoreInfo(ECoreType.Xray), out _);
            if (string.IsNullOrEmpty(binary)) throw new FileNotFoundException("The bundled Xray runtime is unavailable.");
            await ValidateWithCoreAsync(binary, candidate, token);
            token.ThrowIfCancellationRequested();
            if (existing is null) File.Move(candidate, target);
            else File.Replace(candidate, target, backup);
            swapped = true;
            if ((existing is null ? await ConfigHandler.AddServerCommon(config, profile, true)
                                  : await ConfigHandler.EditCustomServer(config, profile)) != 0)
                throw new IOException("Unable to store XDrive profile.");
        }
        catch
        {
            if (swapped)
            {
                if (existing is not null && File.Exists(backup)) File.Move(backup, target, overwrite: true);
                else File.Delete(target);
            }
            throw;
        }
        finally
        {
            File.Delete(candidate);
            File.Delete(backup);
        }
    }

    public static async Task CloneAsync(Config config, ProfileItem managed)
    {
        if (!IsManaged(managed)) throw new ArgumentException("Not a managed XDrive profile.");
        var copy = JsonUtils.DeepCopy(managed);
        copy.IndexId = "";
        copy.Remarks = $"{managed.Remarks}-clone";
        copy.Address = NewFile();
        var target = Utils.GetConfigPath(copy.Address);
        var json = await File.ReadAllTextAsync(Utils.GetConfigPath(managed.Address));
        await WritePrivateNewFileAsync(target, json);
        try { await ConfigHandler.AddServerCommon(config, copy, true); }
        catch { File.Delete(target); throw; }
    }

    public static async Task WritePrivateNewFileAsync(string path, string content, CancellationToken token = default)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using var file = new FileStream(path, options);
            await using var writer = new StreamWriter(file);
            await writer.WriteAsync(content.AsMemory(), token);
            return;
        }
        // No credentials are written until inherited access has been removed.
        using (new FileStream(path, options)) { }
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var owner = identity.User ?? throw new IOException("Cannot resolve the current Windows user.");
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            acl.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(acl);
            options.Mode = FileMode.Open;
            await using var file = new FileStream(path, options);
            await using var writer = new StreamWriter(file);
            await writer.WriteAsync(content.AsMemory(), token);
        }
        catch { File.Delete(path); throw; }
    }

    public static bool ContainsPrivateTransport(string configurationFile)
    {
        try { return File.ReadAllText(configurationFile).Contains("\"xdriveSettings\"", StringComparison.OrdinalIgnoreCase); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static async Task ValidateWithCoreAsync(string binary, string file, CancellationToken token)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(binary)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };
        foreach (var arg in new[] { "run", "-test", "-c", Path.GetFullPath(file) }) process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(deadline.Token); }
        finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
        await Task.WhenAll(stdout, stderr);
        if (process.ExitCode != 0) throw new InvalidDataException("The bundled Xray runtime rejected the XDrive configuration.");
    }
}
