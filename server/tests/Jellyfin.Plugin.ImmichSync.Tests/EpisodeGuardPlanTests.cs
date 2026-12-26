using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;
using static Jellyfin.Plugin.ImmichSync.Live.EpisodeGuardPlan;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class EpisodeGuardPlanTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private const string Rule = "rule1";

    private static Airing A(string id, int hoursFromNow, int? s, int? e, string? title = null, string status = New, string? series = Rule, string name = "Harry Potter and the Philosopher's Stone", int minutes = 60) =>
        new(id, series, "p" + id, status, Now.AddHours(hoursFromNow), Now.AddHours(hoursFromNow).AddMinutes(minutes), name, s, e, title);

    private static Decisions Run(IReadOnlyList<Airing> airings, IEnumerable<LibraryEpisode>? library = null, ISet<string>? cancelledBefore = null, Dictionary<string, (string, DateTime)>? kept = null, DateTime? now = null, ISet<string>? restored = null) =>
        Plan(airings, new HashSet<string> { Rule }, Index(library ?? []), cancelledBefore ?? new HashSet<string>(), kept ?? new Dictionary<string, (string, DateTime)>(), now ?? Now, restored);

    [Fact]
    public void JellyfinSkippingAnEpisodeForAStubBringsBackTheNextAiring()
    {
        // A 7-minute stub in the library; Jellyfin cancelled every airing of that episode (not the guard)
        var library = new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 2, "The Sorting Hat", TimeSpan.FromMinutes(7.8), true) };
        var d = Run([A("x", 2, 1, 2, status: Cancelled), A("y", 4, 1, 2, status: Cancelled)], library);
        Assert.Equal("x", d.Restore.Single().Id);
    }

    [Fact]
    public void AnEpisodeIsBroughtBackOnlyOnce()
    {
        // Brought back before, then cancelled by hand: stays cancelled
        var library = new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 2, null, TimeSpan.FromMinutes(7.8), true) };
        var d = Run([A("x", 2, 1, 2, status: Cancelled), A("y", 4, 1, 2, status: Cancelled)], library, restored: new HashSet<string> { "px" });
        Assert.Empty(d.Restore);
    }

    [Fact]
    public void EveryAiringCancelledWithNoCopyAnywhereIsLeftAlone()
    {
        // Nothing in the library: someone cancelled them on purpose
        var d = Run([A("x", 2, 1, 2, status: Cancelled), A("y", 4, 1, 2, status: Cancelled)]);
        Assert.Empty(d.Restore);
    }

    [Fact]
    public void IncompleteIsUnderFourFifths()
    {
        Assert.True(IsIncomplete(TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(62)));
        Assert.False(IsIncomplete(TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(62)));
        Assert.False(IsIncomplete(TimeSpan.FromMinutes(5), TimeSpan.Zero));
    }

    [Fact]
    public void NormaliseIgnoresCaseAccentsPunctuationTheAndYear()
    {
        Assert.Equal("office", Normalise("The Office"));
        Assert.Equal("doctor who", Normalise("Doctor Who (2005)"));
        Assert.Equal("pokemon", Normalise("Pokémon"));
        Assert.Equal("law and order svu", Normalise("Law & Order: SVU"));
        Assert.Equal("the", Normalise("The"));
        Assert.Equal(string.Empty, Normalise("  "));
    }

    [Fact]
    public void MarathonKeepsTheFirstAiringOfEachEpisode()
    {
        // HBO's marathon: two episodes alternating
        var airings = Enumerable.Range(1, 10).Select(i => A("t" + i, i, 1, i % 2 == 1 ? 1 : 2, i % 2 == 1 ? "The Boy Who Lived" : "The Sorting Hat")).ToList();
        var d = Run(airings);
        Assert.Equal(new[] { "t1", "t2" }, d.Kept.Values.Select(k => k.TimerId).OrderBy(x => x));
        Assert.Equal(8, d.Cancel.Count);
        Assert.All(d.Cancel, c => Assert.Equal("another airing of this episode is being recorded", c.Reason));
    }

    [Fact]
    public void TitleMatchesWhenTheGuideHasNoNumbers()
    {
        var d = Run([A("a", 1, null, null, "The Boy Who Lived"), A("b", 3, null, null, "the boy who lived!")]);
        Assert.Single(d.Cancel);
        Assert.Equal("b", d.Cancel[0].Airing.Id);
    }

    [Fact]
    public void AiringsWithNeitherNumbersNorTitleAreLeftAlone()
    {
        var d = Run([A("a", 1, null, null), A("b", 3, null, null)]);
        Assert.Empty(d.Cancel);
    }

    [Fact]
    public void EpisodeInTheLibraryIsNotRecorded()
    {
        var library = new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 1, "The Boy Who Lived", TimeSpan.FromMinutes(55), true) };
        var d = Run([A("a", 1, 1, 1), A("b", 2, 1, 2)], library);
        Assert.Single(d.Cancel);
        Assert.Equal(("a", "already in the library"), (d.Cancel[0].Airing.Id, d.Cancel[0].Reason));
    }

    [Fact]
    public void AStubRecordingDoesNotCount()
    {
        // 10 minutes of a 60-minute airing: under 80%
        var library = new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 1, null, TimeSpan.FromMinutes(10), true) };
        var d = Run([A("a", 1, 1, 1)], library);
        Assert.Empty(d.Cancel);
    }

    [Fact]
    public void ARecordingStillUnderWayIsNotACopyYet()
    {
        var library = new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 2, null, null, true) };
        Assert.False(InLibrary(A("a", 2, 1, 2), Index(library)));
        Assert.True(InLibrary(A("a", 2, 1, 2), Index([library[0] with { IsRecording = false }])));
    }

    [Fact]
    public void ACopyWithoutAdvertsFromAnotherLibraryCounts()
    {
        // 22 minutes of a 30-minute slot, not a recording: counts
        var library = new[] { new LibraryEpisode("Friends", 3, 13, null, TimeSpan.FromMinutes(22), false) };
        var d = Run([A("a", 1, 3, 13, name: "Friends", minutes: 30)], library);
        Assert.Single(d.Cancel);
    }

    [Fact]
    public void OneOffsAndRecordingsUnderWayAreNeverCancelled()
    {
        var d = Run([A("rec", -1, 1, 1, status: InProgress, minutes: 90), A("mine", 2, 1, 1, series: null), A("later", 4, 1, 1)]);
        Assert.Equal(new[] { "later" }, d.Cancel.Select(c => c.Airing.Id));
        Assert.Equal("rec", d.Kept.Values.Single().TimerId);
    }

    [Fact]
    public void AOneOffOfTheSameEpisodeIsTheOneKept()
    {
        var d = Run([A("series", 1, 1, 1), A("mine", 5, 1, 1, series: null)]);
        Assert.Equal("series", d.Cancel.Single().Airing.Id);
        Assert.Equal("mine", d.Kept.Values.Single().TimerId);
    }

    [Fact]
    public void AnAiringPutBackByHandStays()
    {
        // b was cancelled by the guard before and someone scheduled it again
        var d = Run([A("a", 1, 1, 1), A("b", 3, 1, 1)], cancelledBefore: new HashSet<string> { "pb" });
        Assert.Equal("a", d.Cancel.Single().Airing.Id);
        Assert.Equal("b", d.Kept.Values.Single().TimerId);
    }

    [Fact]
    public void OtherSeriesRecordingsAreLeftAlone()
    {
        var d = Run([A("a", 1, 1, 1, series: "other"), A("b", 3, 1, 1, series: "other")]);
        Assert.Empty(d.Cancel);
    }

    [Fact]
    public void AFailedKeptAiringBringsBackTheNextOne()
    {
        var key = GroupKey(A("x", 0, 1, 1))!;
        var airings = new List<Airing>
        {
            A("kept", -2, 1, 1, status: Error),
            A("next", 3, 1, 1, status: Cancelled),
            A("after", 6, 1, 1, status: Cancelled)
        };
        var d = Run(airings, cancelledBefore: new HashSet<string> { "pnext", "pafter" }, kept: new() { [key] = ("kept", Now.AddHours(-1)) });
        Assert.Equal("next", d.Restore.Single().Id);
        Assert.Equal("next", d.Kept[key].Item1);
    }

    [Fact]
    public void AKeptAiringCancelledByHandBringsNothingBack()
    {
        var key = GroupKey(A("x", 0, 1, 1))!;
        var airings = new List<Airing> { A("kept", 1, 1, 1, status: Cancelled), A("next", 3, 1, 1, status: Cancelled) };
        var d = Run(airings, cancelledBefore: new HashSet<string> { "pnext" }, kept: new() { [key] = ("kept", Now.AddHours(2)) });
        Assert.Empty(d.Restore);
    }

    [Fact]
    public void ARecordingWaitingForTheLibraryIsNotRecordedAgain()
    {
        // Recorded an hour ago, not in the library yet: wait, don't bring the next airing back
        var key = GroupKey(A("x", 0, 1, 1))!;
        var airings = new List<Airing> { A("kept", -2, 1, 1, status: Completed), A("next", 3, 1, 1, status: Cancelled) };
        var d = Run(airings, cancelledBefore: new HashSet<string> { "pnext" }, kept: new() { [key] = ("kept", Now.AddHours(-1)) });
        Assert.Empty(d.Restore);
        Assert.True(d.Kept.ContainsKey(key));
    }

    [Fact]
    public void ShowsSharingAnIdNumberAreTheSameShow()
    {
        var tv = new Dictionary<string, string> { ["Imdb"] = "tt13918446", ["Tvdb"] = "433637" };
        var dvr = new Dictionary<string, string> { ["Tvdb"] = " 433637 " };
        var other = new Dictionary<string, string> { ["Imdb"] = "tt0000001", ["Tvdb"] = "" };
        Assert.True(SameShow(tv, dvr));
        Assert.False(SameShow(tv, other));
        Assert.False(SameShow(other, new Dictionary<string, string> { ["Tvdb"] = "" }));
        Assert.False(SameShow(null, tv));
    }

    [Fact]
    public void AnEpisodeFromTheTvLibraryUnderTheGuideNameIsHad()
    {
        // The TV library's "Harry Potter" S01E01, filed under the guide's name because the two share an ID number
        var library = Index(new[] { new LibraryEpisode("Harry Potter and the Philosopher's Stone", 1, 1, "The Boy Who Lived", TimeSpan.FromMinutes(61), false) });
        Assert.True(InLibrary(A("x", 1, 1, 1), library));
    }
}
