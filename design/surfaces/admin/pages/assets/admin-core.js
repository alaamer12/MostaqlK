'use strict';

      // Shared app shell (skip link, overlays, sidebar rail, topbar) is
      // injected once here so every screen file stays a thin route wrapper.
      document.body.insertAdjacentHTML('afterbegin', `
  <a href="#main-content" class="skip-link">Skip to main content</a>
  <div id="sr-announcer" class="sr-only" aria-live="polite" aria-atomic="true"></div>
  <div id="drawer-backdrop" class="drawer-backdrop" aria-hidden="true"></div>
  <div id="modal-root"></div>
  <div id="toast-container" class="toast-container" aria-live="polite"></div>
  <div id="global-tooltip" class="global-tooltip" role="tooltip" aria-hidden="true"></div>

  <div id="app-shell" class="app-shell">
    <!-- LEFT NAVIGATION RAIL -->
    <aside id="sidebar-rail" class="sidebar-rail" aria-label="Primary navigation">
      <div class="rail-header">
        <div class="brand-wordmark">
          <span class="brand-title">MostaqlK</span>
          <span class="brand-role">v3.5 Multi</span>
          <span id="sidebar-pipeline-dot" class="brand-dot" title="Multi-Platform Pipeline Active"></span>
        </div>

        <button id="collapse-rail-btn" type="button" class="rail-icon-btn desktop-collapse-btn" aria-label="Collapse navigation sidebar" aria-expanded="true" title="Collapse sidebar">
          <i data-lucide="panel-left-close" class="w-5 h-5"></i>
        </button>

        <button id="mobile-close-btn" type="button" class="rail-icon-btn mobile-close-btn" aria-label="Close navigation menu">
          <i data-lucide="x" class="w-5 h-5"></i>
        </button>
      </div>

      <nav id="rail-nav" class="rail-nav" aria-label="Admin routes"></nav>
    </aside>

    <!-- MAIN WORK AREA -->
    <div class="work-area">
      <header class="topbar">
        <div class="topbar-left">
          <button id="mobile-menu-btn" type="button" class="mobile-menu-btn" aria-label="Open navigation menu" aria-controls="sidebar-rail" aria-expanded="false">
            <i data-lucide="menu" class="w-5 h-5"></i>
          </button>

          <span id="topbar-route-slug" class="route-slug font-mono-slug">/admin/overview</span>

          <div class="sync-pill">
            <span id="topbar-sync-dot" class="sync-dot"></span>
            <span id="sync-status-text">Live · 3 Sources</span>
            <button id="refresh-cache-btn" type="button" class="sync-refresh-btn" title="Refresh FusionCache & DuckDB 2.0">
              <i data-lucide="refresh-cw" class="w-3.5 h-3.5"></i>
            </button>
          </div>
        </div>

        <!-- PROFESSIONAL PLATFORMS DROPDOWN WITH LOGO RIBBON -->
        <div class="topbar-center">
          <div id="plat-dropdown-wrap" class="plat-dropdown-wrap">
            <button id="plat-dropdown-trigger" type="button" class="plat-trigger" aria-haspopup="true" aria-expanded="false" aria-controls="plat-dropdown-popover">
              <span class="plat-trigger-label hidden sm:inline">Platforms</span>
              <span id="plat-logo-ribbon" class="logo-ribbon"></span>
              <span id="plat-trigger-summary" class="plat-trigger-summary">3 Active</span>
              <i data-lucide="chevron-down" class="plat-trigger-chev"></i>
            </button>
            <div id="plat-dropdown-popover" class="plat-popover" role="menu" aria-label="Select platforms"></div>
          </div>
        </div>

        <!-- 3-Option Segmented State Switcher -->
        <div class="topbar-right">
          <div class="state-switcher" role="group" aria-label="Preview page state">
            <button type="button" class="state-btn" data-state="production" aria-pressed="true">Production</button>
            <button type="button" class="state-btn" data-state="empty" aria-pressed="false">Empty</button>
            <button type="button" class="state-btn" data-state="loading" aria-pressed="false">Loading</button>
          </div>
        </div>
      </header>

      <main id="main-content" class="page-canvas" tabindex="-1"></main>
    </div>
  </div>
      `);


      /* =======================================================================
         1. EXTENSIBLE N-PLATFORM REGISTRY & CAPABILITY MATRIX
            Add any 4th, 5th, 6th+ platform here — all UI, charts, filters, and
            graceful degradation warnings adapt automatically.
         ======================================================================= */
      const PLATFORMS = [
        {
          id: 'mostaql',
          label: 'Mostaql',
          ar: 'مستقل',
          shortCode: 'م',
          domain: 'mostaql.com',
          color: '#2386C8',
          accentHover: '#1A6DA6',
          accentSoft: 'rgba(35, 134, 200, 0.13)',
          softBg: 'rgba(35, 134, 200, 0.12)',
          tileText: '#ffffff',
          currency: 'USD/SAR',
          coveragePct: 100,
          capabilities: {
            marketPulse: true,
            awardOutcomes: true,
            bidVelocity: true,
            economics: true,
            skills: true,
            clients: true,
            bidderProfiles: true,
            timing: true,
            contentBriefs: true,
            attachments: true,
            sniperScoring: true,
            calibration: true
          },
          exclusiveCapabilities: {
            dormantAudit45d: {
              label: '21d Auto-Close & 45d Latent Hire Audit',
              route: '/admin/lifecycle',
              impact: 'Tracks projects past Day-14 dormancy through Day-21 auto-close cliff and Day-45 post-close latent hiring.',
              whyUnique: 'Only Mostaql enforces a predictable 21-day auto-close cliff with a 45-day post-close hiring audit trail.'
            }
          },
          limitations: {}
        },
        {
          id: 'nafezly',
          label: 'Nafezly',
          ar: 'نفذلي',
          shortCode: 'ن',
          domain: 'nafezly.com',
          color: '#FFA200',
          accentInk: '#D98200',
          accentHover: '#B86D00',
          accentSoft: 'rgba(255, 162, 0, 0.15)',
          softBg: 'rgba(255, 162, 0, 0.14)',
          tileText: '#3A2A00',
          currency: 'USD',
          coveragePct: 92,
          capabilities: {
            marketPulse: true,
            awardOutcomes: true,
            bidVelocity: true,
            economics: true,
            skills: true,
            clients: true,
            bidderProfiles: true,
            timing: true,
            contentBriefs: true,
            attachments: false,
            sniperScoring: true,
            calibration: true
          },
          exclusiveCapabilities: {
            supervisedEscrow: {
              label: 'Supervised Escrow ("مشرف عليه") & Match %',
              route: '/admin/clients',
              impact: 'Measures fill-rate lift and budget premiums on Nafezly platform-supervised projects vs standard briefs.',
              whyUnique: 'Nafezly natively tags platform-managed escrow briefs ("مشرف عليه") and exposes skill match signals.'
            }
          },
          limitations: {
            attachments: 'Nafezly restricts brief attachment metadata (PDF/DOCX/ZIP) to logged-in bidding sessions.'
          }
        },
        {
          id: 'upwork',
          label: 'Upwork',
          ar: 'أب ورك',
          shortCode: 'Up',
          domain: 'upwork.com',
          color: '#14A800',
          accentHover: '#0F8200',
          accentSoft: 'rgba(20, 168, 0, 0.13)',
          softBg: 'rgba(20, 168, 0, 0.12)',
          tileText: '#ffffff',
          currency: 'USD',
          coveragePct: 58,
          capabilities: {
            marketPulse: true,
            awardOutcomes: false,
            bidVelocity: false,
            economics: true,
            skills: true,
            clients: true,
            bidderProfiles: false,
            timing: true,
            contentBriefs: true,
            attachments: false,
            sniperScoring: true,
            calibration: false
          },
          exclusiveCapabilities: {
            connectsAndSpend: {
              label: 'Client Lifetime Spend & Connects Economics',
              route: '/admin/economics',
              impact: 'Analyzes ROI of Connects bid cost (4–16 Connects) against verified client lifetime spend ($0 to $100k+).',
              whyUnique: 'Upwork publicly exposes verified payment status, exact client historical spend, and Connects cost per job.'
            }
          },
          limitations: {
            awardOutcomes: 'Upwork hides final award and contract completion timestamps from public job feeds.',
            bidVelocity: 'Upwork only exposes coarse proposal ranges (e.g. "5 to 10", "20 to 50") rather than exact bid counts.',
            bidderProfiles: 'Upwork hides competing freelancer cards, star ratings, and inter-bid arrival intervals.',
            attachments: 'Upwork requires an authenticated freelancer session to inspect project attachments.',
            calibration: 'Empirical fill calibration requires matured award outcomes, which Upwork does not expose.'
          }
        }
      ];

      const PLATFORM_MAP = new Map(PLATFORMS.map(function (p) { return [p.id, p]; }));

      const CAPABILITY_LABELS = [
        { key: 'marketPulse', label: 'Daily Market Pulse (Volume)', route: '/admin/overview', workaround: 'Core feed always required.' },
        { key: 'awardOutcomes', label: 'Award & Fill Rate Outcomes', route: '/admin/lifecycle', workaround: 'Use client hire-rate proxy on Economics.' },
        { key: 'bidVelocity', label: 'Exact Bid Velocity & Golden Window', route: '/admin/lifecycle', workaround: 'Display coarse proposal range bucket in Sniper.' },
        { key: 'economics', label: 'Posted Budget & Est. GMV', route: '/admin/economics', workaround: 'Normalize hourly ranges to fixed midpoint.' },
        { key: 'skills', label: 'Skills & Opportunity Matrix', route: '/admin/skills', workaround: 'Extract keywords from title if tags omitted.' },
        { key: 'clients', label: 'Client Cohorts & Spend', route: '/admin/clients', workaround: 'Cluster by posting frequency.' },
        { key: 'bidderProfiles', label: 'Competing Bidder Profiles & BCQI', route: '/admin/freelancers', workaround: 'Omit BCQI column and degrade cleanly.' },
        { key: 'timing', label: '24x7 Timing & Heatmaps', route: '/admin/timing', workaround: 'Derived from UTC ingestion timestamps.' },
        { key: 'contentBriefs', label: 'Brief Length & Keyword NLP', route: '/admin/content', workaround: 'Run bilingual regex over description text.' },
        { key: 'attachments', label: 'Attachment Metadata & Lift', route: '/admin/content', workaround: 'Requires authenticated session cookie.' },
        { key: 'sniperScoring', label: 'Live Opportunity Sniper', route: '/admin/scoring', workaround: 'Re-weight score across available signals.' },
        { key: 'calibration', label: 'Empirical Fill Calibration', route: '/admin/scoring', workaround: 'Disable calibration curve for masked feeds.' }
      ];

      const EXCLUSIVE_CAPABILITY_LABELS = [
        { key: 'dormantAudit45d', ownerId: 'mostaql', label: '21d Auto-Close & 45d Latent Hire Audit', route: '/admin/lifecycle' },
        { key: 'supervisedEscrow', ownerId: 'nafezly', label: 'Supervised Escrow ("مشرف عليه") & Match %', route: '/admin/clients' },
        { key: 'connectsAndSpend', ownerId: 'upwork', label: 'Client Lifetime Spend & Connects Economics', route: '/admin/economics' }
      ];

      /* =======================================================================
         2. ROUTE REGISTRY (4 Groups, 12 Routes)
         ======================================================================= */
      const NAV_GROUPS = [
        {
          id: 'market-overview',
          label: 'Market Overview',
          routes: [
            { path: '/admin/overview', title: 'Overview', icon: 'layout-grid', subtitle: 'Cross-platform marketplace pulse, matured hiring momentum, and multi-source scraper health.', emptyTitle: 'No market data recorded yet', emptyDesc: 'Daily summaries and cross-platform alerts will appear once the first ingestion pass completes.', emptyAction: 'Check Scraper Telemetry', emptyActionRoute: '/admin/telemetry' },
            { path: '/admin/lifecycle', title: 'Lifecycle & Velocity', icon: 'clock', subtitle: 'Compare survival curves, proposal velocity, and golden submission windows across supported platforms.', emptyTitle: 'Waiting for multi-snapshot history', emptyDesc: 'Survival curves and time-to-hire distributions populate after the Lifecycle Re-Poller tracks projects.', emptyAction: 'Review Re-Poller Settings', emptyActionRoute: '/admin/settings' },
            { path: '/admin/economics', title: 'Economics & Pricing', icon: 'trending-up', subtitle: 'Compare posted vs. realized estimated GMV, budget tier migration, and daily rate benchmarks.', emptyTitle: 'No normalized pricing records yet', emptyDesc: 'GMV comparisons and daily rate benchmarks appear once enriched projects are stored.', emptyAction: 'Inspect Ingestion Pipeline', emptyActionRoute: '/admin/telemetry' }
          ]
        },
        {
          id: 'supply-demand',
          label: 'Supply & Demand',
          routes: [
            { path: '/admin/skills', title: 'Skills & Niches', icon: 'scatter-chart', subtitle: 'Compare blue-ocean skills, normalized competition, and bundle price lifts across platforms.', emptyTitle: 'Skill graph below minimum sample threshold', emptyDesc: 'Opportunity matrices activate once enough normalized skill tags (N >= 10) are collected.', emptyAction: 'Back to Overview', emptyActionRoute: '/admin/overview' },
            { path: '/admin/clients', title: 'Clients & Owners', icon: 'building-2', subtitle: 'Separate repeat whales from window shoppers and compare hiring-rate cohorts by platform.', emptyTitle: 'No client cohorts profiled yet', emptyDesc: 'Owner segmentation and hiring-rate cohorts populate as project detail pages are enriched.', emptyAction: 'Check Scraper Telemetry', emptyActionRoute: '/admin/telemetry' },
            { path: '/admin/freelancers', title: 'Freelancers & Bidders', icon: 'users', subtitle: 'Examine bidder quality tiers, five-star participation, and speed-vs-rating curves where exposed.', emptyTitle: 'Bidder pool awaiting capture', emptyDesc: 'Supply-side star-rating breakdowns appear once competing bid cards are stored.', emptyAction: 'Configure Capture Settings', emptyActionRoute: '/admin/settings' }
          ]
        },
        {
          id: 'intelligence',
          label: 'Intelligence',
          routes: [
            { path: '/admin/timing', title: 'Timing & Heatmaps', icon: 'calendar-clock', subtitle: 'Compare 24x7 posting intensity, quiet bidding windows, and payday cycles across selected platforms.', emptyTitle: 'Need multi-day timestamps for heatmaps', emptyDesc: 'Day-by-hour activity grids populate after several days of UTC timestamps are logged.', emptyAction: 'Back to Overview', emptyActionRoute: '/admin/overview' },
            { path: '/admin/content', title: 'Content & Briefs', icon: 'file-text', subtitle: 'Measure attachment conversion lift, description length, and bilingual keyword signals.', emptyTitle: 'No brief forensics indexed yet', emptyDesc: 'Attachment lifts and keyword signals populate as full project descriptions are parsed.', emptyAction: 'Inspect Parser Telemetry', emptyActionRoute: '/admin/telemetry' },
            { path: '/admin/scoring', title: 'Sniper & Scoring', icon: 'crosshair', subtitle: 'Rank live open opportunities across all selected platforms with graceful handling of hidden fields.', emptyTitle: 'Scoring models awaiting baseline cohorts', emptyDesc: 'Live opportunity rankings activate once baseline history is available.', emptyAction: 'Review Lifecycle Data', emptyActionRoute: '/admin/lifecycle' },
            { path: '/admin/abuse', title: 'Abusing Projects', icon: 'shield-alert', subtitle: 'Non-ML statistical anomaly scoring (AASE), curved EWMA bot-wave flow detection, and false-positive protection across platforms.', emptyTitle: 'No abuse telemetry scored yet', emptyDesc: 'Curved abuse flow charts and mathematical AASE scores populate once rolling 30-day rate medians and MAD spreads are indexed.', emptyAction: 'Inspect Scraper Telemetry', emptyActionRoute: '/admin/telemetry' },
            { path: '/admin/parity', title: 'Data Parity Reports', icon: 'file-bar-chart-2', subtitle: 'Audit what data each platform HAS, HAS MORE (exclusive signals), or HAS NOT compared to others.', emptyTitle: 'No platforms registered for parity audit', emptyDesc: 'Register at least one platform in the source registry to generate coverage and asymmetry reports.', emptyAction: 'Open Settings & Storage', emptyActionRoute: '/admin/settings' }
          ]
        },
        {
          id: 'operations',
          label: 'Operations',
          routes: [
            { path: '/admin/telemetry', title: 'Scraper & Telemetry', icon: 'activity', subtitle: 'Independent per-platform pipeline controls, RPM caps, DOM drift tracking, and DuckDB VARIANT logs.', emptyTitle: 'Telemetry stream is currently idle', emptyDesc: 'Worker metrics and parser mismatch logs appear here once the background pipeline runs.', emptyAction: 'Open Settings & Storage', emptyActionRoute: '/admin/settings' },
            { path: '/admin/settings', title: 'Settings & Storage', icon: 'sliders-horizontal', subtitle: 'Platform capability matrix, per-source rate limits, encrypted session vaults, and Parquet storage.', emptyTitle: 'Using default runtime configuration', emptyDesc: 'No custom overrides are saved yet. Return to production view to edit settings.', emptyAction: 'Return to Production', emptyActionRoute: null }
          ]
        }
      ];

      const ROUTE_MAP = new Map();
      NAV_GROUPS.forEach(function (g) {
        g.routes.forEach(function (r) {
          ROUTE_MAP.set(r.path, Object.assign({}, r, { groupLabel: g.label }));
        });
      });
      const DEFAULT_ROUTE = '/admin/overview';

      /* =======================================================================
         3. APPLICATION STATE
         ======================================================================= */
      const state = {
        activePath: DEFAULT_ROUTE,
        previewMode: 'production',
        selectedPlatforms: ['mostaql', 'nafezly', 'upwork'], // Extensible array of active platform IDs
        platMenuOpen: false,
        isCollapsed: false,
        isMobileOpen: false,
        // Per-route interactive state
        overviewPulseMetric: 'volume', // 'volume' | 'awardRate'
        lifecycleTier: 'All Tiers',
        econSkill: '.NET / Blazor',
        econDays: 14,
        skillSearch: '',
        skillOceanFilter: 'All',
        timingTz: 'Africa/Cairo',
        timingLayer: 'volume', // 'volume' | 'budget' | 'density'
        timingCompareView: 'multiples', // 'multiples' | 'overlay'
        contentCategory: 'All',
        sniperMinScore: 72,
        parityFilter: 'all', // 'all' | 'more' | 'missing' | 'full'
        parityFocusPlatform: 'all', // 'all' | platformId
        parityScopeMode: 'all', // 'all' (registered) | 'selected' (active scope)
        abuseTimeframe: '14d', // '14d' | '24h'
        abuseFlowMetric: 'count', // 'count' | 'pct'
        abuseVerdictFilter: 'all', // 'all' | 'abusive_high' | 'suspicious_watch' | 'stale_benchmark' | 'clean'
        abuseMinScore: 0,
        variantPlatform: 'mostaql',
        variantField: 'all',
        pipelines: {
          mostaql: { paused: false, rpm: 11.8, maxRpm: 28, workers: 4, httpOk: 99.6, pressure: 1.0, polls: 1440, cookieRevealed: false, cookie: 'mostaql_session=eyJpdiI6Iks3Z2h...DPAPI_KEY_V2_94f2a8c' },
          nafezly: { paused: false, rpm: 7.4,  maxRpm: 20, workers: 3, httpOk: 99.2, pressure: 1.0, polls: 960,  cookieRevealed: false, cookie: 'nafezly_session=eyJpdiI6Ik1xOWp...DPAPI_KEY_V2_31b8e4d' },
          upwork:  { paused: false, rpm: 14.2, maxRpm: 35, workers: 4, httpOk: 98.4, pressure: 1.15, polls: 1680, cookieRevealed: false, cookie: 'upwork_oauth_token=oauth2v2_8b7c...DPAPI_KEY_V2_77c1f9a' }
        },
        jobs: [
          { id: 'DatabaseMaintenanceJob', schedule: 'Every 6h (PeriodicTimer)', detail: 'SQLite WAL truncate + DuckDB CHECKPOINT', lastRun: '2h 14m ago' },
          { id: 'ParquetArchiveJob', schedule: 'Daily 03:00 UTC (Cronos)', detail: '90d multi-source retention -> ZSTD Parquet rotation', lastRun: '16h ago' },
          { id: 'AnomalyAndRollupJob', schedule: 'Hourly :05 (Cronos)', detail: 'Per-platform Z-score |Z|>2.5 scan + FusionCache warm', lastRun: '34m ago' },
          { id: 'HealthAndDiskGuardJob', schedule: 'Every 30m (PeriodicTimer)', detail: 'Volume check: 684 MB / 1024 MB (66.8%)', lastRun: '9m ago' }
        ]
      };

      /* =======================================================================
         4. MULTI-PLATFORM ANALYTICS DATASETS
         ======================================================================= */
      const OVERVIEW_DATA = {
        mostaql: {
          discovered24h: 124, discoveredDelta: '+6.9%',
          fillRate: 41.8, fillSub: '45d Audited: 44.1% · N=3,420',
          timeToHire: 6.4, timeSub: 'P25 2.1h · P75 24.8h',
          posted14d: [114, 122, 98, 108, 128, 134, 121, 126, 118, 102, 120, 129, 119, 124],
          awards14d: [48, 52, 41, 46, 55, 58, 51, 54, 49, 43, 52, 56, 51, 53],
          sameDayRate14d: [19.3, 21.3, 18.4, 20.4, 21.1, 22.4, 19.8, 20.6, 19.5, 18.6, 20.8, 21.7, 20.2, 20.9]
        },
        nafezly: {
          discovered24h: 68, discoveredDelta: '+11.4%',
          fillRate: 36.2, fillSub: '21d Matured · N=1,840',
          timeToHire: 9.1, timeSub: 'P25 3.4h · P75 31.2h',
          posted14d: [58, 63, 51, 56, 67, 72, 64, 69, 62, 53, 65, 71, 64, 68],
          awards14d: [21, 24, 18, 20, 25, 27, 23, 26, 22, 19, 24, 26, 23, 25],
          sameDayRate14d: [15.4, 16.8, 14.2, 15.9, 17.1, 18.0, 16.1, 16.9, 15.6, 14.9, 16.5, 17.4, 16.2, 16.8]
        },
        upwork: {
          discovered24h: 318, discoveredDelta: '+4.2%',
          fillRate: null, fillSub: 'Not exposed publicly',
          timeToHire: null, timeSub: 'No award timestamps',
          posted14d: [292, 310, 268, 285, 326, 342, 308, 319, 298, 274, 312, 334, 305, 318],
          awards14d: null,
          sameDayRate14d: null
        }
      };

      const ALERTS_DATA = [
        { platform: 'mostaql', badgeCls: 'badge-danger', icon: 'shield-alert', tag: 'Abuse Surge', title: 'Guarded EWMA Bot Wave detected (Dec 2–4 · Z = +6.4σ)', desc: 'Cluster of newly registered mobile-dev accounts posting $2.5k/mo–$10k/4d briefs with 0 ongoing communications.', jump: '/admin/abuse', btnLabel: 'Open Abusing Projects' },
        { platform: 'mostaql', badgeCls: 'badge-warn', icon: 'alert-triangle', tag: 'DOM Drift', title: 'InferenceEngine fallback elevated on hire_rate (6.4%)', desc: 'StructuralExtractor missed wrapper class on 23 Mostaql detail pages; regex fallback recovered 100% of values.', jump: '/admin/telemetry', btnLabel: 'Inspect Telemetry' },
        { platform: 'nafezly', badgeCls: 'badge-accent', icon: 'sparkles', tag: 'Exclusive Lift', title: 'Supervised Escrow ("مشرف عليه") briefs hit 57.8% fill rate', desc: 'Platform-supervised Nafezly briefs converted +21.4pp higher than standard self-managed listings over 30d.', jump: '/admin/clients', btnLabel: 'View Client Signal' },
        { platform: 'upwork', badgeCls: 'badge-warn', icon: 'shield-alert', tag: 'Partial Data', title: 'Upwork hides bidder profiles & final award timestamps', desc: '5 of 12 baseline fields are masked on public feeds; Connects & Lifetime Spend exclusive chart remains active.', jump: '/admin/parity', btnLabel: 'Open Parity Report' }
      ];

      const ECON_ESTIMATOR_MAP = {
        '.NET / Blazor':   { mostaql: 48, nafezly: 36, upwork: 115 },
        'AI / LLM & RAG':  { mostaql: 62, nafezly: 46, upwork: 145 },
        'Flutter Mobile':  { mostaql: 42, nafezly: 32, upwork: 95 },
        'UI/UX (Figma)':   { mostaql: 36, nafezly: 28, upwork: 88 },
        'Salla / Zid API': { mostaql: 34, nafezly: 26, upwork: 72 },
        'WordPress':       { mostaql: 18, nafezly: 14, upwork: 48 }
      };

      const SKILLS_DATA = [
        { platform: 'mostaql', name: 'AI / LLM & RAG', category: 'AI & Data', n: 184, wow: 38.4, budget: 640, bidsPer100: 1.8, fill: 58.2, ocean: 'Blue Ocean' },
        { platform: 'mostaql', name: '.NET / Blazor', category: 'Engineering', n: 92, wow: 21.8, budget: 520, bidsPer100: 2.1, fill: 54.5, ocean: 'Blue Ocean' },
        { platform: 'mostaql', name: 'Flutter Mobile', category: 'Mobile', n: 312, wow: 11.5, budget: 480, bidsPer100: 4.2, fill: 47.0, ocean: 'Balanced' },
        { platform: 'mostaql', name: 'WordPress', category: 'CMS / Web', n: 685, wow: -4.8, budget: 110, bidsPer100: 14.2, fill: 34.2, ocean: 'Red Ocean' },
        { platform: 'nafezly', name: 'AI / LLM & RAG', category: 'AI & Data', n: 98, wow: 42.1, budget: 440, bidsPer100: 2.2, fill: 51.4, ocean: 'Blue Ocean' },
        { platform: 'nafezly', name: 'Salla / Zid API', category: 'E-Commerce', n: 156, wow: 24.6, budget: 210, bidsPer100: 4.5, fill: 46.8, ocean: 'Balanced' },
        { platform: 'nafezly', name: 'Logo & Branding', category: 'Design', n: 320, wow: -7.2, budget: 65, bidsPer100: 17.8, fill: 27.5, ocean: 'Red Ocean' },
        { platform: 'upwork',  name: 'AI / LLM & RAG', category: 'AI & Data', n: 640, wow: 51.0, budget: 1450, bidsPer100: 2.6, fill: null, ocean: 'Blue Ocean' },
        { platform: 'upwork',  name: '.NET / Blazor', category: 'Engineering', n: 290, wow: 16.4, budget: 1220, bidsPer100: 3.1, fill: null, ocean: 'Blue Ocean' },
        { platform: 'upwork',  name: 'WordPress', category: 'CMS / Web', n: 1140, wow: -3.2, budget: 260, bidsPer100: 12.9, fill: null, ocean: 'Red Ocean' }
      ];

      const CONTENT_KEYWORDS = [
        { platform: 'mostaql', phrase: 'عمل مستمر / شهري', category: 'Retention', n: 329, fill: 54.8, budget: 460, signal: 'High LTV' },
        { platform: 'mostaql', phrase: 'شركة / مؤسسة', category: 'Entity', n: 518, fill: 56.4, budget: 540, signal: 'Verified Buyer' },
        { platform: 'mostaql', phrase: 'نسبة من الأرباح / شراكة', category: 'Red Flags', n: 194, fill: 8.2, budget: 65, signal: 'Avoid (Ghost)' },
        { platform: 'nafezly', phrase: 'مشرف عليه / ضمان', category: 'Entity', n: 246, fill: 57.8, budget: 420, signal: 'Escrow Verified' },
        { platform: 'nafezly', phrase: 'عاجل / خلال ساعات', category: 'Urgency', n: 184, fill: 43.2, budget: 95, signal: 'Fast Sprint' },
        { platform: 'upwork',  phrase: 'Long-term / Retainer', category: 'Retention', n: 612, fill: null, budget: 1850, signal: 'Enterprise LTV' },
        { platform: 'upwork',  phrase: 'Equity only / Rev-share', category: 'Red Flags', n: 128, fill: null, budget: 120, signal: 'Low Cash Signal' }
      ];

      const SNIPER_QUEUE = [
        {
          id: 'M-948210', platform: 'mostaql',
          title: 'بناء لوحة تحكم تحليلات مالية عبر Blazor + API',
          budget: '$500–1000', age: '18m ago', bidsLabel: '4 bids', bcqi: 'Low (24)', score: 94, fillProb: '76%',
          client: 'KSA FinTech Co. (88% Hire · 14 Completed)',
          breakdown: { seriousness: 96, budgetStrength: 92, lowBcqi: 95, freshness: 93 },
          notes: 'Attached 12-page PDF functional spec + Swagger schema. Only 1 rated bidder so far.'
        },
        {
          id: 'N-412088', platform: 'nafezly',
          title: 'أتمتة تحسين السير الذاتية (CV) عبر Python و LLM — مشرف عليه',
          budget: '$250–500', age: '26m ago', bidsLabel: '3 bids', bcqi: 'Low (28)', score: 91, fillProb: '73%',
          client: 'Cairo HR Tech (Supervised Escrow · 87% Match)',
          breakdown: { seriousness: 92, budgetStrength: 86, lowBcqi: 93, freshness: 92 },
          notes: 'Platform-supervised escrow ("مشرف عليه") with clear API deliverables and minimal early bids.'
        },
        {
          id: 'U-778420', platform: 'upwork',
          title: 'Build Multi-Tenant .NET 9 Analytics API + DuckDB Pipeline',
          budget: '$2,500 Fixed', age: '14m ago', bidsLabel: '5 to 10 (range)', bcqi: 'Masked', score: 88, fillProb: 'N/A',
          client: 'US SaaS Corp ($120k+ Spent · Payment Verified · 12 Connects)',
          breakdown: { seriousness: 95, budgetStrength: 96, lowBcqi: null, freshness: 94 },
          notes: 'Re-weighted sniper score without BCQI/award history; backed by $120k+ verified client lifetime spend.'
        },
        {
          id: 'M-948188', platform: 'mostaql',
          title: 'ربط متجر سلة مع نظام ERP خارجي عبر Webhooks',
          budget: '$250–500', age: '47m ago', bidsLabel: '7 bids', bcqi: 'Moderate (44)', score: 84, fillProb: '64%',
          client: 'Gulf Retail Labs (75% Hire · 6 Completed)',
          breakdown: { seriousness: 85, budgetStrength: 84, lowBcqi: 82, freshness: 85 },
          notes: 'Includes API documentation DOCX. 5-star bidder presence is currently minimal.'
        },
        {
          id: 'N-412054', platform: 'nafezly',
          title: 'تصميم واجهة متجر إلكتروني متكامل على Figma',
          budget: '$150–300', age: '1h 05m ago', bidsLabel: '6 bids', bcqi: 'Moderate (47)', score: 78, fillProb: '56%',
          client: 'Delta Retail (70% Hire · 4 Completed)',
          breakdown: { seriousness: 80, budgetStrength: 76, lowBcqi: 78, freshness: 79 },
          notes: 'Clean bilingual brief with wireframes referenced; moderate bidder density.'
        },
        {
          id: 'U-778391', platform: 'upwork',
          title: 'Senior Flutter Engineer for POS Offline Sync App',
          budget: '$1,200 Fixed', age: '52m ago', bidsLabel: '10 to 15 (range)', bcqi: 'Masked', score: 75, fillProb: 'N/A',
          client: 'UK Commerce Ltd ($18k Spent · Payment Verified · 8 Connects)',
          breakdown: { seriousness: 82, budgetStrength: 86, lowBcqi: null, freshness: 74 },
          notes: 'Strong verified spend & reasonable Connects cost, though proposal range is warming up.'
        }
      ];

      /* =======================================================================
         5. DOM REFERENCES & CORE UTILITIES
         ======================================================================= */
      const appShell = document.getElementById('app-shell');
      const railNav = document.getElementById('rail-nav');
      const mainContent = document.getElementById('main-content');
      const topbarRouteSlug = document.getElementById('topbar-route-slug');
      const syncStatusText = document.getElementById('sync-status-text');
      const topbarSyncDot = document.getElementById('topbar-sync-dot');
      const sidebarPipelineDot = document.getElementById('sidebar-pipeline-dot');
      const refreshCacheBtn = document.getElementById('refresh-cache-btn');
      const platDropdownWrap = document.getElementById('plat-dropdown-wrap');
      const platDropdownTrigger = document.getElementById('plat-dropdown-trigger');
      const platLogoRibbon = document.getElementById('plat-logo-ribbon');
      const platTriggerSummary = document.getElementById('plat-trigger-summary');
      const platDropdownPopover = document.getElementById('plat-dropdown-popover');
      const collapseBtn = document.getElementById('collapse-rail-btn');
      const mobileMenuBtn = document.getElementById('mobile-menu-btn');
      const mobileCloseBtn = document.getElementById('mobile-close-btn');
      const drawerBackdrop = document.getElementById('drawer-backdrop');
      const srAnnouncer = document.getElementById('sr-announcer');
      const modalRoot = document.getElementById('modal-root');
      const toastContainer = document.getElementById('toast-container');
      const stateButtons = Array.from(document.querySelectorAll('.state-btn'));

      let activeCharts = [];
      let activeSliders = [];
      let isMorphing = false;
      const prefersReducedMotion = Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

      function esc(val) {
        return String(val === undefined || val === null ? '' : val)
          .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
          .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
      }

      function gridCls(count, kind) {
        const n = Math.max(1, Math.min(3, count || 1));
        return 'ui-grid ui-grid--n' + n + (kind === 'chart' ? ' ui-grid--chart' : '');
      }

      function refreshIcons() {
        if (window.lucide && typeof window.lucide.createIcons === 'function') {
          try { window.lucide.createIcons(); } catch (_) {}
        }
      }

      function destroyCharts() {
        activeCharts.forEach(function (c) { try { c.destroy(); } catch (_) {} });
        activeCharts = [];
        activeSliders.forEach(function (s) { try { if (s && typeof s.destroy === 'function') s.destroy(); } catch (_) {} });
        activeSliders = [];
      }

      /**
       * Mounts a pro noUiSlider (smooth pointer drag, zero page re-render) with
       * a custom-styled native <input type="range"> fallback when offline.
       */
      function mountProSlider(selector, opts) {
        const host = typeof selector === 'string' ? document.querySelector(selector) : selector;
        if (!host) return null;
        const min = Number(opts.min);
        const max = Number(opts.max);
        const step = Number(opts.step || 1);
        const startVal = Math.max(min, Math.min(max, Number(opts.value)));
        const accent = opts.accent || '#1C6B7C';

        host.innerHTML = '';
        host.style.setProperty('--slider-accent', accent);

        if (typeof window.noUiSlider !== 'undefined' && typeof window.noUiSlider.create === 'function') {
          const track = document.createElement('div');
          track.className = 'calm-noui';
          track.style.setProperty('--slider-accent', accent);
          host.appendChild(track);
          try {
            const instance = window.noUiSlider.create(track, {
              start: [startVal],
              connect: 'lower',
              step: step,
              range: { min: min, max: max },
              behaviour: 'tap-drag',
              animate: false
            });
            let initialized = false;
            instance.on('update', function (values) {
              const num = Math.round(Number(values[0]) / step) * step;
              if (!initialized) {
                initialized = true;
                return;
              }
              if (typeof opts.onInput === 'function') opts.onInput(num);
            });
            activeSliders.push(instance);
            return instance;
          } catch (_) {
            // Fall through to native styled range
          }
        }

        // Graceful offline native fallback
        const inp = document.createElement('input');
        inp.type = 'range';
        inp.className = 'calm-range-fallback';
        inp.min = String(min);
        inp.max = String(max);
        inp.step = String(step);
        inp.value = String(startVal);
        const setPct = function (v) {
          const pct = ((v - min) / Math.max(1, max - min)) * 100;
          inp.style.setProperty('--pct', pct.toFixed(1) + '%');
        };
        setPct(startVal);
        inp.addEventListener('input', function (e) {
          const num = Number(e.target.value);
          setPct(num);
          if (typeof opts.onInput === 'function') opts.onInput(num);
        });
        host.appendChild(inp);
        return inp;
      }

      function mountChart(selector, config) {
        const el = typeof selector === 'string' ? document.querySelector(selector) : selector;
        if (!el) return null;
        if (typeof ApexCharts === 'undefined') {
          el.innerHTML = '<div class="py-10 px-4 text-center text-xs text-[#46636C]">ApexCharts CDN unavailable offline.</div>';
          return null;
        }
        try {
          el.innerHTML = '';
          const chart = new ApexCharts(el, config);
          chart.render();
          activeCharts.push(chart);
          return chart;
        } catch (err) {
          el.innerHTML = '<div class="py-8 px-4 text-center text-xs font-mono-slug text-[#B54545]">Chart fallback: ' + esc(err && err.message ? err.message : 'Error') + '</div>';
          return null;
        }
      }

      function baseChartOpts(height) {
        return {
          chart: {
            height: height || 310,
            fontFamily: 'Plus Jakarta Sans, sans-serif',
            background: 'transparent',
            toolbar: { show: false },
            animations: {
              enabled: !prefersReducedMotion,
              easing: 'easeinout',
              speed: 320,
              animateGradually: { enabled: true, delay: 45 },
              dynamicAnimation: { enabled: true, speed: 240 }
            }
          },
          grid: { borderColor: 'rgba(21, 52, 62, 0.08)', strokeDashArray: 4, padding: { left: 8, right: 12 } },
          dataLabels: { enabled: false },
          legend: { position: 'top', horizontalAlign: 'left', fontSize: '12.5px', fontWeight: 600, labels: { colors: '#16323B' }, markers: { radius: 4 } },
          tooltip: { theme: 'light', style: { fontSize: '12px', fontFamily: 'Plus Jakarta Sans, sans-serif' } }
        };
      }

      function showToast(message) {
        if (!toastContainer) return;
        const item = document.createElement('div');
        item.className = 'toast-item';
        item.innerHTML = '<i data-lucide="check-circle-2" class="w-4 h-4 text-[#7ED4E2] shrink-0"></i><span>' + esc(message) + '</span>';
        toastContainer.appendChild(item);
        refreshIcons();
        setTimeout(function () {
          item.style.opacity = '0';
          item.style.transition = 'opacity 180ms ease';
          setTimeout(function () { if (item.parentNode) item.parentNode.removeChild(item); }, 200);
        }, 3000);
      }

      function announce(msg) {
        if (!srAnnouncer) return;
        srAnnouncer.textContent = '';
        window.requestAnimationFrame(function () { srAnnouncer.textContent = msg; });
      }

      function downloadCsv(filename, headers, rows) {
        try {
          const lines = [headers.join(',')].concat(rows.map(function (r) {
            return r.map(function (c) { return '"' + String(c).replace(/"/g, '""') + '"'; }).join(',');
          }));
          const blob = new Blob([lines.join('\n')], { type: 'text/csv;charset=utf-8;' });
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url; a.setAttribute('download', filename);
          document.body.appendChild(a); a.click(); document.body.removeChild(a);
          URL.revokeObjectURL(url);
        } catch (_) {
          showToast('CSV prepared (' + rows.length + ' rows)');
        }
      }

      function openModal(html) {
        if (!modalRoot) return;
        modalRoot.innerHTML = '<div class="modal-backdrop" id="active-modal-backdrop" role="dialog" aria-modal="true"><div class="modal-card">' + html + '</div></div>';
        refreshIcons();
        const bd = document.getElementById('active-modal-backdrop');
        if (bd) bd.addEventListener('click', function (e) { if (e.target === bd) closeModal(); });
        const closeBtn = modalRoot.querySelector('[data-close-modal]');
        if (closeBtn) closeBtn.addEventListener('click', closeModal);
      }

      function closeModal() {
        if (modalRoot) modalRoot.innerHTML = '';
      }

      /* =======================================================================
         6. PLATFORM SCOPE, IDENTITY TOKENS & CIRCULAR RADIAL REVEAL MORPH
         ======================================================================= */
      function getSelectedPlatforms() {
        return PLATFORMS.filter(function (p) { return state.selectedPlatforms.indexOf(p.id) !== -1; });
      }

      function isMultiMode() {
        return state.selectedPlatforms.length > 1;
      }

      function splitByCapability(capKey) {
        const selected = getSelectedPlatforms();
        return {
          supported: selected.filter(function (p) { return Boolean(p.capabilities[capKey]); }),
          unsupported: selected.filter(function (p) { return !p.capabilities[capKey]; })
        };
      }

      function applyIdentityTokens() {
        const root = document.documentElement;
        const selected = getSelectedPlatforms();
        if (selected.length === 1) {
          const p = selected[0];
          root.style.setProperty('--accent', p.accentInk || p.color);
          root.style.setProperty('--accent-hover', p.accentHover || p.color);
          root.style.setProperty('--accent-soft', p.accentSoft || p.softBg);
          root.style.setProperty('--morph-color', p.color);
        } else {
          root.style.setProperty('--accent', '#1C6B7C');
          root.style.setProperty('--accent-hover', '#155766');
          root.style.setProperty('--accent-soft', 'rgba(28, 107, 124, 0.12)');
          root.style.setProperty('--morph-color', '#1C6B7C');
        }
      }

      function runMorph(originEl, ringColor, applyFn, duration) {
        if (isMorphing) { applyFn(); return; }
        const vw = window.innerWidth, vh = window.innerHeight;
        let cx = vw / 2, cy = vh / 2;
        if (originEl && typeof originEl.getBoundingClientRect === 'function') {
          const r = originEl.getBoundingClientRect();
          cx = r.left + r.width / 2;
          cy = r.top + r.height / 2;
        }
        const maxRadius = Math.hypot(Math.max(cx, vw - cx), Math.max(cy, vh - cy));

        if (typeof document.startViewTransition !== 'function' || prefersReducedMotion) {
          applyFn();
          return;
        }

        const px = ((cx / vw) * 100) + '%';
        const py = ((cy / vh) * 100) + '%';
        const radiusPct = (maxRadius / (Math.hypot(vw, vh) / Math.SQRT2)) * 100;
        const clip = ['circle(0% at ' + px + ' ' + py + ')', 'circle(' + radiusPct + '% at ' + px + ' ' + py + ')'];
        const dur = duration || 480;
        const root = document.documentElement;
        let ring = null;

        isMorphing = true;
        root.style.setProperty('--morph-dur', dur + 'ms');
        root.style.setProperty('--morph-clip-from', clip[0]);
        root.style.setProperty('--morph-color', ringColor || '#1C6B7C');

        try {
          const t = document.startViewTransition(function () {
            applyFn();
            ring = document.createElement('div');
            ring.className = 'morph-ring';
            ring.style.left = (cx - maxRadius) + 'px';
            ring.style.top = (cy - maxRadius) + 'px';
            ring.style.width = ring.style.height = (maxRadius * 2) + 'px';
            ring.style.viewTransitionName = 'ring';
            document.body.appendChild(ring);
          });

          if (t && t.ready && t.ready.then) {
            t.ready.then(function () {
              root.animate(
                { clipPath: clip },
                { duration: dur, easing: 'ease-in-out', fill: 'forwards', pseudoElement: '::view-transition-new(root)' }
              );
            }).catch(function () {});
          }
          if (t && t.finished && t.finished.finally) {
            t.finished.finally(function () {
              isMorphing = false;
              if (ring && ring.parentNode) ring.remove();
              root.style.removeProperty('--morph-dur');
              root.style.removeProperty('--morph-clip-from');
            });
          } else {
            isMorphing = false;
          }
        } catch (_) {
          isMorphing = false;
          applyFn();
        }
      }

      function renderPlatformBadge(platId) {
        const p = PLATFORM_MAP.get(platId);
        if (!p) return '';
        return (
          '<span class="plat-badge" style="background:' + p.softBg + ';color:' + p.color + ';border-color:' + p.color + '33;">' +
            '<span class="plat-dot" style="background:' + p.color + ';"></span>' +
            esc(p.label) +
          '</span>'
        );
      }

      /* MagicUI AnimatedShinyText Pill Badge for Platform-Exclusive Extra Data */
      function renderShinyBadge(text, accentColor) {
        const c = accentColor || '#1C6B7C';
        return (
          '<span class="shiny-badge" style="--shiny-accent:' + c + ';">' +
            '<i data-lucide="sparkles" class="shiny-badge-icon"></i>' +
            '<span class="shiny-text">' + esc(text) + '</span>' +
          '</span>'
        );
      }

      function renderPartialWarning(unsupportedList, capKey) {
        if (!unsupportedList || unsupportedList.length === 0) return '';
        const names = unsupportedList.map(function (p) { return p.label; }).join(', ');
        const reasons = unsupportedList.map(function (p) {
          return '<strong>' + esc(p.label) + ':</strong> ' + esc(p.limitations[capKey] || 'Data not exposed by this platform.');
        }).join(' · ');
        return (
          '<div class="partial-warn-banner" role="note">' +
            '<i data-lucide="alert-triangle" class="w-4 h-4"></i>' +
            '<div>' +
              '<div class="font-bold text-[#6E4112]">Partial Platform Coverage — Excluded: ' + esc(names) + '</div>' +
              '<div class="text-xs mt-0.5">' + reasons + '</div>' +
            '</div>' +
          '</div>'
        );
      }

      function renderUnsupportedCard(unsupportedList, capKey, featureTitle) {
        const names = unsupportedList.map(function (p) { return p.label; }).join(' & ');
        const reasons = unsupportedList.map(function (p) {
          return '<li class="text-xs text-[#46636C]"><strong>' + esc(p.label) + ':</strong> ' + esc(p.limitations[capKey] || 'Not available from this source.') + '</li>';
        }).join('');
        const supportedAll = PLATFORMS.filter(function (p) { return p.capabilities[capKey]; });
        const addIds = supportedAll.map(function (p) { return p.id; }).join(',');
        const addNames = supportedAll.map(function (p) { return p.label; }).join(' + ');

        return (
          '<div class="unsupported-card">' +
            '<div class="unsupported-icon"><i data-lucide="shield-alert" class="w-6 h-6"></i></div>' +
            '<h3 class="text-base font-extrabold text-[#16323B] m-0">' + esc(featureTitle) + ' Unavailable for ' + esc(names) + '</h3>' +
            '<p class="text-xs text-[#46636C] max-w-xl m-0">The currently selected platform(s) do not expose the underlying telemetry required for this visualization:</p>' +
            '<ul class="list-none p-0 m-0 space-y-1">' + reasons + '</ul>' +
            (supportedAll.length > 0
              ? '<button type="button" class="btn-primary mt-2 include-supported-btn" data-add-platforms="' + esc(addIds) + '">' +
                  '<i data-lucide="plus-circle" class="w-4 h-4"></i> Include Supported Platforms (' + esc(addNames) + ')' +
                '</button>'
              : '') +
          '</div>'
        );
      }

      function bindIncludeSupportedButtons() {
        document.querySelectorAll('.include-supported-btn').forEach(function (btn) {
          btn.addEventListener('click', function () {
            const ids = (btn.dataset.addPlatforms || '').split(',').filter(Boolean);
            runMorph(btn, '#1C6B7C', function () {
              ids.forEach(function (id) {
                if (state.selectedPlatforms.indexOf(id) === -1) state.selectedPlatforms.push(id);
              });
              applyIdentityTokens();
              renderPlatformDropdown();
              updatePipelineIndicators();
              renderPage();
            }, 480);
            showToast('Added supported platforms to current scope.');
          });
        });
      }

      function setPlatMenuOpen(open) {
        state.platMenuOpen = Boolean(open);
        if (platDropdownPopover) platDropdownPopover.classList.toggle('is-open', state.platMenuOpen);
        if (platDropdownTrigger) platDropdownTrigger.setAttribute('aria-expanded', String(state.platMenuOpen));
      }

      function renderPlatformDropdown() {
        const selected = getSelectedPlatforms();
        if (platLogoRibbon) {
          platLogoRibbon.innerHTML = selected.map(function (p) {
            const paused = state.pipelines[p.id] && state.pipelines[p.id].paused;
            return (
              '<span class="logo-tile font-arabic" style="background:' + p.color + ';color:' + (p.tileText || '#fff') + ';" title="' + esc(p.label) + '">' +
                esc(p.shortCode) +
                '<span class="live-pip ' + (paused ? 'is-paused' : '') + '"></span>' +
              '</span>'
            );
          }).join('');
        }
        if (platTriggerSummary) {
          platTriggerSummary.textContent = selected.length === 1
            ? selected[0].label
            : (selected.length + ' Active');
        }
        if (!platDropdownPopover) return;

        const allSelected = state.selectedPlatforms.length === PLATFORMS.length;
        const rowsHtml = PLATFORMS.map(function (p) {
          const active = state.selectedPlatforms.indexOf(p.id) !== -1;
          const paused = state.pipelines[p.id] && state.pipelines[p.id].paused;
          const covCls = p.coveragePct === 100 ? 'badge-ok' : (p.coveragePct >= 85 ? 'badge-accent' : 'badge-warn');
          return (
            '<div class="plat-popover-row ' + (active ? 'is-active' : '') + '" data-plat-toggle="' + p.id + '" role="menuitemcheckbox" aria-checked="' + active + '">' +
              '<div class="flex items-center gap-2.5 min-w-0">' +
                '<span class="plat-check-box ' + (active ? 'is-checked' : '') + '" style="' + (active ? 'background:' + p.color + ';' : '') + '">' +
                  (active ? '<i data-lucide="check" class="w-3 h-3"></i>' : '') +
                '</span>' +
                '<span class="logo-tile font-arabic" style="margin-left:0;background:' + p.color + ';color:' + (p.tileText || '#fff') + ';">' +
                  esc(p.shortCode) +
                  '<span class="live-pip ' + (paused ? 'is-paused' : '') + '"></span>' +
                '</span>' +
                '<div class="min-w-0">' +
                  '<div class="text-xs font-extrabold text-[#16323B] leading-tight">' + esc(p.label) + ' <span class="font-arabic font-semibold text-[#46636C]">(' + esc(p.ar) + ')</span></div>' +
                  '<div class="text-[11px] font-mono-slug text-[#46636C] truncate">' + esc(p.domain) + '</div>' +
                '</div>' +
              '</div>' +
              '<div class="flex items-center gap-1.5 shrink-0">' +
                '<span class="badge ' + covCls + ' font-mono-slug" style="padding:2px 6px;font-size:10.5px;">' + p.coveragePct + '%</span>' +
                '<button type="button" class="plat-only-btn" data-plat-only="' + p.id + '" title="Isolate ' + esc(p.label) + ' only">Only</button>' +
              '</div>' +
            '</div>'
          );
        }).join('');

        platDropdownPopover.innerHTML =
          '<div class="plat-popover-head">' +
            '<span class="text-xs font-extrabold text-[#16323B]">Data Sources (' + PLATFORMS.length + ' Registered)</span>' +
            '<button type="button" class="plat-only-btn" data-plat-all="1" ' + (allSelected ? 'style="opacity:0.5;pointer-events:none;"' : '') + '>Select All</button>' +
          '</div>' +
          '<div class="flex flex-col gap-1">' + rowsHtml + '</div>' +
          '<div class="plat-popover-foot">' +
            '<span class="text-[11px] text-[#46636C]">Extensible N-Platform Registry</span>' +
            '<button type="button" class="btn-soft" id="popover-cap-btn" style="padding:4px 9px;font-size:11.5px;">' +
              '<i data-lucide="shield-alert" class="w-3.5 h-3.5 text-[#1C6B7C]"></i> Capabilities' +
            '</button>' +
          '</div>';

        refreshIcons();
      }
      function togglePlatform(platId, originEl) {
        const next = state.selectedPlatforms.slice();
        let ringColor = '#1C6B7C';

        if (platId === 'ALL') {
          if (next.length === PLATFORMS.length) return;
          state.selectedPlatforms = PLATFORMS.map(function (p) { return p.id; });
          ringColor = '#1C6B7C';
        } else {
          const idx = next.indexOf(platId);
          if (idx !== -1) {
            if (next.length === 1) {
              showToast('At least one platform must remain selected.');
              return;
            }
            next.splice(idx, 1);
          } else {
            next.push(platId);
          }
          ringColor = next.length === 1
            ? PLATFORM_MAP.get(next[0]).color
            : PLATFORM_MAP.get(platId).color;
          state.selectedPlatforms = next;
        }

        if (state.selectedPlatforms.indexOf(state.variantPlatform) === -1) {
          state.variantPlatform = state.selectedPlatforms[0];
        }

        runMorph(originEl || platDropdownTrigger, ringColor, function () {
          applyIdentityTokens();
          renderPlatformDropdown();
          updatePipelineIndicators();
          renderPage();
        }, 480);
      }

      function isolatePlatform(platId, originEl) {
        if (state.selectedPlatforms.length === 1 && state.selectedPlatforms[0] === platId) {
          setPlatMenuOpen(false);
          return;
        }
        const p = PLATFORM_MAP.get(platId);
        if (!p) return;
        setPlatMenuOpen(false);
        runMorph(originEl || platDropdownTrigger, p.color, function () {
          state.selectedPlatforms = [platId];
          state.variantPlatform = platId;
          applyIdentityTokens();
          renderPlatformDropdown();
          updatePipelineIndicators();
          renderPage();
        }, 480);
      }

      function openCapabilitiesModal() {
        const headers = PLATFORMS.map(function (p) {
          return '<th class="text-center">' + renderPlatformBadge(p.id) + '<div class="text-[10px] font-mono-slug text-[#46636C] mt-1">' + p.coveragePct + '%</div></th>';
        }).join('');

        const rows = CAPABILITY_LABELS.map(function (cap) {
          const cells = PLATFORMS.map(function (p) {
            if (p.capabilities[cap.key]) {
              return '<td class="text-center"><span class="badge badge-ok"><i data-lucide="check" class="w-3 h-3"></i> Full</span></td>';
            }
            const reason = p.limitations[cap.key] || 'Not exposed';
            return '<td class="text-center"><span class="badge badge-warn" data-tooltip="' + esc(reason) + '"><i data-lucide="alert-triangle" class="w-3 h-3"></i> Missing</span></td>';
          }).join('');
          return '<tr><td class="font-semibold text-[#16323B]">' + esc(cap.label) + '</td>' + cells + '</tr>';
        }).join('');

        openModal(
          '<div class="flex items-start justify-between gap-4 mb-4">' +
            '<div>' +
              '<h3 class="text-lg font-extrabold text-[#16323B] m-0">Per-Platform Data Capability Matrix</h3>' +
              '<p class="text-xs text-[#46636C] mt-1 mb-0">Charts automatically exclude unsupported platforms with an inline warning, and unlock exclusive charts where a platform provides richer data.</p>' +
            '</div>' +
            '<button type="button" class="btn-soft" data-close-modal aria-label="Close"><i data-lucide="x" class="w-4 h-4"></i></button>' +
          '</div>' +
          '<div class="table-wrap mb-4"><table class="calm-table"><thead><tr><th>Analytics Capability</th>' + headers + '</tr></thead><tbody>' + rows + '</tbody></table></div>' +
          '<div class="flex items-center justify-between gap-2">' +
            '<button type="button" class="btn-soft" id="modal-open-parity-btn"><i data-lucide="file-bar-chart-2" class="w-4 h-4 text-[#1C6B7C]"></i> Open Full Parity Report</button>' +
            '<button type="button" class="btn-primary" data-close-modal>Got It</button>' +
          '</div>'
        );

        const parityBtn = document.getElementById('modal-open-parity-btn');
        if (parityBtn) {
          parityBtn.addEventListener('click', function () {
            closeModal();
            navigateTo('/admin/parity', true);
          });
        }
      }

      function updatePipelineIndicators() {
        const selected = getSelectedPlatforms();
        const activeCount = selected.filter(function (p) { return !state.pipelines[p.id].paused; }).length;
        const allPaused = activeCount === 0;
        const totalRpm = selected.reduce(function (acc, p) {
          return acc + (state.pipelines[p.id].paused ? 0 : state.pipelines[p.id].rpm);
        }, 0);
        if (syncStatusText) {
          syncStatusText.textContent = allPaused
            ? 'Paused · 0 RPM'
            : ('Live · ' + selected.length + ' Source' + (selected.length > 1 ? 's' : '') + ' · ' + totalRpm.toFixed(1) + ' RPM');
        }
        if (topbarSyncDot) topbarSyncDot.classList.toggle('is-paused', allPaused);
        if (sidebarPipelineDot) sidebarPipelineDot.classList.toggle('is-paused', allPaused);
      }

      /* =======================================================================
         7. GLOBAL NON-CLIPPING FLOATING TOOLTIP (#global-tooltip)
         ======================================================================= */
      let activeTooltipEl = null;
      function positionGlobalTooltip(target) {
        const tip = document.getElementById('global-tooltip');
        if (!tip || !target) return;
        const rect = target.getBoundingClientRect();
        const tipRect = tip.getBoundingClientRect();
        const pad = 12;
        let left = Math.max(pad, Math.min(window.innerWidth - tipRect.width - pad, rect.left + rect.width / 2 - tipRect.width / 2));
        let top = rect.top - tipRect.height - 10;
        if (top < pad) top = rect.bottom + 10;
        if (top + tipRect.height > window.innerHeight - pad) top = Math.max(pad, window.innerHeight - tipRect.height - pad);
        tip.style.left = Math.round(left) + 'px';
        tip.style.top = Math.round(top) + 'px';
      }
      function showGlobalTooltip(target) {
        const tip = document.getElementById('global-tooltip');
        if (!tip || !target) return;
        const mainText = target.getAttribute('data-tooltip');
        if (!mainText) return;
        const subText = target.getAttribute('data-tooltip-sub');
        activeTooltipEl = target;
        tip.innerHTML = '<div class="global-tooltip-main font-arabic" dir="auto">' + esc(mainText) + '</div>' +
          (subText ? '<div class="global-tooltip-sub" dir="auto">' + esc(subText) + '</div>' : '');
        tip.classList.add('is-visible');
        tip.setAttribute('aria-hidden', 'false');
        positionGlobalTooltip(target);
      }
      function hideGlobalTooltip() {
        const tip = document.getElementById('global-tooltip');
        activeTooltipEl = null;
        if (!tip) return;
        tip.classList.remove('is-visible');
        tip.setAttribute('aria-hidden', 'true');
      }
      function initGlobalTooltip() {
        document.addEventListener('mouseover', function (e) {
          const target = e.target.closest('[data-tooltip]');
          if (target) showGlobalTooltip(target);
          else if (activeTooltipEl) hideGlobalTooltip();
        });
        document.addEventListener('mouseout', function (e) {
          if (!activeTooltipEl) return;
          if (!e.relatedTarget || !activeTooltipEl.contains(e.relatedTarget)) hideGlobalTooltip();
        });
        document.addEventListener('focusin', function (e) {
          const target = e.target.closest('[data-tooltip]');
          if (target) showGlobalTooltip(target);
        });
        document.addEventListener('focusout', hideGlobalTooltip);
        window.addEventListener('scroll', hideGlobalTooltip, true);
        window.addEventListener('resize', hideGlobalTooltip);
      }

      /* =======================================================================
         8. SIDEBAR, EMPTY & LOADING RENDERERS
         ======================================================================= */
      function renderSidebar() {
        if (!railNav) return;
        railNav.innerHTML = NAV_GROUPS.map(function (group) {
          const items = group.routes.map(function (route) {
            const isActive = route.path === state.activePath;
            return (
              '<li class="nav-item">' +
                '<button type="button" class="nav-btn" data-route="' + esc(route.path) + '" aria-current="' + (isActive ? 'page' : 'false') + '">' +
                  '<i data-lucide="' + esc(route.icon) + '"></i>' +
                  '<span class="nav-label">' + esc(route.title) + '</span>' +
                '</button>' +
              '</li>'
            );
          }).join('');
          return '<div class="nav-group"><div class="nav-group-label">' + esc(group.label) + '</div><ul class="nav-list">' + items + '</ul></div>';
        }).join('');
        refreshIcons();
      }

      function renderEmptyState(route) {
        return (
          '<section class="empty-panel">' +
            '<div class="empty-icon"><i data-lucide="' + esc(route.icon) + '" class="w-6 h-6"></i></div>' +
            '<h2 class="empty-title">' + esc(route.emptyTitle) + '</h2>' +
            '<p class="empty-desc">' + esc(route.emptyDesc) + '</p>' +
            '<button type="button" class="btn-primary" id="empty-primary-action" data-target-route="' + esc(route.emptyActionRoute || '') + '">' + esc(route.emptyAction) + '</button>' +
          '</section>'
        );
      }

      function renderLoadingState(routeTitle) {
        return (
          '<div class="page-stack" role="status" aria-label="Loading ' + esc(routeTitle) + '">' +
            '<div class="skel-zone"><div class="ui-grid ui-grid--kpi">' +
              '<div class="skel-block h-24"></div><div class="skel-block h-24"></div><div class="skel-block h-24"></div><div class="skel-block h-24"></div>' +
            '</div></div>' +
            '<div class="skel-zone"><div class="skel-line" style="width:34%;"></div><div class="skel-line skel-line--soft" style="width:58%;"></div><div class="skel-block h-72 mt-2"></div></div>' +
          '</div>'
        );
      }

      /* =======================================================================
         9. PAGE DISPATCHER & SHELL INTERACTIONS
         ======================================================================= */
      const PAGE_HANDLERS = {};

      let fitTimer = null;
      function fitCharts() {
        const fire = function () { window.dispatchEvent(new Event('resize')); };
        window.requestAnimationFrame(function () { window.requestAnimationFrame(fire); });
        clearTimeout(fitTimer);
        fitTimer = setTimeout(fire, 350);
        if (document.fonts && document.fonts.ready) document.fonts.ready.then(fire).catch(function () {});
      }

      (function watchWorkAreaWidth() {
        if (!window.ResizeObserver || !mainContent) return;
        let lastWidth = 0, t = null;
        new ResizeObserver(function (entries) {
          const w = Math.round(entries[0].contentRect.width);
          if (w === lastWidth) return;
          lastWidth = w;
          clearTimeout(t);
          t = setTimeout(function () { window.dispatchEvent(new Event('resize')); }, 120);
        }).observe(mainContent);
      })();

      function renderPage() {
        destroyCharts();
        closeModal();

        const route = ROUTE_MAP.get(state.activePath) || ROUTE_MAP.get(DEFAULT_ROUTE);
        if (topbarRouteSlug) topbarRouteSlug.textContent = route.path;
        document.title = route.title + ' — MostaqlK Multi-Platform Admin';

        railNav.querySelectorAll('.nav-btn').forEach(function (btn) {
          btn.setAttribute('aria-current', btn.dataset.route === route.path ? 'page' : 'false');
        });
        stateButtons.forEach(function (btn) {
          btn.setAttribute('aria-pressed', btn.dataset.state === state.previewMode ? 'true' : 'false');
        });

        let bodyHtml = '';
        if (state.previewMode === 'empty') bodyHtml = renderEmptyState(route);
        else if (state.previewMode === 'loading') bodyHtml = renderLoadingState(route.title);
        else {
          const handler = PAGE_HANDLERS[route.path] || PAGE_HANDLERS[DEFAULT_ROUTE];
          bodyHtml = handler.render();
        }

        const activeBadges = getSelectedPlatforms().map(function (p) { return renderPlatformBadge(p.id); }).join('');

        mainContent.innerHTML =
          '<div class="page-surface">' +
            '<header class="page-header">' +
              '<div>' +
                '<h1 class="page-title">' + esc(route.title) + '</h1>' +
                '<p class="page-subtitle">' + esc(route.subtitle) + '</p>' +
              '</div>' +
              '<div class="flex flex-wrap items-center gap-1.5">' + activeBadges + '</div>' +
            '</header>' +
            bodyHtml +
          '</div>';

        refreshIcons();

        fitCharts();

        if (state.previewMode === 'empty') {
          const emptyBtn = document.getElementById('empty-primary-action');
          if (emptyBtn) {
            emptyBtn.addEventListener('click', function () {
              const target = emptyBtn.dataset.targetRoute;
              state.previewMode = 'production';
              if (target && ROUTE_MAP.has(target)) navigateTo(target, true);
              else renderPage();
            });
          }
        } else if (state.previewMode === 'production') {
          const handler = PAGE_HANDLERS[route.path] || PAGE_HANDLERS[DEFAULT_ROUTE];
          if (handler && typeof handler.init === 'function') handler.init();
        }
      }

      /* Multi-file playfile layout: each admin route is its own HTML file in
         this folder. Navigation between routes is real file navigation; the
         ?state= query (production|empty|loading) is preserved across files. */
      const ROUTE_FILE = {
        '/admin/overview': 'overview.html',
        '/admin/lifecycle': 'lifecycle.html',
        '/admin/economics': 'economics.html',
        '/admin/skills': 'skills.html',
        '/admin/clients': 'clients.html',
        '/admin/freelancers': 'freelancers.html',
        '/admin/timing': 'timing.html',
        '/admin/content': 'content.html',
        '/admin/scoring': 'scoring.html',
        '/admin/abuse': 'abuse.html',
        '/admin/parity': 'parity.html',
        '/admin/telemetry': 'telemetry.html',
        '/admin/settings': 'settings.html'
      };

      function navigateTo(path) {
        const target = ROUTE_MAP.has(path) ? path : DEFAULT_ROUTE;
        const file = ROUTE_FILE[target] || ROUTE_FILE[DEFAULT_ROUTE];
        try { window.location.assign(file + window.location.search); }
        catch (_) { window.location.href = file + window.location.search; }
      }

      function applyPreviewStateParam() {
        try {
          const s = new URLSearchParams(window.location.search).get('state');
          if (s === 'empty' || s === 'loading' || s === 'production') state.previewMode = s;
        } catch (_) {}
      }

      function syncPreviewStateParam() {
        try {
          const url = new URL(window.location.href);
          if (state.previewMode === 'production') url.searchParams.delete('state');
          else url.searchParams.set('state', state.previewMode);
          window.history.replaceState(null, '', url);
        } catch (_) {}
      }

      function toggleDesktopCollapse() {
        state.isCollapsed = !state.isCollapsed;
        appShell.classList.toggle('is-collapsed', state.isCollapsed);
        collapseBtn.setAttribute('aria-expanded', String(!state.isCollapsed));
        collapseBtn.innerHTML = '<i data-lucide="' + (state.isCollapsed ? 'panel-left-open' : 'panel-left-close') + '" class="w-5 h-5"></i>';
        refreshIcons();
        setTimeout(function () { window.dispatchEvent(new Event('resize')); }, 200);
      }

      function openMobileDrawer() {
        state.isMobileOpen = true;
        appShell.classList.add('is-mobile-open');
        drawerBackdrop.classList.add('is-open');
        mobileMenuBtn.setAttribute('aria-expanded', 'true');
        mobileCloseBtn.focus();
      }

      function closeMobileDrawer(restoreFocus) {
        if (!state.isMobileOpen) return;
        state.isMobileOpen = false;
        appShell.classList.remove('is-mobile-open');
        drawerBackdrop.classList.remove('is-open');
        mobileMenuBtn.setAttribute('aria-expanded', 'false');
        if (restoreFocus && mobileMenuBtn) mobileMenuBtn.focus();
      }

      function bindEvents() {
        railNav.addEventListener('click', function (e) {
          const btn = e.target.closest('.nav-btn');
          if (btn && btn.dataset.route) navigateTo(btn.dataset.route, true);
        });

        if (platDropdownTrigger) {
          platDropdownTrigger.addEventListener('click', function (e) {
            e.stopPropagation();
            setPlatMenuOpen(!state.platMenuOpen);
          });
        }

        if (platDropdownPopover) {
          platDropdownPopover.addEventListener('click', function (e) {
            e.stopPropagation();
            const capBtn = e.target.closest('#popover-cap-btn');
            if (capBtn) {
              setPlatMenuOpen(false);
              openCapabilitiesModal();
              return;
            }
            const allBtn = e.target.closest('[data-plat-all]');
            if (allBtn) {
              setPlatMenuOpen(false);
              togglePlatform('ALL', allBtn);
              return;
            }
            const onlyBtn = e.target.closest('[data-plat-only]');
            if (onlyBtn) {
              isolatePlatform(onlyBtn.dataset.platOnly, onlyBtn);
              return;
            }
            const row = e.target.closest('[data-plat-toggle]');
            if (row) {
              togglePlatform(row.dataset.platToggle, row);
            }
          });
        }

        document.addEventListener('click', function (e) {
          if (state.platMenuOpen && platDropdownWrap && !platDropdownWrap.contains(e.target)) {
            setPlatMenuOpen(false);
          }
        });

        stateButtons.forEach(function (btn) {
          btn.addEventListener('click', function () {
            state.previewMode = btn.dataset.state;
            syncPreviewStateParam();
            renderPage();
          });
        });

        if (refreshCacheBtn) {
          refreshCacheBtn.addEventListener('click', function () {
            showToast('Multi-platform FusionCache & DuckDB 2.0 rollups refreshed.');
            renderPage();
          });
        }

        if (collapseBtn) collapseBtn.addEventListener('click', toggleDesktopCollapse);
        if (mobileMenuBtn) mobileMenuBtn.addEventListener('click', openMobileDrawer);
        if (mobileCloseBtn) mobileCloseBtn.addEventListener('click', function () { closeMobileDrawer(true); });
        if (drawerBackdrop) drawerBackdrop.addEventListener('click', function () { closeMobileDrawer(true); });

        document.addEventListener('keydown', function (e) {
          if (e.key === 'Escape') {
            if (state.platMenuOpen) setPlatMenuOpen(false);
            else if (modalRoot && modalRoot.innerHTML) closeModal();
            else if (state.isMobileOpen) closeMobileDrawer(true);
          }
        });

        window.addEventListener('resize', function () {
          if (window.innerWidth >= 960 && state.isMobileOpen) closeMobileDrawer(false);
        });
      }

      function init() {
        state.activePath = (window.ADMIN_ROUTE_PATH && ROUTE_MAP.has(window.ADMIN_ROUTE_PATH))
          ? window.ADMIN_ROUTE_PATH
          : DEFAULT_ROUTE;
        applyPreviewStateParam();
        syncPreviewStateParam();
        applyIdentityTokens();
        renderSidebar();
        renderPlatformDropdown();
        updatePipelineIndicators();
        initGlobalTooltip();
        bindEvents();
        renderPage();
      }

      window.adminInit = init;
