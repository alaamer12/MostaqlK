# Post-Mortem: Directory Publish Crash Trio (WAS 1.8 / Crash-Forwarder Loop / Stale AppWindow Exit)

**Date:** 2026-12-15
**Build under test:** `1.0.4.dev122+80a08fa` (branch `audit/json-null-keys`, worktree `MostaqlK-json-keys`)
**Deployed artifact:** `E:\Games\publish` (Directory publish, `win-x64`, unpackaged)
**Status:** All three crashes fixed, verified live, deployed.

---

## 1. Incident Overview

A Directory-mode publish of MostaqlK crashed repeatedly in production use at `E:\Games\publish`. Investigation with `dotnet-dump analyze` on `%LocalAppData%\CrashDumps\` minidumps, the per-version logs under `%LocalAppData%\MostaqlK\<version>\log\`, and Event Log faulting-module data revealed **three independent defects**, each producing a different fatal signature. A fourth defect (Release-only compile break) was found while producing the fixed build.

| # | Symptom | Exception / Code | Root cause | Fix commit |
|---|---------|------------------|------------|------------|
| 1 | Crash ~2 min after every launch | `COMException 0x80073B01` → stowed `0xC000027B` in `Microsoft.UI.Xaml.dll!OnApplyTemplate` | Windows App SDK **1.8** resolved transitively by the updated .NET 10 MAUI workload; 1.8's unpackaged MUI resource-resolution regression | `ff41365` |
| 2 | Permanent crash loop after ≥2 recorded crashes | `InvalidOperationException` in `NativeCrashForwarder.LoadBacklog` | `OrderByDescending` on `UtcTimestamp` brand (not `IComparable`) | `87a7cb1` |
| 3 | Fatal crash when choosing "Exit" in close-confirm dialog | `0xE0434352` → `0xC000041D` (CLR fatal in window proc) | `AppWindow.Destroy()` on a stale `AppWindow` captured at window setup | `80a08fa` |
| 4 | Release build of `MostaqlK.Runtime` failed CS1026 | Unbalanced parens in `#if/#else` initializer | `FeedTrace.Enabled` shared an opener across configurations | `290e029` |

---

## 2. Bug 1 — Windows App SDK 1.8 Resource-Loader Crash

### Symptoms

- Published app (Directory **and** Portable, **every** publish mode) crashed minutes after launch.
- Event Log: `0xC000027B` (`STATUS_STOWED_EXCEPTION`) fail-fast; managed chain shows `COMException 0x80073B01` — *"The resource loader cache doesn't have loaded the requested MUI entry"* — inside `OnApplyTemplate` during XAML layout measure.
- Faulting module: `Microsoft.UI.Xaml.dll` ProductVersion **1.8**; `Microsoft.WindowsAppRuntime.dll` **1.8**.

### Root cause

`MostaqlK.csproj` had **no pinned `Microsoft.WindowsAppSDK` version** — it was resolved transitively through the .NET 10 MAUI workload. A workload update stopped constraining the version and began resolving **1.8**, which carries a known upstream regression for **unpackaged** apps: MUI/`themeresources.xaml` resource resolution fails at template-application time. This was already documented experimentally in `windows-single-file-portable-regression-2026-12.md` (experiment 5: "WAS 1.8 is broken for this app in *every* mode").

### Fix (`ff41365`)

Pinned the last verified-good 1.7 release via Central Package Management:

- `Directory.Packages.props`: `<PackageVersion Include="Microsoft.WindowsAppSDK" Version="1.7.250909003" />`
- `apps/maui/MostaqlK.csproj`: `<PackageReference Include="Microsoft.WindowsAppSDK" />` with a comment recording the regression and the removal condition ("only after the upstream regression is fixed and re-verified").

The same pin was applied to the legacy layout (`F:\Projects\Mobile\CSharp\MostaqlK\MostaqlK.csproj`, commit `3ef21f4` on `throwaway`).

### Verification

- `Microsoft.UI.Xaml.dll` in the publish output: ProductVersion **1.7**.
- App ran past the ~2-minute crash horizon and stayed up indefinitely.

---

## 3. Bug 2 — NativeCrashForwarder Crash-Loop (`UtcTimestamp` Sort)

### Symptoms

- After any second recorded native crash, the app entered a **permanent respawn/crash loop**: watchdog relaunched, forwarder threw during startup, process died, repeat.
- First observed run: crash at 33.6 s uptime (`STATUS_STOWED_EXCEPTION`), respawned instance died 1.2 s later.

### Root cause

`NativeCrashForwarder.LoadBacklog()` sorted pending crash records with:

```csharp
.OrderByDescending(l => l.Record.DetectedAtUtc)
```

`DetectedAtUtc` is a `UtcTimestamp` — a **brand wrapper that does not implement `IComparable`**. `OrderByDescending` therefore throws `InvalidOperationException` as soon as the backlog contains **two or more** records. The neighboring `NativeCrashIntake` already sorted correctly via `.Primitive.Value`; the forwarder did not.

The irony: the component responsible for forwarding crash records became the crash amplifier — each respawn re-loaded the (now ≥2-record) backlog and died before it could drain it.

### Fix (`87a7cb1`)

```csharp
.OrderByDescending(l => l.Record.DetectedAtUtc.Primitive.Value)
```

One-line change in `apps/maui/Platforms/Windows/NativeCrashForwarder.cs` (~line 193), matching the `NativeCrashIntake` pattern.

### Verification

- Post-fix run: forwarder loaded and forwarded the entire 4-record backlog (22 → 18 pending), `pending-crashes/` drained, no loop.

---

