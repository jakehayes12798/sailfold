using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using SkiaSharp;

namespace Sailfold.Tests;

/// <summary>One profile photo per person or pet, kept in the attachment store, with synthetic people and images.</summary>
public sealed class ProfilePhotoTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Kind = ProfilePhotoTargets.Kind;

    /// <summary>Set, replace, remove and persistence; a refused replacement keeps the previous photo.</summary>
    [DbFact]
    public async Task A_person_has_one_photo_that_is_replaced_only_by_a_good_one()
    {
        var (store, root) = NewStore();
        var person = fx.NewPerson();
        using var caller = DbFixture.As(person.Login);
        // Sizes no other test here uses: identical bytes on another record would rightly keep the file.
        var first = Jpeg(31, 17);
        var second = Jpeg(33, 19);

        var added = await store.AddAsync(Kind, person.Id, "first.jpg", first, null);
        Assert.True((await store.AddAsync(Kind, person.Id, "first.jpg", first, null)).AlreadyAttached);

        var refused = await Assert.ThrowsAsync<ToolException>(() =>
            store.AddAsync(Kind, person.Id, "notes.jpg", "synthetic text"u8.ToArray(), null)
        );
        Assert.Contains("not a photo", refused.Message);
        Assert.Equal(added.Attachment.Id, Assert.Single(await store.ListAsync(person.Id, null)).Id);

        var oversized = await Assert.ThrowsAsync<ToolException>(() =>
            store.AddAsync(Kind, person.Id, "huge.jpg", new byte[AttachmentStore.MaxBytes + 1], null)
        );
        Assert.Contains("at most 50 MB", oversized.Message);
        Assert.Equal(added.Attachment.Id, Assert.Single(await store.ListAsync(person.Id, null)).Id);
        Assert.NotNull(await store.ReadAsync(added.Attachment.Id));

        var replacement = await store.AddAsync(Kind, person.Id, "second.jpg", second, null);
        var current = Assert.Single(await store.ListAsync(person.Id, null));
        Assert.Equal(replacement.Attachment.Id, current.Id);
        Assert.Null(await store.ReadAsync(added.Attachment.Id));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        // Going back to an earlier photo replaces the current one; it does not leave both.
        var restored = await store.AddAsync(Kind, person.Id, "first.jpg", first, null);
        Assert.False(restored.AlreadyAttached);
        current = Assert.Single(await store.ListAsync(person.Id, null));
        Assert.Equal(restored.Attachment.Id, current.Id);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        // Reopened: a new store over the same database and folder.
        var (reopened, _) = NewStore(root);
        Assert.Equal(current.Id, Assert.Single(await reopened.ListAsync(person.Id, null)).Id);

        await store.RemoveAsync(current.Id);
        Assert.Empty(await store.ListAsync(person.Id, null));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>A pet's photo is set, replaced, kept after reopening and removed; an oversized replacement changes nothing.</summary>
    [DbFact]
    public async Task A_pets_photo_is_replaced_and_persists_after_reopening()
    {
        var (store, root) = NewStore();
        var name = "Pet-" + Guid.NewGuid().ToString("N")[..8];
        await fx.Get<PetsTools>().AddPet(name, "Cat");
        await using var pets = fx.Pets();
        var pet = (await PetLookup.MatchPetsAsync(pets, name)).Single().SubjectId;
        using var caller = DbFixture.As(fx.NewPerson().Login);

        var added = await store.AddAsync(Kind, pet, "first.jpg", Jpeg(35, 21), null);
        var replacement = await store.AddAsync(Kind, pet, "second.jpg", Jpeg(37, 23), null);
        Assert.Equal(replacement.Attachment.Id, Assert.Single(await store.ListAsync(pet, null)).Id);
        Assert.Null(await store.ReadAsync(added.Attachment.Id));

        var oversized = await Assert.ThrowsAsync<ToolException>(() =>
            store.AddAsync(Kind, pet, "huge.jpg", new byte[AttachmentStore.MaxBytes + 1], null)
        );
        Assert.Contains("at most 50 MB", oversized.Message);

        // Reopened: a new store over the same database and folder.
        var (reopened, _) = NewStore(root);
        Assert.Equal(replacement.Attachment.Id, Assert.Single(await reopened.ListAsync(pet, null)).Id);
        Assert.NotNull(await reopened.ReadAsync(replacement.Attachment.Id));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        await reopened.RemoveAsync(replacement.Attachment.Id);
        Assert.Empty(await store.ListAsync(pet, null));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Household membership gives nothing; a share lets another adult see but not change the photo, and revoking it ends that.
    /// </summary>
    [DbFact]
    public async Task Another_member_needs_a_share_to_see_and_can_never_change_a_persons_photo()
    {
        var (store, _) = NewStore();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        Guid id;
        using (DbFixture.As(owner.Login))
            id = (await store.AddAsync(Kind, owner.Id, "owner.jpg", Jpeg(8, 8), null)).Attachment.Id;

        async Task SeesNothing()
        {
            Assert.Empty(await store.ListAsync(owner.Id, null));
            Assert.Null(await store.ReadAsync(id));
            await Assert.ThrowsAsync<ToolException>(() => store.RemoveAsync(id));
            await Assert.ThrowsAsync<ToolException>(() => store.CaptionAsync(id, "no"));
            await Assert.ThrowsAsync<ToolException>(() =>
                store.AddAsync(Kind, owner.Id, "other.jpg", Jpeg(9, 9), null)
            );
        }

        using (DbFixture.As(other.Login))
            await SeesNothing();
        // The person whose photo it is can see each refused attempt in their access history.
        await using (var core = fx.Core())
        {
            var refusals = await core.AccessLog
                .Where(e => e.SubjectId == owner.Id && e.CallerPersonId == other.Id && e.Outcome == "denied")
                .Select(e => e.Tool)
                .ToListAsync();
            foreach (var tool in new[] { "view_attachment", "add_attachment", "set_attachment_caption", "remove_attachment" })
                Assert.Contains(tool, refusals);
        }
        // A sign-in linked to nobody sees no person's photo.
        using (DbFixture.As("https://test.example/|test|unlinked"))
            await SeesNothing();

        var grant = new AccessGrant { SubjectId = owner.Id, GranteeId = other.Id, Domain = "health" };
        await using (var core = fx.Core())
        {
            core.AccessGrants.Add(grant);
            await core.SaveChangesAsync();
        }
        using (DbFixture.As(other.Login))
        {
            Assert.NotNull(await store.ReadAsync(id));
            foreach (var change in new Func<Task>[]
            {
                () => store.RemoveAsync(id),
                () => store.CaptionAsync(id, "no"),
                () => store.AddAsync(Kind, owner.Id, "other.jpg", Jpeg(9, 9), null),
            })
                Assert.Contains("Only that person or their guardian", (await Assert.ThrowsAsync<ToolException>(change)).Message);
        }
        // The share is one way: it does not show the grantee's photo to the owner.
        using (DbFixture.As(other.Login))
            await store.AddAsync(Kind, other.Id, "mine.jpg", Jpeg(7, 7), null);
        using (DbFixture.As(owner.Login))
            Assert.Empty(await store.ListAsync(other.Id, null));

        await using (var core = fx.Core())
        {
            Assert.True(await core.AccessLog.AnyAsync(e => e.SubjectId == owner.Id && e.CallerPersonId == other.Id && e.Outcome == "allowed"));
            (await core.AccessGrants.SingleAsync(g => g.Id == grant.Id)).RevokedAt = DateTimeOffset.UtcNow;
            await core.SaveChangesAsync();
        }
        using (DbFixture.As(other.Login))
            await SeesNothing();
    }

    /// <summary>A guardian sets a child's photo; a pet's photo is the household's; an unknown id is refused.</summary>
    [DbFact]
    public async Task Guardians_manage_a_childs_photo_and_pets_follow_the_household_rule()
    {
        var (store, _) = NewStore();
        var parent = fx.NewPerson();
        var child = fx.NewPerson();
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(new Guardianship
            {
                GuardianId = parent.Id,
                ChildId = child.Id,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
            });
            await core.SaveChangesAsync();
        }
        var name = "Pet-" + Guid.NewGuid().ToString("N")[..8];
        await fx.Get<PetsTools>().AddPet(name, "Cat");
        await using var pets = fx.Pets();
        var pet = (await PetLookup.MatchPetsAsync(pets, name)).Single().SubjectId;

        using (DbFixture.As(parent.Login))
        {
            await store.AddAsync(Kind, child.Id, "child.jpg", Jpeg(8, 8), null);
            var missing = await Assert.ThrowsAsync<ToolException>(() =>
                store.AddAsync(Kind, Guid.NewGuid(), "nobody.jpg", Jpeg(8, 8), null)
            );
            Assert.Contains("use its current id", missing.Message);
        }
        using (DbFixture.As(child.Login))
            Assert.Single(await store.ListAsync(child.Id, null));
        using (DbFixture.As(fx.NewPerson().Login))
        {
            var photo = (await store.AddAsync(Kind, pet, "pet.jpg", Jpeg(10, 10), null)).Attachment;
            Assert.Equal(photo.Id, Assert.Single(await store.ListAsync(pet, null)).Id);
            await store.RemoveAsync(photo.Id);
        }
    }

    /// <summary>An assistant reaches a person's photo by name or 'me', and only when that person may be seen.</summary>
    [DbFact]
    public async Task The_list_tool_finds_a_persons_photo_by_name()
    {
        var (store, _) = NewStore();
        var tools = new AttachmentTools(store, new GatewayOptions { PublicUrl = "https://gateway.test.example/" });
        var owner = fx.NewPerson();
        using (DbFixture.As(owner.Login))
        {
            var id = (await store.AddAsync(Kind, owner.Id, "owner.jpg", Jpeg(8, 8), null)).Attachment.Id;
            Assert.Contains(id.ToString(), await tools.ListAsync(person: "me"));
            Assert.Contains(id.ToString(), await tools.ListAsync(person: owner.Name));
        }
        using (DbFixture.As(fx.NewPerson().Login))
        {
            Assert.DoesNotContain("owner.jpg", await tools.ListAsync(person: owner.Name));
            Assert.Contains("full name", (await Assert.ThrowsAsync<ToolException>(() => store.FindPersonAsync("Nobody Synthetic"))).Message);
        }
    }

    /// <summary>
    /// The people the apps offer photos for: ids only for those the caller may see, and change controls only for themself and
    /// their child, matching who the store lets change the photo.
    /// </summary>
    [DbFact]
    public async Task The_people_list_names_only_visible_people_and_who_may_change_their_photo()
    {
        var (store, _) = NewStore();
        var parent = fx.NewPerson();
        var child = fx.NewPerson();
        var sharer = fx.NewPerson();
        var stranger = fx.NewPerson();
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(new Guardianship
            {
                GuardianId = parent.Id,
                ChildId = child.Id,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
            });
            core.AccessGrants.Add(new AccessGrant { SubjectId = sharer.Id, GranteeId = parent.Id, Domain = "health" });
            await core.SaveChangesAsync();
        }

        using var caller = DbFixture.As(parent.Login);
        using var reply = JsonDocument.Parse(await fx.Get<HealthTools>().ListHealthPeople());
        var people = reply.RootElement.GetProperty("people").EnumerateArray()
            .ToDictionary(p => p.GetProperty("id").GetGuid(), p => p.GetProperty("canManage").GetBoolean());

        Assert.True(people[parent.Id]);
        Assert.True(people[child.Id]);
        Assert.False(people[sharer.Id]);
        Assert.False(people.ContainsKey(stranger.Id));
        foreach (var (id, canManage) in people)
        {
            Task Set() => store.AddAsync(Kind, id, "synthetic.jpg", Jpeg(12, 12), null);
            if (canManage)
                await Set();
            else
                await Assert.ThrowsAsync<ToolException>(Set);
        }
    }

    /// <summary>A profile takes no video, and the video path keeps the profile's rule about who may change it.</summary>
    [DbFact]
    public async Task A_profile_refuses_videos()
    {
        var (store, root) = NewStore();
        var owner = fx.NewPerson();
        byte[] video = [.. "\0\0\0\u0014ftypisom\0\0\0\0"u8, .. RandomNumberGenerator.GetBytes(100)];
        async Task<string> Refusal()
        {
            using var staged = await store.StageVideoAsync("synthetic.mp4", new MemoryStream(video));
            return (await Assert.ThrowsAsync<ToolException>(() => store.AddVideoAsync(Kind, owner.Id, staged, null))).Message;
        }

        using (DbFixture.As(owner.Login))
        {
            Assert.Contains("takes a photo, not a video", await Refusal());
            var photo = await Assert.ThrowsAsync<ToolException>(() => store.AddAsync(Kind, owner.Id, "synthetic.jpg", video, null));
            Assert.Contains("not a photo", photo.Message);
        }
        using (DbFixture.As(fx.NewPerson().Login))
            Assert.Contains("use its current id", await Refusal());
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>An assistant asking for a photo it may not see, or that does not exist, is logged as denied, once each.</summary>
    [DbFact]
    public async Task A_refused_get_attachment_is_logged_as_denied()
    {
        var (store, _) = NewStore();
        var tools = new AttachmentTools(store, new GatewayOptions { PublicUrl = "https://gateway.test.example/" });
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        Guid id;
        using (DbFixture.As(owner.Login))
            id = (await store.AddAsync(Kind, owner.Id, "owner.jpg", Jpeg(6, 6), null)).Attachment.Id;
        async Task<int> Denied()
        {
            await using var core = fx.Core();
            return await core.AccessLog.CountAsync(e => e.CallerPersonId == other.Id && e.Outcome == "denied");
        }

        using (DbFixture.As(other.Login))
        {
            await Assert.ThrowsAsync<McpException>(() => tools.GetAsync(id));
            Assert.Equal(1, await Denied());
            await Assert.ThrowsAsync<McpException>(() => tools.GetAsync(Guid.NewGuid()));
            Assert.Equal(2, await Denied());
        }
    }

    private (AttachmentStore Store, string Root) NewStore(string? existing = null)
    {
        var root = existing ?? Path.Combine(fx.DocumentRoot, "profiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        IAttachmentTargets[] targets = [.. fx.Services!.GetServices<IAttachmentTargets>(), new ProfilePhotoTargets(factory)];
        return (new AttachmentStore(factory, targets, root, new DocumentFiles(Key)), root);
    }

    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    private static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }
}
