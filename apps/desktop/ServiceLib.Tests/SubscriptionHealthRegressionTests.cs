using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using ServiceLib.Handler;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class SubscriptionHealthRegressionTests
{
    [Fact]
    public void ClassifiesTlsFailureWithoutTreatingOtherNetworkErrorsAsCertificates()
    {
        Assert.True(SubscriptionHandler.IsSecureConnectionFailure(new HttpRequestException(
            HttpRequestError.SecureConnectionError, "TLS handshake failed", new AuthenticationException())));
        Assert.True(SubscriptionHandler.IsSecureConnectionFailure(new System.IO.IOException(
            "Wrapper", new AuthenticationException("Certificate chain validation failure"))));
        Assert.False(SubscriptionHandler.IsSecureConnectionFailure(new HttpRequestException(
            HttpRequestError.NameResolutionError, "Host not found")));
        Assert.False(SubscriptionHandler.IsSecureConnectionFailure(new System.TimeoutException()));
    }

    [Fact]
    public async Task SubscriptionDownloaderRejectsUntrustedTlsFromLocalFixture()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var secure = new SslStream(socket.GetStream(), leaveInnerStreamOpen: false);
            try
            {
                await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                }, timeout.Token);
            }
            catch (Exception ex) when (ex is AuthenticationException or System.IO.IOException)
            {
                // The client is expected to abort the handshake on trust failure.
            }
        }, timeout.Token);
        var downloader = new DownloadService();
        var categorized = false;
        downloader.Error += (_, failure) => categorized |= SubscriptionHandler.IsSecureConnectionFailure(failure.GetException());
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var response = await downloader.TryDownloadString($"https://localhost:{port}/fixture", (System.Net.IWebProxy?)null, "DicodeTest", timeout.Token);
        Assert.Null(response);
        Assert.True(categorized);
        await server.WaitAsync(timeout.Token);
    }

    [Fact]
    public void PreferredRealPingHasAdequateTimeAndStillReservesFallbacks()
    {
        var total = System.TimeSpan.FromSeconds(12);
        var preferred = ProxyHealthProbe.TargetBudget(total, 4, true);
        Assert.Equal(System.TimeSpan.FromSeconds(6), preferred);
        Assert.Equal(System.TimeSpan.FromSeconds(2), ProxyHealthProbe.TargetBudget(total - preferred, 3, false));
        Assert.Equal(total, ProxyHealthProbe.TargetBudget(total, 1, true));
        Assert.Equal(System.TimeSpan.Zero, ProxyHealthProbe.TargetBudget(System.TimeSpan.Zero, 4, true));
    }
}
