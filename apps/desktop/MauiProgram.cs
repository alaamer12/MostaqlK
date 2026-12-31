using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Onboarding.ViewModels;
using MostaqlK.Features.Onboarding.Views;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Features.Settings.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Runtime.Authority;
using MostaqlK.Runtime.Features.Access;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Upwork;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.TrayIcon;
#if WINDOWS
using MostaqlK.Platforms.Windows;
#endif

namespace MostaqlK;

public static class MauiProgram
{
    // Native title-bar chrome management and CollectionView scrollbar suppression used to live
    // here behind #if WINDOWS - moved to Platforms/Windows/PlatformServiceRegistration.cs (see
    // cross-platform-ui-conventions.md, Mechanism 1) since neither has a mobile equivalent and
    // this shared entry-point file should not carry native WinUI code inline. Behavior unchanged.

    /// <summary>
    /// Best-effort safety net: logs otherwise-unobserved exceptions from background threads
    /// (pipeline loops, fire-and-forget tasks) instead of letting them surface as a silent,
    /// hard-to-diagnose process crash. This cannot catch native/WinRT fast-fail failures (like
    /// the dispatcher-teardown crash fixed via <c>App.RequestPipelineShutdown</c>), but it does
    /// stop ordinary unhandled managed exceptions from taking the whole app down ungracefully.
    /// <see cref="CrashReporter.RegisterGlobalHandlers"/> is the single registration site and is
    /// idempotent, so the earlier call from <c>Platforms/Windows/Program.cs</c> is a no-op here.
    /// </summary>
    private static void RegisterGlobalExceptionLogging()
        => CrashReporter.RegisterGlobalHandlers();

    /// <summary>
    /// The channel this executable was built as, taken from its own <c>ApplicationTitle</c> stamp
    /// (<c>MostaqlK</c> stable, <c>MostaqlK.Canary</c> canary — MAUI writes it into the desktop
    /// assembly's metadata, so it cannot disagree with the binary being run). Null when the stamp is
    /// absent, which leaves the Engine's compiled variant in charge.
    /// </summary>
    private static string? HostChannelSuffix()
    {
        var appName = typeof(MauiProgram).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static a => string.Equals(
                a.Key, "Microsoft.Maui.ApplicationModel.AppInfo.Name", StringComparison.Ordinal))
            ?.Value;

