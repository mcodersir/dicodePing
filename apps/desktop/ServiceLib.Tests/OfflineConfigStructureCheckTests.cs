using ServiceLib.Services;
using Xunit;
using static ServiceLib.Services.OfflineConfigStructureCheck;

namespace ServiceLib.Tests;

public class OfflineConfigStructureCheckTests
{
    [Theory]
    [InlineData("{\"outbounds\":[{\"protocol\":\"freedom\"}]}", Core.Xray, Result.StructureMatched)]
    [InlineData("{\"outbounds\":[{\"type\":\"direct\"}],\"inbounds\":[]}", Core.SingBox, Result.StructureMatched)]
    [InlineData("{\"outbounds\":[{\"type\":\"direct\"}]}", Core.Xray, Result.WrongCore)]
    [InlineData("{\"outbounds\":[{\"protocol\":\"freedom\"}]}", Core.SingBox, Result.WrongCore)]
    [InlineData("{\"outbounds\":[{\"protocol\":\" \"}]}", Core.Xray, Result.InvalidEntry)]
    [InlineData("{\"outbounds\":[false]}", Core.Xray, Result.InvalidEntry)]
    [InlineData("{\"outbounds\":[{\"protocol\":\"freedom\",\"tag\":3}]}", Core.Xray, Result.InvalidEntry)]
    [InlineData("{\"outbounds\":[{\"type\":\"direct\"}],\"inbounds\":[{\"protocol\":\"socks\"}]}", Core.SingBox, Result.WrongCore)]
    [InlineData("{\"outbounds\":[{\"type\":\"direct\"}],\"inbounds\":{}}", Core.SingBox, Result.InboundsArrayRequired)]
    [InlineData("{\"outbounds\":[]}", Core.SingBox, Result.NonemptyOutboundsRequired)]
    [InlineData("[]", Core.Xray, Result.TopLevelObjectRequired)]
    [InlineData("{", Core.Xray, Result.InvalidJson)]
    [InlineData("{\"outbounds\":[],}", Core.Xray, Result.InvalidJson)]
    [InlineData("/* secret */{}", Core.Xray, Result.InvalidJson)]
    public void HandlesStrictStructure(string json, Core core, Result expected) =>
        Assert.Equal(expected, Check(json, core));

    [Fact]
    public void RequiresExplicitCoreAndRejectsDuplicateKeysThroughout()
    {
        Assert.Equal(Result.CoreRequired, Check("{}", null));
        Assert.Equal(Result.CoreRequired, Check("{}", (Core)99));
        Assert.Equal(Result.DuplicateProperty, Check("""{"outbounds":[],"outbounds":[]}""", Core.Xray));
        Assert.Equal(Result.DuplicateProperty, Check("""{"outbounds":[{"protocol":"freedom","nested":[{"id":1,"\u0069d":2}]}]}""", Core.Xray));
        Assert.Equal(Result.DuplicateProperty, Check("""{"outbounds":[{"protocol":"freedom","protoco\u006c":"freedom"}]}""", Core.Xray));
        Assert.Equal(Result.StructureMatched, Check("""{"outbounds":[{"protocol":"freedom","Protocol":"sibling"}]}""", Core.Xray));
    }

    [Fact]
    public void RejectsDuplicateNonblankTagsWithinEachDirectionOnly()
    {
        Assert.Equal(Result.DuplicateTag, Check("""{"outbounds":[{"type":"direct","tag":"a"},{"type":"direct","tag":"a"}]}""", Core.SingBox));
        Assert.Equal(Result.DuplicateTag, Check("""{"outbounds":[{"type":"direct"}],"inbounds":[{"type":"socks","tag":"a"},{"type":"socks","tag":"a"}]}""", Core.SingBox));
        Assert.Equal(Result.StructureMatched, Check("""{"outbounds":[{"type":"direct","tag":"a"},{"type":"direct","tag":"A"},{"type":"direct","tag":" "},{"type":"direct","tag":" "}],"inbounds":[{"type":"socks","tag":"a"}]}""", Core.SingBox));
    }

    [Fact]
    public void RejectsLoneSurrogateEscapesEvenInUnknownProperties()
    {
        Assert.Equal(Result.InvalidJson, Check("""{"outbounds":[{"type":"direct"}],"unknown":"\ud800"}""", Core.SingBox));
        Assert.Equal(Result.InvalidJson, Check("""{"outbounds":[{"type":"direct"}],"unknown":[{"nested":"\udc00"}]}""", Core.SingBox));
        Assert.Equal(Result.StructureMatched, Check("""{"outbounds":[{"type":"direct"}],"unknown":"\ud83d\ude00"}""", Core.SingBox));
    }

    [Fact]
    public void EnforcesByteAndDepthBudgetsAndInvalidUnicode()
    {
        const string prefix = "{\"outbounds\":[{\"type\":\"direct\"}],\"note\":\"";
        const string suffix = "\"}";
        var capacity = MaxUtf8Bytes - prefix.Length - suffix.Length;
        var exact = prefix + new string('a', capacity) + suffix;
        var oversized = prefix + new string('é', capacity / 2 + 1) + suffix;
        Assert.Equal(Result.StructureMatched, Check(exact, Core.SingBox));
        Assert.Equal(Result.TooLarge, Check(exact + " ", Core.SingBox));
        Assert.Equal(Result.TooLarge, Check(oversized, Core.SingBox));
        Assert.Equal(Result.InvalidJson, Check(prefix + "\ud800" + suffix, Core.SingBox));

        string Nested(int count) => "{\"outbounds\":[{\"type\":\"direct\"}],\"note\":"
            + new string('[', count) + "null" + new string(']', count) + "}";
        Assert.Equal(Result.StructureMatched, Check(Nested(MaxDepth - 1), Core.SingBox));
        Assert.Equal(Result.InvalidJson, Check(Nested(MaxDepth), Core.SingBox));
    }
}