## 4. Bug 3 — Stale `AppWindow.Destroy()` on Exit Confirmation

### Symptoms

- Choosing **"Exit"** in the close-confirmation dialog (window X → confirm) crashed the app ~5 minutes into a session.
- Event Log sequence: `0xC000027B` fail-fast in `Microsoft.UI.Xaml.dll` → `0xE0434352` managed exception → `0xC000041D` (CLR fatal / unhandled exception in a native callback).
- Minidump `clrstack -all` showed: `ModalPresenter.ShowConfirmationAsyncCore` → `PlatformServiceRegistration.ConfigureWindowsLifecycleEvents` continuation → **`AppWindow.Destroy()`** → tray `SubclassProc` on the same stack.

### Root cause

The close-confirmation continuation called `appWindow.Destroy()` on an `AppWindow` **captured at window setup**. By the time the async dialog continuation runs, the native window may already be gone; `Destroy()` on the stale object throws `E_INVALIDARG`, which escapes unhandled through the Win32 subclass window proc → `0xC000041D` fatal termination.

### Fix (`80a08fa`)

In `apps/maui/Platforms/Windows/PlatformServiceRegistration.cs` (~line 343), replaced:

```csharp
appWindow.Destroy();
```

with:

```csharp
Microsoft.Maui.Controls.Application.Current?.Quit();
```

`Quit()` is the same teardown path the tray-icon Exit item already uses (`TrayIconService.OnQuit`), so it is the proven route. `ExitIntent.MarkIntentional()` still runs **before** teardown so the out-of-process supervisor treats the exit as deliberate (`StopCleanExit`, no relaunch), and the `isExitConfirmed` flag lets the ensuing `Closing` event through for real.

### Verification (live, on the deployed `E:\Games\publish` build)

```
[pid 19504] app pid=25500 exited: code=0x00000000, cleanExit=True, uptime=0:05:35
[pid 19504] not relaunching: StopCleanExit
```

Exit code `0`, `cleanExit=True`, supervisor did not respawn, zero new entries in `CrashDumps`. The exact path that previously produced `0xC000041D` now exits cleanly.

---

## 5. Bug 4 — Release-Only `FeedTrace.Enabled` Compile Break

### Symptoms

First Release publish of the merged tree failed with **CS1026** (unbalanced parens) inside `MostaqlK.Runtime`.

### Root cause

`FeedTrace.Enabled` used a single `#if DEBUG / #else / #endif` inside one expression. The `#else` (Release) branch shared the outer `!string.Equals(` opener from the DEBUG side, leaving unbalanced parentheses. Latent since `b478c8f`; invisible in Debug builds and in any configuration where the file compiled under DEBUG.

### Fix (`290e029`)

Split the property initializer per-configuration:

```csharp
public static bool Enabled { get; } =
#if DEBUG
    !string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_TRACE_FEED"), "0", StringComparison.Ordinal);
#else
    string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_TRACE_FEED"), "1", StringComparison.Ordinal);
#endif
```

Preserves the documented contract: **Debug = on by default** (opt-out via `MOSTAQLK_TRACE_FEED=0`), **Release = opt-in** via `MOSTAQLK_TRACE_FEED=1`.

---

## 6. Deployment & Verification Summary

| Step | Result |
|------|--------|
| Old `E:\Games\publish` (WAS 1.8, `dev2+18e8c8d`) | Moved to `E:\Games\publish.bak-2026-12-15-crash` (reversible) |
| New publish copied to `E:\Games\publish` | `MostaqlK.exe` = `1.0.4.dev122+80a08fa`; `Microsoft.UI.Xaml.dll` ProductVersion **1.7** |
| Launch soak | >5 min uptime, heartbeat steady, no respawns |
| X → "Exit" confirmation | `cleanExit=True`, code `0`, `StopCleanExit`, no dump |
| `pending-crashes/` | Drained by fixed forwarder |

## 7. Lessons & Follow-ups

1. **Pin runtime-framework packages that affect unpackaged resource resolution.** Transitive resolution through the MAUI workload silently moved WAS 1.7 → 1.8; only a `PackageVersion` pin in CPM prevents recurrence. Revisit when upstream ships a fix (track WindowsAppSDK issue referenced in `windows-single-file-portable-regression-2026-12.md`).
2. **Brand types need explicit sort keys.** Any `OrderBy`/`ThenBy` on a `UtcTimestamp` (or similar non-`IComparable` brand) must project `.Primitive.Value` first. Consider a gate/analyzer rule or making brands implement `IComparable<T>`.
3. **Never call `AppWindow`/`Window` APIs on objects captured before an `await`.** After any async boundary (dialog, dispatcher), re-resolve the window or use the framework-level `Application.Current.Quit()` path.
4. **Watchdog amplifies latent startup crashes.** The crash-forwarder bug turned one bad record-set into an infinite loop; keep `LoadBacklog` total and allocation-light — it runs before the UI is up.
5. **`#if` inside expressions is fragile.** Prefer per-configuration initializers or `partial` members when branches differ structurally, not just in operand.

## 8. Commit Index (branch `audit/json-null-keys`)

| Commit | Subject |
|--------|---------|
| `87a7cb1` | fix(windows): order crash backlog by primitive timestamp |
| `ff41365` | fix(windows): pin WindowsAppSDK 1.7.250909003 against 1.8 resource crash |
| `290e029` | fix(runtime): repair Release-only FeedTrace.Enabled expression |
| `80a08fa` | fix(windows): exit via Application.Quit instead of AppWindow.Destroy |

Legacy-layout equivalents on `throwaway`: `3ef21f4` (WAS pin), `073affb` (Quit fix).