        return appName is not null && appName.StartsWith(ChannelIdentity.BaseAppName, StringComparison.Ordinal)
            ? appName[ChannelIdentity.BaseAppName.Length..]
            : null;
    }

    public static MauiApp CreateMauiApp()
    {
#if WINDOWS
        CurrentPlatform.Initialize(AppPlatform.Windows);
#elif MACCATALYST
        CurrentPlatform.Initialize(AppPlatform.MacCatalyst);
#else
        CurrentPlatform.Initialize(AppPlatform.Headless);
#endif
        // Canonical mode first: MOSTAQLK_ENV wins, Debug builds default to dev,
        // shipped builds to production — every capability check downstream
        // (dev shortcuts, test hooks, diag toggles) reads this ambient context.
#if DEBUG
        MostaqlK.Core.Environment.EnvironmentHostMode.Initialize(isDebugBuild: true);
#else
        MostaqlK.Core.Environment.EnvironmentHostMode.Initialize(isDebugBuild: false);
#endif
        // OS identity is pinned from this executable's own build stamp before anything reads it:
        // the linked Engine assembly must not be the one deciding which channel this process is.
        ChannelIdentity.SetHostChannel(HostChannelSuffix());
        AppPaths.Initialize();
        FilePreferences.Install();
        FilePreferences.FaultSink = static (label, ex) =>
        {
            if (ex is not null)
            {
                Services.Diagnostics.InteractionLogger.Fault(PlainString.From(label), ex);
            }
        };
        Services.Diagnostics.InteractionLogger.LogFilePathResolver = () => AppPaths.LogFilePath;
        // The Engine's crash seam must land in the desktop's real crash record — the crash.log block
        // with thread/environment telemetry and the full exception tree — not only one FAULT line.
        EngineCrashReporter.Sink = static (checkpoint, exception, data) =>
        {
            if (NonEmptyString.TryFrom(PlainString.From(checkpoint), out var key))
            {
                CrashReporter.Report(key, exception, data);
            }
        };
        RegisterGlobalExceptionLogging();
#if WINDOWS
		MostaqlK.Platforms.Windows.PlatformServiceRegistration.HideCollectionViewScrollBars();
#endif

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSentry(options =>
            {
                options.Dsn = "https://90ccacc6ea89ac1af8c0f8cd27a97722@o4507036129361920.ingest.us.sentry.io/4512017976131584";
                options.Debug = false;
                options.Release = $"mostaqlk{ChannelIdentity.Suffix.ToLowerInvariant()}@{typeof(MauiProgram).Assembly.GetName().Version}";
                options.Environment = MostaqlK.Core.Environment.EnvironmentModeParser
                    .ToCanonicalName(MostaqlK.Core.Environment.EnvironmentContext.Mode);
                // Desktop app: one global scope for the whole process, not per async flow.
                options.IsGlobalModeEnabled = true;
                options.AttachStacktrace = true;
                options.MaxBreadcrumbs = 200;
                // Persist envelopes (and the open session) to disk before sending. A native fail-fast kills
                // the process instantly; without a disk cache anything still queued in memory is lost, and
                // the dead session can never be flagged. With it, the next launch uploads what was queued
                // and reports the killed session as abnormal (Release Health -> crash-free sessions).
                options.CacheDirectoryPath = Path.Combine(AppPaths.CacheDirectory, "sentry");
                options.AutoSessionTracking = true;
                // Gzipped WER minidumps forwarded post-mortem (Platforms/Windows/NativeCrashForwarder.cs).
                options.MaxAttachmentSize = 40 * 1024 * 1024;
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                // Tajawal is the mockups' typeface (`font-family: 'Tajawal'` across pages in
                // design/surfaces/). OpenSans has no Arabic coverage, so without these the
                // Arabic-first UI silently fell back to a system face and rendered noticeably
                // differently from the design.
                fonts.AddFont("Tajawal-Regular.ttf", "Tajawal");
                fonts.AddFont("Tajawal-Medium.ttf", "TajawalMedium");
                fonts.AddFont("Tajawal-Bold.ttf", "TajawalBold");
            });

#if DEBUG
        builder.Logging.AddDebug();
        builder.Logging.AddConsole();
#endif

        // Infrastructure
        builder.Services.AddSingleton<Microsoft.Maui.Storage.IPreferences>(FilePreferences.Default);
        // Per-source request headers come from the source descriptor via the policy factory, so the
        // bot-filter User-Agent (and its why) live in Sources/Mostaql rather than inline here. The
        // mostaql policy is seeded with the exact Chrome/126 + Accept + Accept-Language the app sent
        // before, so the bot-filter behavior is unchanged (see MostaqlSource for the full rationale).
        builder.Services.AddSingleton<IHttpClientPolicyFactory, HttpClientPolicyFactory>();
        builder.Services.AddSingleton<HttpClient>(sp => SharedSourceHttpClient.Create(
            sp.GetRequiredService<SourceRegistry>(),
            sp.GetRequiredService<IHttpClientPolicyFactory>()));
        builder.Services.AddSingleton(sp => new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(SchemaVersionedDatabasePath.Resolve(
                AppPaths.DataDirectory, SqliteConnectionFactory.CurrentSchemaVersion))),
            ensureSchema: true,
            schemaModules: new MostaqlK.Infrastructure.Database.Schema.ISchemaModule[]
            {
                new MostaqlK.Infrastructure.Database.Schema.CoreSchemaModule(),
                new MostaqlK.Infrastructure.Database.Schema.TransportStateSchemaModule(),
                new MostaqlK.Sources.Elharefa.Persistence.ElharefaBronzeSchemaModule(),
                new MostaqlK.Sources.Mostaql.Persistence.MostaqlBronzeSchemaModule(),
                new MostaqlK.Sources.Nafezly.Persistence.NafezlyBronzeSchemaModule(),
                new MostaqlK.Sources.Upwork.Persistence.UpworkBronzeSchemaModule(),
            }));
        builder.Services.AddSingleton<SourceReadiness>();
        // Platform-specific WAF token mints are registered by the MAUI host BEFORE AddMostaqlSource()
        // so MostaqlK.Engine stays platform-neutral and Admin/headless hosts fall back to UnavailableTokenMint.
#if WINDOWS
        builder.Services.AddSingleton<ITokenMint, MostaqlK.Platforms.Windows.WebView2TokenMint>();
