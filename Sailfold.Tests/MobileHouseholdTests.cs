using Sailfold.Core;
using Sailfold.Data;
using Sailfold.Lens.Health.Tools;

namespace Sailfold.Tests;

/// <summary>Authorization for the household and activity views, using the same tools as remote clients.</summary>
public sealed class MobileHouseholdTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>Only current guardians may inspect a child's shares and activity.</summary>
    [DbFact]
    public async Task Only_current_guardians_see_shares_and_activity()
    {
        var guardian = fx.NewPerson();

        var tools = fx.Get<HealthTools>();
        var today = TimeProvider.System.Today();
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var child = fx.NewPerson();
            var reader = fx.NewPerson();
            fx.AddGuardianship(guardian.Id, child.Id, today.AddDays(offset), today.AddDays(offset));
            using (DbFixture.As(child.Login))
                await tools.ShareHealthData(reader.Name);
            using (DbFixture.As(reader.Login))
                await tools.SearchHealthRecords(child.Name);
            using (DbFixture.As(guardian.Login))
            {
                Assert.Equal(offset == 0, (await tools.GetHealthAccessLog()).Contains(child.Name));
                Assert.Equal(offset == 0, (await tools.ListHealthShares()).Contains(reader.Name));
            }
        }
    }
}
