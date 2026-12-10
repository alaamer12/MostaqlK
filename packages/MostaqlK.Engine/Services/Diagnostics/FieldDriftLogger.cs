using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services.Diagnostics;

/// <summary>
/// Configuration for <see cref="FieldDriftLogger"/> size rotation, daily segment cap,
/// retention window, and bounded channel capacity.
/// </summary>
public sealed record FieldDriftLoggerOptions(
    int MaxFileBytes = 5 * 1024 * 1024,
    int MaxFilesPerDay = 20,
    int RetentionDays = 7,
    int ChannelCapacity = 4096);

/// <summary>
/// Dedicated asynchronous JSONL logger for schema-drift and unrecoverable field-parse events
/// (<see cref="FieldLineage.RequiresDriftLog"/>), isolated from <c>interaction-log.txt</c>.
/// Enforces bounded memory buffering, per-day size rotation, daily file caps, and 7-day
/// directory retention via <see cref="LogDirectoryPurger"/>.
/// </summary>
public sealed class FieldDriftLogger : IAsyncDisposable
{
    private const string FilePrefix = "field-drift-";
    private const string FileExtension = ".jsonl";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _driftRootDir;
    private readonly FieldDriftLoggerOptions _options;
    private readonly TimeProvider _clock;
    private readonly Channel<FieldLineage> _channel;
    private readonly Task _writerTask;
    private readonly object _enqueueLock = new();
    private readonly object _flushLock = new();
    private readonly List<(long Target, TaskCompletionSource Tcs)> _flushWaiters = [];

    private StreamWriter? _activeWriter;
    private string? _activeDateFolder;
    private string? _activeDayDir;
    private int _currentSegmentIndex = 1;
    private long _currentFileBytes;
    private bool _dayOverflowed;

    private long _enqueuedCount;
    private long _settledCount;
    private long _droppedCount;
    private long _writtenCount;
    private long _overflowSuppressedCount;
    private int _disposed;

    /// <summary>
    /// Initializes a new <see cref="FieldDriftLogger"/> writing JSONL files under
    /// <c>{baseLogsDir}/drift/{yyyy-MM-dd}/field-drift-001.jsonl</c>.
    /// </summary>
    public FieldDriftLogger(
        string baseLogsDir,
        FieldDriftLoggerOptions? options = null,
        TimeProvider? clock = null)
    {
        if (Presence.IsBlank(baseLogsDir))
        {
            throw new ArgumentException("Base logs directory must be non-blank.", nameof(baseLogsDir));
        }

        _options = options ?? new FieldDriftLoggerOptions();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.MaxFileBytes, 0, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.MaxFilesPerDay, 0, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.RetentionDays, 0, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.ChannelCapacity, 0, nameof(options));

        _clock = clock ?? TimeProvider.System;
        _driftRootDir = Path.Combine(baseLogsDir, "drift");

        TryPurgeOldDirectories(_clock.GetUtcNow().UtcDateTime);

        var channelOptions = new BoundedChannelOptions(_options.ChannelCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        };

