using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModuleLocationLabTests
{
    [Fact]
    public async Task OpeningAndClosingWithoutTestingDoesNotRecordSuccess()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanOpenLocalLab);
        Assert.True(await manager.OpenLocalLabAsync(_ => Task.CompletedTask));
        Assert.Empty(manager.ReadHealth());
        Assert.False(new DesktopModuleManager("{}", TimeProvider.System).CanOpenLocalLab);
    }

    [Fact]
    public async Task TestSubmissionsAreScopedToOneOpenDialogAndHistoryExcludesInput()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        DesktopModuleManager.LocalLabSubmit? stale = null;
        Assert.True(await manager.OpenLocalLabAsync(async submit =>
        {
            stale = submit;
            Assert.False(await manager.OpenLocalLabAsync(_ => throw new Exception("Busy")));
            Assert.True(submit(() =>
            {
                Assert.False(submit(() => throw new Exception("Re-entrant")));
                return true;
            }));
            Assert.False(submit(() => false));
            Assert.False(submit(() => throw new InvalidOperationException("synthetic private coordinate")));
        }));
        Assert.False(stale!(() => throw new Exception("Closed")));
        Assert.True(await manager.OpenLocalLabAsync(submit =>
        {
            Assert.False(stale(() => throw new Exception("Former dialog")));
            Assert.True(submit(() => true));
            return Task.CompletedTask;
        }));
        Assert.Collection(manager.ReadHealth(),
            item => Check(item, DesktopModuleHealth.Completed),
            item => Check(item, DesktopModuleHealth.NoResult),
            item => Check(item, DesktopModuleHealth.Failed),
            item => Check(item, DesktopModuleHealth.Completed));
        Assert.Empty(manager.ReadRecentRouteChecks());
    }

    private static void Check(DesktopModuleHealthEntry item, DesktopModuleHealth expected)
    {
        Assert.Equal(DesktopConnectionModule.LocationLab, item.Module);
        Assert.Equal(expected, item.Status);
        Assert.Null(item.ObservedRttMs);
        Assert.DoesNotContain("private coordinate", item.ToString(), StringComparison.Ordinal);
    }
}
