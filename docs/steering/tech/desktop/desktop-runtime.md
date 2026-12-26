# Windows Desktop Runtime & Platform Integration

> Desktop-specific WinUI / Win32 infrastructure in
> `apps/desktop/Platforms/Windows/`.
> Postmortem investigations behind these guards:
> [`../../../postmortems/index.md`](../../../postmortems/index.md).

## 1. Startup, Single-Instance & Bundle Guards

> **Portable single-file release mode is DEPRECATED.** `PublishSingleFile`
> extraction to
> `%TEMP%\.net\` is evicted by OS temp maintenance → hours-in native crash
> (`0xC0000005` in `Microsoft.UI.Xaml.dll`); the mitigations below reduce but
> do not remove
> the risk. `release-windows.ps1` accepts only `-Type Directory`; the GitHub
> release ships a
> zip of the publish folder. Postmortems:
> [`../../../postmortems/windows-single-file-portable-postmortem.md`](../../../postmortems/windows-single-file-portable-postmortem.md),
> [`../../../postmortems/windows-single-file-temp-eviction-and-native-crash-handling.md`](../../../postmortems/windows-single-file-temp-eviction-and-native-crash-handling.md).
> The guards below stay in the binary: they are inert under the directory
> layout and remain
> the safety net if a single-file build is ever produced manually.

- **Launcher-shim publish layout (`apps/desktop/launcher/`):** the shipped
  directory build is reorganized at release time into `MostaqlK.exe` (a ~220 KB
  native Win32 shim, `launcher.cpp` built by `build-launcher.ps1` via
  MSVC/`vcvars64`) at the root plus the entire flat publish payload under
  `app\`. This is the only way to present "one exe at the root" — the flat tree
  itself cannot be split into subfolders because the apphost, WinRT activation,
  and `.mui` resolution all probe relative to the exe's own directory. The shim
  forwards the command line verbatim to `app\MostaqlK.exe` (quoting preserved),
  sets the child working directory to `app\`, waits, and propagates the exit
  code; it is windowless (`SUBSYSTEM:WINDOWS`) and shows a `MessageBoxW` error
  if the payload is missing.
  `AppContext.BaseDirectory`/`Environment.ProcessPath` inside the real app
  resolve to `app\`, so the watchdog, `AppInstance` key, `AppPaths`, resources,
  and MUI folders all behave exactly as in the flat layout — verified
  end-to-end (args forwarded, `Application.Start` reached, watchdog spawned
  from `app\MostaqlK.exe`).
- **`NativeSplashScreen`:** Pure Win32 GDI window painted on a dedicated STA
  thread in `< 20ms` until the WinUI window activates.
- **`BundleExtractionGuard`:** Because `.NET` single-file apphost extracts
  loose assets (`icon_*.png`, Tajawal `.ttf`, WinUI `.pri`/`.mui`) into
  `%TEMP%` *before* managed code runs, `PinDirectory` opens non-delete
  `FileShare.Read` handles (up to 8192) on the
  `Microsoft.WindowsAppRuntime.dll` directory so OS temp cleaners cannot evict
  running assets.
- **Locale Folder Preservation:** `SatelliteResourceLanguages=ar` prunes `.NET`
  satellites only; Windows App SDK `en-US\Microsoft.ui.xaml.dll.mui` must
  remain next to the executable or directory-publish builds fail-fast with
  `0x80004002` / `0xC000027B`.
- **Windows App SDK Pin:** Pinned to `1.7` (`Directory.Packages.props`) due to
  the `1.8` unpackaged `OnApplyTemplate` resource-resolution crash.

## 2. Watchdog, Heartbeat & Post-Mortem Forwarding

- **`AppWatchdog` & `ExitIntent`:** Spawns `MostaqlK.exe --watchdog <pid>`
  watching `Local\MostaqlK[.Canary].App.CleanExit.<pid>`. Relaunches with
  `--silent-start --supervised` on uncatchable WinUI fail-fasts (`0xC000027B` /
  `0xC0000409`), capped at 5 restarts in 30 minutes and suppressed on
  intentional Quit, Windows shutdown, debugger attach, or
  `MOSTAQLK_NO_WATCHDOG=1`.
- **`ProcessHeartbeat` & `FinalizerFloodPolicy`:** Samples memory/GC/finalizer
  backlog every 2 minutes; triggers edge-latched `Heartbeat.FinalizerFlood`
  when sustained `finalizePending >= 4000` drains `< 50%`.
- **`NativeCrashForwarder`:** Packages WER minidumps
  (`%LocalAppData%\CrashDumps`, `pending-crashes/*.json`) + day logs with loop
  clustering (`CrashCauseDigest`) to Sentry on next launch.

## 3. Tray, Toasts & WebView2 WAF Mint

- **`TrayIconService`:** Always reads `ActivePipeline` dynamically
  (`Pause`/`Resume`/`Check now`/recent items/`Settings`/`Quit`). Window close
  hides to tray unless Quit is invoked (`CloseBehaviorService`).
- **`WindowsToastSender`:** Stamps `sourceId` + branded hero banner
  (`banner_*.png`) on every individual or grouped toast; activation morphs to
  that source first (`SourceMorph.ApplyOptimistic`) and ignores clicks lacking
  `sourceId`.
- **`WebView2TokenMint` (`Platforms/Windows/WebView2TokenMint.cs`):** Uses the
  OS WebView2 C#/WinRT projection with hidden `navigator.webdriver` to mint
  `aws-waf-token` on `/u/` routes for `MostaqlWafTokenProvider` (measured
  `0.5–3.0s`).
