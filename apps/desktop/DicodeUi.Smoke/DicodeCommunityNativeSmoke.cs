using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Handler.Builder;
using ServiceLib.Handler.Fmt;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;

internal static class DicodeCommunityNativeSmoke
{
    internal const string Mode = "--community-native";
    private const string Sni = "localhost";
    private const string Loopback = "127.0.0.1";

    internal static async Task Verify(string binary)
    {
        if (!File.Exists(binary)) throw new FileNotFoundException("Point to the verified Xray v26.12.1 executable", binary);
        var directory = Directory.CreateTempSubdirectory("dicode-community-native-");
        try { await RunFixture(Path.GetFullPath(binary), directory.FullName); }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunFixture(string binary, string directory)
    {
        Environment.SetEnvironmentVariable("DICODE_DATA_DIR", directory);
        var app = AppManager.Instance;
        if (!app.InitApp()) throw new InvalidOperationException("Failed to load fixture configuration");
        var config = app.Config;
        config.CoreTypeItem = [new CoreTypeItem { ConfigType = EConfigType.VLESS, CoreType = ECoreType.sing_box }];
        config.TunModeItem.EnableTun = false;
        config.GuiItem.EnableStatistics = false;
        config.GuiItem.DisplayRealTimeSpeed = false;
        config.Inbound[0].LocalPort = FreePort();

        using var rootKey = RSA.Create(2048);
        var request = new CertificateRequest($"CN={Sni}", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(Sni);
        request.CertificateExtensions.Add(names.Build());
        using var root = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        var cert = root.ExportCertificatePem();
        var keyFile = Path.Combine(directory, "fixture.key");
        var certFile = Path.Combine(directory, "fixture.pem");
        await File.WriteAllTextAsync(certFile, cert);
        await File.WriteAllTextAsync(keyFile, rootKey.ExportPkcs8PrivateKeyPem());

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(85));
        using var http = new TcpListener(IPAddress.Loopback, 0);
        http.Start();
        var target = ((IPEndPoint)http.LocalEndpoint).Port;
        // Nothing listens on 127.0.0.2. Only the server Xray's freedom redirect
        // maps this test URL to the response fixture on 127.0.0.1.
        config.SpeedTestItem.SpeedPingTestUrl = $"http://127.0.0.2:{target}/generate_204";
        var ident = Guid.NewGuid().ToString();
        var portsReservedByFixture = new HashSet<int> { config.Inbound[0].LocalPort, target };
        int NewPort()
        {
            int port;
            do { port = FreePort(); } while (!portsReservedByFixture.Add(port));
            return port;
        }
        int wsPort = NewPort(), xhttpPort = NewPort(), socksPort = NewPort();

        object Inbound(string transport, int port, string alpn) => new
        {
            listen = Loopback, port, protocol = "vless",
            settings = new { clients = new[] { new { id = ident } }, decryption = "none" },
            streamSettings = new Dictionary<string, object>
            {
                ["network"] = transport, ["security"] = "tls",
                ["tlsSettings"] = new { alpn = new[] { alpn }, certificates = new[] { new { certificateFile = certFile, keyFile } } },
                [$"{transport}Settings"] = transport == "ws" ? new { path = "/fixture" } : (object)new { path = "/fixture", mode = "packet-up" },
            },
        };
        var upstream = Path.Combine(directory, "upstream.json");
        await File.WriteAllTextAsync(upstream, JsonSerializer.Serialize(new
        {
            log = new { loglevel = "warning" },
            inbounds = new object[] { Inbound("ws", wsPort, "http/1.1"), Inbound("xhttp", xhttpPort, "h2"),
                new { listen = Loopback, port = socksPort, protocol = "mixed", settings = new { auth = "noauth" } } },
            outbounds = new[] { new
            {
                protocol = "freedom",
                settings = new
                {
                    redirect = $"{Loopback}:{target}",
                    firewall = new object[]
                    {
                        // The isolated upstream may reach only our HTTP probe.
                        new { action = "allow", network = "tcp", port = target.ToString(), ip = new[] { Loopback } },
                        new { action = "block", delay = "0" },
                    },
                },
            } },
        }));

        ProfileItem Import(string transport, int port, string alpn)
        {
            var profile = VLESSFmt.Resolve(
                $"vless://{ident}@{Loopback}:{port}?security=tls&encryption=none&host={Sni}&sni={Sni}&alpn={alpn}&type={transport}&path=%2Ffixture&mode=packet-up&fm=%7B%22tcp%22%3A%5B%5D%7D",
                out var message) ?? throw new InvalidOperationException(message);
            profile.IndexId = transport;
            profile.Cert = cert;
            if (profile.CoreType is not null || app.GetCoreType(profile, profile.ConfigType) != ECoreType.Xray)
                throw new InvalidOperationException($"Community {transport} did not select compatible Xray");
            return profile;
        }

        var responses = 0;
        var serve = Task.Run(async () =>
        {
            while (!deadline.IsCancellationRequested)
            {
                using var client = await http.AcceptTcpClientAsync(deadline.Token);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                if (await reader.ReadLineAsync(deadline.Token) != "GET /generate_204 HTTP/1.1")
                    throw new InvalidOperationException("The tunnel forwarded an unexpected request");
                for (var lines = 0; ; lines++)
                {
                    if (lines == 32) throw new InvalidOperationException("Unexpected HTTP header count");
                    if (await reader.ReadLineAsync(deadline.Token) is not { Length: > 0 }) break;
                }
                Interlocked.Increment(ref responses);
                await stream.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), deadline.Token);
            }
        }, deadline.Token);

