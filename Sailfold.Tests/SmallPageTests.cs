using Microsoft.AspNetCore.Http;
using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>The private-response helper applies both cache and referrer protections.</summary>
public sealed class SmallPageTests
{
    [Fact]
    public void No_store_and_no_referrer_are_set_together()
    {
        var context = new DefaultHttpContext();

        SmallPage.NoStoreAndNoReferrer(context);

        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"].ToString());
    }
}
