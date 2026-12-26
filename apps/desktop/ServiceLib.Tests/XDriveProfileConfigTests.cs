using Xunit;

namespace ServiceLib.Tests;

public sealed class XDriveProfileConfigTests
{
    private static XDriveProfileConfig.Fields Fixture() => new()
    {
        Name = "Synthetic private profile", Address = "example.invalid", Port = 443,
        Id = "123e4567-e89b-42d3-a456-426614174000",
        Encryption = "mlkem768x25519plus.native.0rtt.synthetic",
        Folder = "folder-fixture", ClientId = "client-fixture",
        ClientSecret = "synthetic-client-secret", RefreshToken = "synthetic-refresh-token",
    };

    [Fact]
    public void BuildUsesNativeVlessMultiplexAndStrictTls()
    {
        var config = XDriveProfileConfig.Build(Fixture());
        var outbound = config["outbounds"]![0]!;
        Assert.Equal("vless", outbound["protocol"]!.ToString());
        Assert.Null(outbound["mux"]);
        Assert.Null(outbound["settings"]!["flow"]);
        Assert.Equal(8, outbound["settings"]!["multiplex"]!["maxInnerConns"]!.GetValue<int>());
        Assert.Equal("tls", outbound["streamSettings"]!["security"]!.ToString());
        Assert.Null(outbound["streamSettings"]!["tlsSettings"]);
        Assert.Equal("google-drive", outbound["streamSettings"]!["xdriveSettings"]!["service"]!.ToString());
        Assert.Equal("synthetic-refresh-token", outbound["streamSettings"]!["xdriveSettings"]!["secrets"]![2]!.ToString());
    }

    [Fact]
    public void InvalidValuesRejectedWithoutEchoingSecrets()
    {
        var fields = Fixture();
        fields.Encryption = "none";
        Assert.NotNull(XDriveProfileConfig.Validate(fields));
        Assert.DoesNotContain(fields.ClientSecret, Assert.Throws<ArgumentException>(() => XDriveProfileConfig.Build(fields)).Message);
        fields.Encryption = Fixture().Encryption;
        fields.Address = "https://example.invalid/";
        Assert.NotNull(XDriveProfileConfig.Validate(fields));
        fields.Address = Fixture().Address;
        Assert.Null(XDriveProfileConfig.Validate(fields));
    }

    [Fact]
    public void ManagedIdentityRecognizesOnlyAppPrivateFilenameAndXray()
    {
        var managed = new ProfileItem { ConfigType = EConfigType.Custom, CoreType = ECoreType.Xray, Address = $"dicode-xdrive-{Guid.NewGuid():N}.json" };
        Assert.True(XDriveProfileConfig.IsManaged(managed));
        Assert.Null(FmtHandler.GetShareUri(managed));
        managed.Address = "/tmp/" + managed.Address;
        Assert.False(XDriveProfileConfig.IsManaged(managed));
    }

    [Fact]
    public void UrlWithUnsupportedXDriveTransportDoesNotImportOrEchoQuery()
    {
        var fixture = Fixture();
        var link = $"vless://{fixture.Id}@example.invalid:443?type=xdrive&secret={fixture.ClientSecret}";
        Assert.Null(FmtHandler.ResolveConfig(link, out var message));
        Assert.DoesNotContain(fixture.ClientSecret, message);
        var pseudo = new ProfileItem { ConfigType = EConfigType.VLESS, Network = "xdrive", Password = fixture.ClientSecret };
        Assert.Null(VLESSFmt.ToUri(pseudo));
    }

    [Fact]
    public async Task PrivateFilesDoNotOverwriteAndUseOwnerOnlyUnixPermissions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xdrive.json");
        try
        {
            await XDriveProfileConfig.WritePrivateNewFileAsync(path, XDriveProfileConfig.Build(Fixture()).ToJsonString(), TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<IOException>(() => XDriveProfileConfig.WritePrivateNewFileAsync(path, "replacement", TestContext.Current.CancellationToken));
            Assert.True(XDriveProfileConfig.ContainsPrivateTransport(path));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task PrivateProcessOutputPreservesReadinessWithoutExposingRawLines()
    {
        if (OperatingSystem.IsWindows()) return;
        var seen = new ConcurrentQueue<string>();
        using var launch = new ProcessService("/bin/sh",
            "-c \"echo synthetic-private-line; echo 'core: Xray 26.12.1 started' >&2; sleep 4\"",
            Path.GetTempPath(), true, false, null,
            (_, line) => { seen.Enqueue(line); return Task.CompletedTask; }, privateDiagnosticOutput: true);
        await launch.StartAsync();
        try
        {
            await launch.WaitForStartupAsync(TimeSpan.FromSeconds(3));
            Assert.True(launch.StartupCompleted);
            Assert.Empty(seen);
            Assert.Empty(launch.RecentOutput);
        }
        finally { await launch.StopAsync(); }
    }

    [Fact]
    public async Task PinnedNativeXrayAcceptsSyntheticGeneratedConfiguration()
    {
        var binary = Environment.GetEnvironmentVariable("DICODE_XDRIVE_TEST_XRAY");
        if (string.IsNullOrEmpty(binary)) Assert.Skip("Set DICODE_XDRIVE_TEST_XRAY to the verified Xray binary.");
        var start = new ProcessStartInfo(binary!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("vlessenc");
        using var generator = Process.Start(start)!;
        var stdout = generator.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = generator.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await generator.WaitForExitAsync(timeout.Token);
        var output = await stdout + await stderr;
        Assert.Equal(0, generator.ExitCode);
        var match = Regex.Match(output, "\"encryption\"\\s*:\\s*\"([^\"]+)\"");
        Assert.True(match.Success, "Xray did not generate the synthetic encryption fixture.");
        var fields = Fixture();
        fields.Encryption = match.Groups[1].Value;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xdrive.json");
        try
        {
            await XDriveProfileConfig.WritePrivateNewFileAsync(path, XDriveProfileConfig.Build(fields).ToJsonString(), TestContext.Current.CancellationToken);
            await XDriveProfileConfig.ValidateWithCoreAsync(binary!, path, timeout.Token);
        }
        finally { File.Delete(path); }
    }
}
