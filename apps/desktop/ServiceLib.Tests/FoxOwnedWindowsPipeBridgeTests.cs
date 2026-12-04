using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxOwnedWindowsPipeBridgeTests
{
    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Assembly ServiceAssembly = typeof(ProcessService).Assembly;

    [Fact]
    public async Task OnlyExactLocalChildReceivesAckAndUnchangedBytes()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Uses actual Windows pipe credentials.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var goodPeer = StartFixture(Client);
        using var guard = new KillOnDispose(goodPeer);
        // Keep the intended child's PID alive, but do not disclose the endpoint until the
        // wrong-PID local-process fixture has tried its own connection.
        await using var bridge = await StartBridgeAsync(goodPeer, limit.Token, TimeSpan.FromSeconds(10));
        string name = Name(bridge);
        Assert.Matches("^dicode-fox-stream-[a-f0-9-]{36}$", name);
        using (var wrongPeer = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await wrongPeer.ConnectAsync(3000, limit.Token);
            try
            {
                int bytes = await wrongPeer.ReadAsync(new byte[1].AsMemory(), limit.Token);
                Assert.Equal(0, bytes);
            }
            catch (IOException) { /* Windows may report ERROR_BROKEN_PIPE rather than EOF. */ }
        }
        await goodPeer.StandardInput.WriteLineAsync(name.AsMemory(), limit.Token);
        await goodPeer.StandardInput.FlushAsync(limit.Token);
        string? proof = await goodPeer.StandardOutput.ReadLineAsync(limit.Token);
        Assert.Equal("ACL:OK;ACK:70;DATA:OK", proof);
        await goodPeer.WaitForExitAsync(limit.Token);
        Assert.Equal(0, goodPeer.ExitCode);
        await Completion(bridge).WaitAsync(limit.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnclaimedPipeClosesForDeadlineOrCancellation(bool cancel)
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Uses actual Windows pipe cancellation.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        using var goodPeer = StartFixture("$null = [Console]::ReadLine()");
        using var guard = new KillOnDispose(goodPeer);
        var providerClosed = new SignalOnDispose();
        await using var bridge = await StartBridgeAsync(goodPeer, stop.Token,
            cancel ? TimeSpan.FromSeconds(10) : TimeSpan.FromMilliseconds(350), providerClosed);
        if (cancel) stop.Cancel();
        await Completion(bridge).WaitAsync(deadline.Token);
        Assert.Equal(1, providerClosed.Calls);
        using var probe = new NamedPipeClientStream(".", Name(bridge), PipeDirection.InOut, PipeOptions.Asynchronous);
        await Assert.ThrowsAsync<TimeoutException>(() => probe.ConnectAsync(350, deadline.Token));
        await goodPeer.StandardInput.WriteLineAsync("close".AsMemory(), deadline.Token);
        await goodPeer.WaitForExitAsync(deadline.Token);
    }

    private static async Task<IAsyncDisposable> StartBridgeAsync(Process peer, CancellationToken token, TimeSpan claim,
        IDisposable? providerClosed = null)
    {
        var provider = StartFixture(Provider);
        object? session = null;
        try
        {
            var init = ServiceAssembly.GetType("ServiceLib.Services.FoxOwnedWindowsSession", throwOnError: true)!
                .GetMethod("InitializeAsync", Internal)!;
            var initialization = (Task)init.Invoke(null, new object?[]
                { provider, providerClosed, null, token, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(15) })!;
            await initialization.WaitAsync(token);
            session = initialization.GetType().GetProperty("Result")!.GetValue(initialization)!;
            var start = ServiceAssembly.GetType("ServiceLib.Services.FoxOwnedWindowsPipeBridge", throwOnError: true)!
                .GetMethod("Start", Internal)!;
            return (IAsyncDisposable)start.Invoke(null, new object?[] { peer, session, token, claim })!;
        }
        catch
        {
            if (session is IAsyncDisposable owner) await owner.DisposeAsync();
            else
            {
                using (provider)
                using (new KillOnDispose(provider)) { }
            }
            throw;
        }
    }

    private static string Name(IAsyncDisposable bridge) => (string)bridge.GetType().GetProperty("SocketName", Internal)!.GetValue(bridge)!;
    private static Task Completion(IAsyncDisposable bridge) => (Task)bridge.GetType().GetProperty("Completion", Internal)!.GetValue(bridge)!;

    private static Process StartFixture(string script)
    {
        string binary = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var info = new ProcessStartInfo(binary)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes("$ErrorActionPreference = 'Stop'\n" + script)) })
            info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException("Windows fixture did not launch");
    }

    private sealed class KillOnDispose(Process child) : IDisposable
    {
        public void Dispose()
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private sealed class SignalOnDispose : IDisposable
    {
        private int calls;
        internal int Calls => Volatile.Read(ref calls);
        public void Dispose() => Interlocked.Increment(ref calls);
    }

    private const string Provider = """
        $in = [Console]::OpenStandardInput()
        $out = [Console]::OpenStandardOutput()
        $id = [BitConverter]::GetBytes([uint32] $PID)
        [Array]::Reverse($id)
        [byte[]] $magic = 0x44,0x50,0x46,0x31
        $out.Write($magic,0,4)
        $out.Write($id,0,4)
        $out.Flush()
        if ($in.ReadByte() -ne 0x44) { exit 11 }
        $b = New-Object byte[] 32791
        $offset = 0
        while ($offset -lt $b.Length) {
            $count = $in.Read($b,$offset,$b.Length - $offset)
            if ($count -eq 0) { exit 0 }
            $offset += $count
        }
        for ($i=0; $i -lt $b.Length; $i++) {
            if ($b[$i] -ne ($i % 127)) { exit 12 }
            $b[$i] = [byte] (255 - $b[$i])
        }
        $out.Write($b,0,$b.Length)
        $out.Flush()
        $null = $in.ReadByte()
        """;

    private const string Client = """
        $name = [Console]::ReadLine()
        $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $name, [System.IO.Pipes.PipeDirection]::InOut)
        try {
            $pipe.Connect(3000)
            $acl = $pipe.GetAccessControl()
            $sidType = [System.Security.Principal.SecurityIdentifier]
            $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            if ($acl.GetOwner($sidType).Value -ne $sid -or -not $acl.AreAccessRulesProtected) { exit 20 }
            $rules = @($acl.GetAccessRules($true,$true,$sidType))
            $deny = @($rules | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-2' -and $_.AccessControlType -eq 'Deny' })
            $allow = @($rules | Where-Object { $_.IdentityReference.Value -eq $sid -and $_.AccessControlType -eq 'Allow' })
            if ($rules.Count -ne 2 -or $deny.Count -ne 1 -or $allow.Count -ne 1) { exit 21 }
            $ack = $pipe.ReadByte()
            if ($ack -ne 0x46) { exit 22 }
            $b = New-Object byte[] 32791
            for ($i=0; $i -lt $b.Length; $i++) { $b[$i] = [byte] ($i % 127) }
            $pipe.Write($b,0,$b.Length)
            $pipe.Flush()
            $offset = 0
            while ($offset -lt $b.Length) {
                $count = $pipe.Read($b,$offset,$b.Length - $offset)
                if ($count -eq 0) { exit 23 }
                $offset += $count
            }
            for ($i=0; $i -lt $b.Length; $i++) {
                if ($b[$i] -ne (255 - ($i % 127))) { exit 24 }
            }
            [Console]::WriteLine('ACL:OK;ACK:70;DATA:OK')
        } finally { $pipe.Dispose() }
        """;
}
