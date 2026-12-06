using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class FoxPrivateEventDrainTests
{
    private static Task DrainAsync(TextReader input, Func<JsonObject, Task> handle, bool legacy) =>
        (Task)typeof(ProcessService).GetMethod("DrainFoxSessionEventsAsync", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [input, handle, legacy])!;

    [Fact]
    public async Task LegacyDrainContinuesAfterMalformedEventAndFailedVaultUpdate()
    {
        using var input = new StringReader("""
            {
            {"event":"state","state":false}
            {"event":"state","state":{}}
            {"event":"quota","account":{}}
            """);
        var attempted = new List<string>();
        await DrainAsync(input, message =>
        {
            var kind = message["event"]!.GetValue<string>();
            attempted.Add(kind);
            return kind == "state" ? Task.FromException(new FoxException("vault_unreadable", "private")) : Task.CompletedTask;
        }, legacy: true);
        Assert.Equal(new[] { "state", "quota" }, attempted);
    }

    [Fact]
    public async Task WarpDrainStillRejectsMalformedJsonAndDoesNotSuppressUnrelatedHandlerFailure()
    {
        using var malformed = new StringReader("{");
        await Assert.ThrowsAnyAsync<JsonException>(() => DrainAsync(malformed, _ => Task.CompletedTask, legacy: false));

        using var unrelated = new StringReader("""{"event":"unexpected"}""");
        await Assert.ThrowsAsync<IOException>(() => DrainAsync(unrelated, _ => Task.FromException(new IOException("test")), legacy: false));
    }

    [Fact]
    public async Task ReadErrorsAndHandlerCancellationStayTerminal()
    {
        using var broken = new BrokenReader();
        await Assert.ThrowsAsync<IOException>(() => DrainAsync(broken, _ => Task.CompletedTask, legacy: true));

        using var cancelled = new StringReader("""{"event":"quota","account":{}}""");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DrainAsync(cancelled,
            _ => Task.FromCanceled(new CancellationToken(canceled: true)), legacy: true));
    }

    private sealed class BrokenReader : TextReader
    {
        public override Task<string?> ReadLineAsync() => Task.FromException<string?>(new IOException("test"));
    }
}
