using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>The greeting name is the caller's own, and never an address or an ID. No database.</summary>
public sealed class SignedInPersonNameTests
{
    /// <summary>Only the first word of a name is used, and anything that looks like an address or ID is withheld.</summary>
    [Theory]
    [InlineData("Rowan", "Rowan")]
    [InlineData("  Rowan Example  ", "Rowan")]
    [InlineData("Mary-Jane Example", "Mary-Jane")]
    [InlineData("Zoë", "Zoë")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("rowan@example.test", null)]
    [InlineData("Rowan <rowan@example.test>", null)]
    [InlineData("https://test.example/|test|abc", null)]
    [InlineData("P-1a2b3c4d", null)]
    [InlineData("00000000-0000-0000-0000-000000000000", null)]
    public void First_name_is_safe_to_show(string? displayName, string? expected) =>
        Assert.Equal(expected, SignedInPersonTools.FirstName(displayName));

    /// <summary>Read and write accounts may both ask; an account that is not allowed in may not.</summary>
    [Fact]
    public void Every_member_may_call_it()
    {
        Assert.True(GatewayPolicy.Allows("read", "get_my_first_name"));
        Assert.True(GatewayPolicy.Allows("write", "get_my_first_name"));
        Assert.False(GatewayPolicy.Allows(null, "get_my_first_name"));
    }
}

/// <summary>Each login gets the name of its own linked person.</summary>
public sealed class SignedInPersonTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private async Task<string?> NameFor(string login)
    {
        using var scope = DbFixture.As(login);
        var json = await new SignedInPersonTools(
            fx.Get<IDbContextFactory<CoreDbContext>>()
        ).GetMyFirstName();
        return JsonDocument.Parse(json).RootElement.GetProperty("firstName").GetString();
    }

    private async Task<string> Named(string name)
    {
        var person = fx.NewPerson();
        await using var db = fx.Core();
        await db
            .DataSubjects.Where(s => s.Id == person.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DisplayName, name));
        return person.Login;
    }

    /// <summary>Two members each see only their own name, and an unlinked login sees none.</summary>
    [DbFact]
    public async Task Each_caller_sees_only_their_own_name()
    {
        var first = await Named("Rowan Example");
        var second = await Named("Sage Example");

        Assert.Equal("Rowan", await NameFor(first));
        Assert.Equal("Sage", await NameFor(second));
        Assert.Null(await NameFor("https://test.example/|unlinked"));
    }
}
