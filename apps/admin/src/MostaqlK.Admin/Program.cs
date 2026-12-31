using Hangfire;
using Hangfire.Storage.SQLite;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Api;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.FeatureFlags;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Health;
using MostaqlK.Admin.Infrastructure;
using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using MostaqlK.Admin.Notifications;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Runtime.Authority;
using MostaqlK.Runtime.Features.Access;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Elharefa.Persistence;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Mostaql.Persistence;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Nafezly.Persistence;
using MostaqlK.Sources.Upwork;
using MostaqlK.Sources.Upwork.Persistence;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MudBlazor.Services;
using IPNetwork = System.Net.IPNetwork;

namespace MostaqlK.Admin;

public sealed class Program
{
    private Program() { }

    /// <summary>
    /// Maps <c>MOSTAQLK_CHANNEL</c> onto the <see cref="ChannelIdentity"/> suffix:
    /// <c>canary</c> → <c>.Canary</c>, any other set value → stable (<c>""</c>),
    /// unset → <see langword="null"/> (the compiled channel variant decides).
    /// </summary>
    private static string? ResolveChannelSuffix()
    {
        var raw = MostaqlK.Core.Environment.ProcessEnvironment.Get(
            MostaqlK.Core.Environment.EnvironmentVariableNames.Channel);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Trim().Equals("canary", StringComparison.OrdinalIgnoreCase) ? ".Canary" : string.Empty;
    }

