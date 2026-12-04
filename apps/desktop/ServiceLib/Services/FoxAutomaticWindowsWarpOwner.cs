using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;

namespace ServiceLib.Services;

/// <summary>One opt-in Fox serve connection, with explicitly trusted install and provider inputs.</summary>
internal sealed class FoxAutomaticWindowsWarpOwner : IAsyncDisposable
{
    internal const string EventName = "owned_warp_open";
    private const string Operation = "owned_warp_handoff";
    private readonly HashSet<string> authorities;
    private readonly Func<Process, string, IPAddress, CancellationToken, Task<Handoff>> launch;
    private readonly object gate = new();
    private Handoff? owned;
    private bool used, closed;

    internal sealed record Handoff(string SocketName, int OwnerPid, IAsyncDisposable Bridge);

    internal FoxAutomaticWindowsWarpOwner(IEnumerable<string> approvedAuthorities,
        Func<Process, string, IPAddress, CancellationToken, Task<Handoff>> launch)
    {
        authorities = new HashSet<string>(approvedAuthorities, StringComparer.Ordinal);
        this.launch = launch;
        if (authorities.Count == 0) throw new ArgumentException("Missing authenticated Fox authorities");
    }

    internal static FoxAutomaticWindowsWarpOwner Create(string trustedInstalledRoot, string privateAppRoot,
        byte[] pinnedExecutableSha256, uint trustedInterfaceIndex, IPAddress vettedWarpEdge,
        IEnumerable<string> approvedFoxAuthorities)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (pinnedExecutableSha256.Length != 32) throw new ArgumentException("Missing Fox provider digest");
        byte[] digest = (byte[])pinnedExecutableSha256.Clone();
        return new FoxAutomaticWindowsWarpOwner(approvedFoxAuthorities, async (child, authority, address, lifetime) =>
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            var provider = await FoxOwnedWindowsProvider.StartAsync(trustedInstalledRoot, privateAppRoot,
                digest, trustedInterfaceIndex, vettedWarpEdge, authority, address, lifetime).ConfigureAwait(false);
            try
            {
                var bridge = FoxOwnedWindowsPipeBridge.Start(child, provider, lifetime);
                return new Handoff(bridge.SocketName, bridge.OwnerPid, bridge);
            }
            catch
            {
                await provider.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        });
    }

    internal async Task<JsonObject> PrepareAsync(JsonObject request, Process child, CancellationToken lifetime)
    {
        lock (gate)
        {
            if (used || closed) return Refuse();
            used = true;
        }
        try
        {
            if (request["ok"] is not JsonValue ok || !ok.TryGetValue<bool>(out var success) || !success ||
                ReadString(request, "event") != EventName ||
                request["child_pid"] is not JsonValue pid || !pid.TryGetValue<int>(out int candidatePid) ||
                candidatePid <= 0 || candidatePid == Environment.ProcessId || child.Id != candidatePid || child.HasExited ||
                ReadString(request, "fox_authority") is not { } authority || !authorities.Contains(authority) ||
                ReadString(request, "fox_literal") is not { } literal || !TryCanonicalLiteral(literal, out var address))
                return Refuse();
            lifetime.ThrowIfCancellationRequested();

            var candidate = await launch(child, authority, address!, lifetime).ConfigureAwait(false);
            lock (gate)
            {
                if (!closed && !lifetime.IsCancellationRequested && candidate.OwnerPid == Environment.ProcessId &&
                    candidate.SocketName is { Length: 54 } name && name.StartsWith("dicode-fox-stream-", StringComparison.Ordinal) &&
                    Guid.TryParseExact(name[18..], "D", out var id) && name[18..] == id.ToString("D"))
                {
                    owned = candidate;
                    return new JsonObject { ["operation"] = Operation, ["ready"] = true, ["channel"] = "windows-pipe",
                        ["socket_name"] = name, ["owner_pid"] = candidate.OwnerPid };
                }
            }
            await candidate.Bridge.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            // Do not turn provider errors, identity, or literals into IPC diagnostics.
        }
        return Refuse();
    }

    internal static string? ReadString(JsonObject value, string name) =>
        value[name] is JsonValue entry && entry.TryGetValue<string>(out string? text) ? text : null;

    private static bool TryCanonicalLiteral(string literal, out IPAddress? address)
    {
        address = null;
        return literal.Length is >= 2 and <= 45 &&
            literal.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f' or ':' or '.') &&
            IPAddress.TryParse(literal, out address) && address.ToString() == literal;
    }

    private static JsonObject Refuse() => new() { ["operation"] = Operation, ["ready"] = false };

    public async ValueTask DisposeAsync()
    {
        Handoff? handoff;
        lock (gate)
        {
            closed = true;
            handoff = owned;
            owned = null;
        }
        if (handoff is not null) await handoff.Bridge.DisposeAsync().ConfigureAwait(false);
    }
}
