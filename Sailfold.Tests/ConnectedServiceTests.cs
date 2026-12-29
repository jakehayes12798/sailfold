using System.Text.Json;
using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Who may call the connected service tools, and that only a web address is kept. No database.</summary>
public sealed class ConnectedServicePolicyTests
{
    /// <summary>Read accounts may list; only write accounts may change the launcher, and each change is cataloged.</summary>
    [Theory]
    [InlineData("list_connected_services", true)]
    [InlineData("add_connected_service", false)]
    [InlineData("update_connected_service", false)]
    [InlineData("reorder_connected_services", false)]
    public void Read_accounts_only_list(string tool, bool readAllowed)
    {
        Assert.Equal(readAllowed, GatewayPolicy.Allows("read", tool));
        Assert.True(GatewayPolicy.Allows("write", tool));
        Assert.False(GatewayPolicy.Allows(null, tool));
        Assert.Equal(readAllowed, GatewayMutationPolicy.Classify(tool) is null);
    }
}

/// <summary>The household's launcher entries against a real database.</summary>
public sealed class ConnectedServiceTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Address = "https://apps.example.test/recipes";

    private ConnectedServiceStore Store => new(fx.Get<IDbContextFactory<CoreDbContext>>());

    private async Task<(Guid Id, string Login, string Name)> EmptyListAsync()
    {
        await using var core = fx.Core();
        await core.ConnectedServices.ExecuteDeleteAsync();
        return fx.NewPerson("Svc");
    }

    /// <summary>Only http and https addresses with no sign-in in them are kept, and each refusal says why.</summary>
    [DbTheory]
    [InlineData("javascript:alert(1)", "not a full http or https address")]
    [InlineData("ftp://files.example.test/", "not a full http or https address")]
    [InlineData("file:///etc/hosts", "not a full http or https address")]
    [InlineData("/recipes", "not a full http or https address")]
    [InlineData("apps.example.test", "not a full http or https address")]
    [InlineData("https://", "not a full http or https address")]
    [InlineData("https://apps.example.test/a b", "space or line break")]
    [InlineData("https://user:synthetic-secret@apps.example.test/", "user name or password")]
    public async Task An_address_that_is_not_a_plain_web_address_is_refused(string url, string cause)
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);

        var refused = await Assert.ThrowsAsync<ToolException>(() => Store.AddAsync("Recipes", url: url));

        Assert.Contains(cause, refused.Message);
        Assert.DoesNotContain("synthetic-secret", refused.Message);
        Assert.Empty(await Store.ListAsync());
    }

    /// <summary>Each other unusable value names what is wrong and what to do.</summary>
    [DbFact]
    public async Task Unusable_names_subtitles_icons_ids_and_long_addresses_are_refused()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        async Task Refused(Func<Task> call, string cause) =>
            Assert.Contains(cause, (await Assert.ThrowsAsync<ToolException>(call)).Message);

        await Refused(() => Store.AddAsync("  "), "at least one letter or digit");
        await Refused(() => Store.AddAsync(new string('a', 61)), "61 characters");
        await Refused(() => Store.AddAsync("Recipes", new string('a', 121)), "121 characters");
        await Refused(() => Store.AddAsync("Recipes", icon: "logo"), "no service icon 'logo'");
        await Refused(() => Store.AddAsync("Recipes", url: Address + new string('a', 500)), "longer than 500");
        await Refused(() => Store.UpdateAsync("Recipes", enabled: false), "is not a connected service id");
        await Refused(() => Store.UpdateAsync(Guid.NewGuid().ToString(), enabled: false), "no connected service with id");
        Assert.Empty(await Store.ListAsync());
    }

    /// <summary>Adding the same service again, in any casing, adds nothing; another address under its name is refused.</summary>
    [DbFact]
    public async Task Repeating_a_write_changes_nothing()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);

        var first = await Store.AddAsync("Recipes", "Recipes and shopping lists", Address, "recipes");
        var again = await Store.AddAsync("  RECIPES ", url: Address);
        var blank = await Store.AddAsync("recipes!");

        Assert.False(first.AlreadyListed);
        Assert.True(again.AlreadyListed);
        Assert.True(blank.AlreadyListed);
        Assert.Equal(first.Service, Assert.Single(await Store.ListAsync()));
        var taken = await Assert.ThrowsAsync<ToolException>(() => Store.AddAsync("Recipes", url: "https://other.example.test/"));
        Assert.Contains("update_connected_service", taken.Message);

        await using var core = fx.Core();
        var logged = await core.AccessLog.CountAsync(l => l.Actor == person.Login);
        await Store.UpdateAsync(first.Service.Id.ToString(), url: Address);
        Assert.Equal(logged, await core.AccessLog.CountAsync(l => l.Actor == person.Login));
    }

    /// <summary>Editing keeps what was not given, clears what was emptied, and disabling keeps the entry.</summary>
    [DbFact]
    public async Task Edit_and_disable_change_only_what_was_given()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        var id = (await Store.AddAsync("Recipes", "Cooking", Address, "recipes")).Service.Id.ToString();
        await Store.AddAsync("Photos");

        var disabled = await Store.UpdateAsync(id, enabled: false);
        Assert.False(disabled.Enabled);
        Assert.Equal(("Recipes", "Cooking", Address, "recipes"), (disabled.Name, disabled.Subtitle, disabled.Url, disabled.Icon));

        var cleared = await Store.UpdateAsync(id, name: "Pantry list", subtitle: "", url: "", enabled: true);
        Assert.Equal(("Pantry list", null, null, true), (cleared.Name, cleared.Subtitle, cleared.Url, cleared.Enabled));
        var clash = await Assert.ThrowsAsync<ToolException>(() => Store.UpdateAsync(id, name: "photos"));
        Assert.Contains("already named", clash.Message);
    }

    /// <summary>New entries go last; reordering takes every id once and refuses anything else without changing the order.</summary>
    [DbFact]
    public async Task Reorder_needs_every_service_exactly_once()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        var a = (await Store.AddAsync("Alpha")).Service.Id.ToString();
        var b = (await Store.AddAsync("Beta")).Service.Id.ToString();
        var c = (await Store.AddAsync("Gamma")).Service.Id.ToString();
        async Task<IEnumerable<string>> Names() => (await Store.ListAsync()).Select(s => s.Name);
        Assert.Equal(["Alpha", "Beta", "Gamma"], await Names());

        await Store.ReorderAsync([c, a, b]);
        await Store.ReorderAsync([c, a, b]);
        Assert.Equal(["Gamma", "Alpha", "Beta"], await Names());

        foreach (var (ids, cause) in new (string[], string)[]
        {
            ([a, b], "2 of the household's 3"),
            ([a, a, b], "twice"),
            ([a, b, Guid.NewGuid().ToString()], "no connected service with id"),
            ([a, b, "Gamma"], "is not a connected service id"),
        })
            Assert.Contains(cause, (await Assert.ThrowsAsync<ToolException>(() => Store.ReorderAsync(ids))).Message);
        Assert.Equal(["Gamma", "Alpha", "Beta"], await Names());
    }

    /// <summary>A full list refuses another service by saying so, and still answers for one already listed.</summary>
    [DbFact]
    public async Task A_full_list_refuses_another_service()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        await using (var core = fx.Core())
        {
            core.ConnectedServices.AddRange(
                Enumerable.Range(1, ConnectedServiceStore.MaxServices - 1).Select(i => new ConnectedService
                {
                    Name = $"Service {i}",
                    NameKey = NameKey.Normalize($"Service {i}"),
                    IconKey = ConnectedServiceStore.DefaultIcon,
                    SortOrder = i,
                }));
            await core.SaveChangesAsync();
        }
        Assert.False((await Store.AddAsync("Last one that fits")).AlreadyListed);

        var refused = await Assert.ThrowsAsync<ToolException>(() => Store.AddAsync("One too many"));

        Assert.Contains($"{ConnectedServiceStore.MaxServices} connected services, the most it can keep", refused.Message);
        Assert.Contains("update_connected_service", refused.Message);
        Assert.True((await Store.AddAsync("Service 1")).AlreadyListed);
        Assert.Equal(ConnectedServiceStore.MaxServices, (await Store.ListAsync()).Count);
    }

    /// <summary>When another save takes the name between the check and the write, the loser is told and adds nothing.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_name_saved_at_the_same_time_is_refused(bool renaming)
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        var existing = renaming ? (await Store.AddAsync("Photos")).Service.Id.ToString() : null;
        var racing = new ConnectedServiceStore(fx.CoreAfter(() => Store.AddAsync("Recipes")));

        var refused = await Assert.ThrowsAsync<ToolException>(
            () => renaming ? racing.UpdateAsync(existing, name: "Recipes") : racing.AddAsync("Recipes"));

        Assert.Contains("saved a connected service named 'Recipes' at the same time", refused.Message);
        Assert.Contains("list_connected_services", refused.Message);
        Assert.Equal(renaming ? ["Photos", "Recipes"] : new[] { "Recipes" }, (await Store.ListAsync()).Select(s => s.Name));
    }

    /// <summary>The tools answer with the shape the apps read, and pass a refusal's words to the caller.</summary>
    [DbFact]
    public async Task Tools_return_the_list_and_the_refusal()
    {
        var person = await EmptyListAsync();
        using var scope = DbFixture.As(person.Login);
        var tools = new ConnectedServiceTools(Store);

        await tools.Add("Recipes", url: Address, icon: "recipes");
        var listed = JsonDocument.Parse(await tools.List()).RootElement.GetProperty("services")[0];

        Assert.Equal("Recipes", listed.GetProperty("name").GetString());
        Assert.Equal(Address, listed.GetProperty("url").GetString());
        Assert.Equal("recipes", listed.GetProperty("icon").GetString());
        Assert.True(listed.GetProperty("enabled").GetBoolean());
        var refused = await Assert.ThrowsAsync<McpException>(() => tools.Add("Books", url: "ftp://x.example.test/"));
        Assert.Contains("http or https", refused.Message);
    }
}
