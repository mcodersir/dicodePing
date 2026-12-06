using System.Globalization;
using System.Text.Json;
using ServiceLib.Models.Configs;
using Xunit;

namespace ServiceLib.Tests.Models;

public class DesktopActiveSelectionTests
{
    [Fact]
    public void SameValueLeavesRevisionAndRealAbaInvalidatesOldA()
    {
        var config = new Config { IndexId = "A" };
        var firstA = config.ReadActiveSelection();
        config.IndexId = new string('A', 1);
        Assert.True(firstA.IsCurrent(config));
        Assert.Equal(firstA.Revision, config.ReadActiveSelection().Revision);

        config.IndexId = "B";
        var firstB = config.ReadActiveSelection();
        config.IndexId = "A";
        var secondA = config.ReadActiveSelection();

        Assert.Equal("A", secondA.IndexId);
        Assert.Equal(firstA.Revision + 1, firstB.Revision);
        Assert.Equal(firstA.Revision + 2, secondA.Revision);
        Assert.False(firstA.IsCurrent(config));
        Assert.False(firstB.IsCurrent(config));
        Assert.True(secondA.IsCurrent(config));
    }

    [Fact]
    public void MissingEmptyAndCaseDistinctIdsRetainExistingOrdinalSemantics()
    {
        var config = new Config();
        var original = config.ReadActiveSelection();
        Assert.Null(original.IndexId);
        config.IndexId = null!;
        Assert.True(original.IsCurrent(config));
        config.IndexId = "";
        Assert.Equal("", config.IndexId);
        Assert.False(original.IsCurrent(config));
        config.IndexId = "A";
        var upper = config.ReadActiveSelection();
        config.IndexId = "a";
        Assert.Equal("a", config.IndexId);
        Assert.False(upper.IsCurrent(config));
    }

    [Fact]
    public void LegacyJsonKeepsPublicIdAndReplacementCannotReuseSnapshot()
    {
        var config = JsonSerializer.Deserialize<Config>("""{"IndexId":"A","SubIndexId":"sub"}""")!;
        var captured = config.ReadActiveSelection();
        var json = JsonSerializer.Serialize(config);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("A", document.RootElement.GetProperty("IndexId").GetString());
        Assert.Equal("sub", document.RootElement.GetProperty("SubIndexId").GetString());
        Assert.DoesNotContain(document.RootElement.EnumerateObject(), p => p.Name.Contains("Selection", StringComparison.Ordinal) || p.Name.Contains("Revision", StringComparison.Ordinal));

        var restored = JsonSerializer.Deserialize<Config>(json)!;
        Assert.Equal(captured.IndexId, restored.ReadActiveSelection().IndexId);
        Assert.Equal(captured.Revision, restored.ReadActiveSelection().Revision);
        Assert.False(captured.IsCurrent(restored));
        Assert.False(captured.IsCurrent(null));
        Assert.False(default(DesktopActiveSelection).IsCurrent(null));
        Assert.True(captured.IsCurrent(config));
        Assert.Null(JsonSerializer.Deserialize<Config>("{}")!.IndexId);
        Assert.Null(JsonSerializer.Deserialize<Config>("""{"IndexId":null}""")!.IndexId);
    }

    [Fact]
    public void ModuleSaveDraftDoesNotShareMutableSelectionOrOwnership()
    {
        var config = new Config { IndexId = "A", GuiItem = new GUIItem() };
        var original = config.ReadActiveSelection();
        var draft = config.DraftWithModulePreferences(config.GuiItem.ReadModulePreferences());

        Assert.Equal(original.IndexId, draft.IndexId);
        Assert.Equal(original.Revision, draft.ReadActiveSelection().Revision);
        Assert.False(original.IsCurrent(draft));
        var draftSnapshot = draft.ReadActiveSelection();
        draft.IndexId = "draft";
        Assert.True(original.IsCurrent(config));
        Assert.False(draftSnapshot.IsCurrent(draft));
        config.IndexId = "B";
        Assert.Equal("draft", draft.IndexId);
    }

    [Fact]
    public async Task ConcurrentReadersSeeAtomicIdAndRevision()
    {
        const int publications = 30_000;
        var config = new Config { IndexId = "0" };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = TestContext.Current.CancellationToken;
        var writer = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 1; i <= publications; i++)
            {
                config.IndexId = i.ToString(CultureInfo.InvariantCulture);
                if (i % 16 == 0) await Task.Yield();
            }
        }, cancellation);
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            long previous = 0;
            for (var i = 0; i < publications; i++)
            {
                var sample = config.ReadActiveSelection();
                Assert.Equal(sample.Revision - 1, long.Parse(sample.IndexId, CultureInfo.InvariantCulture));
                Assert.True(sample.Revision >= previous);
                previous = sample.Revision;
                if (i % 16 == 0) await Task.Yield();
            }
        }, cancellation)).ToArray();
        start.SetResult();
        await Task.WhenAll(readers.Append(writer));
        Assert.Equal(publications + 1L, config.ReadActiveSelection().Revision);
    }

    [Fact]
    public void ConcurrentWritersDoNotLoseUniqueTransitions()
    {
        const int publications = 4_000;
        var config = new Config();
        Parallel.For(0, publications, i => config.IndexId = i.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(publications, config.ReadActiveSelection().Revision);
    }
}
