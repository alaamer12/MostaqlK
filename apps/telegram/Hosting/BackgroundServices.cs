using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Hosting;

/// <summary>Long-polling loop: drains Telegram updates into <see cref="BotCommandService"/>.</summary>
public sealed class TelegramPollingService(
    ITelegramTransport transport,
    BotCommandService commands,
    TelegramOptions options,
    ILogger<TelegramPollingService> logger) : BackgroundService
{
    private long _offset;

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Telegram polling started (interval {Seconds}s)", options.PollIntervalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<TelegramUpdate> updates;
            try
            {
                updates = await transport.GetUpdatesAsync(_offset, options.PollIntervalSeconds, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "GetUpdates failed; retrying");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            foreach (var update in updates)
            {
                _offset = Math.Max(_offset, update.UpdateId + 1);
                try
                {
                    await commands.HandleUpdateAsync(update, stoppingToken);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Update {UpdateId} handling failed", update.UpdateId);
                }
            }
        }
    }
}

/// <summary>One-shot startup task: publishes the localized command menu (setMyCommands).</summary>
public sealed class CommandMenuRegistrationService(
    CommandMenuRegistrar registrar) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        registrar.RegisterAsync(stoppingToken);
}

/// <summary>Periodic feed sync: Platform API → cache → delivery ledger.</summary>
public sealed class FeedSyncBackgroundService(
    FeedSyncService sync,
    TelegramOptions options,
    ILogger<FeedSyncBackgroundService> logger) : BackgroundService
{
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.FeedSyncIntervalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var seen = await sync.SyncOnceAsync(stoppingToken);
                if (seen.Value > 0)
                {
                    logger.LogInformation("Feed sync cached {Count} projects", seen.Value);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Feed sync cycle failed");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }
}

/// <summary>Periodic delivery drain: ledger → Telegram sends with pacing + retries.</summary>
public sealed class DeliveryBackgroundService(
    DeliveryWorkerService worker,
    TelegramOptions options,
    ILogger<DeliveryBackgroundService> logger) : BackgroundService
{
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(options.DeliveryIntervalMilliseconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var sent = await worker.DispatchDueAsync(stoppingToken);
                if (sent.Value > 0)
                {
                    logger.LogInformation("Delivered {Count} alerts", sent.Value);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Delivery cycle failed");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }
}
