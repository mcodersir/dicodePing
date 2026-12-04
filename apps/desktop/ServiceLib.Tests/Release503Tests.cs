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
        // Find a number the kernel permits for both protocols. A UDP :0
        // result alone may be in an independently reserved Windows TCP range.
        var attemptedTcp = new List<Socket>();
        SocketException? last = null;
        try
        {
            for (int attempt = 0; attempt < 32; attempt++)
            {
                var provisional = CreateExclusiveSocket(SocketType.Stream, ProtocolType.Tcp);
                attemptedTcp.Add(provisional);
                provisional.Bind(new IPEndPoint(IPAddress.Any, 0));
                var port = ((IPEndPoint)provisional.LocalEndPoint!).Port;

                var udp = CreateExclusiveSocket(SocketType.Dgram, ProtocolType.Udp);
                bool ownershipTransferred = false;
                try
                {
                    udp.Bind(new IPEndPoint(IPAddress.Any, port));
                    ownershipTransferred = true;
                    return udp;
                }
                catch (SocketException error) { last = error; }
                finally { if (!ownershipTransferred) udp.Dispose(); }
            }
            throw new IOException("Unable to create the UDP-only regression fixture.", last);
        }
        finally
        {
            // Release every TCP reservation before entering production code.
            foreach (var socket in attemptedTcp) socket.Dispose();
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

