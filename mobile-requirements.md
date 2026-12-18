# MostaqlK Desktop-to-Mobile Software Requirements Specification (SRS) & Parity Report

Complete audit of **every** feature in `apps/desktop` (+ `packages/MostaqlK.Maui.Shared`, `runtime/MostaqlK.Runtime`, `capabilities/MostaqlK.Capabilities`, `sources/*`) and its exact implementation status in `apps/mobile` (`canary-all`).

**Status Legend:** `Implemented` (works end-to-end) · `Partial` (partially wired or degraded) · `Stub / No-Op` (compiles/logs only) · `Missing` (absent in `apps/mobile`) · `Broken` (runtime defect) · `Desktop-Only` (OS-specific, needs Mobile equivalent where noted)

---

## 1. Functional Requirements (User-Facing Features)

### FR-01: Onboarding & First-Run Setup
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-01.1** | First-run gating before main shell / pipeline start (`OnboardingStateService.IsCompleted`) | `Implemented` — [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/App.xaml.cs#L341-L363) | `Implemented` — [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/App.xaml.cs#L132-L139), [AppShell.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/AppShell.xaml.cs#L56-L59) |
| **FR-01.2** | 6-step animated wizard (`OnboardingPage` + `OnboardingViewModel` + `OnboardingStepImage`, step dots, Back/Next/Skip) | `Implemented` — [OnboardingPage.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Onboarding/Views/OnboardingPage.xaml) | `Missing` — Replaced by 1-screen static [WelcomePage.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/WelcomePage.xaml); `OnboardingViewModel` is not registered in [MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/MauiProgram.cs) |
| **FR-01.3** | Platform enablement switches with at-least-one-platform lock during onboarding | `Implemented` — [OnboardingPage.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Onboarding/Views/OnboardingPage.xaml#L22-L104) | `Missing` — [WelcomePage.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/WelcomePage.xaml.cs#L45) calls `CompleteAsync([])` directly |
| **FR-01.4** | Interest chip selection writing `user_profile_tags` + derived `QueryParams` (`R2.1`/`R2.2`) | `Implemented` — [OnboardingPage.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Onboarding/Views/OnboardingPage.xaml#L110-L123) | `Missing` — No interest chips in `WelcomePage` |

### FR-02: Multi-Source Shell & Brand Morphing
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-02.1** | Multi-source backend isolation (Mostaql + Nafezly descriptors, per-source pipelines, SQLite rows, `ScopedSettings`, `BrandPalette`, `ThemeTokens`) | `Implemented` — [MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/MauiProgram.cs#L178-L189) | `Implemented` — [MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/MauiProgram.cs#L132-L158), [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/App.xaml.cs#L41-L71) |
| **FR-02.2** | Active-source switcher UI (`SourceRail` / `SourceSwitchTiles`) across Feed, Settings, Profile | `Implemented` — [SourceRail.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/SourceRail/SourceRail.xaml) | `Missing` — **Blocker:** zero source-switcher UI anywhere in `apps/mobile`; user is stuck on default source (`mostaql`) |
| **FR-02.3** | Source-morph transition (`SourceMorphTransition`) & post-morph card settle (`ContentSettle`) | `Implemented` — [MainWindowWindowsLayout.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml.cs#L182-L193) | `Missing` — No morph trigger; both helpers are Windows-only compositor partials (instant no-op off Windows) |
| **FR-02.4** | Quick Dark/Light toggle in persistent shell chrome | `Implemented` — [SourceRail.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/SourceRail/SourceRail.xaml#L328-L359) | `Partial` — No shell toggle; only inside Settings (`IsDarkMode`) |
| **FR-02.5** | Dynamic per-source contributed navigation pages (`SourceContributionRegistry`) | `Implemented` — [SourceRail.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/SourceRail/SourceRail.xaml#L267-L269) | `Partial` — `ProfilePage` is hardcoded as a static tab in [AppShell.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/AppShell.xaml#L21-L23) |
| **FR-02.6** | Restore last active source on launch (`RememberLastSource`) | `Implemented` — [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/App.xaml.cs#L84-L98) | `Implemented` (unreachable) — [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/App.xaml.cs#L41-L49) reads it, but UI cannot change source |

### FR-03: Project Feed & Cards
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-03.1** | Virtualized project feed (`CollectionView` + tap → `ProjectDetailsPage`) | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L315-L324) | `Implemented` — [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L182-L190) |
| **FR-03.2** | Feed states: Loading (`ShimmerBox`), Error (`RefreshCommand`), Empty (`EmptyStateTitle`/`Subtitle`) | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L292-L313) | `Implemented` — [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L161-L180) |
| **FR-03.3** | Card lifecycle variants: `IsProvisional` (4-box skeleton), `IsBroken` (`BrokenMessage` + `RetryCommand`), `IsStale` (0.55 dim) | `Implemented` — [ProjectCardWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectCardWindowsLayout.xaml#L68-L135) | `Missing` — [ProjectCardMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectCardMobileLayout.xaml) has none of these branches (only `EnrichmentShimmerOverlay`) |
| **FR-03.4** | Card content: Title, Enrichment badge, 2-line Description, `HasSkills`-gated Skill chips | `Implemented` — [ProjectCardWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectCardWindowsLayout.xaml#L138-L208) | `Partial` — [ProjectCardMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectCardMobileLayout.xaml#L23-L88) omits `HasSkills` guard and uses legacy `AccentSoft`/`BrandLink` |
| **FR-03.5** | Card Owner band: `ClientInitials` avatar, `ClientName`, `ClientMeta` | `Implemented` — [ProjectCardWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectCardWindowsLayout.xaml#L211-L261) | `Missing` — Omitted completely on Mobile cards |
| **FR-03.6** | Card Facts strip: Budget (with LTR `$` via `BudgetIsForeignCurrency`), `Delivery`, `ProposalFactLabel`+`ProposalCountText`, `StatusText` | `Implemented` — [ProjectCardWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectCardWindowsLayout.xaml#L265-L323) | `Partial` — Renders **Budget only** (without `BoolToFlowDirectionConverter`); Delivery, Proposals, and Status are all `Missing` |
| **FR-03.7** | Unread chrome: `NewRibbonBadge` ("جديد"), unread dot, unread wash + 260ms `FadeOutUnreadVisuals` | `Implemented` — [ProjectCardWindowsLayout.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectCardWindowsLayout.xaml.cs#L67-L117) | `Partial` — Has `NewRibbonBadge` (flat fill, no Windows chrome sheen) + unread dot; no fade-out animation |
| **FR-03.8** | Header "أُضيفت اليوم" (`TodayStatCard` / `ProjectsAddedTodayText`) + `RateLimitText` | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L98-L173) | `Missing` — Mobile shows `LiveStatusText` + `PollIntervalText` only |
| **FR-03.9** | Feed Footer: Tracked/Unread counts, `MarkAllReadCommand`, `LastScanStatus` + Refresh, `IsPlatformDisabled` notice, `TogglePollingCommand` | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L329-L515) | `Implemented` — Distributed across [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L66-L229) (uses legacy `TrackedCountText` instead of `FooterTrackedText`) |

### FR-04: Search & Typed-Facet Filtering
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-04.1** | Live bilingual FTS5 debounced search (`SearchInputField`, 300ms debounce, clear, source-adaptive `SearchPlaceholder`) | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L221-L254) | `Partial` — Wired in [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L30-L63), but hardcodes `Placeholder="بحث في المشاريع..."` |
| **FR-04.2** | Typed-facet `FilterModal` (capability-gated by `HasFilterFacets`, `MultiChoice` chips + `Range` inputs, passthrough preservation, persists `QueryParams`) | `Implemented` — [FilterModal.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/FilterModal/FilterModal.cs), [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L256-L286) | `Missing` — `FilterModal` is cross-platform in `Maui.Shared` but never mounted in `apps/mobile` |
| **FR-04.3** | Active query summary (`ActiveQueryText`) + "تعديل" shortcut in feed footer | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L390-L422) | `Missing` — Unbound on Mobile |
| **FR-04.4** | Dedicated Advanced Search screen | `Stub / No-Op` on Desktop (`OnAdvancedSearchNavClicked` is a TODO no-op) | `Missing` — No Search tab or page (despite `design/surfaces/mobile/pages/v4-search.html`) |

### FR-05: Project Details & Attachments
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-05.1** | Loading shimmer, Error state, Back nav, Title, Enrichment badge, Retry enrichment (`RetryEnrichmentCommand`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L58-L186) | `Implemented` — [ProjectDetailsMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectDetailsMobileLayout.xaml#L23-L173) |
| **FR-05.2** | Source chip (`ShowSourceChip`/`SourceNameAr`), `DiscoveredAtText`, Breadcrumb | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L72-L160) | `Missing` — Static `"تفاصيل المشروع"` header + raw `Details.EnrichedAt` |
| **FR-05.3** | 5-column `DecisionFacts` strip + `SchemaSections` (`DetailSchemaRenderer`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L207-L402) | `Partial` — No `DecisionFacts` strip; binds legacy `MetaSections` instead of `SchemaSections` |
| **FR-05.4** | Description expand/collapse (`ToggleDescriptionCommand`, `ShowDescriptionToggle`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L244-L267) | `Missing` — Always renders full description |
| **FR-05.5** | Dedicated Owner Card (`ShowOwnerCard`, initials avatar, `OwnerName`, `OwnerSubLine`, `OwnerStats`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L408-L480) | `Partial` — Owner rows appear flat inside `MetaSections`; no dedicated card |
| **FR-05.6** | Skills chips (`HasSkills` / `Skills`) | `Implemented` | `Implemented` — [ProjectDetailsMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectDetailsMobileLayout.xaml#L182-L216) |
| **FR-05.7** | Open on Source (`SourceLinkButton` with source-adaptive `OpenOnSourceLabel`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L162-L167) | `Partial` — Omits `Label="{Binding OpenOnSourceLabel}"` (shows generic `"عرض في المصدر"`) |
| **FR-05.8** | Attachments: Browse (`BrowseCommand`), Secure Download (`AssetDownloadService` / `ResolveCommand`), Reveal/Open Local File (`RevealCommand`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L486-L542) | `Partial` — `Browse` & `Download` work; `FileRevealService` now resolves `MobileFileRevealService` (`OpenFileRequest` + `ShareFileRequest` fallback) fixing the `file://`/`FileUriExposedException` crash, but the `RevealCommand` button itself is still missing in `ProjectDetailsMobileLayout.xaml` (tracked under project-details parity) |
| **FR-05.9** | Footer actions: Copy project link (`OnCopyLinkClicked`) + Mark as read & return (`OnMarkAsReadClicked`) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L563-L579) | `Missing` — Absent from [ProjectDetailsMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectDetailsMobileLayout.xaml) |

### FR-06: Pipeline Telemetry & Radar
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-06.1** | Live `PipelineRadar` canvas (Discovery sweep, Queue pressure ring, Enrichment activity) | `Implemented` — [PipelineDashboardPanel.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/PipelineDashboard/PipelineDashboardPanel.xaml#L97-L105) | `Missing` — `PipelineRadar.Android.cs` / `.iOS.cs` exist in `Maui.Shared` (managed ticker fallback), but never mounted in `apps/mobile` |
| **FR-06.2** | Pipeline cards: Discovery error/fix surface, Queue utilisation bar, 3 Worker status rows (`Worker0..2`) | `Implemented` — [PipelineDashboardPanel.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/PipelineDashboard/PipelineDashboardPanel.xaml#L113-L336) | `Missing` — Never mounted (Mobile HTML design expects a `Dashboard` tab + Radar bottom sheet) |
| **FR-06.3** | Resizable `SplitterHandle` & collapsible 44px mini-rail | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L196-L205) | `Desktop-Only` (Mobile equivalent: Dashboard tab / bottom sheet — `Missing`) |

### FR-07: Notifications & Inbox Flyout
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-07.1** | Notification grouping (`NotificationGrouper`: `EndOfMinute`/`AfterMinutes`/`AfterCount`) & dispatching (`NotificationDispatcher`) | `Implemented` — [MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/MauiProgram.cs#L348-L372) | `Implemented` — [MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/MauiProgram.cs#L265-L288) |
| **FR-07.2** | Native OS toast/push notifications (`INotificationSender`) | `Implemented` — [WindowsToastSender.Windows.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Infrastructure/Notifications/WindowsToastSender.Windows.cs) | `Implemented` — [AndroidNotificationSender.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Platforms/Android/AndroidNotificationSender.cs) (`NotificationManager` + `POST_NOTIFICATIONS`) and [IosNotificationSender.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Platforms/iOS/IosNotificationSender.cs) (`UNUserNotificationCenter`), registered per-TFM in `MauiProgram.cs`; `MobileNotificationSender` remains only as the `#else` fallback |
| **FR-07.3** | Notification tap activation → deep-link to project with `SourceMorph` | `Implemented` — [ToastActivator.Windows.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Infrastructure/Notifications/ToastActivator.Windows.cs) | `Implemented` — [OsNotificationActivation.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Services/OsNotificationActivation.cs) carries the desktop-compatible payload (`projectId&sourceId` / `filter=unread&sourceId`); Android taps arrive via `MainActivity.OnNewIntent`/launch-intent extra, iOS via `AppDelegate`'s `UNUserNotificationCenterDelegate`; both morph via `SourceMorph.Apply` then `AppRoutes.NavigateAsync` |
| **FR-07.4** | In-app `RecentNotificationsFlyout` (10-item history, mark-seen on open, tap to open project) | `Implemented` — [MainWindowWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/MainWindowWindowsLayout.xaml#L521-L539) | `Implemented` — [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L234-L249) |
| **FR-07.5** | Unread notification badge on Bell button (`UnreadNotificationCount`) | `Implemented` — [SourceRail.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformComponents/SourceRail/SourceRail.xaml#L299-L318) | `Missing` — Bell button in [MainWindowMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/MainWindowMobileLayout.xaml#L88-L107) has no badge |

### FR-08: v4 Profile & Completeness (`R1`, `R2`, `D1`–`D14`, `D52`, `D58`, `D62`)
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-08.1** | Per-source Profile page (`ProfileEntryViewModel`): `AvatarStage` + `CompletenessRing` + local photo pick/clear (`ProfileAvatarStore`) | `Implemented` — [ProfileWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Profile/Views/Layouts/ProfileWindowsLayout.xaml#L160-L214) | `Implemented` — [ProfileMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Profile/Views/Layouts/ProfileMobileLayout.xaml#L116-L163) (`Diameter="112"`) |
| **FR-08.2** | Site-read profile fact cards (`HasSiteFacts` from latest `ok=1` `profile_snapshots`) | `Implemented` — [ProfileWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Profile/Views/Layouts/ProfileWindowsLayout.xaml#L224-L272) | `Implemented` — [ProfileMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Profile/Views/Layouts/ProfileMobileLayout.xaml#L169-L211) |
| **FR-08.3** | Manual skills add/remove + 3 inline-editable `ProfileEditCell`s + explicit Save | `Implemented` — [ProfileWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Profile/Views/Layouts/ProfileWindowsLayout.xaml#L275-L483) | `Partial` — Works in [ProfileMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Profile/Views/Layouts/ProfileMobileLayout.xaml#L213-L387), minor gaps: hardcodes `"أيام"` at L363 instead of `{Binding SubAr}`, omits `SourceHintAr` |
| **FR-08.4** | Session-gated unlock info (`HasSessionInfo`) & gap chips (`MissingToEnter`, `MissingFromPublicRead`, `MissingNeedsSession`) | `Implemented` — [ProfileWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Profile/Views/Layouts/ProfileWindowsLayout.xaml#L492-L638) | `Partial` — All 3 gap groups render in [ProfileMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Profile/Views/Layouts/ProfileMobileLayout.xaml#L396-L521); omits `CompletenessLegendAr` & gap subtitle |
| **FR-08.5** | Own-profile crawl (`ProfileCrawlRunner` + `MostaqlProfileRead`) & AWS WAF `ITokenMint` | `Implemented` — [WebView2TokenMint.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Platforms/Windows/WebView2TokenMint.cs) | `Partial` — **Android**: [AndroidWebViewTokenMint.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Platforms/Android/AndroidWebViewTokenMint.cs) is wired (untested on real device). **iOS**: `Missing` (falls back to `UnavailableTokenMint`) |

### FR-09: v4 Winnability & Competitor Analysis (`R3`–`R5`)
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-09.1** | Project bidder rows (`project_bidders`, `من تقدمّوا للمشروع`, unresolved `"بلا معرّف"` tag) | `Implemented` — [ProjectDetailsWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/ProjectDetailsWindowsLayout.xaml#L308-L358) | `Implemented` — [ProjectDetailsMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/ProjectDetailsMobileLayout.xaml#L223-L273) |
| **FR-09.2** | Feed Winnability score pill (`R5.1`), Details factor breakdown + `F1`/`F3` caveats, user-triggered sort-by-score (`R4.8`), Bidders matrix (`/bidders`), Performer dossier (`/performer-profile`), Won-deal chart (`D51`), Profile interactive re-read states | `Missing` on **both** Desktop & Mobile (`WinnabilityEngine` exists in `Capabilities`, HTML designs exist in `design/surfaces/desktop/pages/{bidders,performer-profile,profile}.html`) | `Missing` |

### FR-10: About Page
| ID | Requirement | Desktop Evidence | Mobile Status & Evidence |
|---|---|---|---|
| **FR-10.1** | Version + Channel suffix (`AppVersionDisplay`), identity card, quick facts, version scope, disclaimer link | `Implemented` — [AboutPageWindowsLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/desktop/Features/Projects/Views/Layouts/AboutPageWindowsLayout.xaml) | `Partial` — [AboutPageMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Projects/Views/Layouts/AboutPageMobileLayout.xaml) has stale v1/v2 copy, omits `المنصة`/`سياسة البيانات` rows, row icons, and `v3` scope item |

---

## 2. Complete Settings Catalog Audit ([SettingsCatalog.Builtin.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.Builtin.cs))

Both Desktop and Mobile render `SettingsViewModel.Groups` via `<settingsrow:SettingsRow />`. Desktop-only settings are filtered out cleanly via `OnlyForSurface = AppSurface.Desktop`.

| Setting / Key | Scope | Desktop Status | Mobile Status & Caveats |
|---|---|---|---|
| `platform-switches` (`DisabledPlatforms`) | Global | `Implemented` | `Implemented` |
| `PollIntervalSeconds` (10–3600s) | Global | `Implemented` | `Implemented` |
| `SafeRequests` | Global | `Implemented` | `Implemented` |
| `MaxConcurrentDetailFetches` | Global | `Implemented` | `Implemented` |
| `NotificationGroupingEnabled`, `GroupingMode`, `GroupingThreshold` | Global | `Implemented` | `Partial` — Batches in-app flyout only; `MobileNotificationSender` delivers no OS notifications |
| `StartupEnabled`, `CloseBehaviorAction`, `CloseBehaviorRemembered` | Global | `Implemented` | `Desktop-Only` — Hidden by `OnlyForSurface = Desktop`; Mobile binds `MobileNullStartupService` & `NullCloseBehaviorService` |
| `RememberLastSource` & `ActiveSource` | Global | `Implemented` | `Partial` — Persists and reads at launch, but useless until Mobile gets a source switcher |
| `IsDarkMode` | Global | `Implemented` | `Implemented` |
| `MaxRequestsPerMinute`, `QueryParams`, `IncludeAssets` | PerSource | `Implemented` | `Partial` — Works for default source only (no source switcher or active-source badge on [SettingsPanelMobileLayout.xaml](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/Features/Settings/Views/Layouts/SettingsPanelMobileLayout.xaml)) |
| `EnableSourceNotifications` | PerSource | `Implemented` | `Partial` — Active source only; no OS push delivery |
| `mostaql_waf_bootstrap_enabled` (`MostaqlSettingsContribution`) | PerSource | `Implemented` | `Partial` — Android unverified; **iOS no-op** (still shown even though iOS has `UnavailableTokenMint`) |
| `nafezly_enrichment_retry_enabled` (`NafezlySettingsContribution`) | PerSource | `Broken` (unread anywhere in Nafezly/Runtime) | `Broken` + unreachable (no source switcher) |
| **`session-cookie`** (`CookieEditor`) | PerSource | **`Broken` (shared `SettingsRow` bug)** — `SettingsRow.cs` never subscribes to `row.ExpandedChanged`, never syncs `row.EditText` → `SessionCookieInput`, and never binds `UploadSessionCookieCommand` | **`Broken` (same 3 bugs + confirmation bypass)** — `ConfirmationBox.TryGetActiveNativeWindow()` returns `null` on Mobile, so clearing cookies skips confirmation |
| **`save`** (`حفظ التغييرات`) | Global | **`Broken` (shared bug)** — Catalog sets `CommandName = "save"`, `SettingsViewModel.RowCommandOf` checks `"Save"` (case-sensitive), so button `Command` is `null` | **`Broken`** (same defect) |
| **`supervised-types`, `budget-currency`, `last-scan`, `archive`** (`ReadOnlyStat`) | PerSource | **`Broken` (shared bug)** — Renders dead `"عرض"` link buttons with `Command = null` | **`Broken`** (same defect) |

---

## 3. System, Platform, Security & Diagnostics Requirements

| Requirement | Desktop Implementation | Mobile Status & Exact Gap |
|---|---|---|
| **Channel Isolation (`ChannelIdentity`)** | `MostaqlK` vs `MostaqlK.Canary` OS identities | `Implemented` — `com.mostaqlk` vs `com.mostaqlk.canary` + isolated `AppPaths` |
| **SQLite Schema Versioning & Migrations (`mostaqlk.sv{N}.db`, `SchemaMigrationRunner`)** | `SqliteConnectionFactory` | `Implemented` (shared runtime) |
| **Ingestion Pipeline (`PollService`, `DiffEngine`, `TokenBucketRateLimiter`, `EnrichmentService`, `WorkerPool`, `SourceReadiness`, `FtsQueryService`, `SourceFeedStore`, `IAuthorityBus`, `FeatureGates`)** | Wired in `apps/desktop/MauiProgram.cs` | `Implemented` — Identical DI wiring in [apps/mobile/MauiProgram.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/MauiProgram.cs) |
| **Background Execution / Persistent Polling** | System tray (`TrayIconNativeHost`) keeps process alive indefinitely | `Missing` — **Blocker:** no Android `WorkManager` / Foreground Service, no `POST_NOTIFICATIONS` / `FOREGROUND_SERVICE` permissions in `AndroidManifest.xml`, no iOS `UIBackgroundModes` / `BGAppRefreshTask`; polling dies when OS suspends app |
| **App Foreground/Background Tracking (`AppLifecycleService.IsInBackground`)** | Updated on tray hide/restore | `Partial` — [App.xaml.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/apps/mobile/App.xaml.cs) **never sets `IsInBackground`** in `OnSleep()`/`OnResume()` |
| **OS Reduced Motion & Ambient Suspension (`MotionPreferences`)** | `MotionPreferences.Windows.cs` + `IsInBackgroundChanged` | `Missing` — No `MotionPreferences.Android.cs` (`AnimatorDurationScale`) or `.iOS.cs` (`IsReduceMotionEnabled`); `IsAmbientMotionSuspended` never toggled on sleep/resume |
| **At-Rest Secret Encryption (`ISecretProtector`)** | Windows DPAPI (`IsHardwareBacked = true`) | `Implemented` — [_SecretProtector.Mobile.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/Infrastructure/Security/_SecretProtector.Mobile.cs) now writes AES-GCM blobs keyed by a random DEK held in `SecureStorage` (Android Keystore / iOS Keychain) behind a versioned envelope (`IsHardwareBacked = true`); legacy deterministic-HKDF blobs remain readable for existing installs |
| **Confirmation Dialogs (`ModalPresenter`, `ConfirmationBox`)** | Native WinUI `ContentDialog` | `Stub / No-Op` — [_ModalPresenter.Mobile.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/PlatformConcepts/_ModalPresenter.Mobile.cs) and [_ConfirmationBox.Mobile.cs](file:///f:/Projects/Mobile/CSharp/MostaqlK/packages/MostaqlK.Maui.Shared/UI/DesignSystem/_ConfirmationBox.Mobile.cs) always return `false`/`null` without showing UI |
| **Sentry + Managed Crash Reporting (`CrashReporter`, `InteractionLogger`, `FeedTrace`)** | `MauiProgram.cs` + `CheckAndReportPreviousCrashes()` | `Partial` — Sentry & global handlers wired, but `CheckAndReportPreviousCrashes()` is **never called** on Mobile startup |
| **Process Heartbeat & Finalizer Flood Alarm (`ProcessHeartbeat`)** | Started in `PlatformServiceRegistration.cs:464` | `Missing` — `ProcessHeartbeat.Start()` is **never called** in `apps/mobile` |
| **System Tray, Close-to-Tray, Single-File Relocation, Watchdog, WER Forwarder, WinUI Transform Reuse** | `apps/desktop/Platforms/Windows/*` | `Desktop-Only` (OS-specific; mobile uses OS lifecycle + foreground service/background tasks instead) |
| **Dev Helpers (`DesignDataSeeder`, `NotificationProbe`, `SettingsShapesPage`)** | Registered in Desktop | `Missing` — Not registered in `apps/mobile` |

---

## 4. Prioritized Mobile Parity Roadmap

1. **P0 — Core Product Blockers (4 items):**
   - Native OS Notifications (`Android NotificationManager` + `POST_NOTIFICATIONS` + `iOS UNUserNotificationCenter`) + tap deep-link with `SourceMorph` + Bell unread badge.
   - Multi-Source Switcher UI (`SourceSwitcher` sheet/bar on Feed, Settings, Profile) + active-source header badge.
   - Background Polling (Android Foreground Service / `WorkManager`; iOS `BGAppRefreshTask`).
   - Fix shared `SettingsRow` bugs (`save` case mismatch, `session-cookie` inline editor/file upload, `ReadOnlyStat` dead buttons) + implement real Mobile `ModalPresenter`/`ConfirmationBox` (native MAUI `DisplayAlertAsync` / BottomSheet) so cookie deletion confirms properly.
2. **P1 — Full Desktop UI Parity (5 items):**
   - Mount `FilterModal` + active query bar on `MainWindowMobileLayout`.
   - Wire `OnboardingViewModel` + multi-step `OnboardingPage` (platform switches + interest chips) on Mobile.
   - Bring `ProjectCardMobileLayout` to parity (`IsProvisional`/`IsBroken`+`RetryCommand`/`IsStale`, Owner band, Delivery/Proposals/Status facts, LTR `$`).
   - Bring `ProjectDetailsMobileLayout` to parity (`DecisionFacts`/`SchemaSections`, Owner card, `ToggleDescriptionCommand`, `SourceNameAr`/`OpenOnSourceLabel`, Copy Link, Mark Read & Return, fixed attachment `OpenFileRequest`/`ShareFileRequest` reveal).
   - Mount `PipelineRadar` + Pipeline telemetry + Today stat card (either Dashboard tab per `v4-home.html` or bottom sheet).
3. **P2 — Platform Hardening & Polish (5 items):**
   - Replace `_SecretProtector.Mobile.cs` deterministic HKDF with hardware-backed `SecureStorage` (Android Keystore / iOS Keychain).
   - Wire `AppLifecycleService.IsInBackground`, `MotionPreferences.{Android,iOS}.cs`, `ProcessHeartbeat.Start()`, and `CrashReporter.CheckAndReportPreviousCrashes()`.
   - Add iOS `WKWebView` `ITokenMint` and verify `AndroidWebViewTokenMint` on a real device.
   - Update `AboutPageMobileLayout` copy/rows + `ProfileMobileLayout` minor bindings (`SubAr`, `CompletenessLegendAr`, `SourceHintAr`) + strip native Android `EditText` underline in `AppEntry.Android.cs`.
   - Remove dead `StatusBarViewModel` registration on both Desktop & Mobile.
4. **P3 — Shared v4 Backlog (Desktop + Mobile together):**
   - Winnability score pills + details factor breakdown + user-triggered sort-by-score, `/bidders` matrix, `/performer-profile` dossier, Advanced Search, and interactive Profile re-read states.