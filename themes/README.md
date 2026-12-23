# Stingray community themes

Stingray downloads `index.json` from this folder (Settings > Stingray > Get More Themes). Anyone can add a
theme with a pull request.

## Adding a theme

Add an entry to the `themes` list in `index.json`:

```json
{
  "id": "my-theme",
  "name": "My Theme",
  "author": "your name",
  "description": "One sentence about the look.",
  "background": "#101318", "panel": "#1A1E26", "accent": "#12A6DC", "text": "#FFFFFF", "subText": "#9AA3AE",
  "dialog": "#1A1E26", "itemBackground": "#1A1E26", "progress": "#12A6DC",
  "layout": "estuary"
}
```

| Field | Meaning |
|---|---|
| `id` | Lowercase letters, digits and `-`, up to 40 characters. Must be unique. |
| `name`, `author`, `description` | Shown in the theme list. |
| `background` | Screen background. |
| `panel` | Menu panel and side panels. |
| `accent` | Highlight colour: focus, progress, headings. |
| `text`, `subText` | Main and secondary text. Keep them readable on `background` and `panel`. |
| `dialog` | Dialog background. |
| `itemBackground` | Background of poster tiles before the image loads. |
| `progress` | Watched-progress bars. |
| `layout` | Optional home layout to switch to: `estuary`, `estuaryright`, `embuary`, `horizon` (Arctic), `nox` (Aeon Nox) or `bingie`. |

All colours are `#RRGGBB`. Stingray skips entries that don't follow this format. Themes are colours and a
layout choice only; they can't run code.

Light themes don't work well yet: many screens assume light text on a dark background.
