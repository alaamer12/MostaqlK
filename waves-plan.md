# MostaqlK Mobile Parity — Multi-Agent Wave Plan & Execution Prompts

This execution plan is designed for **Hydrogen-tier (or slightly lower) coding agents** running in parallel across isolated **Git Worktrees**. Every agent is assigned **one small, self-contained task** with **strict file ownership (zero file overlap within a wave)** to prevent merge conflicts, context overload, and premature "done" claims.

---

## 1. Plan Structure & Task Breakdown Overview

* **Total Tasks:** **15 Tasks** divided across **4 Sequential Waves** (`Wave 0` through `Wave 3`).
* **Parallelism per Wave:** Up to **4 Agents** running simultaneously in separate Git worktrees.
* **Task ID Naming Convention (`[TASK_ID]`):**
  * Format: `W{WaveNumber}-{AgentSlot}` (e.g., `W0-A`, `W1-C`, `W2-D`).
  * **Wave 0 (4 tasks: `W0-A` to `W0-D`):** Shared foundation & core P0 blockers (settings bugs, mobile modals, OS notifications, security & file reveal).
  * **Wave 1 (4 tasks: `W1-A` to `W1-D`):** Core UI screens & components (source switcher, onboarding wizard, project card parity, project details parity).
  * **Wave 2 (4 tasks: `W2-A` to `W2-D`):** Intelligence, filters, radar, background polling & app lifecycle.
  * **Wave 3 (3 tasks: `W3-A` to `W3-C`):** Final polish & platform edge parity (About/Profile polish, Settings polish, iOS Token Mint).

### Golden Rules for Parallel Worktree Execution
1. **One Task = One Screen or One Service:** Never overload a Hydrogen-tier agent with multiple screens.
2. **Zero File Overlap per Wave:** Each agent has a hard `Allowed File Scope`. No two agents in the same wave may edit the same file.
3. **No Concurrent Builds / Compiles by Agents:** Agents **must NOT** run `dotnet build`, `dotnet restore`, or solution-wide compile commands inside parallel worktrees, as concurrent builds can lock shared SDK/NuGet/obj resources and corrupt the workspace. Instead, agents verify correctness via **strict static/type auditing (`/typing`), SRS parity checks, XAML/binding verification, and `/bug-free` review**. The human coordinator runs the unified build & test pass after merging each wave.
4. **Two-Step Gate (Plan -> Approve -> Implement):**
   * **Step 1 (Prompt 1 — Plan):** Agent inspects the SRS and codebase, writes a concrete file-level plan, and **stops**.
   * **Step 2 (Prompt 2 — Implement):** Only after your approval does the agent execute the changes and deliver a verified completion report.

---

## 2. Wave Distribution Matrix (15 Tasks Total)

### Wave 0 — Shared Foundation & Core P0 Blockers (4 Tasks)
> **Goal:** Fix shared bugs and core platform services that downstream UI screens depend on.

| Task ID | Worktree Branch | Scoped Task | SRS Reference (`mobile-requirements.md`) | Allowed File Scope (Isolated Ownership) |
|---|---|---|---|---|
| **W0-A** | `wt/w0-settings-bugs` | Fix shared `SettingsRow` & `SettingsViewModel` bugs (`save` case mismatch, `session-cookie` inline editor + file upload, dead `ReadOnlyStat` buttons) | Settings Catalog (`save`, `session-cookie`, `ReadOnlyStat`) | `packages/MostaqlK.Maui.Shared/**/SettingsRow.cs`, `runtime/MostaqlK.Runtime/Features/Settings/**` |
| **W0-B** | `wt/w0-mobile-modals` | Implement real Mobile `ModalPresenter` & `ConfirmationBox` (native MAUI `DisplayAlertAsync` / BottomSheet) replacing no-op stubs | System Requirements (`ModalPresenter`, `ConfirmationBox`) | `packages/MostaqlK.Maui.Shared/UI/PlatformConcepts/_ModalPresenter.Mobile.cs`, `packages/MostaqlK.Maui.Shared/UI/DesignSystem/_ConfirmationBox.Mobile.cs` |
| **W0-C** | `wt/w0-os-notifications` | Implement native OS notifications (Android `NotificationManager` + `POST_NOTIFICATIONS`, iOS `UNUserNotificationCenter`) + notification tap deep-link with `SourceMorph` | `FR-07.2`, `FR-07.3` | `apps/mobile/Services/MobileNotificationSender.cs`, `apps/mobile/Platforms/Android/MainActivity.cs`, `apps/mobile/Platforms/Android/AndroidManifest.xml`, `apps/mobile/Platforms/iOS/AppDelegate.cs` |
| **W0-D** | `wt/w0-security-files` | Replace deterministic HKDF in `_SecretProtector.Mobile.cs` with hardware-backed `SecureStorage` (Keystore/Keychain) + fix `FileRevealService.cs` to use `OpenFileRequest`/`ShareFileRequest` instead of `file://` | `FR-05.8`, System (`ISecretProtector`) | `packages/MostaqlK.Maui.Shared/Infrastructure/Security/_SecretProtector.Mobile.cs`, `packages/MostaqlK.Maui.Shared/Services/FileRevealService.cs` |

