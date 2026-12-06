using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace ServiceLib.Services;

/// <summary>A user-requested local export of bounded, typed connection observations only.</summary>
public static class ConnectionReportArchive
{
    private const int MaxSamples = 64;
    private const int MaxSnapshotChars = 8192;
    private const string Header = "trigger\tstage\troute\toutcome\telapsed_ms";
    private static readonly DateTimeOffset FixedZipTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void Write(Stream output) => WriteSnapshot(output, ConnectionHealthDiagnostics.Snapshot());

    internal static void WriteSnapshot(Stream output, string snapshot)
    {
        var samples = ReadSamples(snapshot);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        void Add(string name, string text)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
            // Wall-clock timestamps and local UTC offsets are not report data.
            entry.LastWriteTime = FixedZipTime;
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(text);
        }

        Add("manifest.json", JsonSerializer.Serialize(new
        {
            schema = 1,
            kind = "connection-health",
            sample_count = samples.Count,
        }));
        var health = new StringBuilder(Header).Append('\n');
        foreach (var sample in samples) health.Append(sample).Append('\n');
        Add("connection-health.tsv", health.ToString());
        Add("README.txt", "Recent connection checks only. The duration is the elapsed check time, not network throughput. "
            + "No raw logs, addresses, configuration, or account details are included. Review before sharing.\n");
    }

    private static Queue<string> ReadSamples(string snapshot)
    {
        var samples = new Queue<string>(MaxSamples);
        if (snapshot.Length > MaxSnapshotChars) return samples;
        using var reader = new StringReader(snapshot);
        if (!string.Equals(reader.ReadLine(), Header, StringComparison.Ordinal)) return samples;

        while (reader.ReadLine() is { } line)
        {
            var columns = line.Split('\t');
            if (columns.Length != 5
                || !TryLabel<ConnectionHealthTrigger>(columns[0], out var trigger)
                || !TryLabel<ConnectionHealthStage>(columns[1], out var stage)
                || !TryLabel<ConnectionHealthRoute>(columns[2], out var route)
                || !TryLabel<ConnectionHealthOutcome>(columns[3], out var outcome)
                || !int.TryParse(columns[4], NumberStyles.None, CultureInfo.InvariantCulture, out var elapsed)
                || elapsed is < 0 or > 60_000)
                continue;

            if (samples.Count == MaxSamples) samples.Dequeue();
            samples.Enqueue(string.Join("\t", trigger, stage, route, outcome, elapsed.ToString(CultureInfo.InvariantCulture)));
        }
        return samples;
    }

    private static bool TryLabel<T>(string text, out string? label) where T : struct, Enum
    {
        label = Enum.TryParse<T>(text, ignoreCase: false, out var parsed) ? Enum.GetName(parsed) : null;
        return label is not null && string.Equals(label, text, StringComparison.Ordinal);
    }
}
