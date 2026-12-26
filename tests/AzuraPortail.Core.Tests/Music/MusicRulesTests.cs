using AzuraPortail.Core.Music;
using Xunit;

namespace AzuraPortail.Core.Tests.Music;

public sealed class MusicRulesTests
{
    [Theory]
    [InlineData("fra", "fr")]
    [InlineData("FRE", "fr")]
    [InlineData("Français", "fr")]
    [InlineData("eng", "en")]
    [InlineData("pl", "pl")]
    [InlineData("Instrumental", "zxx")]
    [InlineData("zxx", "zxx")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("fra/eng", null)]
    [InlineData("klingon", null)]
    public void Language_is_known_or_unknown_never_guessed(string? value, string? expected) =>
        Assert.Equal(expected, MusicRules.NormalizeLanguage(value));

    [Theory]
    [InlineData("fr-z03-98-00012", "FRZ039800012")]
    [InlineData("FRZ039800012", "FRZ039800012")]
    [InlineData("12345", null)]
    [InlineData("", null)]
    public void Isrc_is_compacted(string value, string? expected) =>
        Assert.Equal(expected, MusicRules.NormalizeIsrc(value));

    [Fact]
    public void Words_ignore_accents_case_and_punctuation()
    {
        Assert.Equal("l ete indien", MusicRules.Words("  L’Été  indien ! "));
        Assert.Equal(MusicRules.Fold("AC/DC"), MusicRules.Fold("acdc"));
    }

    [Fact]
    public void Tags_are_trimmed_and_unique() =>
        Assert.Equal(["Été", "hit"], MusicRules.CleanTags([" hit ", "Été", "ete", "", "HIT"]));

    [Fact]
    public void Same_isrc_or_same_artist_and_title_within_five_seconds_are_duplicates()
    {
        var a = Track("Zaz", "Je veux", 200_000, "FR-AAA-10-00001");
        var b = Track("Autre", "Autre", 100_000, "FRAAA1000001");
        var c = Track("zaz", "JE VEUX", 204_000);
        var longer = Track("Zaz", "Je veux", 260_000);
        var untagged = Track("", "Je veux", 200_000);

        var found = Duplicates.Find([a, b, c, longer, untagged]);

        Assert.Equal(new[] { b.Id, c.Id }.Order(), found[a.Id]);
        Assert.Equal([a.Id], found[b.Id]);
        Assert.Equal([a.Id], found[c.Id]);
        Assert.False(found.ContainsKey(longer.Id));
        Assert.False(found.ContainsKey(untagged.Id));
    }

    [Fact]
    public void A_moved_file_finds_its_track_only_when_the_match_is_unique()
    {
        var lost = Track("Zaz", "Je veux", 200_000);
        var found = Track("Zaz", "Je veux", 200_200);
        Assert.Equal(lost.Id, Reattachment.Match([lost], [found])[found.Id]);

        var twin = Track("Zaz", "Je veux", 200_100);
        Assert.Empty(Reattachment.Match([lost], [found, twin]));
        Assert.Empty(Reattachment.Match([lost, twin], [found]));
        Assert.Empty(Reattachment.Match([lost], [found with { Size = 2 }]));
    }

    [Fact]
    public void Isrc_reattaches_a_retagged_file()
    {
        var lost = Track("Zaz", "Je veux", 200_000, "FRAAA1000001");
        var found = Track("ZAZ", "Je veux (remaster)", 201_000, "FRAAA1000001") with { Size = 9 };

        Assert.Equal(lost.Id, Reattachment.Match([lost], [found])[found.Id]);
    }

    private static TrackSignature Track(string artist, string title, int lengthMs, string? isrc = null) =>
        new(Guid.CreateVersion7(), isrc, artist, title, lengthMs, 1);
}
