# Media, Typography & Asset Architecture

> Typefaces, icon generation pipelines, banners, splash screens, and WebP asset optimization across MAUI and Web.
> Related: [`ui-architecture.md`](ui-architecture.md) · [`styling-architecture.md`](styling-architecture.md).

## 1. Typography

- **MAUI Client (`apps/maui/Resources/Fonts/`):** **Tajawal** (`400`, `500`, `700`, `800` TTF faces fixed via `fix_missing_tajawal_fonts.py`) provides full Arabic glyph coverage (OpenSans lacks Arabic), paired with system clean grotesque numerals.
- **Astro Web (`apps/web/public/`):** Self-hosted WOFF2 subsets of **El Messiri Variable** and **Almarai** (400/700) using `font-display: optional` and three preloaded Arabic faces to preserve zero CLS.

## 2. Icons & Raster Rules (`AppIcon` + `SourceGlyphImage`)

- **Zero Unicode Emojis in UI:** Raw emoji characters are prohibited in XAML/C# (`apps/maui/tools/find_unicode_icons.py` verifies zero hits).
- **Pre-baked SVG/PNG Pipeline (`manage_icons.py`):** FontAwesome vector icons are converted to fill-only geometry (annulus/filled shapes, never stroked arcs that MAUI Resizetizer drops) and pre-tinted per tier (`slate`, `white`, `blue`, `green`, `red`).
- **Source Rail Artwork (`SourceGlyphImage`):** `icon_mostaql.svg` and `icon_nafezly.svg` store transparent-hole white vector geometry only; runtime brand backgrounds paint dynamically from `BrandTokens` so source morphs re-tint icons cleanly.

## 3. Special Media & Packaging Guards

- **Excluded from Resizetizer (`apps/maui/MostaqlK.csproj`):** `logo.png`, `banner_*.png` (364×180 exact Windows toast heroes), `Tray/*.ico`, and `Resources/Images/Analysis/*.png` (large v4 key-offer/key-blocked references) are copied verbatim rather than resampled.
- **Single-File Extraction Pin (`BundleExtractionGuard`):** Windows portable single-file builds pin extracted font/icon/`.mui` handles against `%TEMP%` eviction.
- **Web Asset Pipeline (`apps/web`):** Responsive WebP images generated via `sharp` (`recover-assets.mjs`) and deterministic SVG/PNG brand assets (`generate-brand-assets.mjs`), prohibiting inline `data:image` Base64 payloads in HTML/source.
