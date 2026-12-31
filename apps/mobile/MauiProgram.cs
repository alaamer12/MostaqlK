using System.Reflection;
using CommunityToolkit.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Home.Views;
using MostaqlK.Features.Info.Views;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Notifications.Views;
using MostaqlK.Features.Onboarding.ViewModels;
using MostaqlK.Features.Onboarding.Views;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Features.Search.Views;
using MostaqlK.Features.Settings;
using MostaqlK.Features.Flags;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.SearchIndex;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Runtime.Authority;
using MostaqlK.Runtime.Features.Access;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.Sheets;
using Plugin.Maui.BottomSheet.Hosting;

namespace MostaqlK;

/// <summary>
/// Mobile MAUI host composition root for <c>net11.0-android</c> and <c>net11.0-ios</c>.
/// Owns an isolated local SQLite store and platform services with zero Windows dependencies.
/// </summary>
public static class MauiProgram
{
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

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MauiProgram_CreateMauiApp")]
    public static MauiApp CreateMauiApp()
    {
#if ANDROID
        CurrentPlatform.Initialize(AppPlatform.Android);
#elif IOS
        CurrentPlatform.Initialize(AppPlatform.iOS);
#else
        CurrentPlatform.Initialize(AppPlatform.Headless);
#endif
        // Canonical mode: MOSTAQLK_ENV wins where the shell can read it; Debug
        // builds default to dev, shipped builds to production (mobile shells
        // cannot read process env, so the compile-time fallback is the contract).
#if DEBUG
        MostaqlK.Core.Environment.EnvironmentHostMode.Initialize(isDebugBuild: true);
#else
        MostaqlK.Core.Environment.EnvironmentHostMode.Initialize(isDebugBuild: false);
#endif
#if ANDROID && DEBUG
        if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { Intent: { } currentIntent })
        {
            MostaqlK.Platforms.Android.DebugSeedHook.Capture(currentIntent);
        }
#endif
        ChannelIdentity.SetHostChannel(HostChannelSuffix());
        AppPaths.Initialize();
        FilePreferences.Install();
        FilePreferences.FaultSink = static (label, ex) =>
        {
            if (ex is not null)
            {
                InteractionLogger.Fault(PlainString.From(label), ex);
            }
        };
        InteractionLogger.LogFilePathResolver = () => AppPaths.LogFilePath;
        EngineCrashReporter.Sink = static (checkpoint, exception, data) =>
        {
            if (NonEmptyString.TryFrom(PlainString.From(checkpoint), out var key))
            {
                CrashReporter.Report(key, exception, data);
            }
        };
        CrashReporter.RegisterGlobalHandlers();

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .UseSentry(options =>
            {
                options.Dsn = "https://90ccacc6ea89ac1af8c0f8cd27a97722@o4507036129361920.ingest.us.sentry.io/4512017976131584";
                options.Debug = false;
                options.Release = $"mostaqlk.mobile{ChannelIdentity.Suffix.ToLowerInvariant()}@{typeof(MauiProgram).Assembly.GetName().Version}";
                options.Environment = MostaqlK.Core.Environment.EnvironmentModeParser
                    .ToCanonicalName(MostaqlK.Core.Environment.EnvironmentContext.Mode);
                options.IsGlobalModeEnabled = true;
                options.AttachStacktrace = true;
                options.MaxBreadcrumbs = 200;
                options.CacheDirectoryPath = Path.Combine(AppPaths.CacheDirectory, "sentry");
                options.AutoSessionTracking = true;
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                fonts.AddFont("Tajawal-Regular.ttf", "Tajawal");
                fonts.AddFont("Tajawal-Medium.ttf", "TajawalMedium");
                fonts.AddFont("Tajawal-Bold.ttf", "TajawalBold");
                fonts.AddFont("Tajawal-ExtraBold.ttf", "TajawalExtraBold");
                fonts.AddFont("Tajawal-Black.ttf", "TajawalBlack");
                // FontAwesome 6 Free — the design mockups' icon font, bundled so glyph parity is
                // possible without per-icon raster assets (see UI/PlatformComponents/FaIcon).
                fonts.AddFont("fa-solid-900.ttf", "FASolid");
                fonts.AddFont("fa-regular-400.ttf", "FARegular");
            })
            .UseBottomSheet()
            ;

#if DEBUG
        builder.Logging.AddDebug();
        builder.Logging.AddConsole();
#endif

