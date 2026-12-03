using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NLog.Config;
using NLog.Targets;
using ServiceLib.Common;

internal static class DicodePackagingPrivacySmoke
{
    internal static void Run()
    {
        VerifyOptionalCoreArchive();
        VerifyPersistentLogPrivacy();
    }

    private static void VerifyOptionalCoreArchive()
    {
        var temp = Directory.CreateTempSubdirectory("dicode-runtime-proof-");
        try
        {
            var archivePath = Path.Combine(temp.FullName, "runtime.zip");
            var directory = Path.Combine(temp.FullName, "contents");
            Directory.CreateDirectory(directory);
            using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("aether/proof.txt").Open()))
                writer.Write("optional-core fixture");
            var assembly = typeof(v2rayN.Desktop.Views.MainWindow).Assembly;
            var extract = assembly.GetType("v2rayN.Desktop.Common.OptionalCoreInstaller")!
                .GetMethod("ExtractAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
            Task.Run(async () => await (Task)extract.Invoke(null, new object[] { archivePath, directory, CancellationToken.None })!)
                .GetAwaiter().GetResult();
            if (File.ReadAllText(Path.Combine(directory, "aether", "proof.txt")) != "optional-core fixture")
                throw new InvalidDataException("A verified optional-core archive did not retain its contents.");
            Console.WriteLine("PASS optional-core archive extraction preserves a supported layout");
        }
        finally { temp.Delete(true); }
    }

    private static void VerifyPersistentLogPrivacy()
    {
        var previous = LogManager.Configuration;
        var target = new MemoryTarget { Layout = "${message}" };
        var settings = new LoggingConfiguration();
        settings.AddRule(LogLevel.Debug, LogLevel.Fatal, target);
        try
        {
            LogManager.Configuration = settings;
            const string privateValue = "fixture-private-context-not-for-persistence";
            Logging.SaveLog(privateValue);
            Logging.SaveLog(privateValue, new TimeoutException(privateValue));
            if (target.Logs.Count != 2 || target.Logs.Any(line => line.Contains(privateValue, StringComparison.Ordinal)) ||
                !target.Logs.Any(line => line.Contains("timed out", StringComparison.Ordinal)))
                throw new InvalidDataException("Persistent logging did not retain safe event categories only.");
            Console.WriteLine("PASS persistent logs omit caller and exception details");
        }
        finally { LogManager.Configuration = previous; }
    }
}