---

### Wave 1 — Core Screens & Desktop UI Parity (4 Tasks)
> **Goal:** Each agent owns one complete screen/component and brings it to 100% Desktop parity.

| Task ID | Worktree Branch | Scoped Task | SRS Reference (`mobile-requirements.md`) | Allowed File Scope (Isolated Ownership) |
|---|---|---|---|---|
| **W1-A** | `wt/w1-source-switcher` | Build `SourceSwitcher` (sheet/bar) + active-source header badge + quick Dark/Light toggle + unread notification badge on Bell button | `FR-02.2`, `FR-02.4`, `FR-07.5` | `apps/mobile/AppShell.xaml*`, new components under `apps/mobile/Features/Sources/**` |
| **W1-B** | `wt/w1-onboarding` | Replace static `WelcomePage.xaml` with 6-step `OnboardingPage` (platform switches with at-least-one lock + interest chips) and register `OnboardingViewModel` | `FR-01.2`, `FR-01.3`, `FR-01.4` | `apps/mobile/Features/Onboarding/**`, `apps/mobile/Features/Projects/Views/WelcomePage.xaml*`, `apps/mobile/MauiProgram.cs` (VM registration only) |
| **W1-C** | `wt/w1-project-card` | Bring `ProjectCardMobileLayout` to parity: `IsProvisional`/`IsBroken`+`RetryCommand`/`IsStale`, Owner band, full Facts strip (LTR `$` Budget, Delivery, Proposals, Status), `HasSkills`, and unread fade-out | `FR-03.3`, `FR-03.4`, `FR-03.5`, `FR-03.6`, `FR-03.7` | `apps/mobile/Features/Projects/Views/Layouts/ProjectCardMobileLayout.xaml*` |
| **W1-D** | `wt/w1-project-details` | Bring `ProjectDetailsMobileLayout` to parity: `DecisionFacts` + `SchemaSections`, Owner card, `ToggleDescriptionCommand`, `SourceNameAr`/`OpenOnSourceLabel`, Copy Link, Mark Read & Return, and attachment `RevealCommand` | `FR-05.2` through `FR-05.9` | `apps/mobile/Features/Projects/Views/Layouts/ProjectDetailsMobileLayout.xaml*` |

---

### Wave 2 — Filters, Radar, Background Polling & Lifecycle (4 Tasks)
> **Goal:** Wire search facets, pipeline telemetry, background execution, and OS lifecycle/diagnostics.