#endif
        // Source modules: each monitored website registers itself here. Adding a website
        // to the app = one more AddXxxSource() line + one module folder; nothing above or
        // below this block changes.
        builder.Services.AddMostaqlSource();
        builder.Services.AddNafezlySource();
        // Desktop-canary only: Upwork mounts here as the OCP proof for rel.sources.upwork.enabled.
        // Mobile/Admin/Telegram do not mount it — the rollout flag stays Desktop-Canary scoped.
        builder.Services.AddUpworkSource();
        builder.Services.AddElharefaSource();
        builder.Services.AddSingleton<SourceRegistry>(sp =>
            new SourceRegistry(sp.GetServices<ISourceDescriptor>()));
        // Unified flow-control coordinator + request gates (ADR-0024 v2.1, FLW-W02).
        builder.Services.AddSingleton<IFlowControlFeatureFacade, FlowControlFeatureFacade>();
        builder.Services.AddSingleton<IHostResourceProbePlugin, GcHostResourcePressureProvider>();
        builder.Services.AddSingleton<FlowCoordinator>(sp =>
        {
            var envelope = SurfaceFlowEnvelope.MauiDesktop;
            var flowFacade = sp.GetRequiredService<IFlowControlFeatureFacade>();
            var coordinator = new FlowCoordinator(
                envelope.FloatingCredits,
                pressureProbe: sp.GetRequiredService<IHostResourceProbePlugin>(),
                authorityBus: sp.GetService<IAuthorityBus>(),
                adaptiveGovernorEnabled: flowFacade.IsAdaptiveGovernorEnabled);
            var enablement = sp.GetRequiredService<PlatformEnablement>();
            foreach (var descriptor in sp.GetRequiredService<SourceRegistry>().All)
            {
                var policy = FlowControlPolicyResolver.Resolve(envelope, descriptor);
                var discoveryRpm = policy.DiscoveryReserveRpm.Value > 0
                    ? policy.DiscoveryReserveRpm.Value
                    : Math.Max(1, descriptor.DefaultRequestsPerMinute.Primitive.Value);
                coordinator.RegisterSource(new SourceFlowRegistration(
                    Source: descriptor.Id,
                    BaseWorkRpm: policy.EffectiveBaseWorkRpm,
                    MaxWorkRpm: policy.EffectiveMaxWorkRpm,
                    DiscoveryRpm: NonNegativeDouble.From(PlainDouble.From(discoveryRpm)),
                    DiscoveryCadenceFloorMs: SpacingMilliseconds.From(PlainInt.From(Math.Max(0, descriptor.MinSafePollIntervalSeconds.Primitive.Value * 1000))),
                    MinWireSpacingMs: policy.MinWireSpacingMs,
                    BurstAllowance: policy.BurstAllowance,
                    MinWorkRpmFloor: policy.MinWorkRpmFloor,
                    DefaultConcurrency: policy.EffectiveDefaultConcurrency,
                    MaxConcurrency: policy.EffectiveMaxConcurrency,
                    InitialWeight: policy.Weight,
                    ExclusiveCredits: policy.ExclusiveCredits,
                    CreditCeiling: policy.FloatingCreditsPool,
                    IsEnabled: enablement.IsEnabled(descriptor.Id)));
            }

            return coordinator;
        });
        // Transport ladder (Requests/Cffi/Custom/Auto): Windows gets the spike-locked
        // Loxifi.CurlImpersonate engine (Platforms/Windows); MacCatalyst keeps the honest
        // UnavailableCffiHttpEngine until the NSUrlSessionHandler adapter lands — Auto stays on
        // Requests (TR-003) and mandatory Cffi fails cleanly (TR-004).
#if WINDOWS
        builder.Services.AddSingleton<ICffiHttpEngine>(new LoxifiCffiHttpEngine());
#elif MACCATALYST
        // MacCatalyst Cffi rung: NSUrlSessionHandler = authentic Safari/WebKit TLS & H2 with
        // zero native binaries (ADR §4) — a plain osx-arm64 dylib would fail Catalyst codesign.
        builder.Services.AddSingleton<ICffiHttpEngine>(new HandlerBackedCffiHttpEngine(
            static () => new System.Net.Http.NSUrlSessionHandler
            {
                AllowAutoRedirect = false,
                DisableCaching = true,
            },
            (ImpersonationProfile[])[ImpersonationProfile.SafariIos]));
#else
        builder.Services.AddSingleton<ICffiHttpEngine>(UnavailableCffiHttpEngine.Instance);
