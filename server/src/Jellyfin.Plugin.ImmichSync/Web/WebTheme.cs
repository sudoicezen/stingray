using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Web;

/// <summary>One colour scheme, the same as the Stingray Roku app's theme of that name.</summary>
public sealed record WebThemeColours(string Name, string Background, string Panel, string Accent, string Text, string SubText);

/// <summary>
/// The Stingray look for Jellyfin's web app: the Roku app's themes (dark panels, one accent colour, Kodi-like
/// highlights) as a stylesheet that Jellyfin's Custom CSS imports.
/// </summary>
public static partial class WebTheme
{
    public const string DefaultTheme = "estuary";

    // Kept in step with source/utils/stingrayTheme.bs in the Roku app
    public static readonly IReadOnlyDictionary<string, WebThemeColours> Themes = new Dictionary<string, WebThemeColours>(StringComparer.OrdinalIgnoreCase)
    {
        ["estuary"] = new("Estuary (Kodi)", "#101318", "#1A1E26", "#12A6DC", "#FFFFFF", "#9AA3AE"),
        ["ocean"] = new("Ocean", "#000A14", "#05080F", "#4FC3F7", "#FFFFFF", "#8FA6B8"),
        ["ember"] = new("Ember", "#120A06", "#1C110B", "#FF7A1A", "#FFFFFF", "#B39C8C"),
        ["forest"] = new("Forest", "#07110A", "#0E1A12", "#5CC46A", "#FFFFFF", "#93A897"),
        ["midnight"] = new("Midnight (pure black)", "#000000", "#000000", "#3D7BFF", "#FFFFFF", "#8A8F98"),
        ["nord"] = new("Nord", "#2E3440", "#3B4252", "#88C0D0", "#ECEFF4", "#A3ABB9"),
        ["twilight"] = new("Twilight", "#1E1F29", "#282A36", "#BD93F9", "#F8F8F2", "#9EA3C0"),
        ["sakura"] = new("Sakura", "#1A0F14", "#26151D", "#FF79B0", "#FFFFFF", "#B89AA8"),
        ["gold"] = new("Titan Gold", "#0D0B07", "#17130B", "#E8B33C", "#FFFFFF", "#B0A58C"),
        ["crimson"] = new("Crimson", "#120607", "#1C0B0D", "#E53935", "#FFFFFF", "#B39497"),
        ["contrast"] = new("High Contrast", "#000000", "#000000", "#FFD400", "#FFFFFF", "#E0E0E0"),
        ["classic"] = new("Jellyfin Classic", "#000018", "#101420", "#FF6666", "#FFFFFF", "#777777"),
        ["custom"] = new("Custom", "#101318", "#1A1E26", "#12A6DC", "#FFFFFF", "#9AA3AE")
    };

    public static WebThemeColours Colours(string? theme, string? customAccent)
    {
        var colours = Themes.TryGetValue(theme ?? string.Empty, out var found) ? found : Themes[DefaultTheme];
        if (string.Equals(theme, "custom", StringComparison.OrdinalIgnoreCase) && IsHex(customAccent))
        {
            colours = colours with { Accent = customAccent!.ToUpperInvariant() };
        }

        return colours;
    }

    public static bool IsHex(string? text) => text is not null && HexPattern().IsMatch(text);

    /// <summary>"#12A6DC" with alpha 0..1 -> "rgba(18, 166, 220, 0.25)".</summary>
    public static string Rgba(string hex, double alpha)
    {
        var r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({r}, {g}, {b}, {alpha})");
    }

