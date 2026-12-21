using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Handlers;
using Microsoft.Extensions.Logging;
using Plugin.Maui.BottomSheet.Hosting;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Onboarding.ViewModels;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Features.Pipeline.Views;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Features.Settings.Views;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.V4Screens;
using MostaqlK.Features.Home.Views;
using MostaqlK.Features.More.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.SearchIndex;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Runtime.Authority;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK;

/// <summary>
/// Mobile MAUI host composition root for <c>net10.0-android</c> and <c>net10.0-ios</c>.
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

    public static MauiApp CreateMauiApp()
    {
#if ANDROID
        CurrentPlatform.Initialize(AppPlatform.Android);
#elif IOS
        CurrentPlatform.Initialize(AppPlatform.iOS);
#else
        CurrentPlatform.Initialize(AppPlatform.Headless);
#endif
#if ANDROID
        // Last-resort parity-args capture: if MainActivity's pre-base.OnCreate read raced the
        // intent materialization, the current activity is guaranteed populated by the time the
        // MAUI app object (and its App constructor) is built below.
        if (MobileLaunchArgs.Args.Count == 0
            && Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { Intent: { } currentIntent })
        {
            MobileLaunchArgs.Capture(currentIntent);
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
            .UseSentry(options =>
            {
                options.Dsn = "https://90ccacc6ea89ac1af8c0f8cd27a97722@o4507036129361920.ingest.us.sentry.io/4512017976131584";
                options.Debug = false;
                options.Release = $"mostaqlk.mobile{ChannelIdentity.Suffix.ToLowerInvariant()}@{typeof(MauiProgram).Assembly.GetName().Version}";
#if DEBUG
                options.Environment = "debug";
#else
                options.Environment = "production";
#endif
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
#if ANDROID
            .ConfigureMauiHandlers(static handlers =>
                handlers.AddHandler<Border, MostaqlK.Platforms.Android.RippleBorderHandler>())
#endif
            ;

#if ANDROID
        // The AppCompat EditText style enforces a ~44dp floor that silently overrides both
        // HeightRequest and fixed-height parents, inflating every .v4-input well above the
        // mockup's ~34dp spec. Clear the platform minimum and its theme padding only for
        // controls whose HeightRequest was set explicitly (the .v4-input spec path) —
        // default-styled entries keep their platform metrics.
        static void ClearSizedControlFloor(IViewHandler handler)
        {
            if (handler.PlatformView is Android.Views.View view)
            {
                view.SetMinimumHeight(0);
                if (view is Android.Widget.TextView textView)
                {
                    textView.SetMinHeight(0);
                }
                if (handler.VirtualView is VisualElement { HeightRequest: > 0 })
                {
                    view.SetPadding(0, 0, 0, 0);
                    // The theme's edit-text background (InsetDrawable) carries an intrinsic
                    // ~44dp minimum height that survives SetMinHeight/SetMinimumHeight; the
                    // .v4-input wells draw their own surface, so drop it entirely.
                    view.Background = null;
                }
            }
        }

        EntryHandler.Mapper.AppendToMapping("V4MinHeight", (handler, _) => ClearSizedControlFloor(handler));
        EditorHandler.Mapper.AppendToMapping("V4MinHeight", (handler, _) => ClearSizedControlFloor(handler));
        PickerHandler.Mapper.AppendToMapping("V4MinHeight", (handler, _) => ClearSizedControlFloor(handler));

        // Native press ripple for tappable chrome: every Border carrying a gesture recognizer
        // (rows, pills, icon buttons, cards) gets the theme's selectableItemBackground
        // RippleDrawable as its foreground — the same drawable native lists/dialogs use. The
        // pressed state itself is driven by RippleBorderHandler's DispatchTouchEvent override
        // (registered above), which sets Pressed + the touch hotspot before MAUI's gesture
        // pipeline can consume the event.
        BorderHandler.Mapper.AppendToMapping("V4Ripple", (handler, view) =>
        {
            if (view is not Border { GestureRecognizers.Count: > 0 }
                || handler.PlatformView is not { } platformView
                || platformView.Context is not { } context
                || Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.M)
            {
                return;
            }

            var attr = new Android.Util.TypedValue();
            if (!context.Theme.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, attr, resolveRefs: true))
            {
                return;
            }

            platformView.Foreground = context.GetDrawable(attr.ResourceId);
            platformView.Clickable = true;
        });
#endif

#if DEBUG
        builder.Logging.AddDebug();
        builder.Logging.AddConsole();
#endif

        // Infrastructure
        builder.Services.AddSingleton<Microsoft.Maui.Storage.IPreferences>(FilePreferences.Default);
        builder.Services.AddSingleton<IHttpClientPolicyFactory, HttpClientPolicyFactory>();
        builder.Services.AddSingleton<HttpClient>(sp =>
            sp.GetRequiredService<IHttpClientPolicyFactory>()
                .Create(sp.GetRequiredService<SourceRegistry>().Get(SourceId.LegacyDefaultSource)));
        builder.Services.AddSingleton(SqliteConnectionFactory.ForApplicationDatabase(AppPaths.DataDirectory));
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
        builder.Services.AddSingleton<SourceRegistry>(sp =>
            new SourceRegistry(sp.GetServices<ISourceDescriptor>()));
        builder.Services.AddSingleton<SourceContributionRegistry>(sp =>
            new SourceContributionRegistry(
                sp.GetServices<ISourcePageContribution>(),
                sp.GetServices<ISourceSettingsContribution>()));

        builder.Services.AddSingleton<ICookieJarProvider, CookieJarProvider>();
        builder.Services.AddSingleton<ISettingsRepository, FilePreferencesSettingsRepository>();
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(sp => new FeatureFlagEvaluator(
            CurrentPlatform.Current == AppPlatform.iOS ? FeatureSurface.MauiIos : FeatureSurface.MauiAndroid,
            sp.GetRequiredService<ISettingsRepository>()));
        builder.Services.AddSingleton<FeatureGates>();
        builder.Services.AddSingleton<IAuthorityBus, InProcessAuthorityBus>();
        builder.Services.AddSingleton<PlatformEnablement>();
        builder.Services.AddSingleton<IBrandTokenProvider, SourceBrandTokenProvider>();

        builder.Services.AddSingleton<IProjectRepository, ProjectRepository>();
        builder.Services.AddSingleton<IOwnerRepository, OwnerRepository>();
        builder.Services.AddSingleton<IProfileSnapshotRepository, ProfileSnapshotRepository>();
        builder.Services.AddSingleton<IPerformerRepository, PerformerRepository>();
        builder.Services.AddSingleton<IUserProfileRepository, UserProfileRepository>();
        builder.Services.AddSingleton<IProjectBidderRepository, ProjectBidderRepository>();
        // Visual-parity fixture seeder (--seed-design-data): same shared unit the desktop host
        // registers; every dependency below is already in this container.
        builder.Services.AddSingleton<DesignDataSeeder>();
#if ANDROID
        builder.Services.AddSingleton<INotificationSender, MostaqlK.Platforms.Android.AndroidNotificationSender>();
        builder.Services.AddSingleton<MostaqlK.Services.Background.IMobileBackgroundPollController, MostaqlK.Platforms.Android.Background.AndroidBackgroundPollController>();
#elif IOS
        builder.Services.AddSingleton<INotificationSender, MostaqlK.Platforms.iOS.IosNotificationSender>();
        builder.Services.AddSingleton<MostaqlK.Services.Background.IMobileBackgroundPollController, MostaqlK.Platforms.iOS.Background.IosBackgroundPollController>();
#else
        builder.Services.AddSingleton<INotificationSender, MobileNotificationSender>();
#endif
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
                FeedTrace.Diag(checkpoint, variant, data)));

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
            new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(AppPaths.AttachmentsDirectory)) }));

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

        builder.Services.AddSingleton(sp => new SourcePipelineFactory(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IOwnerRepository>(),
            sp.GetRequiredService<IProjectBidderRepository>(),
            sp.GetRequiredService<AssetDownloadService>(),
            sp.GetRequiredService<INotificationDispatcher>(),
            sp.GetRequiredService<SourceRegistry>(),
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
            sp.GetService<IFeatureFlagEvaluator>()));

        builder.Services.AddSingleton<SourcePipelineOrchestrator>();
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

        // Global status
        builder.Services.AddSingleton<GlobalAppStatusService>();
        builder.Services.AddSingleton<AppLifecycleService>();

        // Features: Onboarding
        builder.Services.AddTransient<OnboardingViewModel>();

        // Features: Projects
        builder.Services.AddTransient<ProjectFeedViewModel>();
        builder.Services.AddTransient<ProjectDetailsViewModel>();
        builder.Services.AddTransient<MainWindowPage>();
        builder.Services.AddTransient<AboutPage>();
        builder.Services.AddTransient<ProjectDetailsPage>();
        builder.Services.AddTransient<ProjectsPage>();
        builder.Services.AddTransient<WelcomePage>();

        // Features: V4 design-parity chrome + screens
        builder.Services.AddSingleton<MobileChromeState>();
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
        builder.Services.AddTransient<PipelinePage>();

        // Features: Profile
        builder.Services.AddTransient<ProfileEntryViewModel>();
        builder.Services.AddTransient<ProfilePage>();

        // Features: Settings
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<SettingsPanel>();

        var app = builder.Build();

        _ = app.Services.GetRequiredService<SourcePipelineOrchestrator>();
        app.Services.GetRequiredService<SourceReadiness>().Initialize(() =>
            app.Services.GetRequiredService<ICookieStoreProvider>().InitializeAllAsync());

        return app;
    }

}
