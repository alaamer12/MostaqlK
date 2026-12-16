# UI & Animation Architecture

> Layout separation, component rules, token-only color authority, and binding animation-safety laws.
> Reusable unit inventory: [`../UNITS.md`](../UNITS.md). Styling tokens: [`styling-architecture.md`](styling-architecture.md). Per-OS conventions: [`cross-platform-architecture.md`](cross-platform-architecture.md).

## 1. Animation Safety (Binding Rules 1–7)

Derived from postmortem dump evidence ([`../postmortems/index.md`](../postmortems/index.md)) where per-frame transform allocations released on the CLR finalizer thread or exceptions escaping WinUI callbacks caused uncatchable `0xC000027B` process kills:

1. **No perpetual transform loops while ambient-suspended:** Every timer/animation loop must check `MotionPreferences.IsReducedMotionRequested` (which includes `IsAmbientMotionSuspended` when hidden to tray) and park cleanly.
2. **One-shots must be finite and abortable:** Use `AbortAnimation` / `FinishCurrentTransition`; never chain infinite one-shots.
3. **Prefer compositor properties & single reused transforms:** `TransformReuseMapping` mutates one `CompositeTransform` per WinUI element. Composition-thread animations (`SourceMorphTransition` via `CompositionEllipseGeometry.Radius`, `PipelineRadar` via `RotationAngleInDegrees`, `ContentSettle` via `Visual.Offset`) avoid managed per-frame loops; never animate feed-item opacity during a reveal (causes ghosting).
4. **Long-idle proof before UI release:** Verify `heartbeat.log` `finalizePending` remains flat/draining (`FinalizerFloodPolicy`) with zero `0xC000027B` events.
5. **Grep gate on transform helpers:** No unguarded `TranslateToAsync`/`ScaleToAsync`/`RotateToAsync`/`FadeToAsync`/`Storyboard` in `UI/` or `Features/`.
6. **`TickerGuard.Run` is mandatory:** Every `IDispatcherTimer.Tick` and `Animation.Commit` callback runs inside `TickerGuard.Run` (`TestTickerCallbacksAreGuarded` fails the build otherwise).
7. **Owned native resources in `catch`:** Acquire/dispose composition objects deterministically on failure and reset state flags (`TestNativeObjectCatchesAreBoundAndLogged`).

## 2. Layout & Component Discipline

- **Content-driven sizing (fluid rows):** Never put fixed `HeightRequest` on text-bearing cards or `ItemSizingStrategy="MeasureFirstItem"` on variable-height `CollectionView` lists.
- **Text modes:** Main Arabic content defaults to `WordWrap`; compact fields use `TailTruncation` or `TruncatingLabel`; unbroken URLs/handles use `CharacterWrap`.
- **Error slot (`LabelWithSubText`):** Primary text binds `ExternalMessage`, collapsed `SubText` binds nullable `FixMessage`.
- **Skeleton pairing & shared ticker:** Loading states pair 1:1 with `ShimmerBox` skeletons driven by a single gated 33ms dispatcher ticker, never per-card async loops.
- **No runtime `ImageSource` swapping:** Toggle visibility of pre-baked icons rather than reassigning `Button.ImageSource` dynamically.
- **Read model separation (`SourceFeedStore`):** The MAUI UI render loop reads immutable lock-free `FeedSnapshot` memory (`Provisional` / `Confirmed` / `Stale` / `Broken`) and never queries SQLite on the click/render path.
- **Color authority:** Every XAML color binds `{DynamicResource <Token>}` fed by `NeutralTokenSet` (`ThemeTokens`) and `BrandPalette`; inline hexes, named colors, and color `AppThemeBinding` are banned and checked by `ParserTests`.
