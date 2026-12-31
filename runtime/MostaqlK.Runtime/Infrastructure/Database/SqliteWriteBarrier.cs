using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Per-database-path single-writer serialization barrier (<c>ADR-0024</c>, <c>FLW-W01</c>).
/// Guarantees every mutating SQLite transaction acquires an explicit <c>BEGIN IMMEDIATE</c>
/// reservation under a single <see cref="SemaphoreSlim"/> gate, eliminating <c>DEFERRED</c>
/// upgrade deadlocks (<c>SQLITE_BUSY</c> bypassing <c>busy_timeout</c>).
/// </summary>
/// <remarks>
/// <b>Constitutional invariant:</b> never <c>await</c> HTTP, DNS, <c>Task.Delay</c>,
/// external token-minting calls, or DuckDB work inside callbacks passed to
/// <see cref="ExecuteImmediateAsync{T}"/> or <see cref="EnqueueCoalescedAsync{T}"/>.
/// </remarks>
public sealed class SqliteWriteBarrier : IAsyncDisposable
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly int _maxBatchSize;
    private readonly TimeSpan _flushWindow;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _writerGate = new(1, 1);
    private readonly Channel<IWriteEnvelope> _coalesceChannel;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly Lock _loopStartGate = new();

    private Task? _flushLoopTask;
    private bool _coalescingEnabled = true;
    private int _disposed;
    private int _queueDepth;
    private int _activeWrites;
    private long _totalBatches;
    private long _totalItems;
    private double _lastFlushDurationMs;

    /// <summary>
    /// Creates a new barrier bound to <paramref name="connectionFactory"/>.
    /// </summary>
    /// <param name="connectionFactory">Factory opening connections to the single target DB file.</param>
    /// <param name="maxBatchSize">Maximum operations coalesced into one <c>BEGIN IMMEDIATE</c> transaction.</param>
    /// <param name="flushWindowMs">Maximum wait window before flushing a partial coalesced batch.</param>
    /// <param name="timeProvider">Clock source for flush windows and latency telemetry; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="channelCapacity">Optional bounded queue capacity; defaults to <c>max(256, maxBatchSize * 16)</c>.</param>
    public SqliteWriteBarrier(
        SqliteConnectionFactory connectionFactory,
        int maxBatchSize = 32,
        int flushWindowMs = 25,
        TimeProvider? timeProvider = null,
        int channelCapacity = 0)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        if (maxBatchSize < 1)
        {
            throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(maxBatchSize))), PlainString.From(maxBatchSize.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (flushWindowMs < 0)
        {
            throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(flushWindowMs))), PlainString.From(flushWindowMs.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (channelCapacity < 0)
        {
            throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(channelCapacity))), PlainString.From(channelCapacity.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        _connectionFactory = connectionFactory;
        _maxBatchSize = maxBatchSize;
        _flushWindow = TimeSpan.FromMilliseconds(flushWindowMs);
        _timeProvider = timeProvider ?? TimeProvider.System;

        int capacity = channelCapacity > 0 ? channelCapacity : Math.Max(256, maxBatchSize * 16);
        _coalesceChannel = Channel.CreateBounded<IWriteEnvelope>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false,
        });
    }

    /// <summary>
    /// When <see langword="true"/>, <see cref="EnqueueCoalescedAsync{T}"/> micro-batches writes.
    /// When <see langword="false"/>, it bypasses batching but still executes strictly inside
    /// <c>_writerGate</c> + <c>BEGIN IMMEDIATE</c>.
    /// </summary>
    public bool CoalescingEnabled
    {
        get => Volatile.Read(ref _coalescingEnabled);
        set => Volatile.Write(ref _coalescingEnabled, value);
    }

    /// <summary>Maximum number of queued items combined into one coalesced batch.</summary>
    public int MaxBatchSize => _maxBatchSize;

    /// <summary>Coalescing flush wait window in milliseconds.</summary>
    public int FlushWindowMs => (int)_flushWindow.TotalMilliseconds;

    /// <summary>Number of write items currently waiting inside the coalescing channel.</summary>
    public int QueueDepth => Volatile.Read(ref _queueDepth);

    /// <summary>Number of active writer executions currently holding the writer gate.</summary>
    public int ActiveWrites => Volatile.Read(ref _activeWrites);

    /// <summary>Total number of <c>BEGIN IMMEDIATE</c> transactions executed by this barrier.</summary>
    public long TotalBatches => Interlocked.Read(ref _totalBatches);

    /// <summary>Total number of individual write operations committed by this barrier.</summary>
    public long TotalItems => Interlocked.Read(ref _totalItems);

    /// <summary>Duration of the most recent batch/immediate flush in milliseconds.</summary>
    public double LastFlushDurationMs => Volatile.Read(ref _lastFlushDurationMs);

    /// <summary>
    /// Executes <paramref name="work"/> inside a dedicated <c>BEGIN IMMEDIATE</c> transaction
    /// serialized by the single-writer gate.
    /// </summary>
    public async Task<T> ExecuteImmediateAsync<T>(
        Func<DbWriteContext, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _writerGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _activeWrites);
        long startTimestamp = _timeProvider.GetTimestamp();
        try
        {
            using SqliteConnection connection = _connectionFactory.CreateConnection();
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
            var context = new DbWriteContext(connection, transaction);

            try
            {
                T result = await work(context, cancellationToken).ConfigureAwait(false);
                if (transaction.Connection is not null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }

                Interlocked.Increment(ref _totalBatches);
                Interlocked.Increment(ref _totalItems);
                return result;
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            Volatile.Write(ref _lastFlushDurationMs, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
            Interlocked.Decrement(ref _activeWrites);
            _writerGate.Release();
        }
    }

    /// <summary>
    /// Enqueues <paramref name="work"/> into the bounded coalescing channel, flushing when
    /// <see cref="MaxBatchSize"/> items accumulate or <see cref="FlushWindowMs"/> elapses.
    /// If a coalesced batch throws, the batch rolls back and every item replays in its own
    /// isolated <c>BEGIN IMMEDIATE</c> transaction so one bad row never poisons siblings.
    /// </summary>
    public async Task<T> EnqueueCoalescedAsync<T>(
        Func<DbWriteContext, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!CoalescingEnabled)
        {
            return await ExecuteImmediateAsync(work, cancellationToken).ConfigureAwait(false);
        }

        EnsureFlushLoopStarted();

        var envelope = new WriteEnvelope<T>(work, cancellationToken);
        Interlocked.Increment(ref _queueDepth);
        try
        {
            await _coalesceChannel.Writer.WriteAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Decrement(ref _queueDepth);
            throw;
        }

        return await envelope.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _coalesceChannel.Writer.TryComplete();
        await _shutdownCts.CancelAsync().ConfigureAwait(false);

        Task? loopTask;
        lock (_loopStartGate)
        {
            loopTask = _flushLoopTask;
        }

        if (loopTask is not null)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown drain.
            }
        }

        _shutdownCts.Dispose();
        _writerGate.Dispose();
    }

    private void EnsureFlushLoopStarted()
    {
        if (Volatile.Read(ref _flushLoopTask) is not null)
        {
            return;
        }

        lock (_loopStartGate)
        {
            _flushLoopTask ??= Task.Run(FlushLoopAsync, CancellationToken.None);
        }
    }

    private async Task FlushLoopAsync()
    {
        var batch = new List<IWriteEnvelope>(_maxBatchSize);

        try
        {
            while (true)
            {
                IWriteEnvelope first;
                try
                {
                    first = await _coalesceChannel.Reader.ReadAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (ChannelClosedException)
                {
                    break;
                }

                Interlocked.Decrement(ref _queueDepth);
                batch.Add(first);

                DrainImmediatelyAvailable(batch);

                if (batch.Count < _maxBatchSize && _flushWindow > TimeSpan.Zero && !_shutdownCts.IsCancellationRequested)
                {
                    await WaitForFlushWindowAsync(batch).ConfigureAwait(false);
                }

                await FlushBatchAsync(batch).ConfigureAwait(false);
                batch.Clear();
            }
        }
        finally
        {
            while (_coalesceChannel.Reader.TryRead(out IWriteEnvelope? remaining))
            {
                Interlocked.Decrement(ref _queueDepth);
                batch.Add(remaining);
            }

            if (batch.Count > 0)
            {
                await FlushBatchAsync(batch).ConfigureAwait(false);
                batch.Clear();
            }
        }
    }

    private void DrainImmediatelyAvailable(List<IWriteEnvelope> batch)
    {
        while (batch.Count < _maxBatchSize && _coalesceChannel.Reader.TryRead(out IWriteEnvelope? next))
        {
            Interlocked.Decrement(ref _queueDepth);
            batch.Add(next);
        }
    }

    private async Task WaitForFlushWindowAsync(List<IWriteEnvelope> batch)
    {
        using var windowCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);

        using ITimer timer = _timeProvider.CreateTimer(
            static state =>
            {
                var cts = (CancellationTokenSource)state!;
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Window closed concurrently before timer callback executed.
                }
            },
            windowCts,
            _flushWindow,
            Timeout.InfiniteTimeSpan);

        try
        {
            while (batch.Count < _maxBatchSize)
            {
                DrainImmediatelyAvailable(batch);
                if (batch.Count >= _maxBatchSize)
                {
                    return;
                }

                bool hasMore = await _coalesceChannel.Reader.WaitToReadAsync(windowCts.Token).ConfigureAwait(false);
                if (!hasMore)
                {
                    return;
                }

                DrainImmediatelyAvailable(batch);
            }
        }
        catch (OperationCanceledException)
        {
            // Flush window elapsed or shutdown requested; flush what we have.
        }
    }

    private async Task FlushBatchAsync(List<IWriteEnvelope> batch)
    {
        var runnable = new List<IWriteEnvelope>(batch.Count);
        foreach (IWriteEnvelope item in batch)
        {
            if (item.CancellationToken.IsCancellationRequested)
            {
                item.SetCanceled();
                continue;
            }

            runnable.Add(item);
        }

        if (runnable.Count == 0)
        {
            return;
        }

        await _writerGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        Interlocked.Increment(ref _activeWrites);
        long startTimestamp = _timeProvider.GetTimestamp();
        try
        {
            if (runnable.Count == 1)
            {
                await ReplaySingleItemAsync(runnable[0]).ConfigureAwait(false);
                return;
            }

            var outcomes = new List<(IWriteEnvelope Envelope, object? Result)>(runnable.Count);
            bool batchSucceeded = false;

            using (SqliteConnection connection = _connectionFactory.CreateConnection())
            using (SqliteTransaction transaction = connection.BeginTransaction(deferred: false))
            {
                var context = new DbWriteContext(connection, transaction);
                try
                {
                    foreach (IWriteEnvelope item in runnable)
                    {
                        if (item.CancellationToken.IsCancellationRequested)
                        {
                            outcomes.Add((item, CancelledSentinel.Instance));
                            continue;
                        }

                        object? result = await item.ExecuteAsync(context).ConfigureAwait(false);
                        if (transaction.Connection is null)
                        {
                            // A callback explicitly rolled back the shared batch transaction;
                            // isolate every item via per-row replay.
                            throw new InvalidOperationException("Coalesced batch transaction was rolled back by an item callback.");
                        }

                        outcomes.Add((item, result));
                    }

                    if (transaction.Connection is not null)
                    {
                        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    }

                    batchSucceeded = true;
                }
                catch
                {
                    await TryRollbackAsync(transaction).ConfigureAwait(false);
                }
            }

            if (batchSucceeded)
            {
                int committedCount = 0;
                foreach ((IWriteEnvelope envelope, object? result) in outcomes)
                {
                    if (ReferenceEquals(result, CancelledSentinel.Instance))
                    {
                        envelope.SetCanceled();
                    }
                    else
                    {
                        envelope.SetResult(result);
                        committedCount++;
                    }
                }

                Interlocked.Increment(ref _totalBatches);
                if (committedCount > 0)
                {
                    Interlocked.Add(ref _totalItems, committedCount);
                }

                return;
            }

            // Single-row fault isolation: replay every item inside its own BEGIN IMMEDIATE
            // transaction so one bad row never poisons valid siblings.
            foreach (IWriteEnvelope item in runnable)
            {
                await ReplaySingleItemAsync(item).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _lastFlushDurationMs, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
            Interlocked.Decrement(ref _activeWrites);
            _writerGate.Release();
        }
    }

    private async Task ReplaySingleItemAsync(IWriteEnvelope item)
    {
        if (item.CancellationToken.IsCancellationRequested)
        {
            item.SetCanceled();
            return;
        }

        using SqliteConnection connection = _connectionFactory.CreateConnection();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        var context = new DbWriteContext(connection, transaction);

        try
        {
            object? result = await item.ExecuteAsync(context).ConfigureAwait(false);
            if (transaction.Connection is not null)
            {
                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            Interlocked.Increment(ref _totalBatches);
            Interlocked.Increment(ref _totalItems);
            item.SetResult(result);
        }
        catch (OperationCanceledException) when (item.CancellationToken.IsCancellationRequested)
        {
            await TryRollbackAsync(transaction).ConfigureAwait(false);
            item.SetCanceled();
        }
        catch (Exception ex)
        {
            await TryRollbackAsync(transaction).ConfigureAwait(false);
            item.SetException(ex);
        }
    }

    private static async Task TryRollbackAsync(SqliteTransaction transaction)
    {
        if (transaction.Connection is null)
        {
            return;
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            // SQLite may already have rolled back automatically (e.g. ABORT/ROLLBACK trigger).
            Debug.WriteLine($"[SqliteWriteBarrier] rollback ignored: {ex.Message}");
        }
    }

    private interface IWriteEnvelope
    {
        CancellationToken CancellationToken { get; }
        Task<object?> ExecuteAsync(DbWriteContext context);
        void SetResult(object? result);
        void SetException(Exception exception);
        void SetCanceled();
    }

    private sealed class WriteEnvelope<T>(
        Func<DbWriteContext, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) : IWriteEnvelope
    {
        private readonly TaskCompletionSource<T> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken CancellationToken { get; } = cancellationToken;
        public Task<T> Task => _tcs.Task;

        public async Task<object?> ExecuteAsync(DbWriteContext context) =>
            await work(context, CancellationToken).ConfigureAwait(false);

        public void SetResult(object? result) => _tcs.TrySetResult((T)result!);
        public void SetException(Exception exception) => _tcs.TrySetException(exception);
        public void SetCanceled() => _tcs.TrySetCanceled(CancellationToken);
    }

    private sealed class CancelledSentinel
    {
        public static readonly CancelledSentinel Instance = new();
    }
}