#endif
        builder.Services.AddSingleton<TransportPluginRegistry>(sp => new TransportPluginRegistry(
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetServices<ISourceTransportContribution>()));
        builder.Services.AddSingleton<ITransportLadderStateStore>(sp => new SqliteTransportLadderStateStore(
            sp.GetRequiredService<SqliteConnectionFactory>()));
        // Per-source Core IWafTokenProvider contracts bridged onto the pipeline's mint seam.
        builder.Services.AddSingleton<MostaqlK.Infrastructure.Http.Transport.IWafTokenProvider>(
            sp => new SourceWafTokenBridge(sp.GetServices<MostaqlK.Core.Sources.IWafTokenProvider>()));
        builder.Services.AddSingleton<SourceTransportPipeline>(sp => new SourceTransportPipeline(
            sp.GetRequiredService<TransportPluginRegistry>(),
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetRequiredService<IHttpClientPolicyFactory>(),
            sp.GetRequiredService<ITransportLadderStateStore>(),
            sp.GetRequiredService<MostaqlK.Infrastructure.Http.Transport.IWafTokenProvider>()));
        // Index of every per-source contribution (settings sections, pages) built from the DI
        // collections, mirroring SourceRegistry. Adding a source's contribution is only a module-side
        // registration — the shared UI asks the registry for the ACTIVE source's sections and never
        // branches on a source id (contract §10 "growth without branches").
        builder.Services.AddSingleton<SourceContributionRegistry>(sp =>
            new SourceContributionRegistry(
                sp.GetServices<ISourcePageContribution>(),
                sp.GetServices<ISourceSettingsContribution>()));
        // One isolated cookie jar + one namespaced settings store per registered source.
        builder.Services.AddSingleton<ICookieJarProvider, CookieJarProvider>();
        builder.Services.AddSingleton<ISettingsRepository, FilePreferencesSettingsRepository>();
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(sp => new RuntimeFeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            MostaqlKFlags.Catalog,
            authorityBus: sp.GetService<IAuthorityBus>(),
            settings: sp.GetRequiredService<ISettingsRepository>()));
        builder.Services.AddSingleton<FeatureGates>();
        // ADR-0021: single composition point for the six-layer config-bounds resolver.
        builder.Services.AddSingleton(sp => ConfigBoundsComposition.Create(sp.GetRequiredService<SourceRegistry>()));
        builder.Services.AddSingleton<IHostCapabilityProbe>(sp => new TransportHostCapabilityProbe(
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetRequiredService<SourceRegistry>()));
        // ADR-0021 access vessel: Tier 10 (/ff) + Tier 30 (host capability if registered) + Tier 40 (/fc)
        // souls wired live; remote entitlement/quota sync stays deferred (D6) until billing ships.
        builder.Services.AddSingleton<IAccessVerdictFacade>(sp =>
        {
            var registry = sp.GetRequiredService<SourceRegistry>();
            var flags = sp.GetRequiredService<IFeatureFlagEvaluator>();
            return new AccessVerdictFacade(AccessPipelineComposition.Create(
                flags: flags,
                flagResolver: static ctx =>
                    FeatureFlagKey.TryFrom(ctx.Feature.AsPlain(), out var key) ? key : null,
                hostProbe: sp.GetService<IHostCapabilityProbe>(),
                capabilityEvaluator: ctx =>
                {
                    if (!CapabilityId.TryFrom(ctx.Feature.AsPlain(), out var capId))
                    {
                        return new MostaqlK.Core.Capabilities.CapabilityEvaluation(
                            CapabilityId.From(PlainString.From("cap.unknown")),
                            MostaqlK.Core.Capabilities.CapabilityCoverageMode.Full,
                            registry.All, [], []);
                    }

                    var selected = ctx.Source is { } srcId
                        ? registry.All.Where(d => d.Id == srcId).ToArray()
                        : registry.All;
                    return MostaqlK.Core.Capabilities.CapabilityEvaluator.EvaluateEffective(selected, capId, registry.All, flags);
                }));
        });
        builder.Services.AddSingleton<ISourcesFeatureFacade, SourcesFeatureFacade>();
        builder.Services.AddSingleton<IPersonalizationFeatureFacade, PersonalizationFeatureFacade>();
        builder.Services.AddSingleton<IAnalyticsFeatureFacade, AnalyticsFeatureFacade>();
        builder.Services.AddSingleton<IAuthorityBus, InProcessAuthorityBus>();
        // Which platforms are switched on, and the at-least-one-enabled invariant. One instance for
        // the settings row, the pipeline start-up, and the toast dispatcher — the rule must not be
        // decided three ways.
        builder.Services.AddSingleton<PlatformEnablement>();
        // Live brand palette of whichever source owns the UI identity (SourceLinkButton et al.).
        builder.Services.AddSingleton<MostaqlK.UI.DesignSystem.BrandTokens.IBrandTokenProvider, MostaqlK.UI.DesignSystem.BrandTokens.SourceBrandTokenProvider>();
        builder.Services.AddSingleton<IProjectRepository, ProjectRepository>();
        builder.Services.AddSingleton<IOwnerRepository, OwnerRepository>();
        builder.Services.AddSingleton<IProfileSnapshotRepository, ProfileSnapshotRepository>();
        builder.Services.AddSingleton<IPerformerRepository, PerformerRepository>();
        builder.Services.AddSingleton<IUserProfileRepository, UserProfileRepository>();
        builder.Services.AddSingleton<IProjectBidderRepository, ProjectBidderRepository>();
