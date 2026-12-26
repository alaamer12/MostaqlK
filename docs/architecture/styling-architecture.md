# Styling & Visual Identity Architecture

> Two-axis identity system (`data-source` hue × light/dark theme), token
> authorities, source morphing, and state-color separation.
> Visual reference hub: [`../../design/index.md`](../../design/index.md) ·
> [`../../design/shared/index.md`](../../design/shared/index.md).

## 1. Two-Axis Identity & State Truth

> **Golden Visual Rule:** *Source color is identity; state color is truth.*

1. **Axis 1 — Source Hue (`--brand`, `--brand-ink`, `--brand-soft`,
   `--brand-on`, `--brand-link`):**
   - **Mostaql:** Light `#2386C8` (ink `#1A6DA6`, soft `#EFF6FB`, on `#FFFFFF`)
     · Dark `#5CA8DE` (ink `#5CA8DE`, soft `rgba(92,168,222,0.14)`, on
     `#0B1C2A`).
   - **Nafezly:** Light `#FFA200` (ink `#9A6100`, soft `#FFF4DE`, on `#3A2A00`)
     · Dark `#FFB84D` (ink `#FFB84D`, soft `rgba(255,184,77,0.14)`, on
     `#2A1D00`). *Note: `#0194fe` was rejected as indistinguishable from
     Mostaql blue at badge scale.*
   - **AA Contrast Guard:** Always use `--brand-ink` (never raw `--brand`,
     especially Nafezly orange) for small text (`<= 14px`) on light surfaces.
2. **Axis 2 — Theme Value (`Light` / `Dark`):**
   - Neutral surfaces (`NeutralTokenSet` via `ThemeTokens` in MAUI;
     `tokens.css` in prototypes) handle surface, ink, hairline borders, and
     skeleton tones independently of source brand.
3. **State Colors (Invariant Across Sources):**
   - **Positive / Enriched / Healthy:** Green (`#2E9E6B` light / `#4FBF8C` dark)
   - **Pending / Warning:** Amber (`#D97706` / `#FBBF24`)
   - **Failed / Danger:** Red (`#DC2626` / `#F87171`)
   - **Analytical Indices (Winnability Score & Rival Threat D66/D67):** Must
     NEVER reuse green/amber/red state colors — tint strictly along the
     `--brand` scale.

## 2. Source Morph & Mount Settle Mechanics

- **Desktop Native (`SourceMorphTransition.Windows.cs`):** Captures a
  pre-quiesced old frame, clips the live compositor visual using
  `CompositionEllipseGeometry.Radius` animated outward (`500ms` source morph /
  `400ms` theme morph, ease-in-out) with a 3px `ShapeVisual` orbit ring + outer
  glow fading over the final 25%. Falls back to opacity crossfade or instant
  swap under `MotionPreferences.IsReducedMotionRequested`.
- **Card Mount Settle (`ContentSettle`):** Transform-only `Visual.Offset` 8px
  rise (`340ms`, `50ms` stagger, capped at `600ms`) after reveal completion —
  never animate opacity of cards during reveal.
- **Web (`apps/web`):** Six-layer SCSS cascade (`_values.scss` ->
  `_tokens.scss` -> `_vocabulary.scss` -> `system/` -> `features/` ->
  `global.scss`) completely independent of MAUI.
