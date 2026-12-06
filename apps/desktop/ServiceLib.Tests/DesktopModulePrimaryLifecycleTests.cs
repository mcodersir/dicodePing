using System.Text.Json.Nodes;
using ServiceLib.Manager;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModulePrimaryLifecycleTests
{
    [Fact]
    public void ReadsOnlyTheActualOwnerAndSessionSignalsWithoutCreatingHealthHistory()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        var evidence = new DesktopCoreExitEvidence<object>();
        var first = new object();
        var replacement = new object();
        DesktopPrimaryLifecycle? Read() => manager.InspectPrimaryLifecycle(evidence.ReadLocalLifecycle);

        Assert.True(manager.CanInspectPrimaryLifecycle);
        Assert.Equal(DesktopModuleCompatibility.UnknownContext,
            manager.Resolve(DesktopConnectionModule.CoreHealthMonitor, new(null, null, false, false, Platform: "android")));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.CoreHealthMonitor, true));
        Assert.Equal(DesktopPrimaryLifecycle.NoActiveObservation, Read());
        evidence.BeginPrimary(first);
        Assert.Equal(DesktopPrimaryLifecycle.Starting, Read());
        Assert.False(evidence.MarkReady(first, 8, chainRunning: false));
        Assert.Equal(DesktopPrimaryLifecycle.Starting, Read());
        Assert.Equal(DesktopCoreExitKind.StartingPrimary, evidence.ObservePrimaryExit(first, 0).Kind);
        Assert.Equal(DesktopPrimaryLifecycle.ObservedExitBeforeReady, Read());
        evidence.RetirePrimary();
        Assert.Equal(DesktopPrimaryLifecycle.ObservedExitBeforeReady, Read());

        evidence.BeginPrimary(replacement);
        Assert.Equal(DesktopPrimaryLifecycle.Starting, Read());
        Assert.Equal(DesktopCoreExitKind.StalePrimary, evidence.ObservePrimaryExit(first, 8).Kind);
        Assert.True(evidence.MarkReady(replacement, 9, chainRunning: true));
        Assert.Equal(DesktopCoreExitKind.StalePrimary, evidence.ObservePrimaryExit(replacement, 8).Kind);
        Assert.Equal(DesktopPrimaryLifecycle.ReadyPointReached, Read());
        Assert.Equal(DesktopCoreExitKind.ReadyPrimary, evidence.ObservePrimaryExit(replacement, 9).Kind);
        Assert.Equal(DesktopCoreExitKind.DuplicatePrimary, evidence.ObservePrimaryExit(replacement, 9).Kind);
        Assert.Equal(DesktopPrimaryLifecycle.ObservedExitAfterReady, Read());

        evidence.BeginPrimary(new object());
        evidence.RetirePrimary();
        Assert.Equal(DesktopPrimaryLifecycle.NoActiveObservation, Read());
        Assert.Equal(DesktopCoreExitKind.StalePrimary, evidence.ObservePrimaryExit(replacement, 9).Kind);
        Assert.Equal(DesktopPrimaryLifecycle.NoActiveObservation, Read());
        Assert.Empty(manager.ReadHealth());
        Assert.Empty(manager.ReadRecentRouteChecks());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IncompleteCapabilityDoesNotReadRuntime(bool invalidateActivation)
    {
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var monitor = catalog["modules"]!.AsArray().Single(module =>
            module?["id"]?.GetValue<string>() == "core_health_monitor")!;
        if (invalidateActivation) monitor["activation"] = "automatic";
        else monitor["support"]![0]!["capabilities"] = new JsonArray(JsonValue.Create("explicit_module_action"));
        var manager = new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System);
        Assert.False(manager.CanInspectPrimaryLifecycle);
        Assert.Null(manager.InspectPrimaryLifecycle(() => throw new Exception("Unqualified runtime read")));
    }
}