#if WINDOWS
		// Windows-only toast delivery backend. The dispatcher depends on INotificationSender;
		// a non-Windows registration is future Android work, not required for V1 shipping.
		builder.Services.AddSingleton<INotificationSender, WindowsToastSender>();
#elif ANDROID
		builder.Services.AddSingleton<INotificationSender, MostaqlK.Platforms.Android.AndroidNotificationSender>();
#endif
        builder.Services.AddSingleton<Infrastructure.Database.SearchIndex.FtsQueryService>();
        // v3 frame-decoupled read model (plan Step 1): the ONLY thing the feed renders from. It
        // runs the existing bounded repository queries off the click path, coalesces bursts, and
        // pointer-swaps immutable per-source snapshots; SnapshotUpdated is marshalled to the UI
        // dispatcher. Registration line only — the store itself lives in Services/SourceFeedStore.cs.
        builder.Services.AddSingleton<SourceFeedStore>(sp => new SourceFeedStore(
            new RepositorySourceFeedDataProvider(
                sp.GetRequiredService<IProjectRepository>(),
                (source, query, limit, ct) => sp.GetRequiredService<Infrastructure.Database.SearchIndex.FtsQueryService>()
                    .SearchAsync(source, query.Primitive, limit, ct)),
            sp.GetRequiredService<SourceRegistry>().All.Select(descriptor => descriptor.Id).ToArray(),
            marshal: static action =>
            {
                // Same teardown-guarded dispatcher pattern as GlobalAppStatusService: a post after
                // the WinUI dispatcher is gone must fail soft, never fast-fail the process.
                try
                {
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher is null)
                    {
                        action();
                        return;
                    }

                    dispatcher.Dispatch(action);
                }
                catch (Exception ex)
                {
                    MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("SourceFeedStore.Marshal.DispatchFailed"), ex);
                }
            },
            faultSink: static (label, ex) =>
            {
                if (ex is not null)
                {
                    MostaqlK.Services.Diagnostics.InteractionLogger.Fault(label, ex);
                }
            },
            // FEED BUG HUNT (dev74): FeedDiag.* checkpoints into the interaction log. Temporary.
            // Feed diagnostics are dev-surface: FeedTrace.Enabled is on by default in Debug and
            // opt-in in Release, so a published build wires the store sink only when asked.
            diag: static (checkpoint, variant, data) =>
                MostaqlK.Services.Diagnostics.FeedTrace.Diag(checkpoint, variant, data),
            // Read-state choke point (reactive plan R4.2): every optimistic read/unread flip
            // syncs the notification inbox + badge through the dispatcher.
            notifications: sp.GetService<INotificationDispatcher>()));
        // Deferred preference/settings writes (plan Steps 2-3): report background write faults the
        // same way; teardown flush is wired by the app host.
        MostaqlK.Core.Platform.DeferredPreferences.FaultSink = static (label, ex) =>
        {
            if (ex is not null)
            {
                MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From(label.Value), ex);
            }
        };
        builder.Services.AddSingleton(sp => new AssetDownloadService(
            sp.GetRequiredService<IHttpClientPolicyFactory>(),
            sp.GetRequiredService<SourceRegistry>(),
            sp.GetRequiredService<ICookieJarProvider>(),
            sp.GetRequiredService<SourceReadiness>(),
            new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(AppPaths.AttachmentsDirectory)) },
            sp.GetRequiredService<SourceTransportPipeline>()));
        builder.Services.AddSingleton<DesignDataSeeder>();
        // v4 D57: a source that declares a field without a label or a retrieval is a bug in that
        // source's own map. It used to become a silently missing row; now it reaches the log.
        MostaqlK.Features.Projects.ViewModels.DetailSchemaRenderer.FaultSink = static (label, ex) =>
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("SchemaRenderer.Field"), PlainString.From(ex is null ? "E" : "FAULT"), new { label = label.Primitive.Value, error = ex?.Message });
        };
        // Session cookie uploaded from Settings, held encrypted in `app_secrets` (DPAPI/CurrentUser)
        // and republished into this source's cookie jar so the fetcher/downloader can resolve real
        // attachment URLs.
        builder.Services.AddSingleton<ISecretProtector, DesktopSecretProtector>();
        builder.Services.AddSingleton<ISecretRepository, SecretRepository>();
        // Per-source session stores (one CookieStore per descriptor), handed out by source so the
        // Settings cookie card manages the ACTIVE source's session instead of a single startup-bound
        // one. Mirrors ICookieJarProvider; each store installs into its own source's jar (contract §5/§10).
        builder.Services.AddSingleton<ICookieStoreProvider, CookieStoreProvider>();

        // v4 D22/D52: the user's own avatar as one file per source under Data/avatars, so the
        // first-launch copy set carries it forward. Not a DB blob and not a secret.
        builder.Services.AddSingleton<IProfileAvatarStore>(_ => new ProfileAvatarStore(FilePathBrand.From(PlainString.From(AppPaths.AvatarDirectory))));

        // Pipeline services: one full engine per registered source, assembled by the factory
        // and grouped by the orchestrator. The per-source components (queue, tracker, limiter,
        // poll loop, worker pool) are registered as TRANSIENT live-facade resolutions of the
        // CURRENTLY ACTIVE pipeline: transient UI VMs (settings, feed, status bar) reconstruct per
        // opening and thereby re-point automatically on a source morph, while singleton hosts
        // (tray, dispatcher) capture the active instances at their own construction, exactly as
        // before. Object identity is unchanged while the active source is stable — same engine,
        // same budget, same telemetry; only a switch changes what a fresh resolution sees.
        builder.Services.AddSingleton(sp => new MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator(
            sp.GetRequiredService<SqliteConnectionFactory>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IOwnerRepository>(),
            sp.GetRequiredService<IProjectBidderRepository>(),
            new MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator.SourceMedallionBinding[]
            {
                new(sp.GetRequiredService<MostaqlK.Sources.Elharefa.Persistence.ElharefaBronzeStore>(),
                    sp.GetRequiredService<MostaqlK.Sources.Elharefa.Persistence.ElharefaProjector>()),
                new(sp.GetRequiredService<MostaqlK.Sources.Mostaql.Persistence.MostaqlBronzeStore>(),
                    sp.GetRequiredService<MostaqlK.Sources.Mostaql.Persistence.MostaqlProjector>()),
                new(sp.GetRequiredService<MostaqlK.Sources.Nafezly.Persistence.NafezlyBronzeStore>(),
                    sp.GetRequiredService<MostaqlK.Sources.Nafezly.Persistence.NafezlyProjector>()),
                new(sp.GetRequiredService<MostaqlK.Sources.Upwork.Persistence.UpworkBronzeStore>(),
                    sp.GetRequiredService<MostaqlK.Sources.Upwork.Persistence.UpworkProjector>()),
            }));
        builder.Services.AddSingleton<MostaqlK.Sources.Elharefa.Persistence.ElharefaBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Mostaql.Persistence.MostaqlBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Nafezly.Persistence.NafezlyBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Upwork.Persistence.UpworkBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Elharefa.Persistence.ElharefaProjector>();
        builder.Services.AddSingleton<MostaqlK.Sources.Mostaql.Persistence.MostaqlProjector>();
        builder.Services.AddSingleton<MostaqlK.Sources.Nafezly.Persistence.NafezlyProjector>();
        builder.Services.AddSingleton<MostaqlK.Sources.Upwork.Persistence.UpworkProjector>();
        builder.Services.AddSingleton(sp =>
        {
            var registry = sp.GetRequiredService<SourceRegistry>();
            return new SourcePipelineFactory(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IOwnerRepository>(),
            sp.GetRequiredService<IProjectBidderRepository>(),
            sp.GetRequiredService<AssetDownloadService>(),
            sp.GetRequiredService<INotificationDispatcher>(),
            registry,
            sp.GetRequiredService<ISettingsRepository>(),
            sp.GetRequiredService<IProfileSnapshotRepository>(),
            sp.GetServices<ISourceProfileRead>(),
            action =>
            {
                try
                {
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher is null || !dispatcher.IsDispatchRequired)
                    {
                        action();
                        return;
                    }
                    dispatcher.Dispatch(action);
                }
                catch (Exception ex)
                {
                    Services.Diagnostics.InteractionLogger.Fault(PlainString.From("SourcePipelineStatus.Marshal.DispatchFailed"), ex);
                }
            },
            () => AppPaths.PurgeOldLogs(AppPaths.DefaultLogRetentionDays),
            sp.GetService<IFeatureFlagEvaluator>(),
            sp.GetService<IAuthorityBus>(),
            sp.GetRequiredService<EffectiveConfigResolver>(),
            FeatureSurface.MauiDesktop,
            sp.GetService<MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator>(),
            flowCoordinator: sp.GetService<FlowCoordinator>());
        });
        builder.Services.AddSingleton<SourcePipelineOrchestrator>();
        // App-lifetime pipeline→store bridge (reactive-UI plan R0.3): the shared
        // ProjectFeedViewModel no longer subscribes to pipeline events itself, so desktop
        // needs the same single trigger the mobile host wires.
        builder.Services.AddSingleton<PipelineStoreBridge>(sp => new PipelineStoreBridge(
            sp.GetRequiredService<SourcePipelineOrchestrator>(),
            sp.GetRequiredService<SourceFeedStore>(),
            sp.GetRequiredService<SourceRegistry>(),
            marshal: static action =>
            {
                try
                {
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher is null || !dispatcher.IsDispatchRequired)
                    {
                        action();
                        return;
                    }

                    dispatcher.Dispatch(action);
                }
                catch (Exception ex)
                {
                    Services.Diagnostics.InteractionLogger.Fault(PlainString.From("PipelineStoreBridge.Marshal.DispatchFailed"), ex);
                }
            }));
        builder.Services.AddSingleton<ActivePipeline>();
        builder.Services.AddTransient(sp => sp.GetRequiredService<ActivePipeline>().Queue);
        builder.Services.AddTransient(sp => sp.GetRequiredService<ActivePipeline>().Tracker);
        builder.Services.AddTransient(sp => sp.GetRequiredService<ActivePipeline>().Limiter);
        builder.Services.AddTransient<IEnrichmentService>(sp => sp.GetRequiredService<ActivePipeline>().Enrichment);
        builder.Services.AddTransient<IPollService>(sp => sp.GetRequiredService<ActivePipeline>().Poll);
        builder.Services.AddTransient(sp => sp.GetRequiredService<ActivePipeline>().Pool);
        builder.Services.AddSingleton<OnboardingStateService>();

        // Notifications
        // The grouper is ONE app-wide instance driven by SYSTEM settings, so it is seeded from the
        // store at construction. It used to start with Enabled=false and be told otherwise only when
        // the settings page happened to be constructed, which meant grouping was off after every fresh
        // launch no matter what the user had configured — the same class of bug as the worker pool
        // counting itself until someone opened Settings. Defaults here are the catalog's own literals
        // (TestSettingsDefaultsAgreeWithServices pins the catalog side; the harvest guarantees the flat
        // container already holds whatever an existing install had stored per platform).
        builder.Services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<ISettingsRepository>();
            var threshold = PositiveInt.From(PlainInt.From(Math.Max(1, settings.GetGlobal(SettingsKeys.GroupingThreshold, 5))));
            var grouper = new NotificationGrouper
            {
                Enabled = PlainBool.From(settings.GetGlobal(SettingsKeys.NotificationGroupingEnabled, true)),
                Mode = CanonicalEnum.TryParseOrDefault(
                    PlainString.From(settings.GetGlobal(SettingsKeys.GroupingMode, nameof(NotificationGroupingMode.EndOfMinute))),
                    NotificationGroupingMode.EndOfMinute,
                    ignoreCase: PlainBool.False),
                AfterCountThreshold = threshold,
                AfterMinutesThreshold = threshold,
            };

            // Logged because "grouping silently off after a fresh launch" was the bug: the singleton's
            // start-up state is now whatever the store says, and this line is the evidence it did.
            InteractionLogger.Mark(PlainString.From("NotificationGrouper.Seeded"), PlainString.From("A"), new
            {
                Enabled = grouper.Enabled.Value,
                Mode = grouper.Mode.ToString(),
                AfterCountThreshold = grouper.AfterCountThreshold.Value,
            });
            return grouper;
        });
        builder.Services.AddSingleton<INotificationDispatcher, NotificationDispatcher>();

        // Tray icon — Windows-only desktop capability. PlatformCapability makes the
        // "null on mobile" answer explicit and typed; Windows behavior is unchanged.
        builder.Services.AddSingleton(sp =>
            PlatformCapability<TrayIconService>.WindowsOnly(() =>
                new TrayIconService(
                    sp.GetRequiredService<ActivePipeline>(),
                    sp.GetRequiredService<GlobalAppStatusService>()))!);