| Task ID | Worktree Branch | Scoped Task | SRS Reference (`mobile-requirements.md`) | Allowed File Scope (Isolated Ownership) |
|---|---|---|---|---|
| **W2-A** | `wt/w2-feed-filters` | Mount `FilterModal` in `MainWindowMobileLayout`, wire source-adaptive `SearchPlaceholder`, `ActiveQueryText` + edit shortcut, and `FooterTrackedText` | `FR-04.1`, `FR-04.2`, `FR-04.3`, `FR-03.9` | `apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml*` |
| **W2-B** | `wt/w2-pipeline-radar` | Mount `PipelineRadar` + `PipelineDashboardPanel` cards (Discovery, Queue, Workers `0..2`) + Today stat card (`ProjectsAddedTodayText`, `RateLimitText`) in a Dashboard tab or BottomSheet | `FR-03.8`, `FR-06.1`, `FR-06.2` | New screen/components under `apps/mobile/Features/Pipeline/**` |
| **W2-C** | `wt/w2-bg-polling` | Implement Background Polling: Android Foreground Service / `WorkManager` (+ `FOREGROUND_SERVICE` permission) and iOS `UIBackgroundModes` / `BGAppRefreshTask` | System (`Background Execution / Persistent Polling`) | `apps/mobile/Platforms/Android/Background/**`, `apps/mobile/Platforms/iOS/Background/**`, `AndroidManifest.xml`, `Info.plist` |
| **W2-D** | `wt/w2-lifecycle-diag` | Wire `AppLifecycleService.IsInBackground` in `OnSleep`/`OnResume`, add `MotionPreferences.{Android,iOS}.cs`, start `ProcessHeartbeat.Start()` and `CrashReporter.CheckAndReportPreviousCrashes()`, remove dead `StatusBarViewModel` | System (`Lifecycle`, `MotionPreferences`, `CrashReporter`, `ProcessHeartbeat`) | `apps/mobile/App.xaml.cs`, `packages/MostaqlK.Maui.Shared/**/MotionPreferences.{Android,iOS}.cs` |

---

### Wave 3 — Final Polish & Platform Edge Parity (3 Tasks)
> **Goal:** Close all remaining minor UI copy/binding gaps and iOS WebView token minting.

| Task ID | Worktree Branch | Scoped Task | SRS Reference (`mobile-requirements.md`) | Allowed File Scope (Isolated Ownership) |
|---|---|---|---|---|
| **W3-A** | `wt/w3-about-profile` | Update `AboutPageMobileLayout.xaml` copy/rows + fix `ProfileMobileLayout.xaml` minor bindings (`SubAr`, `CompletenessLegendAr`, `SourceHintAr`) + strip Android underline in `AppEntry.Android.cs` | `FR-08.3`, `FR-08.4`, `FR-10.1` | `apps/mobile/Features/Projects/Views/Layouts/AboutPageMobileLayout.xaml*`, `apps/mobile/Features/Profile/Views/Layouts/ProfileMobileLayout.xaml*`, `AppEntry.Android.cs` |
| **W3-B** | `wt/w3-settings-polish` | Add active-source header badge to `SettingsPanelMobileLayout.xaml` and hide/disable `mostaql_waf_bootstrap_enabled` on iOS when unsupported | Settings Catalog (`PerSource`, `mostaql_waf_bootstrap_enabled`) | `apps/mobile/Features/Settings/Views/Layouts/SettingsPanelMobileLayout.xaml*` |
| **W3-C** | `wt/w3-ios-tokenmint` | Implement `IosWebViewTokenMint` using `WKWebView` on iOS to replace `UnavailableTokenMint` | `FR-08.5` | `apps/mobile/Platforms/iOS/IosWebViewTokenMint.cs` |

---

# Prompt 1 — Planning Prompt (Plan-Then-Approve Gate)

> **When to use:** Send this prompt to each agent at the start of a wave inside its dedicated Git worktree. Fill in only the 4 placeholders in **Section 1**.
> **Important:** This prompt enforces a strict **read-only planning gate** and forbids running `build`/`compile` commands.

