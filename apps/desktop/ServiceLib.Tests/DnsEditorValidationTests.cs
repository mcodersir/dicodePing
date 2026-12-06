using ReactiveUI.Primitives;
using ServiceLib.ViewModels;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DnsEditorValidationTests
{
    [Theory]
    [InlineData(0, "{}")]
    [InlineData(0, "[{\"servers\":[]}]")]
    [InlineData(1, "{\"servers\":null}")]
    [InlineData(1, "{\"servers\":[null]}")]
    [InlineData(2, "{}")]
    [InlineData(2, "{\"servers\":null}")]
    [InlineData(2, "{\"servers\":[]}")]
    [InlineData(2, "{\"servers\":[null]}")]
    [InlineData(3, "{\"servers\":[{\"type\":null}]}")]
    [InlineData(3, "{\"servers\":[{\"type\":\" \"}]}")]
    [InlineData(3, "{\"servers\":[84]}")]
    public async Task RejectedDnsEditLeavesEveryLiveFieldUnchanged(int field, string invalidDns)
    {
        var original = new SimpleDNSItem
        {
            DirectDNS = "192.0.2.1",
            RemoteDNS = "192.0.2.2",
            FakeIP = false,
            GlobalFakeIp = true
        };
        var config = new Config { SimpleDNSItem = original };
        var before = JsonUtils.Serialize(original);
        var editor = new DNSSettingViewModel(config)
        {
            DirectDNS = "192.0.2.3",
            RemoteDNS = "192.0.2.4",
            FakeIP = true,
            UseSystemHosts = true
        };
        var closed = false;
        editor.RequestClose += (_, _) => closed = true;
        switch (field)
        {
            case 0: editor.NormalDNSCompatible = invalidDns; break;
            case 1: editor.TunDNSCompatible = invalidDns; break;
            case 2: editor.NormalDNS2Compatible = invalidDns; break;
            case 3: editor.TunDNS2Compatible = invalidDns; break;
        }

        await editor.SaveCmd.Execute().ToTask(TestContext.Current.CancellationToken);

        Assert.Same(original, config.SimpleDNSItem);
        Assert.Equal(before, JsonUtils.Serialize(config.SimpleDNSItem));
        Assert.False(closed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    [InlineData("192.0.2.1,https://example.invalid/dns-query")]
    [InlineData("{\"servers\":[\"192.0.2.1\",{\"address\":\"192.0.2.2\"}]}")]
    public void XrayKeepsDefaultsPlainListAndObjectForms(string dns) =>
        Assert.True(DNSSettingViewModel.IsValidXrayDns(dns));

    [Fact]
    public void SingboxKeepsDefaultAndTypedServerForms()
    {
        Assert.True(DNSSettingViewModel.TryReadSingboxDns("", out var empty));
        Assert.Null(empty);
        Assert.True(DNSSettingViewModel.TryReadSingboxDns(" \t", out var whitespace));
        Assert.Null(whitespace);
        Assert.True(DNSSettingViewModel.TryReadSingboxDns(
            """{"servers":[{"type":"local","tag":"test"}]}""", out var valid));
        Assert.Equal("local", Assert.Single(valid!.servers).type);
    }

    [Fact]
    public void BuiltInCustomDnsExamplesRemainAccepted()
    {
        Assert.True(DNSSettingViewModel.IsValidXrayDns(EmbedUtils.GetEmbedText(Global.DNSV2rayNormalFileName)));
        Assert.True(DNSSettingViewModel.TryReadSingboxDns(EmbedUtils.GetEmbedText(Global.DNSSingboxNormalFileName), out _));
        Assert.True(DNSSettingViewModel.TryReadSingboxDns(EmbedUtils.GetEmbedText(Global.TunSingboxDNSFileName), out _));
    }
}
