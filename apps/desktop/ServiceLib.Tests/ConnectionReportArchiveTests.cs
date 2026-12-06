using System.IO.Compression;
using System.Text.Json;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class ConnectionReportArchiveTests
{
    private const string Header = "trigger\tstage\troute\toutcome\telapsed_ms\n";

    [Fact]
    public void ExportsOnlyCanonicalSamplesAndFixedEntries()
    {
        const string privatePayload = "https://private.example/192.0.2.1?token=ZySecret";
        var snapshot = Header
            + "Manual\tAvailability\tStandard\tPassed\t007\n"
            + $"Manual\tAvailability\t{privatePayload}\tPassed\t9\n"
            + "0\tAvailability\tStandard\tPassed\t4\n"
            + "Manual\tAvailability\tStandard\tPassed\t60001\n"
            + "Manual\tAvailability\tStandard\tPassed\t8\textra\n"
            + "AutoCheck\tProxiedHttp\tFoxViaWarp\tNoResult\t60000\n";
        var result = Export(snapshot);
        Assert.Equal(new[] { "README.txt", "connection-health.tsv", "manifest.json" }, result.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Header + "Manual\tAvailability\tStandard\tPassed\t7\n"
            + "AutoCheck\tProxiedHttp\tFoxViaWarp\tNoResult\t60000\n", result["connection-health.tsv"]);
        using var manifest = JsonDocument.Parse(result["manifest.json"]);
        Assert.Equal(2, manifest.RootElement.GetProperty("sample_count").GetInt32());
        Assert.Equal(new[] { "kind", "sample_count", "schema" },
            manifest.RootElement.EnumerateObject().Select(property => property.Name).Order());
        Assert.DoesNotContain("private.example", string.Concat(result.Values));
        Assert.DoesNotContain("192.0.2.1", string.Concat(result.Values));
        Assert.DoesNotContain("ZySecret", string.Concat(result.Values));
    }

    [Fact]
    public void RetainsAtMostLatest64Samples()
    {
        var result = Export(Header + string.Concat(Enumerable.Range(0, 100)
            .Select(i => $"Manual\tAvailability\tStandard\tPassed\t{i}\n")));
        var samples = result["connection-health.tsv"].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(65, samples.Length);
        Assert.Equal("Manual\tAvailability\tStandard\tPassed\t36", samples[1]);
        Assert.Equal("Manual\tAvailability\tStandard\tPassed\t99", samples[^1]);
    }

    [Fact]
    public void UnknownOrOversizedSnapshotsFailClosed()
    {
        Assert.Equal(Header, Export("unsupported schema\nManual\tAvailability\tStandard\tPassed\t7\n")["connection-health.tsv"]);
        Assert.Equal(Header, Export(Header + new string('x', 8192))["connection-health.tsv"]);
    }

    private static Dictionary<string, string> Export(string snapshot)
    {
        using var buffer = new MemoryStream();
        ConnectionReportArchive.WriteSnapshot(buffer, snapshot);
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            Assert.Equal(1980, e.LastWriteTime.Year);
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }
}