```markdown
# Planning Task — [TASK_ID]: [SHORT_TASK_TITLE]

**EXECUTION MODE: PLAN-ONLY (STRICT READ-ONLY GATE).**
You are working inside an isolated Git worktree (`[WORKTREE_BRANCH]`) as part of a parallel 4-agent wave. Your job in this turn is **ONLY** to inspect the repository, verify the exact Desktop reference and Mobile gap against `mobile-requirements.md`, and produce a concrete, file-level implementation plan.
- **Do NOT modify, create, or delete any source files yet.**
- **Do NOT run `dotnet build`, `dotnet restore`, or any compile commands** (multiple agents are running in parallel and concurrent builds will corrupt shared resources).
- **Stop and wait for explicit approval after delivering the plan.**

## 1. Task Assignment
- **Task ID:** `[TASK_ID]`
- **SRS Reference:** Read `mobile-requirements.md` and verify every detail for: `[SRS_REQUIREMENTS]`
- **Allowed File Scope (Hard Fence):** You may ONLY plan edits within:
  - `[ALLOWED_FILES_OR_FOLDERS]`
- **Strictly Out of Scope:** Do NOT touch files belonging to other parallel worktrees in this wave, and do NOT refactor unrelated screens, shared pipelines, or Desktop code unless explicitly listed above.

## 2. Required Skills & Orchestration
Use the following skills intentionally during your investigation and planning:
- **`/ff`** & **`/fc`** — Use fast-find and fast-context to locate exact Desktop reference files, ViewModels, services, converters, and Mobile targets without guessing file paths or symbol names.
- **`/architecture`** (all relevant architectural dimensions: layering, MVVM, DI registration, `apps/mobile` vs. `packages/MostaqlK.Maui.Shared` vs. `runtime/MostaqlK.Runtime` boundaries, and design tokens) — Ensure your plan strictly respects existing architecture and package boundaries.
- **`/typing`** — Verify exact C# types, nullability annotations (`?`), generic constraints, command parameter types, and XAML `x:DataType` / compiled binding types before designing any change.
- **`/bug-free`** — Identify potential runtime defects, null-reference hazards, RTL/LTR layout issues, and Android/iOS platform pitfalls upfront so they are designed out of the plan.
- **`/parallelize` & `/subagent`** — If you need to inspect multiple independent areas concurrently (e.g., Desktop XAML reference vs. Mobile XAML vs. ViewModel properties vs. converters), you may delegate read-only inspection to subagents. You remain the single owner and must synthesize all findings yourself.

## 3. Mandatory Investigation Checklist
Before writing the plan, you MUST inspect and verify:
1. Every requirement and edge case listed in `mobile-requirements.md` for `[SRS_REQUIREMENTS]`.
2. The exact **Desktop reference implementation** cited in `mobile-requirements.md`.
3. The exact **current Mobile files**, their ViewModels, commands, and bindings.
4. Existing **design tokens, styles, and converters** in `MostaqlK.Maui.Shared` so you reuse them instead of hardcoding values.
5. Real **edge cases & failure states** (loading, empty, error, null data, RTL/LTR currency formatting, Android/iOS platform differences).

## 4. Required Plan Output Format
Deliver a concise, concrete Markdown plan containing:
1. **SRS Parity Audit (Current State):** Exact file paths and line numbers of what exists today vs. what is missing or broken relative to `mobile-requirements.md`.
2. **Exact File Change Map:** Every file you will create or edit (confirming 100% compliance with the Allowed File Scope) and the exact changes in each.
3. **Type & Binding Contract (`/typing`):** Exact ViewModel properties, commands, `x:DataType` declarations, converters, and nullability contracts you will wire up.
4. **Architecture & Token Alignment (`/architecture`):** How the changes respect package boundaries, DI, and shared design tokens.
5. **Defect Prevention & Edge Cases (`/bug-free`):** How Android, iOS, RTL/LTR, null/empty/loading/error states, and lifecycle edge cases will be handled safely.
6. **Non-Build Verification Plan:** How you will statically verify XAML/C# correctness, SRS parity, and zero regressions without running a global build.
7. **Risks or Blockers:** Anything that would require touching a file outside your Allowed File Scope (flag it now before coding).

**STOP HERE after presenting the plan. Wait for my approval before running `/implement` or editing any files.**
```

---

# Prompt 2 — Implementation Prompt (Full-Ownership Execution)

> **When to use:** After reviewing and approving the agent's plan, send this prompt in the same session to execute the implementation inside the worktree.

