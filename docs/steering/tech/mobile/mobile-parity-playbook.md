# Mobile Engineering & Visual Parity Playbook (`Android / iOS MAUI`)

> Engineering architecture and automated pixel-parity workflow for the Mobile
> edition (versions & channels:
> [`../../../releases.md`](../../../releases.md)).
> Design mockups & 390×844 gallery:
> [`../../../../design/surfaces/mobile/index.md`](../../../../design/surfaces/mobile/index.md).

## 1. Mobile Navigation & Layout Architecture

- **`ShellDestinations` (`_ShellDestinations.Mobile.cs`):** Resolves a 4-tab
  RTL `TabBar` (`الرئيسية`, `المشاريع`, `البحث`, `المزيد`) bound to pre-baked
  raster icons (`PlatformSelect.For<Func<ImageSource>>()` using
  `ImageSource.FromFile` inside APK/IPA bundles).
- **Layout Barrels (`Features/*/Views/Layouts/*MobileLayout.xaml`):** Host
  pages (`MainWindowPage`, `ProjectDetailsPage`, `SettingsPanel`, `AboutPage`,
  `OnboardingPage`, `ProfilePage`, `ProjectCard`) inject touch layouts
  inheriting the host `BindingContext`.
- **Android Platform Mappers
  (`Platforms/Android/PlatformServiceRegistration.cs`):**
  - `RemoveNativeInputUnderlines()` clears Material
    `EditText`/`Editor`/`SearchBar` underlines so custom capsule styling
    renders cleanly.
  - `SetBottomNavVisibility(...)` hides `BottomNavigationView` when
    `Shell.TabBarIsVisible="False"` on pushed detail screens
    (`ProjectDetailsMobileLayout` uses a pinned `82,*,76` grid for sticky CTA
    bar).
- **Android WAF & Crypto Posture:** `AndroidWebViewTokenMint` (`ADR-0018`)
  handles `/u/` WAF bootstrap (unverified on physical hardware; degrades
  honestly to `waf_challenge`); `_SecretProtector.Mobile.cs` provides AES-GCM
  software protection (`IsHardwareBacked = false`).

## 2. Intent Extra & Debug Launch Flags (`StartupArguments`)

Android `adb shell am start` intent extras (`-e <key> <val>`) project
identically to desktop `--key=value` CLI flags via
`_StartupArguments.Mobile.cs`:

- `--default-page=<dashboard|projects|search|more|project-details|onboarding|profile|about|terms|privacy>`
- `--theme=<light|dark>` · `--design-data=1` · `--project-id=<id>`
- Deep-state flags: `--more-opened`, `--more-closed`,
  `--more-bottomsheet-visible`, `--search-keyword-chosen`,
  `--search-manual-input`, `--search-sort-sheet`, `--search-drawer`,
  `--search-drawer-sheet`, `--search-no-results`.

## 3. Automated Visual Parity Pipeline (`apps/desktop/tools/`)

- **Baseline Capture:** Playwright renders mobile mockups under
  [`../../../../design/surfaces/mobile/pages/`](../../../../design/surfaces/mobile/pages/)
  at `360×735` (`device_scale_factor = 3.0` -> `1080×2206 px`).
- **Device Capture & Crop:** `run_visual_parity_tests.py` runs
  `adb exec-out screencap -p` and crops OS status/nav chrome
  `(0, 64, 1080, 2270)` to match the exact `1080×2206` canvas.
- **Scoring (`compare_images.py` / `image_similarity.py`):** Evaluates 11×11
  Gaussian SSIM, 4×4 regional grids (`270×551` cells), CIELAB K-means palette
  similarity (`>= 0.997`), and diff heatmaps.
- **Unicode Emoji Guard:** `find_unicode_icons.py` enforces zero raw Unicode
  emojis across XAML/C#; `manage_icons.py` generates pre-tinted vector/raster
  icon variants.
