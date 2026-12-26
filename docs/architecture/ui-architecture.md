# UI & Animation Architecture

> Layout separation, zero-CLS loading skeletons, fluid sizing, token-only color
> authority, and binding animation-safety laws.
> Reusable unit catalog: [`../UNITS.md`](../UNITS.md) · Styling tokens:
> [`styling-architecture.md`](styling-architecture.md) · Accessibility:
> [`accessibility-architecture.md`](accessibility-architecture.md) ·
> Cross-platform layouts:
> [`cross-platform-architecture.md`](cross-platform-architecture.md) · Seams:
> [`seams-architecture.md`](seams-architecture.md).

---

## 1. Animation Safety (Binding Rules 1–7)

Derived from Windows crash-dump postmortems
([`../postmortems/index.md`](../postmortems/index.md)) where per-frame
transform allocations reclaimed on the CLR finalizer thread or exceptions
escaping WinUI callbacks caused uncatchable `0xC000027B` process kills:

1. **No Perpetual Loops While Ambient-Suspended:** Every timer/animation loop
   checks `MotionPreferences.IsReducedMotionRequested` (which includes
   `IsAmbientMotionSuspended` when minimized/hidden to tray) and parks cleanly.
2. **Finite & Abortable One-Shots:** Use `AbortAnimation` /
   `FinishCurrentTransition`; never chain infinite managed one-shots.
3. **Compositor Properties & Reused Transforms Only:** `TransformReuseMapping`
   mutates one `CompositeTransform` per WinUI element. Composition-thread
   animations (`SourceMorphTransition` via `CompositionEllipseGeometry.Radius`,
   `PipelineRadar` via `RotationAngleInDegrees`, `ContentSettle` via
   `Visual.Offset`) avoid managed per-frame allocations; never animate card
   opacity during a reveal (causes ghosting).
4. **Long-Idle Proof Before Release:** Verify `heartbeat.log` `finalizePending`
   remains flat/draining (`FinalizerFloodPolicy`) with zero `0xC000027B` events.
5. **Transform Helper Ban (Wave-2 Gate Closure):** No unguarded
   `TranslateToAsync`, `ScaleToAsync`, `RotateToAsync`, `FadeToAsync`, or
   `Storyboard` calls in `UI/` or `Features/`. *(Audit note: currently
   documented without an active `ParserTests` scan — closed by `MarkupWallGate`
   in [`gates-architecture.md`](gates-architecture.md).)*
6. **Mandatory `TickerGuard.Run`:** Every `IDispatcherTimer.Tick` and
   `Animation.Commit` callback runs inside `TickerGuard.Run`
   (`TestTickerCallbacksAreGuarded`).
7. **Deterministic Native Cleanup:** Own and dispose native composition handles
   inside `catch`, reset caller flags, and log via `InteractionLogger.Fault`
   (`TestNativeObjectCatchesAreBoundAndLogged`).

---

## 2. Layout Stability & Zero-CLS Ergonomics

- **Fluid Content-Driven Sizing:** Never place fixed `HeightRequest` on
  text-bearing cards or `ItemSizingStrategy="MeasureFirstItem"` on
  variable-height `CollectionView` lists — Arabic multi-line titles and skill
  chips vary widely across listings.
- **Zero-CLS Skeletons:**
  - **MAUI (`apps/desktop`, `apps/mobile`):** Loading states pair 1:1 with
    `ShimmerBox` skeletons driven by a single shared 33ms gated ticker (never
    per-card timers).
  - **Admin (`apps/admin`):** Reserve card/chart heights with
    `AdminLoadingState` skeletons; mobile routes lead with data/state panels
    ahead of scope chrome (`ADR-0020`).
  - **Web (`apps/web`):** Preload 3 Arabic font faces
    (`font-display: optional`) and set explicit `width`/`height` /
    `aspect-ratio` on all lesson thumbnails to guarantee zero layout shift.
- **Text Truncation & Error Slots:**
  - Body text defaults to `WordWrap`; compact rows use `TruncatingLabel` /
    `TailTruncation`; URLs/handles use `CharacterWrap`.
  - Error slots bind `LabelWithSubText` (`Primary` = `ExternalMessage`,
    collapsed `SubText` = nullable `FixMessage`).
- **No Runtime `ImageSource` Swapping:** Toggle visibility of pre-baked icons
  rather than mutating `Button.ImageSource` dynamically.

---

## 3. Read-Model Separation & Wrapper Authority

- **Lock-Free Read Model (`SourceFeedStore`):** The MAUI UI render thread reads
  immutable `FeedSnapshot` memory (`Provisional` / `Confirmed` / `Stale` /
  `Broken`) and never executes SQLite queries on click or scroll paths.
- **Color Token Authority:** Every XAML color binds `{DynamicResource <Token>}`
  fed by `NeutralTokenSet` (`ThemeTokens`) and `BrandPalette`. Inline `#HEX`,
  named colors, and color `{AppThemeBinding}` are banned (`ParserTests`
  enforces it).
- **`UNITS.md` Markup Wall:** All UI screens compose owned wrappers
  (`AppButton`, `AppEntry`, `AppToggle`, `AppCard`, `PressableButton`,
  `PressablePicker`, `SettingsRow`, `AdminChartPanel`, `AdminIcon`) rather than
  raw MAUI or `<Mud*>` controls (existing raw-control debt tracked for Wave-3/4
  burn-down in [`seams-architecture.md`](seams-architecture.md)).