    /// <summary>The stylesheet. Only colours and gentle shapes: nothing is hidden or moved, so nothing can go missing.</summary>
    public static string Css(WebThemeColours c)
    {
        var accentSoft = Rgba(c.Accent, 0.22);
        var accentLine = Rgba(c.Accent, 0.55);
        var panelGlass = Rgba(c.Panel, 0.92);
        return $$"""
/* Stingray for Jellyfin's web app: theme "{{c.Name}}". Served by the Stingray Server plugin. */
:root {
  --stingray-bg: {{c.Background}};
  --stingray-panel: {{c.Panel}};
  --stingray-accent: {{c.Accent}};
  --stingray-accent-soft: {{accentSoft}};
  --stingray-accent-line: {{accentLine}};
  --stingray-text: {{c.Text}};
  --stingray-subtext: {{c.SubText}};
}

/* Page and panels */
html, body, .backgroundContainer, .dashboardDocument .mainAnimatedPage, .skinBody { background-color: var(--stingray-bg) !important; }
.backgroundContainer.withBackdrop { background-color: {{Rgba(c.Background, 0.86)}} !important; }
body, .skinHeader, .itemDetailPage, .detailPageContent { color: var(--stingray-text); }
.skinHeader, .skinHeader-withBackground, .skinHeader.semiTransparent { background-color: {{panelGlass}} !important; }
.mainDrawer, .mainDrawer-scrollContainer, .dialog, .formDialogHeader, .formDialogFooter, .actionSheet, .actionSheetContent,
.MuiDrawer-paper, .MuiPaper-root, .MuiAppBar-root { background-color: var(--stingray-panel) !important; color: var(--stingray-text) !important; }
.fieldDescription, .secondaryText, .cardText-secondary, .listItemBodyText-secondary, .itemMiscInfo, .sectionTitle-sub { color: var(--stingray-subtext) !important; }

/* Side menu: the current page as in the TV's menu */
.navMenuOption { border-radius: 0.5em; margin: 0.1em 0.4em; }
.navMenuOption-selected, .navMenuOption:hover, .Mui-selected { background-color: var(--stingray-accent-soft) !important; color: var(--stingray-text) !important; }
.navMenuOption-selected .navMenuOptionIcon, .Mui-selected .MuiListItemIcon-root { color: var(--stingray-accent) !important; }

/* Headings and links */
.sectionTitle, .sectionTitle a, h1, h2, .pageTitle { color: var(--stingray-text); }
.sectionTitle-cards > .sectionTitleTextButton:hover, a:not(.emby-button):hover { color: var(--stingray-accent) !important; }

/* Accent: buttons, tabs, progress, ticks, sliders */
.button-submit, .emby-button.raised.button-submit, .MuiButton-containedPrimary { background-color: var(--stingray-accent) !important; color: #fff !important; }
.emby-tab-button-active, .emby-tab-button.emby-button-foreground:focus, .emby-tab-button:hover { color: var(--stingray-accent) !important; }
.emby-tab-button-active { box-shadow: inset 0 -3px 0 var(--stingray-accent); }
.itemProgressBarForeground, .playbackProgress > div, .MuiLinearProgress-bar { background-color: var(--stingray-accent) !important; }
.playedIndicator, .countIndicator, .indicator.countIndicator { background-color: var(--stingray-accent) !important; }
.emby-checkbox:checked + span + .checkboxOutline, .emby-checkbox:checked + .checkboxLabel + .checkboxOutline { background-color: var(--stingray-accent) !important; border-color: var(--stingray-accent) !important; }
.emby-slider::-webkit-slider-thumb { background: var(--stingray-accent) !important; }
.emby-slider::-moz-range-thumb { background: var(--stingray-accent) !important; }
.emby-slider-background-lower, .mdl-slider-background-lower { background-color: var(--stingray-accent) !important; }
.emby-input:focus, .emby-textarea:focus, .emby-select-withcolor:focus { border-color: var(--stingray-accent) !important; box-shadow: 0 0 0 1px var(--stingray-accent); }
.paper-icon-button-light:hover:not(:disabled), .btnPlay:hover { color: var(--stingray-accent) !important; }

/* Posters: rounded, with the TV's highlight frame */
.cardScalable, .cardImageContainer, .cardContent, .listItemImage { border-radius: 0.6em; }
.card:focus .cardBox, .card:hover .cardBox .cardScalable, .card.show-focus:focus .cardBox { box-shadow: 0 0 0 3px var(--stingray-accent) !important; border-radius: 0.65em; }
.cardOverlayContainer { border-radius: 0.6em; }
.cardOverlayButton-hover:hover, .cardOverlayFab-primary { background-color: var(--stingray-accent) !important; }
.listItem:hover, .listItem:focus { background-color: var(--stingray-accent-soft) !important; }

/* Details page: title in the accent, like the TV's details screen */
.itemName.infoText.parentNameLast, .detailPagePrimaryContainer .itemName { color: var(--stingray-text); }
.detailButton:hover .detailButton-content, .detailButton:focus .detailButton-content { background-color: var(--stingray-accent-soft) !important; color: var(--stingray-accent) !important; }
.itemDetailPage .itemMiscInfo-primary .starRatingContainer .material-icons { color: var(--stingray-accent) !important; }

/* Video player's on-screen controls */
.videoOsdBottom .osdTextContainer, .videoOsdBottom .osdTimeText { color: var(--stingray-text); }
.osdPositionSlider::-webkit-slider-thumb { background: var(--stingray-accent) !important; }

/* Scrollbars */
::-webkit-scrollbar-thumb { background: var(--stingray-accent-line); border-radius: 6px; }
::-webkit-scrollbar-track { background: transparent; }
* { scrollbar-color: var(--stingray-accent-line) transparent; }
""";
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexPattern();
}
