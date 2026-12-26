# Media, Typography & Asset Architecture

> Arabic-first typography, fill-only icon pipelines, platform-gated raster/tray
> assets, channel-distinct mobile icons, single-file extraction safety, and Web
> image delivery.
> Related: [`ui-architecture.md`](ui-architecture.md) ·
> [`styling-architecture.md`](styling-architecture.md) ·
> [`cross-platform-architecture.md`](cross-platform-architecture.md) ·
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. Typography Delivery

- **MAUI Hosts (`apps/desktop`, `apps/mobile` via `MostaqlK.Maui.Shared`):**

  **Tajawal** (`400`, `500`, `700`, `800` TTF weights verified by
  `fix_missing_tajawal_fonts.py`) provides full Arabic glyph coverage (OpenSans
  lacks Arabic), paired with clean grotesque tabular/Western numerals inside
  BiDi-isolated spans.
- **Astro Web (`apps/web/public/`):** Self-hosted WOFF2 subsets of **El Messiri
  Variable** and **Almarai** (`400`/`700`) loaded with `font-display: optional`
  and three preloaded Arabic font faces to guarantee zero CLS.

---

## 2. Vector Icons & Brand Artwork (`AppIcon` + `SourceGlyphImage`)

- **Zero Unicode Emojis in UI:** Raw emoji codepoints are prohibited in XAML,
  Razor, and C# (`apps/desktop/tools/find_unicode_icons.py` enforces zero
  hits).
- **Pre-Baked Fill-Only SVG/PNG Pipeline (`manage_icons.py`):** MAUI
  Resizetizer drops stroked SVG arcs; therefore all FontAwesome icons compile
  into fill-only compound geometry and pre-tinted tier variants (`slate`,
  `white`, `blue`, `green`, `red`).
- **Source Rail Artwork (`SourceGlyphImage`):** `icon_{source}.svg`
  (`icon_mostaql.svg`, `icon_nafezly.svg`) holds transparent-hole white vector
  geometry only; runtime brand backgrounds tint dynamically from `BrandTokens`
  during `SourceMorphTransition` (`BrandIconContract` enforces one SVG per
  `ISourceModule`).
- **Admin Icons (`apps/admin`):** `Blazicons.Lucide` sealed behind
  `AdminIcon.razor`.

---

## 3. Host-Scoped Assets, Packaging & Extraction Guards

- **Strict Asset Isolation (Wave-2 Fix across
  [`MostaqlK.Desktop.csproj`](../../apps/desktop/MostaqlK.Desktop.csproj) and
  [`MostaqlK.Mobile.csproj`](../../apps/mobile/MostaqlK.Mobile.csproj)):**
  - **Desktop-only assets (`apps/desktop`):** `Tray/*.ico` (currently leaked
    into Android/iOS via unconditional `<EmbeddedResource>`), `banner_*.png`
    (364×180 Windows toast heroes), Windows `logo.png`, and
    `Resources/Images/Analysis/*.png` (excluded from Resizetizer resampling).
  - **Mobile-only channel artwork (`apps/mobile`):** Distinct `MauiIcon` and
    `MauiSplashScreen` per channel (`stable` vs. `canary` badge) selected by
    `$(Channel)` so `com.mostaqlk` and `com.mostaqlk.canary` are visually
    unmistakable side-by-side.
- **Bundle Extraction Pin (`BundleExtractionGuard`):** Retained safety net for
  single-file builds — portable release mode is deprecated (directory publish
  only); see `docs/steering/tech/desktop/desktop-runtime.md` §1 and
  `windows-single-file-temp-eviction-and-native-crash-handling.md`.
- **Astro Web Asset Pipeline (`apps/web`):** Build-time responsive WebP
  generation via `sharp` (`recover-assets.mjs`, `generate-brand-assets.mjs`)
  with explicit `width`/`height` attributes; inline `data:image` Base64 URIs in
  HTML/templates are banned.
