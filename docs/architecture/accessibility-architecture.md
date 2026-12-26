# Accessibility & Sensory Adaptation Architecture

> Sensory comfort, visual contrast, typographic legibility, cognitive density,
> permission autonomy, and assistive navigation across Desktop, Mobile, Admin,
> and Web.
> Related: [`ui-architecture.md`](ui-architecture.md) ·
> [`styling-architecture.md`](styling-architecture.md) ·
> [`display-architecture.md`](display-architecture.md) ·
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. Philosophy: Accessibility as User Empowerment

Accessibility in MostaqlK covers more than screen-reader markup: it protects
visual comfort during long monitoring sessions, prevents motion-triggered
discomfort or WinUI crashes, preserves strict user autonomy over permissions
and alerts, and guarantees full Arabic RTL keyboard/touch operability.

---

## 2. Visual Adaptation & Contrast Tiers

| Capability                      | Desktop & Mobile (`apps/desktop`, `apps/mobile`)                                                                          | Admin (`apps/admin`)                                          | Web & Academy (`apps/web`)                                                                     |
| ------------------------------- | ------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| **Theme Modes**                 | Light & Dark via `NeutralTokenSet` (`ThemeTokens`) + `{DynamicResource}` (zero hardcoded hexes, zero `AppThemeBinding`)   | MudBlazor `AdminTheme` Light/Dark tokens (`Calm Sea` palette) | SCSS 6-layer cascade (`_tokens.scss`) Light/Dark + high-contrast CSS tokens                    |
| **Brand Text AA Guard**         | Small text (`<= 14px`) MUST bind `--brand-ink` (e.g., Nafezly `#9A6100` on light `#FFF4DE`, never raw `#FFA200` orange)   | Same `--brand-ink` / MudBlazor contrast tokens                | `>= 4.5:1` normal text, `>= 3:1` large text & UI controls (verified by `@axe-core/playwright`) |
| **Eye-Comfort / High-Contrast** | Planned Wave 3: optional High-Contrast preset token set layered over `NeutralTokenSet` without altering state-color truth | Inherited via MudBlazor accessible palette                    | Native `prefers-contrast: more` media query support                                            |

- **State-Color Non-Ambiguity:** Green/Amber/Red state indicators always pair
  color with an `AppIcon` / `AdminIcon` glyph and Arabic text label
  (`LabelWithSubText`) so color-blind users never rely on hue alone.

---

## 3. Typographic Flexibility & Text Scaling

- **Primary Typefaces:** Arabic-first **Tajawal**
  (`packages/MostaqlK.Maui.Shared/Resources/Fonts/`) and **El Messiri /
  Almarai** (`apps/web/public/`) guarantee complete Arabic glyph shaping and
  crisp tabular/grotesque numerals.
- **200% Text Scaling Without Clipping:**
  - Every text-bearing card, `SettingsRow`, and `ProjectCard` uses fluid,
    content-driven sizing (no fixed `HeightRequest` on text containers —
    [`ui-architecture.md`](ui-architecture.md) §2).
  - Compact metadata fields use `TruncatingLabel` / `TailTruncation` with
    explicit tooltip or detail-view expansion so enlarged fonts never collide
    with adjacent badges or action buttons.
- **Reading Comfort:** Optional user font-scale and distraction-free lesson
  reading layout in `apps/web` (`/watch/[slug]`).

---

## 4. Cognitive Density & Touch Ergonomics

- **Host-Appropriate Density:**
  - **Desktop (`apps/desktop`) & Admin (`apps/admin`):** Information-dense
    multi-pane monitoring (`SourceRail` + feed + `PipelineRadar` / analytics
    grid) with collapsible secondary sections and clear visual hierarchy.
  - **Mobile (`apps/mobile`):** Spacious touch-first cards, `>= 44×44dp`
    minimum interactive tap targets on all buttons, chips, `TabBar` items, and
    swipe/filter actions.
- **Zero-Surprise State Clarity:** Loading states render 1:1 `ShimmerBox` /
  `AdminLoadingState` skeletons; failures render non-destructive inline banners
  (`LabelWithSubText` / `AdminStatePanel`) with actionable retry controls
  rather than vanishing content.

---

## 5. User Autonomy & Permission Hygiene

- **No Cold Permission Prompts:** Mobile (`apps/mobile`) must NEVER request OS
  notification permission (`POST_NOTIFICATIONS` on Android 13+ /
  `UNUserNotificationCenter` on iOS) on cold launch. Request permission only
  inside an explicit contextual trigger (Onboarding notification step or
  toggling source alerts ON in Settings).
- **Explicit OS Integration Consent:** Desktop `startup_enabled` (HKCU `Run`)
  and close-to-tray behavior are strictly opt-in or explicitly confirmed
  (`ExitConfirmationBox`), never silently enabled.
- **Zero Autoplay / Unsolicited Popups:** No auto-playing lesson video/audio in
  `apps/web`; no unprompted marketing modals.

---

## 6. Sensory & Motion Protection

- **Reduced Motion Authority:**
  - **MAUI:**
    [`MotionPreferences.IsReducedMotionRequested`](../../packages/MostaqlK.Maui.Shared/UI/PlatformComponents/MotionPreferences.cs) combines OS reduced-motion preferences with `IsAmbientMotionSuspended` (window hidden/minimized to tray). `SourceMorphTransition`, `PipelineRadar`, `ContentSettle`, and `ShimmerBox` immediately degrade to static swaps or pause loops. <!-- markdownlint-disable-line MD013 -->
  - **Web & Admin:** Respect `@media (prefers-reduced-motion: reduce)` across
    transitions, skeleton shimmers, and chart animations.
- **Haptics & Sound:** Touch haptics (`PressableEffect` on Android/iOS) are
  subtle and respect OS haptic settings; notification sounds respect OS
  channel/Do-Not-Disturb settings.

---

## 7. Assistive Navigation & Verification

- **Keyboard & Focus Order:** All Desktop controls, dialogs, and Web/Admin
  interactive elements preserve logical RTL tab order and visible
  `:focus-visible` focus rings (Web FAQ/disclosures remain functional without
  JS).
- **Semantic Accessibility Properties (`AutomationId` & Screen Readers):**
  - Every interactive MAUI control exposes `SemanticProperties.Description` /
    `SemanticProperties.Hint` and a **platform-neutral `AutomationId`** (Wave 2
    fix: eliminate `SettingsRow.cs:911` `DeviceInfo.Current.Platform` branch so
    Desktop and Mobile share clean semantic IDs).
  - Decorative icons (`AppIcon`, `SourceGlyphImage`) set `SemanticProperties` /
    `aria-hidden="true"` when paired with visible text labels.
- **Verification & Gates:**
  - `apps/web`: `@axe-core/playwright` accessibility assertions in Playwright
    E2E (`bun run test:e2e`), wired into
    [`gates-architecture.md`](gates-architecture.md) (Wave 2).
  - `apps/desktop` & `apps/mobile`: Static XAML checks in `MarkupWallGate`
    (Wave 2) for raw controls missing owned accessible wrappers (`AppButton`,
    `AppEntry`, `AppToggle`).
