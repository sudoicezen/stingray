using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class LocalUpkeepTests
{
    [Fact]
    public void AreaIsTheZipCodesStationsAndTheTeamsHomeAreas()
    {
        var austin = LocalUpkeep.AreaCalls("78701", []);
        Assert.Contains("KTBC", austin);
        Assert.DoesNotContain("KDKA", austin);

        var withSteelers = LocalUpkeep.AreaCalls("78701", ["Pittsburgh Steelers"]);
        Assert.Contains("KTBC", withSteelers);
        Assert.Contains("KDKA", withSteelers);

        Assert.Contains("KDKA", LocalUpkeep.AreaCalls(string.Empty, ["Pittsburgh Steelers"]));
        Assert.Empty(LocalUpkeep.AreaCalls(string.Empty, []));
        Assert.Empty(LocalUpkeep.AreaCalls(string.Empty, ["A team typed by hand"]));
    }

    [Fact]
    public void FingerprintChangesOnlyWhenAnActiveRealSourceIsUpdated()
    {
        static JsonElement[] Sources(string pia, string events, string inactive) => JsonDocument.Parse($$"""
            [
              {"id": 1, "is_active": true, "source_type": "xmltv", "updated_at": "{{pia}}"},
              {"id": 38, "is_active": true, "source_type": "xmltv", "updated_at": "{{events}}"},
              {"id": 3, "is_active": false, "source_type": "xmltv", "updated_at": "{{inactive}}"},
              {"id": 37, "is_active": true, "source_type": "dummy", "updated_at": null}
            ]
            """).RootElement.EnumerateArray().ToArray();

        var before = GuideRefresher.Fingerprint(Sources("a", "b", "c"));
        Assert.Equal(before, GuideRefresher.Fingerprint(Sources("a", "b", "changed while off")));
        Assert.NotEqual(before, GuideRefresher.Fingerprint(Sources("a", "events renamed", "c")));
    }
}
