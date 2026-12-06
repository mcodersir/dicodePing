using System.Text.Json.Nodes;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModuleReportTests
{
    [Fact]
    public async Task OneExplicitExportAtATimeWithCancellationAndPrivateBoundedReceipts()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanExportPrivateReport);
        Assert.Empty(manager.ReadHealth());
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.DiagnosticReport, true));
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = manager.ExportPrivateReportAsync(() => release.Task);
        Assert.False(active.IsCompleted);
        Assert.Equal(DesktopReportExportOutcome.Unavailable,
            await manager.ExportPrivateReportAsync(() => throw new Exception("duplicate picker")));
        release.SetResult(false);
        Assert.Equal(DesktopReportExportOutcome.Cancelled, await active);
        Assert.Equal(DesktopReportExportOutcome.Cancelled,
            await manager.ExportPrivateReportAsync(() => throw new OperationCanceledException()));
        Assert.Empty(manager.ReadHealth());
        Assert.Equal(DesktopReportExportOutcome.Failed,
            await manager.ExportPrivateReportAsync(() => throw new IOException("synthetic private destination")));
        var failed = Assert.Single(manager.ReadHealth());
        Assert.Equal(DesktopModuleHealth.Failed, failed.Status);
        Assert.DoesNotContain("private destination", failed.ToString(), StringComparison.Ordinal);
        var cap = JsonNode.Parse(ModuleCatalogData514.Json)!["policy"]!["decision_history_max"]!.GetValue<int>();
        for (int i = 0; i < cap + 2; i++)
            Assert.Equal(DesktopReportExportOutcome.Saved, await manager.ExportPrivateReportAsync(() => Task.FromResult(true)));
        Assert.Empty(manager.ReadRecentRouteChecks());
        var health = manager.ReadHealth();
        Assert.Equal(cap, health.Count);
        Assert.All(health, item =>
        {
            Assert.Equal(DesktopConnectionModule.DiagnosticReport, item.Module);
            Assert.Equal(DesktopModuleHealth.Completed, item.Status);
            Assert.Null(item.ObservedRttMs);
            Assert.DoesNotContain("private destination", item.ToString(), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsupportedCatalogNeverOpensThePicker(bool invalidateActivation)
    {
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var module = catalog["modules"]!.AsArray().Single(m => m?["id"]?.GetValue<string>() == "diagnostic_report")!;
        if (invalidateActivation) module["activation"] = "automatic";
        else module["support"]![0]!["capabilities"] = new JsonArray(JsonValue.Create("explicit_report_export"));
        var manager = new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System);
        Assert.False(manager.CanExportPrivateReport);
        Assert.Equal(DesktopReportExportOutcome.Unavailable,
            await manager.ExportPrivateReportAsync(() => throw new Exception("unqualified picker")));
        Assert.Empty(manager.ReadHealth());
    }
}
