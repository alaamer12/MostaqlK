using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Hosting;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Infrastructure.PlatformApi;
using MostaqlK.Telegram.Infrastructure.Telegram;
using MostaqlK.Telegram.Ports;

var builder = Host.CreateApplicationBuilder(args);

// ---- configuration: MOSTAQLK_TG_* + MOSTAQLK_FF_* env overrides ----
builder.Configuration.AddEnvironmentVariables(prefix: "MOSTAQLK_TG_");
var options = new TelegramOptions
{
    BotToken = Environment.GetEnvironmentVariable("MOSTAQLK_TG_BOT_TOKEN"),
    PlatformApiUrl = Environment.GetEnvironmentVariable("MOSTAQLK_TG_PLATFORM_API_URL")
        ?? builder.Configuration["Telegram:PlatformApiUrl"] ?? "http://localhost:5000",
    ApiKey = Environment.GetEnvironmentVariable("MOSTAQLK_TG_API_KEY") ?? string.Empty,
    DataRoot = Environment.GetEnvironmentVariable("MOSTAQLK_TG_DATA_ROOT")
        ?? Path.Combine(builder.Environment.ContentRootPath, "data"),
    PollIntervalSeconds = int.TryParse(Environment.GetEnvironmentVariable("MOSTAQLK_TG_POLL_INTERVAL_SECONDS"), out var poll) ? poll : 30,
    FeedSyncIntervalSeconds = 60,
    DeliveryIntervalMilliseconds = 1000,
    MaxFeedPagesPerCycle = 10,
    DeliveryBatchSize = 50,
    FeedFilter = Environment.GetEnvironmentVariable("MOSTAQLK_TG_FEED_FILTER"),
};

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);

// ---- /ff: lite-tier flags for the TelegramBot surface (env: MOSTAQLK_FF_*) ----
builder.Services.AddSingleton<IFeatureFlagEvaluator>(
    new FeatureFlagEvaluator(FeatureSurface.TelegramBot));

// ---- persistence: telegram.sv1.db via the shared schema-module runner ----
builder.Services.AddSingleton(_ => TelegramDatabase.CreateFactory(options.DataRoot));
builder.Services.AddSingleton<ISubscriberRepository, SqliteSubscriberRepository>();
builder.Services.AddSingleton<ICachedProjectRepository>(sp =>
    new SqliteBotStores(sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>()));
builder.Services.AddSingleton<IDeliveryLedgerRepository>(sp =>
    new SqliteBotStores(sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>()));
builder.Services.AddSingleton<IFeedCursorRepository>(sp =>
    new SqliteBotStores(sp.GetRequiredService<MostaqlK.Infrastructure.Database.SqliteConnectionFactory>()));

// ---- Platform API v1 client ----
builder.Services.AddHttpClient<IPlatformApiClient, PlatformApiHttpClient>((sp, client) =>
{
    var opts = sp.GetRequiredService<TelegramOptions>();
    client.BaseAddress = new Uri(opts.PlatformApiUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
});

// ---- Telegram transport (real Bot API; tests inject fakes) ----
builder.Services.AddSingleton<ITelegramTransport>(sp =>
{
    var opts = sp.GetRequiredService<TelegramOptions>();
    if (string.IsNullOrWhiteSpace(opts.BotToken))
    {
        throw TelegramErrors.MissingBotToken();
    }

    return new TelegramBotAdapter(opts.BotToken);
});

// ---- application + hosted loops ----
builder.Services.AddSingleton<BotCommandService>();
builder.Services.AddSingleton<FeedSyncService>();
builder.Services.AddSingleton<IFieldSupportResolver, CapabilityFieldSupportResolver>();
builder.Services.AddSingleton<DeliveryWorkerService>();
builder.Services.AddHostedService<TelegramPollingService>();
builder.Services.AddHostedService<FeedSyncBackgroundService>();
builder.Services.AddHostedService<DeliveryBackgroundService>();

var host = builder.Build();
await host.RunAsync();
