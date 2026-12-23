namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

public class ReminderTests
{
    [Theory]
    [InlineData("Lakers", "NBA Basketball: Lakers at Celtics", true)]
    [InlineData("lakers", "LAKERS PRE-GAME", true)]
    [InlineData("Lakers", "Lakersville Weekly", false)]
    [InlineData("Formula 1", "Formula 1: Abu Dhabi Grand Prix", true)]
    [InlineData("F1", "F1 Live", true)]
    [InlineData("F1", "TF1 Journal", false)]
    [InlineData("Nadal", null, false)]
    public void KeywordsMatchWholeWords(string keyword, string? name, bool expected) =>
        Assert.Equal(expected, ReminderService.Matches(keyword, name));

    [Fact]
    public void EpisodeTitlesCountToo() => Assert.True(ReminderService.Matches("Celtics", "NBA Basketball", "Lakers at Celtics"));
}