        _channel = Channel.CreateBounded<FieldLineage>(channelOptions, OnItemDropped);
        _writerTask = Task.Run(WriteLoopAsync);
    }

    /// <summary>
    /// Number of queued lineage items evicted because the bounded channel reached capacity.
    /// </summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    /// <summary>
    /// Number of drift records successfully written to disk.
    /// </summary>
    public long WrittenCount => Interlocked.Read(ref _writtenCount);

    /// <summary>
    /// Number of drift records suppressed after reaching <see cref="FieldDriftLoggerOptions.MaxFilesPerDay"/>.
    /// </summary>
    public long OverflowSuppressedCount => Interlocked.Read(ref _overflowSuppressedCount);

    /// <summary>
    /// Enqueues <paramref name="lineage"/> when <see cref="FieldLineage.RequiresDriftLog"/> is
    /// <see langword="true"/>; skips <see cref="FieldQualityStatus.Valid"/> and
    /// <see cref="FieldQualityStatus.Absent"/> records without blocking.
    /// </summary>
    public bool TryRecord(FieldLineage lineage)
    {
        ArgumentNullException.ThrowIfNull(lineage);

        if (!lineage.RequiresDriftLog)
        {
            return false;
        }

        lock (_enqueueLock)
        {
            if (_disposed != 0)
            {
                return false;
            }

            Interlocked.Increment(ref _enqueuedCount);
            if (!_channel.Writer.TryWrite(lineage))
            {
                Interlocked.Increment(ref _settledCount);
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Waits until all drift records queued prior to this call have been processed and flushed to disk.
    /// </summary>
    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Volatile.Read(ref _disposed) != 0)
        {
            return _writerTask.WaitAsync(cancellationToken);
        }

        TaskCompletionSource tcs;
        lock (_flushLock)
        {
            long target = Interlocked.Read(ref _enqueuedCount);
            if (Interlocked.Read(ref _settledCount) >= target)
            {
                return Task.CompletedTask;
            }

            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _flushWaiters.Add((target, tcs));
            if (Interlocked.Read(ref _settledCount) >= target)
            {
                _flushWaiters.RemoveAt(_flushWaiters.Count - 1);
                return Task.CompletedTask;
            }
        }

        return tcs.Task.WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        lock (_enqueueLock)
        {
            if (_disposed == 0)
            {
                _disposed = 1;
                _channel.Writer.TryComplete();
            }
        }

        await _writerTask.ConfigureAwait(false);
    }

    private void OnItemDropped(FieldLineage _)
    {
        Interlocked.Increment(ref _droppedCount);
        Interlocked.Increment(ref _settledCount);
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                try
                {
                    while (_channel.Reader.TryRead(out FieldLineage? lineage))
                    {
                        try
                        {
                            WriteItem(lineage);
                        }
                        catch
                        {
                            // Diagnostic logging is best-effort and must never terminate the writer loop.
                        }
                        finally
                        {
                            Interlocked.Increment(ref _settledCount);
                        }
                    }
                }
                finally
                {
                    CloseActiveWriterSafe();
                    CompleteFlushWaiters();
                }
            }
        }
        finally
        {
            CloseActiveWriterSafe();
            CompleteFlushWaiters();
        }
    }

    private void WriteItem(FieldLineage lineage)
    {
        DateTime utcNow = _clock.GetUtcNow().UtcDateTime;
        string dateFolder = utcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (!string.Equals(_activeDateFolder, dateFolder, StringComparison.Ordinal))
        {
            CloseActiveWriterSafe();
            if (_activeDateFolder is not null)
            {
                TryPurgeOldDirectories(utcNow);
            }

            _activeDateFolder = dateFolder;
            _activeDayDir = Path.Combine(_driftRootDir, dateFolder);
            Directory.CreateDirectory(_activeDayDir);
            InitializeDaySegmentState(_activeDayDir);
        }

        if (_dayOverflowed || _activeDayDir is null)
        {
            Interlocked.Increment(ref _overflowSuppressedCount);
            return;
        }

        var entry = new DriftLogEntry(
            lineage.Source.ToString(),
            lineage.SiteProjectId,
            lineage.FieldKey,
            lineage.ExpectedShape,
            lineage.ObservedShape,
            lineage.ExtractionPath,
            lineage.NormalizerVersion,
            lineage.QualityStatus.ToString(),
            Presence.NullIfBlank(lineage.FailureCode),
            Presence.NullIfBlank(lineage.Note),
            FieldLineage.SanitizeSnippet(lineage.RawSnippet),
            CanonicalTimestamp.FormatUtc(lineage.ObservedAtUtc));

        string jsonLine = JsonSerializer.Serialize(entry, JsonOptions) + "\n";
        int incomingBytes = Utf8NoBom.GetByteCount(jsonLine);

        while (_currentFileBytes > 0 && _currentFileBytes + incomingBytes > _options.MaxFileBytes)
        {
            CloseActiveWriterSafe();
            _currentSegmentIndex++;
            if (_currentSegmentIndex > _options.MaxFilesPerDay)
            {
                _dayOverflowed = true;
                Interlocked.Increment(ref _overflowSuppressedCount);
                return;
            }

            string nextPath = GetSegmentPath(_activeDayDir, _currentSegmentIndex);
            _currentFileBytes = File.Exists(nextPath) ? new FileInfo(nextPath).Length : 0;
        }

        EnsureWriterOpen(_activeDayDir, _currentSegmentIndex);
        if (_activeWriter is null)
        {
            return;
        }

        _activeWriter.Write(jsonLine);
        _currentFileBytes += incomingBytes;
        Interlocked.Increment(ref _writtenCount);
    }

    private void InitializeDaySegmentState(string dayDir)
    {
        _dayOverflowed = false;
        _currentSegmentIndex = 1;
        _currentFileBytes = 0;

        int highestExisting = 0;
        foreach (string file in Directory.EnumerateFiles(dayDir, $"{FilePrefix}*{FileExtension}"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!name.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            string suffix = name[FilePrefix.Length..];
            if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index >= 1)
            {
                if (index > highestExisting)
                {
                    highestExisting = index;
                }
            }
        }

        if (highestExisting > _options.MaxFilesPerDay)
        {
            _currentSegmentIndex = _options.MaxFilesPerDay + 1;
            _dayOverflowed = true;
            return;
        }

        if (highestExisting >= 1)
        {
            _currentSegmentIndex = highestExisting;
            string activePath = GetSegmentPath(dayDir, _currentSegmentIndex);
            _currentFileBytes = File.Exists(activePath) ? new FileInfo(activePath).Length : 0;
        }
    }

    private void EnsureWriterOpen(string dayDir, int segmentIndex)
    {
        if (_activeWriter is not null)
        {
            return;
        }

        string path = GetSegmentPath(dayDir, segmentIndex);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        _activeWriter = new StreamWriter(stream, Utf8NoBom);
        _currentFileBytes = stream.Length;
    }

    private void CloseActiveWriterSafe()
    {
        if (_activeWriter is null)
        {
            return;
        }

        try
        {
            _activeWriter.Flush();
            _activeWriter.Dispose();
        }
        catch
        {
            // Best-effort close
        }
        finally
        {
            _activeWriter = null;
        }
    }

    private void CompleteFlushWaiters()
    {
        long settled = Interlocked.Read(ref _settledCount);
        List<TaskCompletionSource>? completed = null;

        lock (_flushLock)
        {
            for (int i = _flushWaiters.Count - 1; i >= 0; i--)
            {
                if (settled >= _flushWaiters[i].Target)
                {
                    completed ??= new List<TaskCompletionSource>();
                    completed.Add(_flushWaiters[i].Tcs);
                    _flushWaiters.RemoveAt(i);
                }
            }
        }

        if (completed is not null)
        {
            foreach (TaskCompletionSource tcs in completed)
            {
                tcs.TrySetResult();
            }
        }
    }

    private void TryPurgeOldDirectories(DateTime utcNow)
    {
        try
        {
            Directory.CreateDirectory(_driftRootDir);
            LogDirectoryPurger.Purge(_driftRootDir, _options.RetentionDays, utcNow);
        }
        catch
        {
            // Retention purge is best-effort
        }
    }

    private static string GetSegmentPath(string dayDir, int segmentIndex) =>
        Path.Combine(dayDir, $"{FilePrefix}{segmentIndex:D3}{FileExtension}");

    private sealed record DriftLogEntry(
        string Source,
        long SiteProjectId,
        string FieldKey,
        string ExpectedShape,
        string ObservedShape,
        string ExtractionPath,
        string NormalizerVersion,
        string QualityStatus,
        string? FailureCode,
        string? Note,
        string? RawSnippet,
        string ObservedAtUtc);
}
