using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Models;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Verifies owner controls and the anonymous pet care disclosure boundary.</summary>
public sealed class PetCareShareTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Current = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Current;
    }

    private PetCareShares Service(TimeProvider clock) =>
        new(
            fx.Get<IDbContextFactory<PetsDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            clock
        );

    private async Task<Guid> AddPet(string name)
    {
        await fx.Get<PetsTools>().AddPet(name, "Cat");
        await using var db = fx.Pets();
        return await db
            .Pets.Where(p => p.Subject!.DisplayName == name)
            .Select(p => p.SubjectId)
            .SingleAsync();
    }

    private static ClaimsPrincipal Principal(string login, string access)
    {
        var parts = login.Split('|', 2);
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("iss", parts[0]),
                    new Claim("sub", parts[1]),
                    new Claim(GatewayPolicy.AccessClaim, access),
                ],
                "test"
            )
        );
    }

    private static DefaultHttpContext Recipient(string? credential)
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { credential }))
        );
        return http;
    }

    /// <summary>Guests see a minimal projection for the selected pets until expiry or revocation.</summary>
    [DbFact]
    public async Task Recipient_access_is_scoped_time_limited_and_credential_free_in_audit()
    {
        var owner = fx.NewPerson();
        var clock = new Clock();
        var shares = Service(clock);
        var allowedName = "Included-" + Guid.NewGuid().ToString("N");
        var omittedName = "Excluded-" + Guid.NewGuid().ToString("N");
        var today = DateOnly.FromDateTime(clock.Current.UtcDateTime);
        NewPetCareShare live;
        NewPetCareShare revoked;
        using (DbFixture.As(owner.Login))
        {
            var allowed = await AddPet(allowedName);
            var omitted = await AddPet(omittedName);
            await using var db = fx.Pets();
            db.Vaccinations.AddRange(
                new Vaccination
                {
                    PetId = allowed,
                    Vaccine = "Synthetic vaccine",
                    AdministeredOn = today,
                    LotNumber = "excluded-lot",
                },
                new Vaccination
                {
                    PetId = omitted,
                    Vaccine = "unselected-vaccine",
                    AdministeredOn = today,
                }
            );
            db.Medications.AddRange(
                new Medication
                {
                    PetId = allowed,
                    Name = "Synthetic medication",
                    Dose = "Example dose",
                    Reason = "excluded-reason",
                },
                new Medication
                {
                    PetId = allowed,
                    Name = "expired-medication",
                    EndedOn = today.AddDays(-1),
                },
                new Medication
                {
                    PetId = allowed,
                    Name = "future-medication",
                    StartedOn = today.AddDays(1),
                }
            );
            await db.SaveChangesAsync();
            live = await shares.CreateAsync(owner.Login, [allowedName], 1);
            revoked = await shares.CreateAsync(owner.Login, [allowedName], 2);
            Assert.NotEqual(live.Credential, revoked.Credential);
            var revokedAt = await Task.WhenAll(
                shares.RevokeAsync(owner.Login, revoked.ShareId),
                shares.RevokeAsync(owner.Login, revoked.ShareId)
            );
            Assert.Equal(revokedAt[0], revokedAt[1]);
        }

        var context = Recipient(live.Credential);
        var result = await PetCareShareEndpoint.ReadAsync(context, shares);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"]);
        var projected = Assert.IsType<PetCareSummary>(
            Assert.IsAssignableFrom<IValueHttpResult>(result).Value
        );
        var pet = Assert.Single(projected.Pets);
        Assert.Equal(allowedName, pet.Name);
        Assert.Equal("Synthetic vaccine", Assert.Single(pet.Vaccinations).Vaccine);
        Assert.Equal("Example dose", Assert.Single(pet.Medications).Dose);
        var body = JsonSerializer.Serialize(projected);
        foreach (
            var excluded in new[]
            {
                omittedName,
                "unselected-vaccine",
                "excluded-lot",
                "excluded-reason",
                "expired-medication",
                "future-medication",
                live.Credential,
            }
        )
            Assert.DoesNotContain(excluded, body);

        clock.Current = live.ExpiresAt;
        foreach (
            var ended in new[]
            {
                live.Credential,
                revoked.Credential,
                new string('x', 43),
                "malformed",
            }
        )
        {
            var denied = await PetCareShareEndpoint.ReadAsync(Recipient(ended), shares);
            Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(denied).StatusCode);
            Assert.DoesNotContain(
                ended,
                JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(denied).Value)
            );
        }
        await using var pets = fx.Pets();
        var audits = await pets.ChangeLog.Where(a => a.Kind == "care_share").ToListAsync();
        Assert.Single(audits, a => a.RecordId == live.ShareId && a.Action == "read");
        Assert.Single(audits, a => a.RecordId == revoked.ShareId && a.Action == "revoke");
        Assert.Single(audits, a => a.RecordId == live.ShareId && a.Action == "denied");
        Assert.Single(audits, a => a.RecordId == revoked.ShareId && a.Action == "denied");
        // Requests that match no share add nothing, and a repeat within the hour adds no second row.
        var total = await pets.ChangeLog.CountAsync(a => a.Kind == "care_share");
        foreach (var repeat in new[] { new string('y', 43), "malformed", revoked.Credential })
            Assert.Null(await shares.ReadAsync(repeat));
        Assert.Null(await shares.ReadAsync(null));
        Assert.Equal(total, await pets.ChangeLog.CountAsync(a => a.Kind == "care_share"));
        Assert.DoesNotContain(live.Credential, JsonSerializer.Serialize(audits));
        Assert.DoesNotContain(revoked.Credential, JsonSerializer.Serialize(audits));
        var hash = await pets
            .Database.SqlQuery<string>(
                $"""SELECT credential_hash AS "Value" FROM pets.care_share WHERE id = {live.ShareId}"""
            )
            .SingleAsync();
        Assert.NotEqual(live.Credential, hash);
        Assert.Matches("^[a-f0-9]{64}$", hash);
    }

    /// <summary>A medication stays on a shared summary through the household's last day of it.</summary>
    [DbFact]
    public async Task A_medication_ending_on_the_households_day_is_still_shared()
    {
        var owner = fx.NewPerson();
        using var _ = DbFixture.As(owner.Login);
        var name = "Pet-share-test-" + Guid.NewGuid().ToString("N");
        var pet = await AddPet(name);
        await using (var db = fx.Pets())
        {
            db.Medications.Add(
                new Medication
                {
                    PetId = pet,
                    Name = "Synthetic last-day medication",
                    EndedOn = new DateOnly(2030, 3, 1),
                }
            );
            await db.SaveChangesAsync();
        }
        // Already 2 March in UTC, still the evening of 1 March five hours west.
        var shares = Service(new HouseholdTestClock("2030-03-02T02:00:00Z", -5));
        var share = await shares.CreateAsync(owner.Login, [name], 1);

        var summary = await shares.ReadAsync(share.Credential);

        Assert.Single(Assert.Single(summary!.Pets).Medications);
    }

    /// <summary>The configured write owner is the only caller allowed to create or revoke links.</summary>
    [DbFact]
    public async Task Management_requires_the_configured_owner_and_valid_selection()
    {
        var owner = fx.NewPerson();
        var member = fx.NewPerson();
        using var _ = DbFixture.As(owner.Login);
        var shares = Service(new Clock());
        var options = new GatewayOptions
        {
            PetCareShareOwner = owner.Login,
            PublicUrl = "https://pet-care.example.invalid/",
        };
        var context = Recipient(null);
        var tools = new PetCareShareTools(
            shares,
            options,
            new HttpContextAccessor { HttpContext = context }
        );
        var name = "Pet-share-test-" + Guid.NewGuid().ToString("N");
        await AddPet(name);
        foreach (
            var caller in new[]
            {
                new ClaimsPrincipal(),
                Principal(member.Login, "write"),
                Principal(owner.Login, "read"),
            }
        )
        {
            context.User = caller;
            Assert.False(PetCareShareTools.Available(options, caller, "create_pet_care_share"));
            var error = await Assert.ThrowsAsync<McpException>(() => tools.CreateAsync([name], 1));
            Assert.Contains("sign in", error.Message);
            await Assert.ThrowsAsync<McpException>(() =>
                tools.RevokeAsync(Guid.NewGuid().ToString())
            );
        }
        context.User = Principal(owner.Login, "write");
        Assert.True(PetCareShareTools.Available(options, context.User, "create_pet_care_share"));
        Assert.False(GatewayPolicy.Allows("read", "create_pet_care_share"));
        var invalidHours = await Assert.ThrowsAsync<McpException>(() =>
            tools.CreateAsync([name], 169)
        );
        Assert.Contains("168 hours", invalidHours.Message);
        var empty = await Assert.ThrowsAsync<McpException>(() => tools.CreateAsync([], 1));
        Assert.Contains("list_pets", empty.Message);
        var missing = await Assert.ThrowsAsync<McpException>(() =>
            tools.CreateAsync([name, "missing-pet"], 1)
        );
        Assert.Contains("selection 2", missing.Message);
        Assert.Contains("retry", missing.Message);
        var invalidId = await Assert.ThrowsAsync<McpException>(() => tools.RevokeAsync("unknown"));
        Assert.Contains("copy", invalidId.Message, StringComparison.OrdinalIgnoreCase);
        await Assert.ThrowsAsync<McpException>(() => tools.RevokeAsync(Guid.NewGuid().ToString()));
        using var created = JsonDocument.Parse(await tools.CreateAsync([name], 1));
        var link = new Uri(created.RootElement.GetProperty("link").GetString()!);
        Assert.Equal("/pet-care", link.AbsolutePath);
        Assert.Empty(link.Query);
        Assert.Equal(44, link.Fragment.Length);
        Assert.NotNull(await shares.ReadAsync(link.Fragment[1..]));
        await tools.RevokeAsync(created.RootElement.GetProperty("shareId").GetString()!);
        Assert.Null(await shares.ReadAsync(link.Fragment[1..]));
    }
}