        using var server = await Start(binary, upstream, [wsPort, xhttpPort, socksPort], deadline.Token);
        var profiles = new[] { Import("ws", wsPort, "http/1.1"), Import("xhttp", xhttpPort, "h2") };
        var routeCount = 0;

        async Task Probe(string path, int[] ports, string stage, bool expectSuccess = true)
        {
            using var process = await Start(binary, path, ports, deadline.Token);
            try
            {
                foreach (var port in ports)
                {
                    var before = Volatile.Read(ref responses);
                    var proxy = new WebProxy($"socks5://{Loopback}:{port}");
                    var delay = await ConnectionHandler.GetRealPingTime(proxy, deadline.Token);
                    if (!expectSuccess)
                    {
                        if (delay > 0 || Volatile.Read(ref responses) != before)
                            throw new InvalidOperationException("The generated config let an untrusted TLS peer reach the origin");
                        Console.WriteLine("PASS untrusted TLS peer rejected through production Xray config");
                        continue;
                    }
                    if (delay <= 0 || Volatile.Read(ref responses) <= before)
                        throw new InvalidOperationException($"No tunneled 204 through {stage} route");
                    routeCount++;
                    Console.WriteLine($"PASS {stage} through production Xray config ({delay} ms)");
                }
            }
            finally { await Stop(process); }
        }

