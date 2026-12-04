namespace ServiceLib.Common;

internal static class ConfigurationBackupArchive
{
    private const string StagePrefix = ".dicode-config-";
    private const string StageSuffix = ".tmp";

    internal static bool Create(string configurationDirectory, string archivePath, string configurationEntryName, DateTime timestamp) =>
        Create(configurationDirectory, archivePath, configurationEntryName, timestamp,
            static () => Directory.CreateTempSubdirectory("dicode-backup-copy-"));

    // A stage factory is supplied by the fixture to verify cleanup without using app data.
    internal static bool Create(string configurationDirectory, string archivePath, string configurationEntryName,
        DateTime timestamp, Func<DirectoryInfo> newStage)
    {
        DirectoryInfo? stage = null;
        try
        {
            stage = newStage();
            // Preserve the visible archive root from older backups. The owner directory itself
            // never enters the ZIP and is private and unique for every invocation.
            var zipRoot = Path.Combine(stage.FullName, $"v2rayN_{timestamp:yyyyMMdd-HHmmss-fff}");
            var copied = Directory.CreateDirectory(Path.Combine(zipRoot, configurationEntryName));

            // Keep copying the same top-level regular file set as the previous backup path,
            // except private/config-commit staging names. Filter before opening each file.
            foreach (var file in new DirectoryInfo(configurationDirectory).EnumerateFiles())
            {
                if (file.Extension == file.Name || IsConfigurationStageFileName(file.Name))
                    continue;
                file.CopyTo(Path.Combine(copied.FullName, file.Name), overwrite: true);
            }
            return FileUtils.CreateFromDirectory(zipRoot, archivePath);
        }
        catch (IOException)
        {
            Logging.SaveLog("Could not prepare configuration backup.");
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            Logging.SaveLog("Could not prepare configuration backup.");
            return false;
        }
        finally
        {
            if (stage is not null)
            {
                try { stage.Delete(recursive: true); }
                catch (DirectoryNotFoundException) { }
                catch (IOException) { Logging.SaveLog("Could not clean up the temporary configuration backup."); }
                catch (UnauthorizedAccessException) { Logging.SaveLog("Could not clean up the temporary configuration backup."); }
            }
        }
    }

    private static bool IsConfigurationStageFileName(string name)
    {
        if (name.Equals("guiNConfig.json_temp", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(Global.ConfigFileName + "_temp", StringComparison.OrdinalIgnoreCase))
            return true;

        if (name.Length != StagePrefix.Length + 32 + StageSuffix.Length ||
            !name.StartsWith(StagePrefix, StringComparison.OrdinalIgnoreCase) ||
            !name.EndsWith(StageSuffix, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var digit in name.AsSpan(StagePrefix.Length, 32))
        {
            if (!Uri.IsHexDigit(digit))
                return false;
        }

        return true;
    }
}