```markdown
# Implementation Execution — [TASK_ID]: [SHORT_TASK_TITLE]

The plan is **APPROVED** (incorporating any adjustments noted above). Proceed immediately into full implementation inside this worktree (`[WORKTREE_BRANCH]`) and do **NOT** stop until every Definition of Done item is genuinely implemented and verified.

## 1. Skills & Execution Strategy
Apply all of the following skills actively during implementation and self-review:
- **`/implement`** — Execute the approved plan step-by-step with clean, idiomatic C# / .NET MAUI XAML matching the repository's existing conventions.
- **`/architecture`** (all architectural dimensions) — Continuously enforce package boundaries, MVVM separation, DI patterns, and shared design tokens.
- **`/typing`** — Enforce strict type safety, accurate nullability (`#nullable enable` awareness), valid `x:DataType` compiled bindings, exact method/event signatures, and zero implicit/unsafe casts.
- **`/bug-free`** — Perform a rigorous zero-defect audit on every line written: check null-reference paths, empty/loading/error states, RTL/LTR formatting, disposal/unsubscribe leaks, and Android/iOS platform guards.
- **`/ff`** & **`/fc`** — Re-verify any symbol, converter, or resource key directly in the codebase before referencing it (never guess a resource key or property name).
- **`/parallelize` & `/subagent`** — You may delegate isolated, non-overlapping subtasks (e.g., Android vs. iOS platform partial files, or independent static verification checks) to subagents with clear file ownership. You own final integration and must review every delegated change.

## 2. Non-Negotiable Rules (Musts & Never-Dos)
- **NO Concurrent Builds / Compiles:** **Do NOT run `dotnet build`, `dotnet restore`, or solution-wide compile commands.** Multiple agents are active in parallel worktrees and concurrent builds will corrupt the workspace. The coordinator will run the unified build after merging the wave.
- **100% Real Functionality:** Wire real ViewModels, commands, services, and converters. **Never** leave placeholder UI, hardcoded mock data, dead buttons (`Command = null`), or `TODO` stubs for in-scope requirements.
- **Strict Scope Fence:** Only modify files approved in the plan. **Never** edit unrelated files or other worktrees' areas.
- **No Silent Failures:** Handle null, empty, error, and loading states cleanly. **Never** swallow exceptions with empty `catch` blocks.
- **Visual & RTL Fidelity:** Reuse existing `MostaqlK.Maui.Shared` tokens and converters (e.g., `BoolToFlowDirectionConverter` for LTR `$` in RTL). **Never** hardcode raw hex colors or break RTL layout.

## 3. Verification & Quality Audit (Without Global Build)
Before finishing, you MUST perform a thorough manual and static verification pass:
1. **SRS Parity Check:** Re-read `[SRS_REQUIREMENTS]` in `mobile-requirements.md` line-by-line and verify every single requirement is satisfied end-to-end.
2. **Static Type & Binding Audit (`/typing`):** Verify every C# `using`, namespace, method signature, generic type, nullability check, XAML `xmlns`, `x:DataType`, `{Binding ...}` path, and `StaticResource`/`DynamicResource` key exists in the repo.
3. **Bug-Free Audit (`/bug-free`):** Trace every new code path for null dereferences, unhandled exceptions, race conditions, UI thread marshaling (`MainThread.BeginInvokeOnMainThread`), and Android/iOS conditional compilation (`#if ANDROID`, `#if IOS`).
4. **Scope & Hygiene Check:** Run `git status` and `git diff --stat` to confirm zero out-of-scope edits, zero leftover debug code, and zero unused imports.

## 4. Definition of Done (Mandatory Final Report)
Do not declare completion until every box is genuinely verified:
- [ ] Every requirement in `[SRS_REQUIREMENTS]` from `mobile-requirements.md` is fully implemented end-to-end (zero stubs or placeholders).
- [ ] All C# types, namespaces, `using` directives, XAML `x:DataType` bindings, converters, and resource keys are verified against the actual codebase (`/typing`).
- [ ] Zero-defect audit completed for null safety, RTL/LTR, loading/empty/error states, and platform guards (`/bug-free`).
- [ ] `git status` and `git diff --stat` confirm edits stay strictly inside the Allowed File Scope.
- [ ] No `dotnet build` / compile commands were executed during this parallel wave.

End your response with a concise **Final Deliverable Report** listing:
1. **Files Changed** (with exact paths).
2. **SRS Requirements Satisfied** (mapped 1-to-1 to `[SRS_REQUIREMENTS]`).
3. **Static & Bug-Free Verification Summary** (what you verified for types, bindings, resources, and edge cases).
4. **Follow-Up / Coordinator Notes** (anything the coordinator should verify during the post-wave build & runtime test).
```