    public static async Task<int> Main(string[] args)
    {
        CurrentPlatform.Initialize(AppPlatform.Headless, AppSurface.Admin);
        DotEnvLoader.LoadIfPresent(PlainString.From(Directory.GetCurrentDirectory()));
        var builder = WebApplication.CreateBuilder(args);
        // Canonical mode resolution + strict env validation before any service
        // reads capabilities (MOSTAQLK_ENV wins; ASPNETCORE_ENVIRONMENT maps).
        AdminEnvironment.Initialize(builder.Configuration, builder.Environment);
        // Channel stamp before any data-root/identity path is evaluated: MOSTAQLK_CHANNEL
        // wins, an unset var defers to the channel this binary was compiled as.
        ChannelIdentity.SetHostChannel(ResolveChannelSuffix());
        // Published output carries its own wwwroot; the manifest-backed asset pipeline is a
        // development-time facility and its runtime manifest is deliberately not published.
        if (builder.Environment.IsDevelopment())
        {
            builder.WebHost.UseStaticWebAssets();
        }
        builder.Host.ConfigureHostOptions(configure => configure.ShutdownTimeout = TimeSpan.FromSeconds(15));
        var options = builder.Configuration.GetSection(AdminOptions.SectionName).Get<AdminOptions>() ?? new AdminOptions();
        options.DataRoot = DotEnvLoader.ResolveDataRoot(builder.Configuration, builder.Environment).Primitive.Value;
        options.AdminEmail = builder.Configuration["ADMIN_EMAIL"] ?? builder.Configuration["AdminBootstrap:Email"];
        options.AdminPassword = builder.Configuration["ADMIN_PASSWORD"] ?? builder.Configuration["AdminBootstrap:Password"];
        var bootstrapConfigured = !string.IsNullOrWhiteSpace(options.AdminEmail) && !string.IsNullOrWhiteSpace(options.AdminPassword);
        options.Validate();
        builder.Services.AddSingleton(options);
        builder.Services.AddHttpContextAccessor();
        InteractionLogger.LogFilePathResolver = () => Path.Combine(options.DataRoot, "log", "interaction-log.txt");
        builder.Services.AddSingleton(_ => new FieldDriftLogger(FilePathBrand.From(PlainString.From(Path.Combine(options.DataRoot, "log")))));

        foreach (var directory in new[]
        {
            options.DataRoot,
            options.ArchiveDirectory,
            options.KeysDirectory,
            Path.GetDirectoryName(options.LiveDatabasePath)!,
            Path.GetDirectoryName(options.IdentityDatabasePath)!,
            Path.GetDirectoryName(options.HangfireDatabasePath)!,
            options.AttachmentsDirectory,
        })
        {
            Directory.CreateDirectory(directory);
        }

        // Platform API consumer provisioning runs before the web host: it needs the live DB
        // schema installed but never binds a port.
        if (args.Length > 0 && args[0] is "--api-provision" or "--api-rotate" or "--api-revoke" or "--api-list")
        {
            return await PlatformApiProvisioningCli.RunAsync(args, options);
        }

        // Medallion offline re-projection (ADR-0023) — same pre-host pattern.
        if (args.Length > 0 && args[0] is "--reproject")
        {
            return (await MedallionReprojectCli.RunAsync(args.Select(PlainString.From).ToArray(), options)).Value;
        }

        var port = builder.Configuration.GetValue("PORT", 8080);
#pragma warning disable S5332 // HTTP bind is intentional: the admin app runs behind a TLS-terminating proxy and binds the container PORT.
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
#pragma warning restore S5332

        builder.Services.Configure<ForwardedHeadersOptions>(configure =>
        {
            configure.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            configure.KnownIPNetworks.Clear();
            configure.KnownProxies.Clear();
            configure.ForwardLimit = 1;
            foreach (var cidr in options.TrustedProxyCidrs)
            {
                configure.KnownIPNetworks.Add(IPNetwork.Parse(cidr));
            }
        });

        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName($"MostaqlK.Admin{ChannelIdentity.Suffix}")
            .PersistKeysToFileSystem(new DirectoryInfo(options.KeysDirectory));
        if (OperatingSystem.IsWindows())
        {
            dataProtection.ProtectKeysWithDpapi();
        }
        builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        builder.Services.AddSingleton<IAdminAuditService, AdminAuditService>();
        builder.Services.AddSingleton<ISchemaModule, CoreSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, AdminIngestionSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, AdminAnalyticsSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, AdminPlatformApiSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, AdminFeatureFlagSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, AdminEntitlementSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, TransportStateSchemaModule>();
        // Medallion Bronze modules (ADR-0023): source-owned native schemas.
        builder.Services.AddSingleton<ISchemaModule, ElharefaBronzeSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, MostaqlBronzeSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, NafezlyBronzeSchemaModule>();
        builder.Services.AddSingleton<ISchemaModule, UpworkBronzeSchemaModule>();
        builder.Services.AddSingleton<ElharefaBronzeStore>();
        builder.Services.AddSingleton<MostaqlBronzeStore>();
        builder.Services.AddSingleton<NafezlyBronzeStore>();
        builder.Services.AddSingleton<UpworkBronzeStore>();
        builder.Services.AddSingleton<ElharefaProjector>();
        builder.Services.AddSingleton<MostaqlProjector>();
        builder.Services.AddSingleton<NafezlyProjector>();
        builder.Services.AddSingleton<UpworkProjector>();
        builder.Services.AddSingleton(sp => new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(options.LiveDatabasePath)),
            ensureSchema: false,
            schemaModules: sp.GetServices<ISchemaModule>()));
        var settingsRepository = new JsonSettingsRepository(options.SettingsPath);
        builder.Services.AddSingleton<ISettingsRepository>(settingsRepository);
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(sp => new RuntimeFeatureFlagEvaluator(
            FeatureSurface.AdminWeb,
            AdminFlags.Catalog,
            authorityBus: sp.GetService<IAuthorityBus>(),
            settings: sp.GetRequiredService<ISettingsRepository>()));
        builder.Services.AddSingleton<IPlatformApiFeatureFacade, PlatformApiFeatureFacade>();
        builder.Services.AddSingleton<IFlowControlFeatureFacade, FlowControlFeatureFacade>();
        builder.Services.AddSingleton<ISourcesFeatureFacade, SourcesFeatureFacade>();
        var runtimeSettingsState = new AdminRuntimeSettingsState(settingsRepository);
        builder.Services.AddSingleton(runtimeSettingsState);
        // An explicitly configured worker count is operator intent and outranks the value the
        // settings UI persisted; without this, a Railway env var would silently do nothing.
        if (runtimeSettingsState.HasSavedValue && builder.Configuration["Admin:HangfireWorkerCount"] is null)
        {
            var envelope = SurfaceFlowEnvelope.AdminWeb;
            options.HangfireWorkerCount = Math.Clamp(
                runtimeSettingsState.Current.WorkerCount,
                envelope.MinHangfireWorkers!.Value.Primitive.Value,
                envelope.MaxHangfireWorkers!.Value.Primitive.Value);
        }

        builder.Services.AddSingleton<IProjectRepository, ProjectRepository>();
        builder.Services.AddSingleton<IOwnerRepository, OwnerRepository>();
        builder.Services.AddSingleton<IPerformerRepository, PerformerRepository>();
        builder.Services.AddSingleton<IProjectBidderRepository, ProjectBidderRepository>();
        builder.Services.AddSingleton(sp => new BronzeSilverCoordinator(
            sp.GetRequiredService<SqliteConnectionFactory>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IOwnerRepository>(),
            sp.GetRequiredService<IProjectBidderRepository>(),
            [
                new BronzeSilverCoordinator.SourceMedallionBinding(
                    sp.GetRequiredService<ElharefaBronzeStore>(),
                    sp.GetRequiredService<ElharefaProjector>()),
                new BronzeSilverCoordinator.SourceMedallionBinding(
                    sp.GetRequiredService<MostaqlBronzeStore>(),
                    sp.GetRequiredService<MostaqlProjector>()),
                new BronzeSilverCoordinator.SourceMedallionBinding(
                    sp.GetRequiredService<NafezlyBronzeStore>(),
                    sp.GetRequiredService<NafezlyProjector>()),
                new BronzeSilverCoordinator.SourceMedallionBinding(
                    sp.GetRequiredService<UpworkBronzeStore>(),
                    sp.GetRequiredService<UpworkProjector>()),
            ]));
        // IAssetRepository/AssetRepository were retired with the velvet merge — no consumer
        // resolves them; attachments flow through AssetDownloadService instead.
        builder.Services.AddSingleton<ISecretRepository, SecretRepository>();
        builder.Services.AddSingleton<IUserProfileRepository, UserProfileRepository>();
        builder.Services.AddSingleton<IAuthorityBus, InProcessAuthorityBus>();
        builder.Services.AddSingleton<SourceRegistry>();
        // ADR-0021: single composition point for the six-layer config-bounds
        // resolver — ingestion RPM/worker clamps resolve through it, never literals.
        builder.Services.AddSingleton(sp => ConfigBoundsComposition.Create(
            sp.GetRequiredService<SourceRegistry>()));
        builder.Services.AddSingleton<ICookieJarProvider, CookieJarProvider>();
        builder.Services.AddSingleton<ICookieStoreProvider, CookieStoreProvider>();
        builder.Services.AddSingleton<SourceReadiness>();
        builder.Services.AddSingleton<IHttpClientPolicyFactory, HttpClientPolicyFactory>();
        builder.Services.AddSingleton<HttpClient>(sp => SharedSourceHttpClient.Create(
            sp.GetRequiredService<SourceRegistry>(),
            sp.GetRequiredService<IHttpClientPolicyFactory>()));
        // Transport ladder Cffi rung: Loxifi.CurlImpersonate (curl-impersonate) in-process on
        // linux-x64 — the spike-locked engine (ADR §4). IsAvailable probes for the native .so the
        // package drops beside the assembly; absent → Auto degrades to Requests (TR-003).
        builder.Services.AddSingleton<ICffiHttpEngine>(sp =>
            (ICffiHttpEngine)new LoxifiCffiHttpEngine());
        builder.Services.AddSingleton<TransportPluginRegistry>(sp => new TransportPluginRegistry(
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetServices<ISourceTransportContribution>()));
        builder.Services.AddSingleton<ITransportLadderStateStore>(sp => new SqliteTransportLadderStateStore(
            sp.GetRequiredService<SqliteConnectionFactory>()));
        // Per-source Core IWafTokenProvider contracts (Mostaql mint, ...) bridged onto the
        // pipeline's transport-tier mint seam; sources without a provider answer null.
        builder.Services.AddSingleton<MostaqlK.Infrastructure.Http.Transport.IWafTokenProvider>(
            sp => new SourceWafTokenBridge(sp.GetServices<MostaqlK.Core.Sources.IWafTokenProvider>()));
        builder.Services.AddSingleton<SourceTransportPipeline>(sp => new SourceTransportPipeline(
            sp.GetRequiredService<TransportPluginRegistry>(),
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetRequiredService<IHttpClientPolicyFactory>(),
            sp.GetRequiredService<ITransportLadderStateStore>(),
            sp.GetRequiredService<MostaqlK.Infrastructure.Http.Transport.IWafTokenProvider>()));
        builder.Services.AddSingleton<AssetDownloadService>(sp => new AssetDownloadService(
            sp.GetRequiredService<IHttpClientPolicyFactory>(),
            sp.GetRequiredService<SourceRegistry>(),
            sp.GetRequiredService<ICookieJarProvider>(),
            sp.GetRequiredService<SourceReadiness>(),
            new AssetDownloadOptions
            {
                MaxBytes = PositiveLong.From(PlainLong.From(options.MaxAttachmentBytes)),
                AttachmentDirectory = FilePathBrand.From(PlainString.From(options.AttachmentsDirectory)),
            },
            sp.GetRequiredService<SourceTransportPipeline>()));
        builder.Services.AddMostaqlSource();
        builder.Services.AddNafezlySource();
        // Mounted behind rel.sources.upwork.enabled + IHostCapabilityProbe (D2).
        builder.Services.AddUpworkSource();
        builder.Services.AddElharefaSource();
        // Browser fallback seam (D3): runs strictly inside SourceTransportPipeline as a
        // TransportTier.Custom contribution so Ladder-A SSRF/rate/size guards always apply.
        builder.Services.AddSingleton<PlaywrightElharefaBrowserFallback>(sp => new PlaywrightElharefaBrowserFallback(
            sp.GetRequiredService<IFeatureFlagEvaluator>(),
            sp.GetRequiredService<IHttpClientPolicyFactory>()));
        builder.Services.AddSingleton<IElharefaBrowserFallback>(sp => sp.GetRequiredService<PlaywrightElharefaBrowserFallback>());
        builder.Services.AddSingleton<ISourceTransportContribution>(sp => sp.GetRequiredService<PlaywrightElharefaBrowserFallback>());

        // Gate-0 frozen seams: platform descriptors, page/chart modules, and domain dashboard
        // readers. New pages, exclusive charts, or platform-aware features register by adding a
        // module/implementation class — AdminPageCatalog and DashboardPageReader stay untouched.
        // Platform descriptors are derived generically: every ISourceDescriptor registered above
        // (instance registrations from Add*Source) yields one SourcePlatformDescriptor — a new
        // source needs no edit here.
        foreach (var sourceDescriptor in builder.Services
            .Where(static d => d.ServiceType == typeof(ISourceDescriptor))
            .Select(static d => d.ImplementationInstance)
            .OfType<ISourceDescriptor>()
            .ToList())
        {
            var captured = sourceDescriptor;
            builder.Services.AddSingleton<IPlatformDescriptor>(_ => new SourcePlatformDescriptor(captured));
        }
        foreach (var pageModule in AdminPageModules.All)
        {
            builder.Services.AddSingleton<IAdminPageModule>(pageModule);
        }

        foreach (var chartModule in AdminExclusiveChartModules.All)
        {
            builder.Services.AddSingleton<IExclusiveChartModule>(chartModule);
        }

        builder.Services.AddSingleton<AdminPageCatalog>();
        builder.Services.AddSingleton<IMultiPlatformAggregator, UnsupportedMultiPlatformAggregator>();
        builder.Services.AddSingleton<IParityDashboardReader, CapabilityParityDashboardReader>();
        builder.Services.AddSingleton<IClientsDashboardReader, StubClientsDashboardReader>();
        builder.Services.AddSingleton<IAbuseDashboardReader, StubAbuseDashboardReader>();
        builder.Services.AddSingleton<IExtendedChartsReader, StubExtendedChartsReader>();

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<LoginThrottle>();
        builder.Services.AddSingleton<AnalyticsOperationLog>(_ => new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(options.DataRoot))));
        builder.Services.AddSingleton(_ => new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(options.DataRoot))));
        builder.Services.AddSingleton<IMemoryGovernor>(sp => sp.GetRequiredService<AnalyticsResourceProbe>());
        builder.Services.AddSingleton<IHostResourceProbePlugin>(sp => sp.GetRequiredService<AnalyticsResourceProbe>());
        builder.Services.AddSingleton(sp =>
        {
            var flowFacade = sp.GetRequiredService<IFlowControlFeatureFacade>();
            var envelope = SurfaceFlowEnvelope.AdminWeb;
            var coordinator = new FlowCoordinator(
                envelope.FloatingCredits,
                pressureProbe: sp.GetRequiredService<IHostResourceProbePlugin>(),
                authorityBus: sp.GetRequiredService<IAuthorityBus>(),
                clock: sp.GetRequiredService<TimeProvider>(),
                adaptiveGovernorEnabled: flowFacade.IsAdaptiveGovernorEnabled);

            var registry = sp.GetRequiredService<SourceRegistry>();
            var enablement = sp.GetService<PlatformEnablement>();
            var settingsRepo = sp.GetRequiredService<ISettingsRepository>();
            foreach (var descriptor in registry.All)
            {
                var requestedRpm = RateLimitRpm.From(PlainInt.From(
                    settingsRepo.Get(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, descriptor.DefaultRequestsPerMinute.Primitive.Value)));
                var resolved = FlowControlPolicyResolver.Resolve(envelope, descriptor, requestedRpm);
                var discoveryCadenceMs = SpacingMilliseconds.From(PlainInt.From(
                    Math.Max(resolved.MinWireSpacingMs.Primitive.Value, descriptor.MinSafePollIntervalSeconds.Primitive.Value * 1000)));
                coordinator.RegisterSource(new SourceFlowRegistration(
                    descriptor.Id,
                    resolved.EffectiveBaseWorkRpm,
                    resolved.EffectiveMaxWorkRpm,
                    NonNegativeDouble.From(PlainDouble.From(Math.Max(1, resolved.DiscoveryReserveRpm.Value))),
                    discoveryCadenceMs,
                    resolved.MinWireSpacingMs,
                    resolved.BurstAllowance,
                    resolved.MinWorkRpmFloor,
                    resolved.EffectiveDefaultConcurrency,
                    resolved.EffectiveMaxConcurrency,
                    resolved.Weight,
                    resolved.ExclusiveCredits,
                    envelope.FloatingCredits,
                    enablement?.IsEnabled(descriptor.Id) ?? PlainBool.True));
            }

            return coordinator;
        });
        builder.Services.AddSingleton<IAnalyticsProjection, DuckDbAnalyticsProjection>();
        var e2eDashboardFixture = builder.Configuration["MOSTAQLK_E2E_FIXTURE_PATH"];
        if (!string.IsNullOrWhiteSpace(e2eDashboardFixture))
        {
            // Fixture payloads are seeded data: allowed only where the mode
            // matrix permits local seeded data (dev/test/local staging), and in
            // production-behavior modes they additionally require the explicit
            // MOSTAQLK_E2E_ALLOW_FIXTURE=1 opt-in. Production refuses outright.
            var fixtureAllowed = MostaqlK.Core.Environment.EnvironmentShorthands.CanUseLocalSeededData()
                && (!MostaqlK.Core.Environment.EnvironmentShorthands.IsProductionBehavior()
                    || string.Equals(builder.Configuration["MOSTAQLK_E2E_ALLOW_FIXTURE"], "1", StringComparison.Ordinal));
            if (!fixtureAllowed)
            {
                throw new InvalidOperationException(
                    "MOSTAQLK_E2E_FIXTURE_PATH is an offline seeded-data seam. It requires a mode that permits local seeded data (dev/test/staging) and, under production-behavior modes, MOSTAQLK_E2E_ALLOW_FIXTURE=1. It cannot be used in Production.");
            }

            builder.Services.AddSingleton<IDashboardQueryService>(_ => new E2EFixtureDashboardQueryService(FilePathBrand.From(PlainString.From(e2eDashboardFixture))));
        }
        else
        {
            builder.Services.AddSingleton<IDashboardQueryService, DashboardQueryService>();
        }
        builder.Services.AddSingleton<IExportService, ExportService>();

        builder.Services.AddDbContext<AdminIdentityDbContext>(configure =>
            configure.UseSqlite(new SqliteConnectionStringBuilder { DataSource = options.IdentityDatabasePath }.ToString()));
        builder.Services.AddIdentity<IdentityUser, IdentityRole>(configure =>
            {
                configure.Password.RequiredLength = 12;
                configure.Password.RequireUppercase = true;
                configure.Password.RequireLowercase = true;
                configure.Password.RequireDigit = true;
                configure.Password.RequireNonAlphanumeric = false;
                configure.Lockout.MaxFailedAccessAttempts = 5;
                configure.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                configure.Lockout.AllowedForNewUsers = true;
                configure.SignIn.RequireConfirmedEmail = true;
            })
            .AddEntityFrameworkStores<AdminIdentityDbContext>()
            .AddDefaultTokenProviders();
        builder.Services.ConfigureApplicationCookie(configure =>
        {
            configure.Cookie.Name = $"MostaqlK.Admin{ChannelIdentity.Suffix}";
            configure.Cookie.HttpOnly = true;
            configure.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            configure.Cookie.SameSite = SameSiteMode.Strict;
            configure.ExpireTimeSpan = TimeSpan.FromHours(8);
            configure.SlidingExpiration = true;
            configure.LoginPath = "/admin/account/login";
            configure.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                },
                OnRedirectToAccessDenied = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                },
            };
        });
        builder.Services.AddAuthorization(configure =>
        {
            configure.AddPolicy("Administrator", policy => policy.RequireRole(AdministratorBootstrap.AdministratorRole));
            // Platform API consumer scheme — completely isolated from the Administrator cookie
            // policy (OWASP API5/BFLA): a consumer key satisfies only this scheme.
            configure.AddPolicy(ApiConsumerPrincipal.AuthenticationType, policy => policy
                .AddAuthenticationSchemes(ApiConsumerAuthentication.SchemeName)
                .RequireAuthenticatedUser());
        });
        builder.Services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiConsumerAuthenticationHandler>(
                ApiConsumerAuthentication.SchemeName, _ => { });

        // Platform API v1 (consumer-agnostic): store, crypto primitives, rate limiter, and the
        // OCP endpoint modules. The api_enriched_feed append lives inside AdminIngestionStore's
        // enrichment commit transaction — no hook needed here.
        builder.Services.AddSingleton<ApiConsumerStore>();
        builder.Services.AddSingleton<PlatformFeedStore>();
        builder.Services.AddSingleton<SavedQueryStore>();
        builder.Services.AddSingleton<SavedQueryValidator>();
        builder.Services.AddSingleton<SavedQueryValidationCoordinator>();
        builder.Services.AddSingleton<SavedQueryPoller>();
        builder.Services.AddSingleton<EncryptedPageTokenService>();
        builder.Services.AddSingleton<ApiConsumerRateLimiter>();
        builder.Services.AddSingleton<IRequestSignatureVerifier, NoOpRequestSignatureVerifier>();
        builder.Services.AddSingleton<IPlatformApiModule, ProjectsApiModule>();
        builder.Services.AddSingleton<IPlatformApiModule, SourcesApiModule>();
        builder.Services.AddSingleton<IPlatformApiModule, CategoriesApiModule>();
        builder.Services.AddSingleton<IPlatformApiModule, SkillsApiModule>();
        builder.Services.AddSingleton<IPlatformApiModule, SavedQueriesApiModule>();
        builder.Services.AddSingleton<SqliteFeatureFlagRepository>();
        builder.Services.AddSingleton<IPlatformApiModule, FlagsApiModule>();
        // ADR-0021 access vessel: commercial authority + snapshot/policy sources.
        builder.Services.AddSingleton<SqliteEntitlementRepository>();
        builder.Services.AddSingleton<IEntitlementSnapshotSource>(sp => sp.GetRequiredService<SqliteEntitlementRepository>());
        builder.Services.AddSingleton<IQuotaSnapshotSource>(sp => sp.GetRequiredService<SqliteEntitlementRepository>());
        builder.Services.AddSingleton<IEntitlementPolicy>(sp => sp.GetRequiredService<SqliteEntitlementRepository>());
        builder.Services.AddSingleton<IHostCapabilityProbe>(sp => new TransportHostCapabilityProbe(
            sp.GetRequiredService<ICffiHttpEngine>(),
            sp.GetRequiredService<SourceRegistry>()));
        builder.Services.AddSingleton<IPlatformApiModule, AccessApiModule>();
        builder.Services.AddSingleton<DevicePushTokenStore>();
        builder.Services.AddSingleton<IPlatformApiModule, DevicePushTokensApiModule>();
        // Outbound Cloud Push dispatch adapters: Polly v8 retry/circuit-breaker/timeout ONLY
        // (zero caching, zero hedging; strictly isolated from scraping — ADR-0024 Q4 / FLW-W08).
        builder.Services.AddHttpClient<FcmHttpV1PushAdapter>(client =>
        {
            client.BaseAddress = new Uri("https://fcm.googleapis.com/v1/");
        }).AddMostaqlKPushDispatchPipeline();
        builder.Services.AddHttpClient<ApnsHttp2PushAdapter>(client =>
        {
            client.BaseAddress = new Uri("https://api.push.apple.com/");
        }).AddMostaqlKPushDispatchPipeline();
        builder.Services.AddSingleton<IPushChannelAdapter>(sp => sp.GetRequiredService<FcmHttpV1PushAdapter>());
        builder.Services.AddSingleton<IPushChannelAdapter>(sp => sp.GetRequiredService<ApnsHttp2PushAdapter>());
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.UnmappedMemberHandling =
                System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow);

        builder.Services.AddHangfire(configure => configure
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(HangfireStorageFactory.CreateStorage(FilePathBrand.From(PlainString.From(options.HangfireDatabasePath)))));
        if (bootstrapConfigured)
        {
            builder.Services.AddHangfireServer(configure =>
            {
                configure.WorkerCount = options.HangfireWorkerCount;
                configure.Queues = ["pipeline", "analytics", "maintenance"];
                configure.ServerTimeout = TimeSpan.FromMinutes(1);
                configure.ShutdownTimeout = TimeSpan.FromSeconds(15);
            });
            // Analytics jobs depend on AdminIngestionStore, which only exists in the
            // bootstrapped path — registering them unconditionally breaks health-only
            // startup under Development's validate-on-build.
            builder.Services.AddSingleton<IAnalyticsMaintenanceService, AnalyticsJobs>();
            builder.Services.AddSingleton<IAnalyticsMaintenanceDispatcher, AnalyticsMaintenanceDispatcher>();
            builder.Services.AddAdminIngestion(options);
        }

        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddMudServices();
        builder.Services.AddHealthChecks()
            .AddCheck("admin-live", () => HealthCheckResult.Healthy())
            .AddCheck<AdminDatabaseHealthCheck>("admin-ready")
            .AddCheck<EnrichmentBacklogHealthCheck>("enrichment-backlog");

        var app = builder.Build();
        app.Logger.LogInformation("Admin host built; initializing source readiness.");
        if (builder.Environment.IsProduction() && options.UsesDefaultWideProxyRanges)
        {
            app.Logger.LogWarning(
                "Admin:TrustedProxyCidrs is still the shipped private-range default. Behind a shared platform mesh any peer can forge X-Forwarded-For and evade the per-IP login throttle; pin the gateway address (for example Admin__TrustedProxyCidrs__0=20.0.0.0/32).");
        }

        if (bootstrapConfigured)
        {
            // Schema first, awaited. The analytics outbox self-installs on its first read, and a
            // background installer racing that read is a first-boot SQLITE_BUSY crash on a fresh volume.
            await AdminDatabaseMigrator.InstallAsync(app.Services.GetRequiredService<SqliteConnectionFactory>());
            await app.Services.GetRequiredService<SqliteFeatureFlagRepository>().SeedCatalogAsync(AdminFlags.Catalog);
            app.Services.GetRequiredService<SourceReadiness>().Initialize(async () =>
            {
                _ = app.Services.GetRequiredService<AdminIngestionStore>();
                await app.Services.GetRequiredService<ICookieStoreProvider>().InitializeAllAsync();
            });
        }
        else
        {
            app.Services.GetRequiredService<SourceReadiness>().Initialize(() => Task.CompletedTask);
        }

        app.Logger.LogInformation("Initializing the administrator account.");
        var administratorReady = (await AdministratorBootstrap.InitializeAsync(app.Services, options, app.Lifetime.ApplicationStopping)).Value;
        if (!administratorReady)
        {
            app.Logger.LogWarning("Administrator bootstrap is not configured; starting in health-only mode.");
            app.UseForwardedHeaders();
            app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "admin-live", StringComparison.Ordinal), ResponseWriter = StructuredHealthResponseWriter.WriteAsync });
            app.MapHealthChecks("/health/enrichment", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "enrichment-backlog", StringComparison.Ordinal), ResponseWriter = StructuredHealthResponseWriter.WriteAsync });
            app.MapGet("/health/ready", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
            await app.RunAsync();
            return 0;
        }

        var projection = app.Services.GetRequiredService<IAnalyticsProjection>();
        var projectionStatus = await projection.EnsureFreshAsync(TimeSpan.FromMinutes(5), app.Lifetime.ApplicationStopping);
        if (projectionStatus.IsError.Value)
        {
            throw new InvalidOperationException("Admin analytics projection could not be initialized.", projectionStatus.Error.Cause);
        }

        await app.Services.GetRequiredService<SourceReadiness>().WaitAsync(app.Lifetime.ApplicationStopping);
        app.Logger.LogInformation("Registering Hangfire recurring jobs.");
        var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
        app.Logger.LogInformation("Hangfire recurring-job manager resolved.");
        JobRegistry.RegisterRecurringJobs(
            recurringJobs,
            app.Services.GetRequiredService<SourceRegistry>(),
            app.Logger,
            options.QueryPollCron);
        app.Logger.LogInformation("Hangfire recurring jobs registered; starting the host.");

        app.UseForwardedHeaders();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers.XFrameOptions = "DENY";
            await next();
        });
        app.UseHttpsRedirection();
        app.UseStaticFiles();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }
        // RFC 9457 problem+json for every /api/* failure — including auth challenges, 404/405
        // fallthrough, and unhandled exceptions. Non-API paths keep their existing behavior.
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception exception) when (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
            {
                var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("MostaqlK.PlatformApi");
                await PlatformApiProblemMapper.WriteInternalAsync(context, exception, logger);
            }
        });
        app.UseStatusCodePages(async statusContext =>
        {
            var context = statusContext.HttpContext;
            if (context.Response.HasStarted
                || !context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
            {
                return;
            }

            var problem = context.Response.StatusCode switch
            {
                StatusCodes.Status400BadRequest => PlatformApiErrors.BadRequest("API-004", "Bad request", "The request could not be processed."),
                StatusCodes.Status401Unauthorized => PlatformApiErrors.Unauthenticated(),
                StatusCodes.Status403Forbidden => PlatformApiErrors.InsufficientScope(),
                StatusCodes.Status404NotFound => PlatformApiErrors.NotFound(),
                StatusCodes.Status405MethodNotAllowed => PlatformApiErrors.MethodNotAllowed(),
                StatusCodes.Status413PayloadTooLarge => PlatformApiErrors.PayloadTooLarge(),
                StatusCodes.Status429TooManyRequests => PlatformApiErrors.RateLimited(1),
                StatusCodes.Status503ServiceUnavailable => PlatformApiErrors.StoreUnavailable(),
                _ => PlatformApiErrors.Internal(),
            };
            await PlatformApiProblemMapper.WriteAsync(context, problem);
        });
        // /ff kill-switch for the consumer Platform API v1 surface: when
        // ops.platform_api.v1 is OFF the whole surface is indistinguishable from an unknown
        // route — the same PlatformApiErrors.NotFound() problem+json, checked BEFORE
        // authentication so unauthenticated probes get the identical 404 (no 401 oracle).
        // /api/v1/admin stays reachable so operators can re-enable the surface.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(V1ApiRoutes.Prefix, StringComparison.Ordinal)
                && !context.Request.Path.StartsWithSegments(V1ApiRoutes.Prefix + "/admin", StringComparison.Ordinal))
            {
                var platformApi = context.RequestServices.GetRequiredService<IPlatformApiFeatureFacade>();
                if (!platformApi.IsPlatformApiV1Enabled.Value)
                {
                    await PlatformApiProblemMapper.WriteAsync(context, PlatformApiErrors.NotFound())
                        .ConfigureAwait(false);
                    return;
                }
            }

            await next(context);
        });
        app.UseAuthentication();
        app.UseAuthorization();
        // Idempotency-Key state machine for mutating v1 endpoints — runs after auth so the
        // resolved consumer is on HttpContext.Items.
        app.UseWhen(
            context => context.Request.Path.StartsWithSegments(V1ApiRoutes.Prefix, StringComparison.Ordinal),
            branch => branch.UseMiddleware<IdempotencyMiddleware>());
        app.UseAntiforgery();
        app.MapAdminAnalyticsEndpoints();
        app.MapAdminTransportEndpoints();
        app.MapAdminFlowTelemetryEndpoints();
        app.MapPlatformApiV1();
        // /ff operator surface: Administrator-policy flag registry + kill-switch overrides.
        var adminFlagsGroup = app.MapGroup("/api/v1/admin").RequireAuthorization("Administrator");
        foreach (var flagsModule in app.Services.GetServices<IPlatformApiModule>().OfType<FlagsApiModule>())
        {
            flagsModule.MapAdminEndpoints(adminFlagsGroup);
        }
        foreach (var accessModule in app.Services.GetServices<IPlatformApiModule>().OfType<AccessApiModule>())
        {
            accessModule.MapAdminEndpoints(adminFlagsGroup);
        }
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "admin-live", StringComparison.Ordinal), ResponseWriter = StructuredHealthResponseWriter.WriteAsync });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "admin-ready", StringComparison.Ordinal), ResponseWriter = StructuredHealthResponseWriter.WriteAsync });
        app.MapHealthChecks("/health/enrichment", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "enrichment-backlog", StringComparison.Ordinal), ResponseWriter = StructuredHealthResponseWriter.WriteAsync });
        app.MapHangfireDashboard("/admin/hangfire", new DashboardOptions
        {
            Authorization = [new AdministratorDashboardAuthorizationFilter()],
        });
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        await app.RunAsync();
        return 0;
    }
}
