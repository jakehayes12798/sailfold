using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Tools;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Who may read a person's open health conflicts, and which ones, with synthetic claims.</summary>
public sealed class HealthConflictReadTests(DbFixture fx) : IClassFixture<DbFixture>
{
    [DbFact]
    public async Task Conflicts_are_listed_only_to_people_who_may_see_both_records()
    {
        var owner = fx.NewPerson("SyntheticConflictOwner");
        var friend = fx.NewPerson("SyntheticConflictFriend");
        var stranger = fx.NewPerson("SyntheticConflictStranger");
        var tools = fx.Get<HealthTools>();
        var standard = await ConflictAsync(owner.Id, Sensitivity.Standard);
        var sensitive = await ConflictAsync(owner.Id, Sensitivity.Sensitive);
        using (DbFixture.As(owner.Login))
        {
            await tools.ShareHealthData(friend.Name);
            Assert.Equal(new[] { standard, sensitive }.Order(), (await ListedAsync(tools, "me")).Order());
        }

        using (DbFixture.As(friend.Login))
            Assert.Equal([standard], await ListedAsync(tools, owner.Name));

        using (DbFixture.As(stranger.Login))
        {
            var refused = await Assert.ThrowsAsync<McpException>(() => tools.GetConflicts(owner.Name));
            Assert.Contains("do not have access", refused.Message);
        }
    }

    private static async Task<List<Guid>> ListedAsync(HealthTools tools, string person)
    {
        using var listed = JsonDocument.Parse(await tools.GetConflicts(person));
        return listed.RootElement.EnumerateArray().Select(c => c.GetProperty("conflictId").GetGuid()).ToList();
    }

    // Two sources that disagree, each with its own health record, which is what makes a claim visible.
    private async Task<Guid> ConflictAsync(Guid subject, string sensitivity)
    {
        var key = "Condition|synthetic-" + Guid.NewGuid().ToString("N");
        await using var core = fx.Core();
        var first = await FactClaims.AssertAsync(core, subject, "health", key, "{\"value\":\"present\"}", "portal", "portal:synthetic-a");
        var second = await FactClaims.AssertAsync(core, subject, "health", key, "{\"value\":\"absent\"}", "document", "document:synthetic-b");
        await using var health = fx.Health();
        foreach (var claim in new[] { first.Claim.Id, second.Claim.Id })
            health.Resources.Add(
                new HealthResource
                {
                    SubjectId = subject,
                    ResourceType = "Condition",
                    FhirId = Guid.NewGuid().ToString("N"),
                    Version = 1,
                    Resource = "{\"resourceType\":\"Condition\"}",
                    ContentHash = Guid.NewGuid().ToString("N"),
                    MappingVersion = "test",
                    SourceKind = "self",
                    Sensitivity = sensitivity,
                    FactClaimId = claim,
                }
            );
        await health.SaveChangesAsync();
        return second.Conflict!.Id;
    }
}
