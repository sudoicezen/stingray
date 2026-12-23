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

    /// <summary>The stylesheet. Colours, shapes and highlights only: nothing is hidden or moved, so nothing can go missing.</summary>
    public static string Css(WebThemeColours c)
    {
        var accentSoft = Rgba(c.Accent, 0.18);
        var accentMid = Rgba(c.Accent, 0.35);
        var accentLine = Rgba(c.Accent, 0.6);
        var accentGlow = Rgba(c.Accent, 0.14);
        var panelGlass = Rgba(c.Panel, 0.94);
        var shade = Rgba(c.Background, 0.88);
        return $$"""
/* Stingray for Jellyfin's web app: theme "{{c.Name}}". Served by the Stingray Server plugin. */
:root {
  --stingray-bg: {{c.Background}};
  --stingray-panel: {{c.Panel}};
  --stingray-accent: {{c.Accent}};
  --stingray-accent-soft: {{accentSoft}};
  --stingray-accent-mid: {{accentMid}};
  --stingray-accent-line: {{accentLine}};
  --stingray-text: {{c.Text}};
  --stingray-subtext: {{c.SubText}};
}

/* Page: the TV's dark backdrop with a soft glow of the accent, as on Stingray's home screen */
html, body, .skinBody { background: var(--stingray-bg) !important; }
.backgroundContainer, .mainAnimatedPages, .skinBody {
  background:
    radial-gradient(1200px 700px at 0% 0%, {{accentGlow}}, transparent 65%),
    radial-gradient(900px 600px at 100% 100%, {{Rgba(c.Accent, 0.07)}}, transparent 60%),
    linear-gradient(180deg, var(--stingray-panel) 0%, var(--stingray-bg) 45%) fixed !important;
}
.backgroundContainer.withBackdrop { background: {{shade}} !important; }
body { color: var(--stingray-text); }
.fieldDescription, .secondaryText, .cardText-secondary, .listItemBodyText-secondary, .itemMiscInfo, .sectionTitle-sub { color: var(--stingray-subtext) !important; }

/* Header: a solid panel with an accent line, the current page in the accent */
.skinHeader, .skinHeader.semiTransparent, .skinHeader-withBackground, .MuiAppBar-root {
  background: {{panelGlass}} !important;
  border-bottom: 2px solid var(--stingray-accent) !important;
  box-shadow: 0 4px 24px rgba(0, 0, 0, 0.45) !important;
}
.headerButton.MuiButton-root, .headerTabs .emby-tab-button { border-radius: 0.6em !important; color: var(--stingray-text) !important; }
.headerButton.MuiButton-root:hover, .headerButton.MuiButton-root:focus-visible { background: var(--stingray-accent-soft) !important; }
.headerButton.MuiButton-root.Mui-selected, .headerButton.MuiButton-root[aria-current="page"], .emby-tab-button-active {
  color: var(--stingray-accent) !important;
  box-shadow: inset 0 -3px 0 var(--stingray-accent) !important;
}
.headerButton .MuiSvgIcon-root, .headerButton .material-icons { color: var(--stingray-accent); }
.MuiPaper-root, .MuiMenu-paper, .MuiDrawer-paper, .mainDrawer, .dialog, .actionSheet, .actionSheetContent, .formDialogHeader, .formDialogFooter {
  background-color: var(--stingray-panel) !important;
  color: var(--stingray-text) !important;
}
.MuiMenuItem-root:hover, .MuiMenuItem-root.Mui-selected, .MuiListItemButton-root.Mui-selected, .navMenuOption-selected, .navMenuOption:hover {
  background-color: var(--stingray-accent-soft) !important;
}
.MuiListItemButton-root.Mui-selected .MuiListItemIcon-root, .navMenuOption-selected .navMenuOptionIcon { color: var(--stingray-accent) !important; }
.navMenuOption { border-radius: 0.6em; margin: 0.1em 0.4em; }

/* Row titles: the accent bar of the TV's menu */
.sectionTitle, .sectionTitle-cards {
  border-left: 4px solid var(--stingray-accent);
  padding-left: 0.6em !important;
  margin-left: 0 !important;
  font-weight: 600 !important;
  letter-spacing: 0.02em;
  color: var(--stingray-text) !important;
}
/* A title that carries the page's own left gap keeps it, with the bar inside it */
.sectionTitle.padded-left { margin-left: 3.3% !important; }
.sectionTitleTextButton { background: transparent !important; border: 0 !important; }
.sectionTitleTextButton:hover .sectionTitle, a.sectionTitleTextButton:hover, .sectionTitleTextButton:hover .material-icons { color: var(--stingray-accent) !important; }

/* Posters: rounded, lifted, with the TV's highlight ring */
.cardScalable, .cardImageContainer, .cardContent, .cardOverlayContainer, .blurhash-canvas { border-radius: 0.8em !important; }
.cardScalable { box-shadow: 0 6px 18px rgba(0, 0, 0, 0.45); transition: transform 0.15s ease, box-shadow 0.15s ease; }
.card:hover .cardScalable, .card:focus .cardScalable, .card.show-focus:focus .cardScalable {
  transform: translateY(-4px);
  box-shadow: 0 0 0 3px var(--stingray-accent), 0 10px 28px rgba(0, 0, 0, 0.6) !important;
}
.cardText-first, .cardText-first a { color: var(--stingray-text) !important; }
.card:hover .cardText-first, .card:hover .cardText-first a { color: var(--stingray-accent) !important; }
.cardOverlayFab-primary, .cardOverlayButton-hover:hover { background-color: var(--stingray-accent) !important; color: #fff !important; }
/* Tiles without a picture (Live TV, channels): the panel with the icon in the accent, not a flat colour */
.defaultCardBackground, .defaultCardBackground1, .defaultCardBackground2, .defaultCardBackground3, .defaultCardBackground4, .defaultCardBackground5 {
  background: linear-gradient(135deg, var(--stingray-panel), var(--stingray-bg)) !important;
}
.cardImageIcon { color: var(--stingray-accent) !important; opacity: 0.9; }

/* Accent: progress, counts, ticks, sliders, focus */
.itemProgressBarForeground, .playbackProgress > div, .MuiLinearProgress-bar { background-color: var(--stingray-accent) !important; }
.countIndicator, .playedIndicator, .indicator.countIndicator { background-color: var(--stingray-accent) !important; }
.emby-checkbox:checked + span + .checkboxOutline, .emby-checkbox:checked + .checkboxLabel + .checkboxOutline { background-color: var(--stingray-accent) !important; border-color: var(--stingray-accent) !important; }
.emby-slider::-webkit-slider-thumb, .osdPositionSlider::-webkit-slider-thumb { background: var(--stingray-accent) !important; }
.emby-slider::-moz-range-thumb { background: var(--stingray-accent) !important; }
.emby-slider-background-lower, .mdl-slider-background-lower { background-color: var(--stingray-accent) !important; }
.emby-input:focus, .emby-textarea:focus, .emby-select-withcolor:focus { border-color: var(--stingray-accent) !important; box-shadow: 0 0 0 1px var(--stingray-accent); }
.paper-icon-button-light:hover:not(:disabled), .emby-scrollbuttons-button:hover { color: var(--stingray-accent) !important; }
a:not(.emby-button):not(.cardImageContainer):hover { color: var(--stingray-accent); }

/* Buttons: outlined panels that fill with the accent, like the TV's buttons */
.emby-button.raised:not(.button-submit), .MuiButton-outlined {
  background: var(--stingray-panel) !important;
  border: 1px solid var(--stingray-accent-line) !important;
  border-radius: 0.6em !important;
  color: var(--stingray-text) !important;
}
.emby-button.raised:not(.button-submit):hover, .emby-button.raised:not(.button-submit):focus { background: var(--stingray-accent-mid) !important; }
.button-submit, .emby-button.raised.button-submit, .MuiButton-containedPrimary { background: var(--stingray-accent) !important; color: #fff !important; border-radius: 0.6em !important; }
.detailButton:hover .detailButton-content, .detailButton:focus .detailButton-content { background-color: var(--stingray-accent-soft) !important; color: var(--stingray-accent) !important; }

/* Lists and the details page */
.listItem { border-radius: 0.6em; }
.listItem:hover, .listItem:focus { background-color: var(--stingray-accent-soft) !important; }
.detailPagePrimaryContainer .itemName, .itemName.infoText { color: var(--stingray-text); }
.detailPageContent .sectionTitle { border-left-color: var(--stingray-accent); }
.itemMiscInfo .starRatingContainer .material-icons, .starIcon { color: var(--stingray-accent) !important; }

/* Video player's controls */
.videoOsdBottom { background: linear-gradient(0deg, {{Rgba(c.Background, 0.9)}}, transparent) !important; }

/* Scrollbars */
::-webkit-scrollbar-thumb { background: var(--stingray-accent-line); border-radius: 6px; }
::-webkit-scrollbar-track { background: transparent; }
* { scrollbar-color: var(--stingray-accent-line) transparent; }
""";
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexPattern();
}
