using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopThreatFeedAdmissionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ExactSignedBytesNormalizeAsciiAndInternationalNamesWithoutExposingMutableState()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = Create(key);
        Assert.Equal(DesktopThreatFeedResult.Applied, Import(feed, key, "UPPER.example\nbücher.example\n", 1));
        var accepted = Assert.IsType<DesktopThreatFeedSnapshot>(feed.Snapshot());
        Assert.Equal(1, accepted.Version);
        Assert.Equal(new[] { "upper.example", "xn--bcher-kva.example" }, accepted.ExactDomains);
    }

    [Fact]
    public void TamperingOrUntrustedSignerNeverReplacesFailSafeSnapshot()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = Create(key);
        Assert.Equal(DesktopThreatFeedResult.Applied, Import(feed, key, "previous.example", 1));
        var previous = feed.Snapshot();
        var body = Encoding.UTF8.GetBytes("next.example");
        var manifest = MakeManifest(body, 2);
        var signature = Sign(key, manifest);
        Assert.Equal(DesktopThreatFeedResult.InvalidSignature,
            feed.Import(manifest, Sign(other, manifest), body));
        Assert.Equal(DesktopThreatFeedResult.InvalidPayload,
            feed.Import(manifest, signature, Encoding.UTF8.GetBytes("else.example")));
        Assert.Equal(DesktopThreatFeedResult.InvalidSignature,
            feed.Import(MakeManifest(body, 3), signature, body));
        Assert.Same(previous, feed.Snapshot());
    }

    [Theory]
    [InlineData("*.example.test")]
    [InlineData("192.0.2.12")]
    [InlineData("https://blocked.example")]
    [InlineData("valid.example\n\nother.example")]
    [InlineData("a.example\nA.example\n")]
    [InlineData("bücher.example\nxn--bcher-kva.example")]
    [InlineData("not-valid.example.")]
    [InlineData("alternate。example")]
    [InlineData("blocked\u202E.example")]
    [InlineData(" example.test")]
    [InlineData("one-label")]
    public void RefusesWholeSignedPayloadWithAnyInvalidDirectiveOrDuplicate(string value)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = Create(key);
        Assert.Equal(DesktopThreatFeedResult.InvalidDomains, Import(feed, key, value, 1));
        Assert.Null(feed.Snapshot());
    }

    [Fact]
    public void StrictBoundsAndEncodingAreAppliedWithoutAnEmptyReplacement()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = Create(key);
        Assert.Equal(DesktopThreatFeedResult.Applied, Import(feed, key, "good.example", 1));
        var good = feed.Snapshot();
        string names = string.Join('\n', Enumerable.Range(1, 4097).Select(i => $"test{i}.example"));
        Assert.Equal(DesktopThreatFeedResult.InvalidDomains, Import(feed, key, names, 2));
        Assert.Equal(DesktopThreatFeedResult.InvalidDomains, Import(feed, key, new string('a', 64) + ".example", 2));
        var invalidUtf8 = new byte[] { 0xC0, 0xAF };
        var manifest = MakeManifest(invalidUtf8, 2);
        Assert.Equal(DesktopThreatFeedResult.InvalidDomains, feed.Import(manifest, Sign(key, manifest), invalidUtf8));
        Assert.Equal(DesktopThreatFeedResult.InvalidPayload, feed.Import(manifest, Sign(key, manifest), new byte[256 * 1024 + 1]));
        Assert.Same(good, feed.Snapshot());
    }

    [Fact]
    public void ReplayExpirationClockRollbackAndRevocationFailClosed()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new TestClock(Now);
        var feed = Create(key, clock);
        Assert.Equal(DesktopThreatFeedResult.Applied, Import(feed, key, "first.example", 1));
        Assert.Equal(DesktopThreatFeedResult.Replay, Import(feed, key, "duplicate.example", 1));
        clock.UtcNow = Now.AddDays(2);
        Assert.Null(feed.Snapshot());
        clock.UtcNow = Now;
        Assert.Null(feed.Snapshot());
        Assert.Equal(DesktopThreatFeedResult.NotCurrent, Import(feed, key, "already-expired.example", 2));
        Assert.Equal(DesktopThreatFeedResult.Replay,
            Import(feed, key, "compressed-replay.example", 1, Now.AddDays(1), Now.AddDays(3)));
        Assert.Equal(DesktopThreatFeedResult.Applied,
            Import(feed, key, "new.example", 2, Now.AddDays(1), Now.AddDays(3)));
        feed.RevokePinnedSigner();
        Assert.Null(feed.Snapshot());
        Assert.Equal(DesktopThreatFeedResult.Revoked,
            Import(feed, key, "revoked.example", 3, Now.AddDays(1), Now.AddDays(3)));
    }

    [Fact]
    public void ExpiredOrForeignFeedManifestAndUnexpectedTrustKeyAreRejected()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var foreignCurve = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var feed = Create(key);
        var payload = Encoding.UTF8.GetBytes("valid.example");
        var wrongFeed = MakeManifest(payload, 2, feedId: "other");
        Assert.Equal(DesktopThreatFeedResult.InvalidManifest, feed.Import(wrongFeed, Sign(key, wrongFeed), payload));
        Assert.Equal(DesktopThreatFeedResult.InvalidManifest,
            Import(feed, key, "wrong-lifetime.example", 2, Now.AddHours(-2), Now.AddDays(31)));
        Assert.Equal(DesktopThreatFeedResult.NotCurrent,
            Import(feed, key, "wrong-start.example", 2, Now.AddMinutes(6), Now.AddDays(1)));
        var spki = key.ExportSubjectPublicKeyInfo();
        Assert.Throws<ArgumentException>(() => new DesktopThreatFeedAdmission("local", spki, new byte[32]));
        Assert.Throws<ArgumentException>(() => Create(foreignCurve));
        var malformedKey = spki.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<ArgumentException>(() => new DesktopThreatFeedAdmission("local", malformedKey, SHA256.HashData(malformedKey)));
    }

    [Fact]
    public async Task ConcurrentVersionChecksAreAtomicAndOnlyNewestSurvives()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = Create(key);
        var payload = Encoding.UTF8.GetBytes("snapshot.example");
        var bundles = Enumerable.Range(1, 24).Select(i =>
        {
            var manifest = MakeManifest(payload, i);
            return (Manifest: manifest, Signature: Sign(key, manifest));
        }).ToArray();
        await Task.WhenAll(bundles.Select(b => Task.Run(() => feed.Import(b.Manifest, b.Signature, payload))));
        Assert.Equal(24, Assert.IsType<DesktopThreatFeedSnapshot>(feed.Snapshot()).Version);
    }

    private static DesktopThreatFeedAdmission Create(ECDsa key, TestClock? clock = null)
    {
        var spki = key.ExportSubjectPublicKeyInfo();
        return new("local", spki, SHA256.HashData(spki), clock ?? new(Now));
    }

    private static DesktopThreatFeedResult Import(DesktopThreatFeedAdmission feed, ECDsa key, string domains, int version,
        DateTimeOffset? from = null, DateTimeOffset? until = null)
    {
        var payload = Encoding.UTF8.GetBytes(domains);
        var manifest = MakeManifest(payload, version, from, until);
        return feed.Import(manifest, Sign(key, manifest), payload);
    }

    private static byte[] MakeManifest(byte[] payload, int version, DateTimeOffset? from = null,
        DateTimeOffset? until = null, string feedId = "local") =>
        Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"dicode-threat-feed-v1\n{feedId}\n{version}\n{(from ?? Now.AddMinutes(-1)).ToUnixTimeSeconds()}\n{(until ?? Now.AddDays(1)).ToUnixTimeSeconds()}\n{payload.Length}\n{Convert.ToHexStringLower(SHA256.HashData(payload))}\n"));

    private static byte[] Sign(ECDsa key, byte[] manifest) =>
        key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    private sealed class TestClock(DateTimeOffset utc) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
