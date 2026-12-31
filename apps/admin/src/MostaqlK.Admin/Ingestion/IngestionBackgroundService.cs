using MostaqlK.Admin.Configuration;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

public sealed class IngestionBackgroundService(
    IngestionProcessor processor,
    IngestionWorkSignal signal,
    AdminOptions options,
    ILogger<IngestionBackgroundService> logger) : BackgroundService
{
    private static readonly PositiveInt BatchSize = PositiveInt.From(PlainInt.From(32));
    private static readonly TimeSpan WakeFallbackInterval = TimeSpan.FromSeconds(5);
    private readonly List<Task> _workers = [];
    private CancellationTokenSource? _stopping;
    private int _stopRequested;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Volatile.Read(ref _stopRequested) != 0)
        {
            return;
        }

        _stopping = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

        signal.StartAccepting();
        try
        {
            await processor.ProcessBatchAsync(BatchSize, _stopping.Token);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Initial ingestion batch failed with {ErrorType}; durable work was retained.", ex.GetType().Name);
        }

        var envelope = SurfaceFlowEnvelope.AdminWeb;
        var workerCount = Math.Clamp(
            options.IngestionIoConcurrency,
            envelope.MinGlobalInFlightIo.Primitive.Value,
            envelope.MaxGlobalInFlightIoCeiling.Primitive.Value);
        for (var index = 0; index < workerCount; index++)
        {
            _workers.Add(RunWorkerAsync(_stopping.Token));
        }

        await Task.WhenAll(_workers);
        _stopping?.Dispose();
        _stopping = null;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _stopRequested, 1);
        signal.StopAccepting();
        if (_stopping is { } stopping)
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            stopping.Dispose();
            _stopping = null;
        }
        if (_workers.Count > 0)
        {
            var all = Task.WhenAll(_workers);
            var completed = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(15), cancellationToken));
            if (completed != all)
            {
                logger.LogWarning(
                    "Ingestion shutdown reached the 15-second checkpoint; uncommitted SQLite leases remain recoverable.");
            }
        }

        await base.StopAsync(cancellationToken);
    }

    private async Task RunWorkerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var processed = await processor.ProcessBatchAsync(BatchSize, cancellationToken);
                if (processed.Value > 0)
                {
                    continue;
                }

                await signal.WaitAsync(WakeFallbackInterval, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Ingestion worker loop fault ({ErrorType}); durable work was retained.", ex.GetType().Name);
                try
                {
                    await signal.WaitAsync(WakeFallbackInterval, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