#if WINDOWS
		builder.Services.AddSingleton<MostaqlK.Platforms.Windows.WindowsStartupService>();
#endif
        builder.Services.AddSingleton<IStartupService>(sp =>
            PlatformCapability<IStartupService>.Resolve(
#if WINDOWS
				windows: () => sp.GetRequiredService<MostaqlK.Platforms.Windows.WindowsStartupService>()
#endif
            ) ?? new NullDesktopStartupService());

        // X-button close-to-tray confirmation (Avast-style "keep running in background")
        builder.Services.AddSingleton<CloseBehaviorService>();
        builder.Services.AddSingleton<ICloseBehaviorService>(sp => sp.GetRequiredService<CloseBehaviorService>());

        // Global Status — property changes arrive on pipeline background threads, so the
        // service marshals through the Application dispatcher (same teardown-guarded pattern
        // as SourceFeedStore: a post after the dispatcher is gone must fail soft).
        builder.Services.AddSingleton(sp => new GlobalAppStatusService(
            sp.GetRequiredService<SourceRegistry>(),
            marshal: static action =>
            {
                try
                {
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher is null)
                    {
                        action();
                        return;
                    }

                    dispatcher.Dispatch(action);
                }
                catch (Exception ex)
                {
                    MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("GlobalAppStatusService.Marshal.DispatchFailed"), ex);
                }
            }));
        builder.Services.AddSingleton<AppLifecycleService>();

        // Features: Projects
        builder.Services.AddTransient<ProjectFeedViewModel>();
        builder.Services.AddTransient<ProjectDetailsViewModel>();
        builder.Services.AddTransient<MainWindowPage>();
        builder.Services.AddTransient<AboutPage>();
        builder.Services.AddTransient<ProjectDetailsPage>();

        // Features: Notifications
        builder.Services.AddTransient<NotificationCenterViewModel>();

        // Features: Profile (v4 R2.2 — this page is the second writer of the one profile model; the
        // first-run wizard is the other, and both go through IUserProfileRepository).
        builder.Services.AddTransient<ProfileEntryViewModel>();
        builder.Services.AddTransient<ProfilePage>();

        // Features: Settings
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<SettingsPanel>();

        // Features: Onboarding
        builder.Services.AddTransient<OnboardingViewModel>();
        builder.Services.AddTransient<OnboardingPage>();

