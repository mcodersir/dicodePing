using System.Text.Json.Nodes;
using ServiceLib.Services;
using Xunit;
using static ServiceLib.Services.OfflineConfigStructureCheck;

namespace ServiceLib.Tests;

public sealed class DesktopModuleConfigValidatorTests
{
    private const string Input = """{"outbounds":[{"protocol":"freedom","tag":"synthetic-private-marker"}]}""";

    [Fact]
    public async Task ExplicitOfflineActionIsNotAPreferenceAndKeepsOnlyBoundedHealth()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("config_validator", manager.Describe(DesktopConnectionModule.ConfigValidator)!.Id);
        Assert.True(manager.CanCheckConfigStructure);
        Assert.Empty(manager.ReadHealth());
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.ConfigValidator, true));
        Assert.True(manager.ValidatePreferences(default, default));
        Assert.Equal(Result.CoreRequired, await manager.CheckConfigStructureAsync(Input, null, token));
        Assert.Empty(manager.ReadHealth());
        Assert.Equal(Result.StructureMatched, await manager.CheckConfigStructureAsync(Input, Core.Xray, token));
        Assert.Equal(Result.WrongCore, await manager.CheckConfigStructureAsync(Input, Core.SingBox, token));
        Assert.Empty(manager.ReadRecentRouteChecks());
        var health = manager.ReadHealth();
        Assert.Equal(2, health.Count);
        Assert.All(health, item =>
        {
            Assert.Equal(DesktopModuleHealth.Completed, item.Status);
            Assert.Equal(DesktopConnectionModule.ConfigValidator, item.Module);
            Assert.Null(item.ObservedRttMs);
            Assert.DoesNotContain("synthetic-private-marker", item.ToString(), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("activation")]
    [InlineData("capabilities")]
    [InlineData("permissions")]
    public async Task UnqualifiedCatalogDoesNotStartOfflineWork(string field)
    {
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var validator = catalog["modules"]!.AsArray().Single(module =>
            module?["id"]?.GetValue<string>() == "config_validator")!;
        switch (field)
        {
            case "activation": validator["activation"] = "automatic"; break;
            case "capabilities": validator["support"]![0]!["capabilities"] = new JsonArray(); break;
            case "permissions": validator["permissions"] = new JsonArray(JsonValue.Create("some-new-permission")); break;
        }
        var manager = new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System);
        Assert.False(manager.CanCheckConfigStructure);
        var calls = 0;
        Assert.Null(await manager.RunConfigStructureCheckAsync(Input, Core.Xray, TestContext.Current.CancellationToken,
            (_, _) => { calls++; return Result.StructureMatched; }));
        Assert.Equal(0, calls);
        Assert.Empty(manager.ReadHealth());
    }

    [Fact]
    public async Task RevokedRequestReturnsNoResultAndKeepsItsSlotUntilTheParserExits()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        var testToken = TestContext.Current.CancellationToken;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = manager.RunConfigStructureCheckAsync(Input, Core.Xray, cancel.Token, (_, _) =>
        {
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5), testToken)) throw new TimeoutException();
            return Result.StructureMatched;
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);
            cancel.Cancel();
            Assert.Null(await manager.CheckConfigStructureAsync(Input, Core.Xray, testToken));
            Assert.Empty(manager.ReadHealth());
        }
        finally { release.Set(); }
        Assert.Null(await active.WaitAsync(TimeSpan.FromSeconds(5), testToken));
        Assert.Empty(manager.ReadHealth());
        Assert.Equal(Result.StructureMatched, await manager.CheckConfigStructureAsync(Input, Core.Xray, testToken));
    }
}
