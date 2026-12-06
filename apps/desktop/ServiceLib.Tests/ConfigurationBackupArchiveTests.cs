using System.IO.Compression;
using ServiceLib.Common;
using Xunit;

namespace ServiceLib.Tests;

public sealed class ConfigurationBackupArchiveTests : IDisposable
{
    private static readonly DateTime Stamp = new(2026, 12, 4, 9, 8, 7, 123);
    private const string ArchiveRoot = "v2rayN_20261204-090807-123/guiConfigs/";
    private readonly DirectoryInfo _sandbox = Directory.CreateTempSubdirectory("dicode-backup-tests-");
    private string Configs => Path.Combine(_sandbox.FullName, "source");
    private string Archive => Path.Combine(_sandbox.FullName, "test.zip");
    private string Stage => Path.Combine(_sandbox.FullName, "stage");

    [Fact]
    public void RealZipExcludesOnlyKnownStageNamesAndKeepsExistingDataAndLayout()
    {
        var source = Directory.CreateDirectory(Configs);
        const string hex = "0123456789abcdef0123456789abcdef";
        string[] transient =
        [
            "guiNConfig.json_temp",
            "DicodePingConfig.json_temp",
            ".dicode-config-" + hex + ".tmp",
            ".DICODE-CONFIG-" + new string('A', 32) + ".TMP",
        ];
        string[] keep =
        [
            "DicodePingConfig.json", "guiNConfig.json", "guiNDB.db", "آزمایشی.json",
            "guiNConfig.json_temp.notes", "DicodePingConfig.json_temp.keep",
            ".dicode-config-" + hex[..31] + ".tmp", ".dicode-config-" + hex + "A.tmp",
            ".dicode-config-" + "Z" + hex[1..] + ".tmp", ".dicode-config-" + hex + ".zip",
            "prefix.dicode-config-" + hex + ".tmp", "cache.tmp",
        ];
        foreach (var name in transient)
            File.WriteAllText(Path.Combine(source.FullName, name), "private-partial-fixture");
        foreach (var name in keep)
            File.WriteAllText(Path.Combine(source.FullName, name), "fixture: " + name);
        File.WriteAllText(Path.Combine(source.FullName, ".unrelated-dotfile"), "old copy skipped this");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Configs, "nested")).FullName, "profile.json"),
            "old copy was non-recursive");

        using (File.Open(Path.Combine(Configs, transient[2]), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(ConfigurationBackupArchive.Create(Configs, Archive, "guiConfigs", Stamp, NewStage));
        }
        Assert.False(Directory.Exists(Stage));
        using var zip = ZipFile.OpenRead(Archive);
        Assert.Equal(keep.Select(name => ArchiveRoot + name).Order(StringComparer.Ordinal),
            zip.Entries.Select(entry => entry.FullName.Replace('\\', '/')).Order(StringComparer.Ordinal));
        foreach (var name in keep)
        {
            var entry = Assert.Single(zip.Entries, entry => entry.FullName.Replace('\\', '/') == ArchiveRoot + name);
            using var reader = new StreamReader(entry.Open());
            Assert.Equal("fixture: " + name, reader.ReadToEnd());
        }
        // Backup can omit private staging files, but must never delete or change originals.
        Assert.All(transient, name => Assert.Equal("private-partial-fixture", File.ReadAllText(Path.Combine(Configs, name))));
    }

    [Fact]
    public void MissingSourceCleansOwnedStageAndPreservesExistingDestination()
    {
        File.WriteAllText(Archive, "older-data");
        Assert.False(ConfigurationBackupArchive.Create(Configs, Archive, "guiConfigs", Stamp, NewStage));
        Assert.False(Directory.Exists(Stage));
        Assert.Equal("older-data", File.ReadAllText(Archive));
    }

    [Fact]
    public void FailedArchiveCreationCleansStageWithoutDeletingUnrelatedFiles()
    {
        Directory.CreateDirectory(Configs);
        File.WriteAllText(Path.Combine(Configs, "profile.json"), "source");
        Directory.CreateDirectory(Archive);
        File.WriteAllText(Path.Combine(Archive, "existing.txt"), "keep");
        Assert.False(ConfigurationBackupArchive.Create(Configs, Archive, "guiConfigs", Stamp, NewStage));
        Assert.False(Directory.Exists(Stage));
        Assert.Equal("source", File.ReadAllText(Path.Combine(Configs, "profile.json")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Archive, "existing.txt")));
    }

    [Fact]
    public void StageOnlySourceStillProducesLegacyDirectoryLayout()
    {
        Directory.CreateDirectory(Configs);
        File.WriteAllText(Path.Combine(Configs, "guiNConfig.json_temp"), "private-partial-fixture");
        Assert.True(ConfigurationBackupArchive.Create(Configs, Archive, "guiConfigs", Stamp, NewStage));
        Assert.False(Directory.Exists(Stage));
        using var zip = ZipFile.OpenRead(Archive);
        var directory = Assert.Single(zip.Entries);
        Assert.Equal(ArchiveRoot, directory.FullName.Replace('\\', '/'));
        Assert.Equal(0, directory.Length);
    }

    private DirectoryInfo NewStage() => Directory.CreateDirectory(Stage);
    public void Dispose() => _sandbox.Delete(recursive: true);
}