#if WINDOWS
		// See Platforms/Windows/PlatformServiceRegistration.cs for the tray icon/close-to-tray/
		// title-bar lifecycle wiring itself — kept out of this shared entry-point file per
		// cross-platform-ui-conventions.md's "no in-body #if PLATFORM outside CurrentPlatform.cs"
		// rule. `setWindowsAppRef` must be invoked once, right after builder.Build() below.
		var setWindowsAppRef = MostaqlK.Platforms.Windows.PlatformServiceRegistration.ConfigureWindowsLifecycleEvents(builder);
#endif

        var app = builder.Build();

        // One-time settings-scope harvest MUST run before the orchestrator (and the singleton
        // grouper/limiter/pool it constructs) reads preferences — otherwise those singletons
        // consume pre-harvest values on exactly the launch the migration exists for.
        var harvestSettings = app.Services.GetRequiredService<ISettingsRepository>();
        if (MostaqlK.Features.Settings.SettingsScopeHarvest.ShouldRun(harvestSettings).Value)
        {
            var harvestActive = SourceId.TryFrom(
                PlainString.From(harvestSettings.GetGlobal(SettingsKeys.ActiveSource, (string?)null)),
                out var resolvedHarvestSource)
                ? resolvedHarvestSource
                : SourceId.LegacyDefaultSource;
            var moved = MostaqlK.Features.Settings.SettingsScopeHarvest.Run(
                harvestSettings,
                harvestActive,
                app.Services.GetRequiredService<SourceRegistry>().All.Select(static descriptor => descriptor.Id).ToList());
            if (moved.Count > 0)
            {
                InteractionLogger.Mark(
                    PlainString.From("App.Startup.SettingsScopeHarvest"),
                    PlainString.From("A"),
                    new { moved = string.Join(",", moved.Select(static key => key.ToString())) });
            }
        }

        // Construct every source pipeline once, immediately after the container exists: this is
        // what attaches the per-source status objects to GlobalAppStatusService, and it must
        // happen before the first window binds to the projection.
        _ = app.Services.GetRequiredService<SourcePipelineOrchestrator>();
        _ = app.Services.GetRequiredService<PipelineStoreBridge>();
        // Registers unified per-source FlowRequestGate instances before any fetcher runs (FLW-W02).
        var flowCoordinator = app.Services.GetRequiredService<FlowCoordinator>();
        var requestPolicyFactory = app.Services.GetRequiredService<IHttpClientPolicyFactory>();
        foreach (var descriptor in app.Services.GetRequiredService<SourceRegistry>().All)
        {
            requestPolicyFactory.RegisterRequestGate(descriptor.Id, new FlowRequestGate(flowCoordinator, descriptor.Id));
        }

        // Settings, schema, secret store, and every source cookie jar must be ready before any
        // fetcher or attachment download is allowed to perform network I/O.
        app.Services.GetRequiredService<SourceReadiness>().Initialize(() =>
            app.Services.GetRequiredService<ICookieStoreProvider>().InitializeAllAsync());

#if WINDOWS
		setWindowsAppRef(app);
#endif

        return app;
    }

    private sealed class NullDesktopStartupService : IStartupService
    {
        public PlainBool IsSupported => PlainBool.False;
        public PlainBool IsStartupEnabled => PlainBool.False;
        public PlainBool SetStartup(PlainBool enable) => PlainBool.False;
        public PlainBool SetStartupEnabled(PlainBool enable) => PlainBool.False;
    }
}
