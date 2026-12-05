using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;
public class Release503Tests
{
    [Fact]
    public void UdpOnlyPortOwnerCannotBeSelectedAsTheMixedProxyPort()
    {
        using var occupied = CreateUdpOnlyOwner();
        var port = ((IPEndPoint)occupied.LocalEndPoint!).Port;
        var candidate = Utils.GetFreePort(port);
        Assert.NotEqual(port, candidate);
        Assert.InRange(candidate, 1, 65535);

        using var tcp = CreateExclusiveSocket(SocketType.Stream, ProtocolType.Tcp);
        tcp.Bind(new IPEndPoint(IPAddress.Any, candidate));
        tcp.Listen(1);
        using var udp = CreateExclusiveSocket(SocketType.Dgram, ProtocolType.Udp);
        udp.Bind(new IPEndPoint(IPAddress.Any, candidate));
    }

    private static Socket CreateUdpOnlyOwner()
    {
        // UDP and TCP can have different dynamic and excluded ranges on Windows.
        // UDP-first minimizes collisions with an excluded UDP range. If the
        // dynamic ranges do not overlap, probe spaced, non-privileged numbers
        // instead of repeatedly asking the kernel for the next dynamic port.
        const int dynamicAttempts = 16;
        const int fixedAttempts = 96;
        var rejectedDynamicUdp = new List<Socket>(dynamicAttempts);
        SocketException? last = null;
        try
        {
            for (int attempt = 0; attempt < dynamicAttempts + fixedAttempts; attempt++)
            {
                var requested = attempt < dynamicAttempts
                    ? 0
                    : 8192 + ((attempt - dynamicAttempts) * 977 % 40960);
                var udp = CreateExclusiveSocket(SocketType.Dgram, ProtocolType.Udp);
                bool udpBound = false;
                bool keepUdp = false;
                try
                {
                    udp.Bind(new IPEndPoint(IPAddress.Any, requested));
                    udpBound = true;
                    var port = ((IPEndPoint)udp.LocalEndPoint!).Port;
                    using var tcp = CreateExclusiveSocket(SocketType.Stream, ProtocolType.Tcp);
                    tcp.Bind(new IPEndPoint(IPAddress.Any, port));
                    tcp.Listen(1);
                    // The provisional TCP listener closes before ownership
                    // transfers; the caller holds only the occupied UDP socket.
                    keepUdp = true;
                    return udp;
                }
                catch (SocketException error) when (error.SocketErrorCode is
                    SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                {
                    last = error;
                    if (requested == 0 && udpBound)
                    {
                        // Do not let the kernel recycle a failed dynamic choice.
                        rejectedDynamicUdp.Add(udp);
                        keepUdp = true;
                    }
                }
                finally
                {
                    if (!keepUdp) udp.Dispose();
                }
            }
            throw new IOException("Unable to create the UDP-only regression fixture.", last);
        }
        finally
        {
            foreach (var socket in rejectedDynamicUdp) socket.Dispose();
        }
    }

    private static Socket CreateExclusiveSocket(SocketType type, ProtocolType protocol) =>
        new(AddressFamily.InterNetwork, type, protocol) { ExclusiveAddressUse = true };

    [Theory]
    [InlineData("FwpmTransactionCommit0 failed > The object is referenced by other objects so cannot be deleted.", true)]
    [InlineData("FwpmTransactionCommit0 failed > 0x8032000a", true)]
    [InlineData("FwpmTransactionCommit0 failed > Access denied", false)]
    [InlineData("listen tcp: address already in use", false)]
    public void OnlyTheReportedWfpConflictTriggersBoundedRecovery(string message, bool expected) =>
        Assert.Equal(expected, WindowsTunRuntime.IsWfpObjectInUseFailure(message));
}

