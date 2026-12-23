namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Web;
using Xunit;

public class WebThemeTests
{
    private const string Url = "/Stingray/Web/theme.css?v=abc";

    [Fact]
    public void AddsTheBlockFirstAndKeepsTheRest()
    {
        var merged = WebThemeBranding.Merge(".foo { color: red; }", Url);
        Assert.StartsWith(WebThemeBranding.StartMark, merged);
        Assert.Contains("@import url(\"/Stingray/Web/theme.css?v=abc\");", merged);
        Assert.EndsWith(".foo { color: red; }", merged);
    }

    [Fact]
    public void ReplacesAnOldBlockInsteadOfAddingAnother()
    {
        var once = WebThemeBranding.Merge(".foo {}", "/Stingray/Web/theme.css?v=old");
        var twice = WebThemeBranding.Merge(once, Url);
        Assert.Equal(1, twice.Split(WebThemeBranding.StartMark).Length - 1);
        Assert.DoesNotContain("v=old", twice);
    }

    [Fact]
    public void TurningOffLeavesOnlyTheRest()
    {
        var on = WebThemeBranding.Merge(".foo {}", Url);
        Assert.Equal(".foo {}", WebThemeBranding.Merge(on, null));
        Assert.Equal(string.Empty, WebThemeBranding.Merge(WebThemeBranding.Merge(string.Empty, Url), null));
    }

    [Fact]
    public void CustomColourOnlyForCustomAndOnlyWhenValid()
    {
        Assert.Equal("#FF0000", WebTheme.Colours("custom", "#ff0000").Accent);
        Assert.Equal("#12A6DC", WebTheme.Colours("custom", "red; } body { display:none").Accent);
        Assert.Equal("#FF7A1A", WebTheme.Colours("ember", "#ff0000").Accent);
        Assert.Equal("#12A6DC", WebTheme.Colours("nonsense", null).Accent);
    }

    [Fact]
    public void CssUsesTheThemeColours()
    {
        var css = WebTheme.Css(WebTheme.Colours("nord", null));
        Assert.Contains("--stingray-accent: #88C0D0;", css);
        Assert.Contains("--stingray-bg: #2E3440;", css);
    }
}
