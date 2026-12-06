using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Helper;
using ServiceLib.Manager;
using ServiceLib.Models.Entities;

internal static class DicodeProbePersistenceSmoke
{
    internal const string ParentMode = "--real-delay-restart";
    internal const string ChildMode = "--real-delay-restart-child";
    private const string Measured = "fixture-fresh-measured";
    private const string Failed = "fixture-fresh-timeout";
    private const string Existing = "fixture-existing";
    private const string ResultPrefix = "FIXTURE_REAL_DELAY=";

    internal static async Task Verify()
    {
        var directory = Directory.CreateTempSubdirectory("dicode-real-delay-");
        try
        {
            var written = await RunChild("write", directory.FullName);
            var result = written.Split("\n").Select(line => line.Trim())
                .Single(line => line.StartsWith(ResultPrefix, StringComparison.Ordinal));
            var delay = int.Parse(result[ResultPrefix.Length..], CultureInfo.InvariantCulture);
            if (delay <= 0) throw new InvalidOperationException("The real delay probe did not produce a measurement");
            await RunChild("read", directory.FullName, delay.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("PASS real HTTP delay, duplicate/mixed SQLite writes, and probe restoration in a fresh process");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task<string> RunChild(params string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DicodeUi.Smoke.dll"));
        start.ArgumentList.Add(ChildMode);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Set the isolated path before either child initializes AppManager or SQLite.
        start.Environment["DICODE_DATA_DIR"] = args[1];
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not launch probe fixture");
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await child.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            throw new TimeoutException($"Probe persistence fixture timed out ({args[0]})");
        }
        if (child.ExitCode != 0)
            throw new InvalidOperationException($"Probe persistence fixture failed ({args[0]}): {await stderr}\n{await stdout}");
        return await stdout;
    }

    internal static async Task Run(string[] args)
    {
        if (args.Length != 3 && args.Length != 4)
            throw new ArgumentException("Expected write/read mode and an isolated fixture directory");
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[2]));
        var fixturePath = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        if (fixturePath is null || !path.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(fixturePath)), StringComparison.Ordinal)
            || !Path.GetFileName(path).StartsWith("dicode-real-delay-", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to run the fixture against non-fixture data");
        if (!AppManager.Instance.InitApp()) throw new InvalidOperationException("Could not initialize fixture data");
        await ProfileExManager.Instance.Init();
        var manager = ProfileExManager.Instance;

        if (args[1] == "read")
        {
            var expected = int.Parse(args[3], CultureInfo.InvariantCulture);
            var rows = (await manager.GetProfileExs()).ToDictionary(x => x.IndexId, StringComparer.Ordinal);
            if (rows.Count != 3 || rows[Measured].Delay != expected || rows[Measured].Speed != 12.5m
                || rows[Measured].IpInfo != "ZZ 192.0.2.10" || rows[Failed].Delay != -1 || rows[Existing].Delay != 37)
                throw new InvalidOperationException("Persisted measurements differed after reopening the database");
            return;
        }
        if (args[1] != "write" || (await manager.GetProfileExs()).Count != 0)
            throw new InvalidOperationException("Write must start with an empty probe table");

        await SQLiteHelper.Instance.InsertAllAsync(new[] { Measured, Failed, Existing }.Select(id =>
            new ProfileItem { IndexId = id, ConfigType = EConfigType.SOCKS, Address = "127.0.0.1", Port = 10808 }));
        manager.SetTestDelay(Existing, 20);
        await manager.SaveTo();

        var delay = await MeasureLoopback();
        // Mirrors the multiple enqueue sites in PattN #41: a new row may be
        // touched by delay, location, speed, and a retest before one flush.
        manager.SetTestDelay(Measured, delay);
        manager.SetTestIpInfo(Measured, "ZZ 192.0.2.10");
        manager.SetTestSpeed(Measured, 12.5m);
        manager.SetTestDelay(Measured, delay);
        manager.SetTestDelay(Failed, -1);
        manager.SetTestDelay(Existing, 37);
        await Task.WhenAll(manager.SaveTo(), manager.SaveTo());
        Console.WriteLine(ResultPrefix + delay.ToString(CultureInfo.InvariantCulture));
    }

    private static async Task<int> MeasureLoopback()
    {
        const string probeUrl = "http://dicode-delay-smoke.invalid/generate_204";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var expectedRequest = $"GET {probeUrl} HTTP/1.1";
        async Task Reply()
        {
            for (var i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync(deadline.Token);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                if (await reader.ReadLineAsync(deadline.Token) != expectedRequest)
                    throw new InvalidOperationException("The real delay request did not use the test proxy");
                for (var remaining = 20; ; remaining--)
                {
                    if (remaining == 0) throw new InvalidOperationException("Too many test request headers");
                    if (await reader.ReadLineAsync(deadline.Token) is not { Length: > 0 }) break;
                }
                await stream.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), deadline.Token);
            }
        }
        var server = Reply();
        AppManager.Instance.Config.SpeedTestItem.SpeedPingTestUrl = probeUrl;
        var proxy = new WebProxy($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
        var result = await ConnectionHandler.GetRealPingTime(proxy, deadline.Token);
        await server;
        if (result <= 0) throw new InvalidOperationException("The captured HTTP operations did not yield a real delay");
        return result;
    }
}
