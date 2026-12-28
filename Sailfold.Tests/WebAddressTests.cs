using Sailfold.Core.Tools;
using Sailfold.Data;

namespace Sailfold.Tests;

/// <summary>Which addresses may be stored and later opened as a link.</summary>
public sealed class WebAddressTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData(" https://apps.example.test/recipes ", "https://apps.example.test/recipes")]
    [InlineData("HTTP://Apps.Example.test", "http://apps.example.test/")]
    public void A_plain_web_address_is_normalized_and_a_blank_one_is_none(string? given, string? expected) =>
        Assert.Equal(expected, WebAddress.Normalize(given, "service address", 200));

    [Theory]
    [InlineData("https://apps.example.test/a b", "space or line break")]
    [InlineData("https://apps.example.test/a\nb", "space or line break")]
    [InlineData("javascript:alert(1)", "not a full http or https address")]
    [InlineData("file:///synthetic", "not a full http or https address")]
    [InlineData("apps.example.test", "not a full http or https address")]
    [InlineData("https://", "not a full http or https address")]
    [InlineData("https://user:synthetic-secret@apps.example.test/", "user name or password")]
    [InlineData("https://apps.example.test/a-path-longer-than-allowed", "longer than 30 characters")]
    public void Anything_else_is_refused_with_the_cause_and_never_repeated(string given, string cause)
    {
        var refused = Assert.Throws<ToolException>(() => WebAddress.Normalize(given, "service address", 30));

        Assert.Contains("service address", refused.Message);
        Assert.Contains(cause, refused.Message);
        Assert.DoesNotContain("synthetic-secret", refused.Message);
    }
}
