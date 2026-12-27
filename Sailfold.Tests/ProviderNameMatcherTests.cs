using Sailfold.Lens.Health.Services;

namespace Sailfold.Tests;

/// <summary>Provider name matching and the machine-made-name rule. Pure, no database. All names are synthetic.</summary>
public class ProviderNameMatcherTests
{
    private static ProviderCandidate Candidate(string name, string? kind = null) =>
        new(Guid.NewGuid(), name, kind);

    [Fact]
    public void Normalizing_ignores_case_spacing_and_punctuation()
    {
        Assert.Equal("cedargroveinc", ProviderNameMatcher.Normalize("Cedar Grove, Inc."));
        Assert.Equal("cedargroveinc", ProviderNameMatcher.Normalize("  CEDAR-GROVE inc  "));
        Assert.Equal("", ProviderNameMatcher.Normalize("  . - "));
        Assert.Equal("", ProviderNameMatcher.Normalize(null));
    }

    [Fact]
    public void A_misspelled_name_finds_the_real_provider_and_nothing_unrelated()
    {
        var cedar = Candidate("Cedar Grove Community Health Inc.");
        var found = ProviderNameMatcher.Suggest(
            "CeddarGrov",
            [cedar, Candidate("Brookfield OneChart"), Candidate("Lakeside Health")]
        );

        var only = Assert.Single(found);
        Assert.Equal(cedar.Id, only.Id);
    }

    /// <summary>
    /// Leftover providers with the same words fill the capped list when the typed name does not carry the run's tag, which is why the
    /// database tests type the tag. Typing it must rank that provider first among more look-alikes than the cap allows.
    /// </summary>
    [Fact]
    public void A_typed_unique_tag_ranks_its_provider_first_among_more_look_alikes_than_the_cap()
    {
        var look_alikes = Enumerable
            .Range(0, ProviderNameMatcher.MaxSuggestions + 3)
            .Select(i => Candidate($"Cedar Grove Community Health 0a1b2c{i}d"))
            .ToList();
        var mine = Candidate("Cedar Grove Community Health e5f6a7b8");

        var found = ProviderNameMatcher.Suggest(
            "CeddarGrov Community Health e5f6a7b8",
            [.. look_alikes, mine]
        );

        Assert.Equal(ProviderNameMatcher.MaxSuggestions, found.Count);
        Assert.Equal(mine.Id, found[0].Id);
    }

    [Fact]
    public void A_name_inside_a_longer_one_ranks_first_and_ties_sort_by_name()
    {
        var found = ProviderNameMatcher.Suggest(
            "brookfield",
            [
                Candidate("Zeta Brookfield Clinic"),
                Candidate("Brookfield OneChart"),
                Candidate("Unrelated Practice"),
            ]
        );

        Assert.Equal(["Brookfield OneChart", "Zeta Brookfield Clinic"], found.Select(c => c.Name));
    }

    [Fact]
    public void A_one_letter_slip_in_a_short_name_still_matches()
    {
        var found = ProviderNameMatcher.Suggest("Brookfieldd", [Candidate("Brookfield OneChart")]);

        Assert.Equal("Brookfield OneChart", Assert.Single(found).Name);
    }

    [Fact]
    public void Too_short_or_unrelated_text_offers_nothing_and_the_list_is_capped()
    {
        Assert.Empty(ProviderNameMatcher.Suggest("ab", [Candidate("Abbey Clinic")]));
        Assert.Empty(ProviderNameMatcher.Suggest("", [Candidate("Abbey Clinic")]));
        Assert.Empty(ProviderNameMatcher.Suggest("Zzqxv Nowhere", [Candidate("Abbey Clinic")]));

        var many = Enumerable.Range(1, 9).Select(i => Candidate($"Valley Health {i}"));
        Assert.Equal(
            ProviderNameMatcher.MaxSuggestions,
            ProviderNameMatcher.Suggest("health", many).Count
        );
    }

    [Theory]
    [InlineData("Epic-1a2b3c4d", null)]
    [InlineData("Prov-1a2b3c4d", "")]
    [InlineData("Provider-1A2B3C4D", null)]
    [InlineData("Provider-6d040a4bfb", null)]
    [InlineData("CcdaProv-54febf23", null)]
    [InlineData("Synthetic provider 3f2504e0-4f89-11d3-9a0c-0305e82c3301", null)]
    [InlineData("Synthetic 3f2504e04f8911d39a0c0305e82c3301", null)]
    [InlineData("Synthetic long identity provider 3f2504e04f8911d39a0c0305e82c3301", " ")]
    [InlineData("Anything at all", "test")]
    [InlineData("Anything at all", " TEST ")]
    public void Machine_made_and_test_kind_entries_are_recognized(string name, string? kind) =>
        Assert.True(ProviderNameMatcher.IsTestEntry(name, kind));

    [Theory]
    [InlineData("Brookfield OneChart", null)]
    [InlineData("Cedar Grove Community Health Inc.", "Community health center")]
    [InlineData("Epic Systems Clinic", null)]
    [InlineData("Synthetic Health Partners", null)]
    [InlineData("Epic-1a2b3c4d", "Health system (Epic)")]
    [InlineData("Provider-6d040a4bfbc", null)]
    [InlineData("CcdaProv Health", null)]
    public void A_real_provider_is_never_taken_for_a_test_entry(string name, string? kind) =>
        Assert.False(ProviderNameMatcher.IsTestEntry(name, kind));
}