        // Infrastructure
        builder.Services.AddSingleton<Microsoft.Maui.Storage.IPreferences>(FilePreferences.Default);
        builder.Services.AddSingleton<Microsoft.Maui.Networking.IConnectivity>(_ => Microsoft.Maui.Networking.Connectivity.Current);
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
            }));
        builder.Services.AddSingleton<SourceReadiness>();

#if ANDROID
        builder.Services.AddSingleton<MostaqlK.Platforms.Android.AndroidWebViewTokenMint>();
        builder.Services.AddSingleton<ITokenMint>(sp =>
            PlatformCapability<ITokenMint>.MobileOnly(
                () => sp.GetRequiredService<MostaqlK.Platforms.Android.AndroidWebViewTokenMint>())
            ?? new UnavailableTokenMint());
#endif

#if IOS
        builder.Services.AddSingleton<MostaqlK.Platforms.iOS.IosWebViewTokenMint>();
        builder.Services.AddSingleton<ITokenMint>(sp =>
            PlatformCapability<ITokenMint>.MobileOnly(
                () => sp.GetRequiredService<MostaqlK.Platforms.iOS.IosWebViewTokenMint>())
            ?? new UnavailableTokenMint());
#endif

        // Source modules
        builder.Services.AddMostaqlSource();
        builder.Services.AddNafezlySource();
        builder.Services.AddElharefaSource();
        builder.Services.AddSingleton<SourceRegistry>(sp =>
            new SourceRegistry(sp.GetServices<ISourceDescriptor>()));
        // Unified flow-control coordinator + request gates (ADR-0024 v2.1, FLW-W02).
        builder.Services.AddSingleton<IFlowControlFeatureFacade, FlowControlFeatureFacade>();
#if ANDROID
        builder.Services.AddSingleton<MostaqlK.Platforms.Android.DeviceHealthProbe>();
        builder.Services.AddSingleton<IHostResourceProbePlugin>(sp => sp.GetRequiredService<MostaqlK.Platforms.Android.DeviceHealthProbe>());
#elif IOS
        builder.Services.AddSingleton<MostaqlK.Platforms.iOS.DeviceHealthProbe>();
        builder.Services.AddSingleton<IHostResourceProbePlugin>(sp => sp.GetRequiredService<MostaqlK.Platforms.iOS.DeviceHealthProbe>());
#else
        builder.Services.AddSingleton<IHostResourceProbePlugin, GcHostResourcePressureProvider>();
