using System.Diagnostics;

internal static class DesktopLayoutSuite
{
    internal const string LayoutMode = "--desktop-layout";
    internal static readonly int[] ProfileWidths = [320, 360, 480, 800, 1180];
    private static readonly int[] PoolWidths = [340, 580, 850, 1100];
    private const int ChildTimeoutMilliseconds = 180_000;

    private static IEnumerable<string[]> Cases()
    {
        // Run the locale/tray/editor check even if a heavier layout later fails.
        yield return ["--desktop-513"];
        yield return ["--desktop-smart-preview"];
        yield return [DicodeProbePersistenceSmoke.ParentMode];
        yield return ["--persistent-log-privacy"];
        yield return ["--desktop-busy-cues"];
        yield return ["--desktop-onboarding-514"];
        yield return [LayoutMode, "controls"];
        foreach (var width in ProfileWidths)
            yield return [LayoutMode, $"profiles-{width}"];
        foreach (var group in new[] { "shell", "home", "options", "caption", "fox", "settings-proxy", "chooser" })
            yield return [LayoutMode, group];
        foreach (var width in PoolWidths)
        foreach (var rtl in new[] { false, true })
        foreach (var dark in new[] { false, true })
            yield return [LayoutMode, $"pool-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}"];
        yield return [LayoutMode, "fox-reopen"];
        yield return ["--fox-vault"];
        foreach (var group in new[] { "updater", "ranking", "modules-main", "packaging" })
            yield return [LayoutMode, group];
    }

    internal static bool TryParsePool(string group, out int width, out bool rtl, out bool dark)
    {
        var parts = group.Split('-');
        width = 0;
        rtl = dark = false;
        if (parts is not ["pool", var widthText, "rtl" or "ltr", "dark" or "light"]
            || !int.TryParse(widthText, out width) || !PoolWidths.Contains(width))
            return false;
        rtl = parts[2] == "rtl";
        dark = parts[3] == "dark";
        return true;
    }

    internal static void Run()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("No desktop QA executable path.");
        var failed = new List<string>();
        foreach (var args in Cases())
        {
            var name = string.Join(' ', args);
            Console.WriteLine($"START isolated desktop smoke: {name}");
            var clock = Stopwatch.StartNew();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DicodeUi.Smoke.dll"));
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            using var child = Process.Start(start) ?? throw new InvalidOperationException($"Could not start desktop smoke: {name}");
            if (!child.WaitForExit(ChildTimeoutMilliseconds))
            {
                if (!child.HasExited)
                {
                    try { child.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (child.HasExited) { }
                    if (!child.WaitForExit(5_000))
                        throw new TimeoutException($"Desktop smoke could not be stopped: {name}");
                }
                failed.Add($"{name} (timeout)");
            }
            else if (child.ExitCode != 0)
                failed.Add($"{name} (exit {child.ExitCode})");
            else
                Console.WriteLine($"PASS isolated desktop smoke: {name} in {clock.Elapsed.TotalSeconds:F1}s");
        }
        if (failed.Count != 0)
            throw new InvalidOperationException("Desktop smoke failures: " + string.Join("; ", failed));
    }
}