        ServerTestItem TestItem(ProfileItem profile, int order) => new()
        {
            IndexId = profile.IndexId, Profile = profile, Address = profile.Address, Port = profile.Port,
            ConfigType = profile.ConfigType, QueueNum = order, CoreType = app.GetCoreType(profile, profile.ConfigType),
        };
        try
        {
            var path = Path.Combine(directory, "client.json");
            foreach (var profile in profiles)
            {
                var built = await CoreConfigContextBuilder.Build(config, profile);
                if (built.Context.RunCoreType != ECoreType.Xray || !built.ValidatorResult.Success)
                    throw new InvalidOperationException($"Invalid generated {profile.IndexId} context");
                var setup = await CoreConfigHandler.GenerateClientConfig(built.Context, path);
                if (!setup.Success) throw new InvalidOperationException(setup.Msg);
                var document = JsonNode.Parse(await File.ReadAllTextAsync(path));
                var proxy = document!["inbounds"]!.AsArray().First(x => x!["protocol"]!.ToString() == "mixed");
                await Probe(path, [proxy!["port"]!.GetValue<int>()], $"active {profile.IndexId}");

                var test = TestItem(profile, 0);
                var single = await CoreConfigHandler.GenerateClientSpeedtestConfig(config, built.Context, test, path);
                if (!single.Success) throw new InvalidOperationException(single.Msg);
                await Probe(path, [test.Port], $"individual {profile.IndexId}");
            }
            var batch = profiles.Select(TestItem).ToList();
            var generated = await CoreConfigHandler.GenerateClientSpeedtestConfig(config, path, batch, ECoreType.Xray);
            if (!generated.Success || batch.Any(item => !item.AllowTest)) throw new InvalidOperationException(generated.Msg);
            await Probe(path, batch.Select(it => it.Port).ToArray(), "batch");
            if (routeCount != 6) throw new InvalidOperationException("Not all six fixture routes were exercised");

            // Exercise the same core lifecycle used by the desktop's Connect
            // command, but never touch system proxy, TUN or global DNS.
            File.Copy(binary, Utils.GetBinPath(Utils.GetExeName("xray"), ECoreType.Xray.ToString()));
            var manager = CoreManager.Instance;
            await manager.Init(config, (_, _) => Task.CompletedTask);
            try
            {
                var socks = new ProfileItem
                {
                    IndexId = "fixture-socks-a", Remarks = "Identical local route",
                    ConfigType = EConfigType.SOCKS, Address = Loopback, Port = socksPort,
                    Network = nameof(ETransport.raw),
                };
                var corePreference = new CoreTypeItem { ConfigType = EConfigType.SOCKS, CoreType = ECoreType.Xray };
                config.CoreTypeItem.Add(corePreference);
                config.IndexId = socks.IndexId;
                var snapshot = await CoreConfigContextBuilder.BuildAll(config, socks);
                if (!snapshot.Success || snapshot.MainResult.Context.RunCoreType != ECoreType.Xray)
                    throw new InvalidOperationException("The initial local SOCKS snapshot did not resolve Xray");
                corePreference.CoreType = ECoreType.sing_box;
                await manager.LoadCore(snapshot.MainResult.Context, snapshot.PreSocksResult?.Context);
                if (!manager.IsRunning || app.RunningCoreType != ECoreType.Xray ||
                    manager.ActiveProfileId != socks.IndexId || !await manager.VerifyTrafficAsync(deadline.Token))
                    throw new InvalidOperationException("The prepared Xray route did not survive a concurrent change of core preference");
                Console.WriteLine("PASS captured Xray core survives a changed live preference and carries real loopback traffic");

                corePreference.CoreType = ECoreType.Xray;
                var session = manager.SessionId;
                var unchanged = await CoreConfigContextBuilder.BuildAll(config, socks);
                await manager.LoadCore(unchanged.MainResult.Context, unchanged.PreSocksResult?.Context);
                if (!manager.IsRunning || manager.SessionId != session)
                    throw new InvalidOperationException("The identical same-profile reload restarted unnecessarily");
                var clone = JsonUtils.DeepCopy(socks)!;
                clone.IndexId = "fixture-socks-b";
                config.IndexId = clone.IndexId;
                var switched = await CoreConfigContextBuilder.BuildAll(config, clone);
                await manager.LoadCore(switched.MainResult.Context, switched.PreSocksResult?.Context);
                if (!manager.IsRunning || manager.ActiveProfileId != clone.IndexId || manager.SessionId == session
                    || !await manager.VerifyTrafficAsync(deadline.Token))
                    throw new InvalidOperationException("A duplicate-content profile switch retained the wrong profile/session");
                Console.WriteLine("PASS same-profile reload retained its session; duplicate-content profile switch selected its own session");

                var retained = manager.SessionId;
                await manager.LoadCore(null, null);
                if (!manager.IsRunning || manager.ActiveProfileId != clone.IndexId || manager.SessionId != retained
                    || string.IsNullOrWhiteSpace(manager.LastStartupError))
                    throw new InvalidOperationException("Invalid requested context displaced the previous healthy runtime or lost the error");
                Console.WriteLine("PASS invalid profile attempt preserved the previous route and exposed the error");
            }
            finally
            {
                await manager.CoreStop();
            }

            // Same working route, with only the test CA removed.
            profiles[0].Cert = "";
            var untrusted = await CoreConfigContextBuilder.Build(config, profiles[0]);
            var rejectedSetup = await CoreConfigHandler.GenerateClientConfig(untrusted.Context, path);
            if (!rejectedSetup.Success) throw new InvalidOperationException(rejectedSetup.Msg);
            await Probe(path, [config.Inbound[0].LocalPort], "untrusted WS", expectSuccess: false);
        }
        finally
        {
            await Stop(server);
            await deadline.CancelAsync();
            try { await serve; } catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
            await ServiceLib.Helper.SQLiteHelper.Instance.DisposeDbConnectionAsync();
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<Process> Start(string binary, string path, int[] ports, CancellationToken token)
    {
        var info = new ProcessStartInfo(binary) { WorkingDirectory = Path.GetDirectoryName(binary)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "run", "-config", path }) info.ArgumentList.Add(arg);
        var process = Process.Start(info) ?? throw new InvalidOperationException("Xray did not launch");
        try
        {
            foreach (var port in ports)
            {
                while (!process.HasExited)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var client = new TcpClient();
                        await client.ConnectAsync(IPAddress.Loopback, port, token);
                        break;
                    }
                    catch (SocketException) { await Task.Delay(50, token); }
                }
                if (process.HasExited) throw new InvalidOperationException($"Xray exited with {process.ExitCode}");
            }
            return process;
        }
        catch
        {
            await Stop(process);
            process.Dispose();
            throw;
        }
    }

    private static async Task Stop(Process process)
    {
        if (!process.HasExited) process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync();
    }
}