#endif
        builder.Services.AddSingleton<FlowCoordinator>(sp =>
        {
            var surface = CurrentPlatform.Current == AppPlatform.iOS ? FeatureSurface.MauiIos : FeatureSurface.MauiAndroid;
            var envelope = SurfaceFlowEnvelope.ForSurface(surface, MobileSyncMode.LocalStandalone);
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

        // Mobile Dual-Mode offline outbox, push adapter seam, and sync-mode coordinator (ADR-0024 §4).
        builder.Services.AddSingleton<MobileOfflineOutboxStore>();
#if ANDROID
        builder.Services.AddSingleton<IPushRegistrationService, MostaqlK.Platforms.Android.PushAdapter>();
#elif IOS
        builder.Services.AddSingleton<IPushRegistrationService, MostaqlK.Platforms.iOS.PushAdapter>();
#else
        builder.Services.AddSingleton<IPushRegistrationService, NoOpPushRegistrationService>();
#endif
        builder.Services.AddSingleton<IMobileSyncTransportPlugin, LocalScrapingSyncPlugin>();
        builder.Services.AddSingleton<IMobileSyncTransportPlugin, CloudPushSyncPlugin>();
        builder.Services.AddSingleton<IMobileSyncModeCoordinator, MobileSyncModeCoordinator>();

        // Sealed internal API HTTP pipeline (RFC 9111 caching + Polly v8 resilience, zero hedging)
        // wired STRICTLY to the CloudPush Platform API delta client — NEVER LocalStandalone scraping!
        builder.Services.AddHttpClient(CloudPushSyncPlugin.DeltaHttpClientName)
            .AddMostaqlKInternalApiPipeline();
        // Transport ladder (Requests/Cffi/Custom/Auto): Android gets AndroidMessageHandler
        // (authentic Android Chrome/Conscrypt TLS — the platform default anyway); iOS gets
        // NSUrlSessionHandler (authentic Safari/WebKit TLS & H2, zero native binaries, AOT-safe).
        // Both wrap the platform-neutral HandlerBackedCffiHttpEngine in Runtime — no vendor or
        // platform types cross the seam. Unknown TFMs keep the honest Unavailable fallback.
#if ANDROID
        builder.Services.AddSingleton<ICffiHttpEngine>(new HandlerBackedCffiHttpEngine(
            static () => new Xamarin.Android.Net.AndroidMessageHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            },
            (ImpersonationProfile[])[ImpersonationProfile.ChromeLatest]));
#elif IOS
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
        builder.Services.AddSingleton<SourceContributionRegistry>(sp =>
            new SourceContributionRegistry(
                sp.GetServices<ISourcePageContribution>(),
                sp.GetServices<ISourceSettingsContribution>()));

        builder.Services.AddSingleton<ICookieJarProvider, CookieJarProvider>();
        builder.Services.AddSingleton<ISettingsRepository, FilePreferencesSettingsRepository>();
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(sp => new RuntimeFeatureFlagEvaluator(
            CurrentPlatform.Current == AppPlatform.iOS ? FeatureSurface.MauiIos : FeatureSurface.MauiAndroid,
            MobileFlags.Catalog,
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
        builder.Services.AddSingleton<IMobileFeatureFacade, MobileFeatureFacade>();
        builder.Services.AddSingleton<IAuthorityBus, InProcessAuthorityBus>();
        builder.Services.AddSingleton<PlatformEnablement>();
        builder.Services.AddSingleton<IBrandTokenProvider, SourceBrandTokenProvider>();

        builder.Services.AddSingleton<IProjectRepository, ProjectRepository>();
        builder.Services.AddSingleton<IOwnerRepository, OwnerRepository>();
        builder.Services.AddSingleton<IProfileSnapshotRepository, ProfileSnapshotRepository>();
        builder.Services.AddSingleton<IPerformerRepository, PerformerRepository>();
        builder.Services.AddSingleton<IUserProfileRepository, UserProfileRepository>();
        builder.Services.AddSingleton<ISavedProjectRepository, SavedProjectRepository>();
        builder.Services.AddSingleton(sp => new SavedProjectsStore(
            sp.GetRequiredService<ISavedProjectRepository>(),
            ct => LegacySavedBookmarksImporter.ImportAsync(
                sp.GetRequiredService<ISavedProjectRepository>(), ct)));
        builder.Services.AddSingleton<IProjectBidderRepository, ProjectBidderRepository>();
        // Visual-parity fixture seeder (--seed-design-data): Debug builds only — Release APKs
        // carry zero test/parity seeding surface (App.Android.cs guards every use under DEBUG).
#if DEBUG
        builder.Services.AddSingleton<DesignDataSeeder>();
#endif
#if ANDROID
        builder.Services.AddSingleton<INotificationSender, MostaqlK.Platforms.Android.AndroidNotificationSender>();
        builder.Services.AddSingleton<MostaqlK.Services.Background.INotificationPermissionService, MostaqlK.Platforms.Android.AndroidNotificationPermissionService>();
        builder.Services.AddSingleton<MostaqlK.Services.Background.IMobileBackgroundPollController, MostaqlK.Platforms.Android.Background.AndroidBackgroundPollController>();
#elif IOS
        builder.Services.AddSingleton<MostaqlK.Platforms.iOS.IosNotificationSender>();
        builder.Services.AddSingleton<INotificationSender>(sp => sp.GetRequiredService<MostaqlK.Platforms.iOS.IosNotificationSender>());
        builder.Services.AddSingleton<MostaqlK.Services.Background.INotificationPermissionService, MostaqlK.Platforms.iOS.IosNotificationPermissionService>();
        builder.Services.AddSingleton<MostaqlK.Services.Background.IMobileBackgroundPollController, MostaqlK.Platforms.iOS.Background.IosBackgroundPollController>();
#else
        builder.Services.AddSingleton<INotificationSender, MobileNotificationSender>();
        // Null Object: no OS background track on this target — defined no-op, never fail-open.
        builder.Services.AddSingleton<MostaqlK.Services.Background.IMobileBackgroundPollController, MostaqlK.Services.Background.NoOpBackgroundPollController>();
#endif
        // «No visible window» probe for BoundedBackgroundCycle's headless-wake detection —
        // MauiProgram is the composition root allowed to touch MAUI APIs; headless hosts
        // (Engine.Tests) leave the probe null and get CurrentPlatform.IsHeadless instead.
        MostaqlK.Services.Background.BoundedBackgroundCycle.NoVisibleWindowProbe = static () =>
            PlainBool.From(Application.Current?.Windows.Count is null or 0);
        builder.Services.AddSingleton<FtsQueryService>();

        builder.Services.AddSingleton<SourceFeedStore>(sp => new SourceFeedStore(
            new RepositorySourceFeedDataProvider(
                sp.GetRequiredService<IProjectRepository>(),
                (source, query, limit, ct) => sp.GetRequiredService<FtsQueryService>()
                    .SearchAsync(source, query.Primitive, limit, ct)),
            sp.GetRequiredService<SourceRegistry>().All.Select(static descriptor => descriptor.Id).ToArray(),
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
                    InteractionLogger.Fault(PlainString.From("SourceFeedStore.Marshal.DispatchFailed"), ex);
                }
            },
            faultSink: static (label, ex) =>
            {
                if (ex is not null)
                {
                    InteractionLogger.Fault(label, ex);
                }
            },
            diag: static (checkpoint, variant, data) =>
                FeedTrace.Diag(checkpoint, variant, data),
            // Read-state choke point (reactive plan R4.2): every optimistic read/unread flip
            // syncs the notification inbox + badge through the dispatcher.
            notifications: sp.GetService<INotificationDispatcher>()));

        DeferredPreferences.FaultSink = static (label, ex) =>
        {
            if (ex is not null)
            {
                InteractionLogger.Fault(PlainString.From(label.Value), ex);
            }
        };

        builder.Services.AddSingleton(sp => new AssetDownloadService(
            sp.GetRequiredService<IHttpClientPolicyFactory>(),
            sp.GetRequiredService<SourceRegistry>(),
            sp.GetRequiredService<ICookieJarProvider>(),
            sp.GetRequiredService<SourceReadiness>(),
            new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(AppPaths.AttachmentsDirectory)) },
            sp.GetRequiredService<SourceTransportPipeline>()));

        DetailSchemaRenderer.FaultSink = static (label, ex) =>
        {
            InteractionLogger.Mark(
                PlainString.From("SchemaRenderer.Field"),
                PlainString.From(ex is null ? "E" : "FAULT"),
                new { label = label.Primitive.Value, error = ex?.Message });
        };

        // Mobile uses AES-GCM (_SecretProtector.Mobile.cs) behind SecretProtector / DesktopSecretProtector.
        builder.Services.AddSingleton<ISecretProtector, DesktopSecretProtector>();
        builder.Services.AddSingleton<ISecretRepository, SecretRepository>();
        builder.Services.AddSingleton<ICookieStoreProvider, CookieStoreProvider>();
        builder.Services.AddSingleton<IProfileAvatarStore>(_ =>
            new ProfileAvatarStore(FilePathBrand.From(PlainString.From(AppPaths.AvatarDirectory))));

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
            }));
        builder.Services.AddSingleton<MostaqlK.Sources.Elharefa.Persistence.ElharefaBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Mostaql.Persistence.MostaqlBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Nafezly.Persistence.NafezlyBronzeStore>();
        builder.Services.AddSingleton<MostaqlK.Sources.Elharefa.Persistence.ElharefaProjector>();
        builder.Services.AddSingleton<MostaqlK.Sources.Mostaql.Persistence.MostaqlProjector>();
        builder.Services.AddSingleton<MostaqlK.Sources.Nafezly.Persistence.NafezlyProjector>();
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
            static action =>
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
                    InteractionLogger.Fault(PlainString.From("SourcePipelineStatus.Marshal.DispatchFailed"), ex);
                }
            },
            () => AppPaths.PurgeOldLogs(AppPaths.DefaultLogRetentionDays),
            sp.GetService<IFeatureFlagEvaluator>(),
            sp.GetService<IAuthorityBus>(),
            sp.GetRequiredService<EffectiveConfigResolver>(),
            CurrentPlatform.Current == AppPlatform.iOS ? FeatureSurface.MauiIos : FeatureSurface.MauiAndroid,
            sp.GetService<MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator>(),
            flowCoordinator: sp.GetService<FlowCoordinator>());
        });

        builder.Services.AddSingleton<SourcePipelineOrchestrator>();
        // App-lifetime pipeline→store bridge (reactive-UI plan R0.3): alive from frame 0,
        // independent of whether any feed tab is ever opened.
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
                    InteractionLogger.Fault(PlainString.From("PipelineStoreBridge.Marshal.DispatchFailed"), ex);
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

            InteractionLogger.Mark(PlainString.From("NotificationGrouper.Seeded"), PlainString.From("A"), new
            {
                Enabled = grouper.Enabled.Value,
                Mode = grouper.Mode.ToString(),
                AfterCountThreshold = grouper.AfterCountThreshold.Value,
            });
            return grouper;
        });
        builder.Services.AddSingleton<INotificationDispatcher, NotificationDispatcher>();

        // Desktop-only services receive honest mobile no-ops.
        builder.Services.AddSingleton<IStartupService, MobileNullStartupService>();
        builder.Services.AddSingleton<ICloseBehaviorService, NullCloseBehaviorService>();

        // Global status — property changes arrive on pipeline background threads, so the
        // service marshals through the Application dispatcher (same pattern as SourceFeedStore).
        builder.Services.AddSingleton(sp => new GlobalAppStatusService(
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
                    InteractionLogger.Fault(PlainString.From("GlobalAppStatusService.Marshal.DispatchFailed"), ex);
                }
            }));
        builder.Services.AddSingleton<AppLifecycleService>();

        // Features: Onboarding
        builder.Services.AddTransient<OnboardingViewModel>();
        builder.Services.AddTransient<OnboardingPage>();

        // Features: Projects
        builder.Services.AddTransient<ProjectFeedViewModel>();
        builder.Services.AddTransient<ProjectDetailsViewModel>();
        builder.Services.AddTransient<ProjectDetailsPage>();
        builder.Services.AddTransient<ProjectsPage>();

        // Features: Mobile chrome, native feedback & sheets
        builder.Services.AddSingleton<IHapticService, HapticService>();
        builder.Services.AddSingleton<IToastService, MobileToastService>();
        builder.Services.AddSingleton<IMobileSheetService, MobileSheetService>();
        builder.Services.AddSingleton<MobileChromeViewModel>();
        builder.Services.AddSingleton<MobilePollingController>();
        builder.Services.AddTransient<HomePage>();
        builder.Services.AddTransient<MorePage>();
        builder.Services.AddTransient<SearchPage>();
        builder.Services.AddTransient<NotificationsPage>();
        builder.Services.AddTransient<SavedPage>();
        builder.Services.AddTransient<InfoPage>();
        builder.Services.AddTransient<ProfileEditPage>();

        // Features: Notifications
        builder.Services.AddTransient<NotificationCenterViewModel>();

        // Features: Pipeline
        builder.Services.AddTransient<PipelineDashboardViewModel>();

        // Features: Profile
        builder.Services.AddTransient<ProfileEntryViewModel>();
        builder.Services.AddTransient<ProfilePage>();

        // Features: Settings
        builder.Services.AddTransient<SettingsViewModel>();

        var app = builder.Build();

        // One-time settings-scope harvest MUST run before the orchestrator (and the singleton
        // grouper/limiter/pool it constructs) reads preferences — otherwise those singletons
        // consume pre-harvest values on exactly the launch the migration exists for.
        var harvestSettings = app.Services.GetRequiredService<ISettingsRepository>();
        if (SettingsScopeHarvest.ShouldRun(harvestSettings).Value)
        {
            var harvestActive = SourceId.TryFrom(
                PlainString.From(harvestSettings.GetGlobal(SettingsKeys.ActiveSource, (string?)null)),
                out var resolvedHarvestSource)
                ? resolvedHarvestSource
                : SourceId.LegacyDefaultSource;
            var moved = SettingsScopeHarvest.Run(
                harvestSettings,
                harvestActive,
                app.Services.GetRequiredService<SourceRegistry>().All.Select(static descriptor => descriptor.Id).ToList());
            if (moved.Count > 0)
            {
                InteractionLogger.Mark(
                    PlainString.From("MobileApp.Startup.SettingsScopeHarvest"),
                    PlainString.From("A"),
                    new { moved = string.Join(",", moved.Select(static key => key.ToString())) });
            }
        }

        _ = app.Services.GetRequiredService<SourcePipelineOrchestrator>();
        // Eagerly construct the bridge so its pipeline subscriptions exist before the first
        // poll cycle can fire (registration order alone would defer it to first resolution).
        _ = app.Services.GetRequiredService<PipelineStoreBridge>();
        // Registers unified per-source FlowRequestGate instances before any fetcher runs (FLW-W02).
        var flowCoordinator = app.Services.GetRequiredService<FlowCoordinator>();
        var requestPolicyFactory = app.Services.GetRequiredService<IHttpClientPolicyFactory>();
        foreach (var descriptor in app.Services.GetRequiredService<SourceRegistry>().All)
        {
            requestPolicyFactory.RegisterRequestGate(descriptor.Id, new FlowRequestGate(flowCoordinator, descriptor.Id));
        }
        app.Services.GetRequiredService<SourceReadiness>().Initialize(() =>
            app.Services.GetRequiredService<ICookieStoreProvider>().InitializeAllAsync());

        return app;
    }

    private sealed class NoOpPushRegistrationService : IPushRegistrationService
    {
        public PushRegistrationState State => PushRegistrationState.Unregistered;
        public DevicePushToken? CurrentToken => null;
        public Task<MostaqlK.Core.Result<DevicePushToken>> RegisterAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(MostaqlK.Core.Result<DevicePushToken>.Err(FlowControlErrors.CloudPushUnavailable()));
        public Task<MostaqlK.Core.Result<PlainBool>> HandleTokenRotatedAsync(DevicePushToken newToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(MostaqlK.Core.Result<PlainBool>.Ok(PlainBool.False));
        public Task<MostaqlK.Core.Result<PlainBool>> RevokeOnLogoutAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(MostaqlK.Core.Result<PlainBool>.Ok(PlainBool.True));
    }
}
