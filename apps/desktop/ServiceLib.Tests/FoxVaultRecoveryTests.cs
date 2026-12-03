using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxVaultRecoveryTests
{
    [Fact]
    public async Task UnreadableVaultIsPreservedUntilExplicitArchiveAndSignInCanStartAgain()
    {
        await WithTemporaryData(async () =>
        {
            Directory.CreateDirectory(FoxAccounts.Folder);
            var active = Path.Combine(FoxAccounts.Folder, "accounts.enc");
            byte[] original = [0x7f, 0x11, 0x22];
            File.WriteAllBytes(active, original);

            var error = await Assert.ThrowsAsync<FoxException>(() => FoxAccounts.ListAsync());
            Assert.Equal("vault_unreadable", error.Code);
            await Assert.ThrowsAsync<FoxException>(() => FoxAccounts.SaveAsync(new FoxAccount(), create: true));
            Assert.Equal(original, File.ReadAllBytes(active));
            Assert.Empty(Directory.GetFiles(FoxAccounts.Folder, "accounts.unreadable-*.enc"));

            var backup = await FoxAccounts.ArchiveUnreadableVaultAsync();
            Assert.NotNull(backup);
            Assert.Equal(original, File.ReadAllBytes(backup));
            Assert.False(File.Exists(active));
            Assert.Empty(await FoxAccounts.ListAsync());

            var account = new FoxAccount();
            await FoxAccounts.SaveAsync(account, create: true);
            Assert.Equal(account.Id, Assert.Single(await FoxAccounts.ListAsync()).Id);
            Assert.Equal(original, File.ReadAllBytes(backup));
        });
    }

    [Fact]
    public async Task HealthyVaultCannotBeArchivedByRecovery()
    {
        await WithTemporaryData(async () =>
        {
            var account = new FoxAccount();
            await FoxAccounts.SaveAsync(account, create: true);
            var active = Path.Combine(FoxAccounts.Folder, "accounts.enc");
            var original = File.ReadAllBytes(active);

            Assert.Null(await FoxAccounts.ArchiveUnreadableVaultAsync());
            Assert.Equal(original, File.ReadAllBytes(active));
            Assert.Equal(account.Id, Assert.Single(await FoxAccounts.ListAsync()).Id);
        });
    }

    private static async Task WithTemporaryData(Func<Task> action)
    {
        var before = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        var folder = Path.Combine(Path.GetTempPath(), "dicode-fox-vault-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("DICODE_DATA_DIR", folder);
        try { await action(); }
        finally
        {
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", before);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
