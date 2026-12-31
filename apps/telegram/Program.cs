using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Hosting;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Infrastructure.PlatformApi;
using MostaqlK.Telegram.Infrastructure.Telegram;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

var builder = Host.CreateApplicationBuilder(args);

// ---- configuration: single env seam (process env > .env > defaults, boot-validated) ----
var options = TelegramEnvironment.Load(PlainString.From(builder.Environment.ContentRootPath));

// ---- canonical axes: headless OS platform, Telegram product surface ----
MostaqlK.Core.Platform.CurrentPlatform.Initialize(
    MostaqlK.Core.Platform.AppPlatform.Headless, AppSurface.Telegram);

// ---- channel stamp: MOSTAQLK_CHANNEL wins; unset defers to the compiled variant ----
var channelRaw = MostaqlK.Core.Environment.ProcessEnvironment.Get(
    MostaqlK.Core.Environment.EnvironmentVariableNames.Channel);
MostaqlK.Core.Platform.ChannelIdentity.SetHostChannel(
    string.IsNullOrWhiteSpace(channelRaw) ? null
        : channelRaw.Trim().Equals("canary", StringComparison.OrdinalIgnoreCase) ? ".Canary" : string.Empty);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);

// ---- /ff: scale-tier flags for the TelegramBot surface (env: MOSTAQLK_FF_*) ----
// readEnv bridges the seam's merged process-env > .env reader so flag overrides in
// apps/telegram/.env reach the evaluator (process env still wins inside the seam).
builder.Services.AddSingleton<IFeatureFlagEvaluator>(sp =>
{
    var opts = sp.GetRequiredService<TelegramOptions>();
    return new RuntimeFeatureFlagEvaluator(
        FeatureSurface.TelegramBot,
        TelegramFlags.Catalog,
        readEnv: name => opts.EnvReader?.Invoke(name.Value) is { } raw
            ? PlainString.From(raw)
            : null);
});
builder.Services.AddSingleton<ITelegramFeatureFacade, TelegramFeatureFacade>();

// ---- persistence: telegram.sv1.db via the shared schema-module runner ----
builder.Services.AddSingleton(_ => TelegramDatabase.CreateFactory(options.DataRoot));
builder.Services.AddSingleton<ISubscriberRepository>(sp =>
    new SqliteSubscriberRepository(
        sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>(),
        sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<ISubscriberQueryRepository>(sp =>
    new SqliteSubscriberQueryRepository(
        sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>(),
        sp.GetRequiredService<ISubscriberRepository>(),
        sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<SqliteBotStores>(sp =>
    new SqliteBotStores(
        sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>(),
        sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<ICachedProjectRepository>(sp => sp.GetRequiredService<SqliteBotStores>());
builder.Services.AddSingleton<IDeliveryLedgerRepository>(sp => sp.GetRequiredService<SqliteBotStores>());
builder.Services.AddSingleton<IFeedCursorRepository>(sp => sp.GetRequiredService<SqliteBotStores>());

// ---- Platform API v1 client (bounded RFC 9111 cache + Polly v8 resilience via shared seam) ----
builder.Services.AddHttpClient<IPlatformApiClient, PlatformApiHttpClient>((sp, client) =>
{
    var opts = sp.GetRequiredService<TelegramOptions>();
    client.BaseAddress = new Uri(opts.PlatformApiUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
})
.AddMostaqlKInternalApiPipeline();

// ---- Telegram transport (real Bot API; tests inject fakes) ----
builder.Services.AddSingleton<ITelegramTransport>(sp =>
{
    var opts = sp.GetRequiredService<TelegramOptions>();
    if (string.IsNullOrWhiteSpace(opts.BotToken))
    {
        throw TelegramErrors.MissingBotToken();
    }

    return new TelegramBotAdapter(opts.BotToken, opts.BotApiUrl);
});

// ---- application + hosted loops ----
builder.Services.AddSingleton<BotCommandService>();
builder.Services.AddSingleton<CommandMenuRegistrar>();
builder.Services.AddSingleton<FeedSyncService>();
builder.Services.AddSingleton<IFieldSupportResolver, CapabilityFieldSupportResolver>();
builder.Services.AddSingleton<DeliveryWorkerService>();
builder.Services.AddHostedService<CommandMenuRegistrationService>();
builder.Services.AddHostedService<TelegramPollingService>();
builder.Services.AddHostedService<FeedSyncBackgroundService>();
builder.Services.AddHostedService<DeliveryBackgroundService>();

var host = builder.Build();
await host.RunAsync();
