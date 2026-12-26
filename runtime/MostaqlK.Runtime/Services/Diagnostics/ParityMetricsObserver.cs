using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Parity;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Diagnostics;

/// <summary>
/// Configuration for <see cref="ParityMetricsObserver"/>: bounded channel capacity, daily file
/// rotation, retention window, and the sample-guard floor used to stamp
/// <see cref="CapabilityCoverage.SampleOk"/> on emitted capability rows.
/// </summary>
public sealed record ParityMetricsObserverOptions
{
    public static PositiveInt DefaultChannelCapacity { get; } = PositiveInt.From(PlainInt.From(4096));
    public static PositiveInt DefaultMaxBytesPerFile { get; } = PositiveInt.From(PlainInt.From(5 * 1024 * 1024));
    public static PositiveInt DefaultMaxFilesPerDay { get; } = PositiveInt.From(PlainInt.From(20));
    public static PositiveInt DefaultRetentionDays { get; } = PositiveInt.From(PlainInt.From(7));
    public static NonNegativeInt DefaultSampleGuardMinProjects { get; } = NonNegativeInt.From(PlainInt.From(100));

    public PositiveInt ChannelCapacity { get; init; } = DefaultChannelCapacity;
    public PositiveInt MaxBytesPerFile { get; init; } = DefaultMaxBytesPerFile;
    public PositiveInt MaxFilesPerDay { get; init; } = DefaultMaxFilesPerDay;
    public PositiveInt RetentionDays { get; init; } = DefaultRetentionDays;
    public NonNegativeInt SampleGuardMinProjects { get; init; } = DefaultSampleGuardMinProjects;
}

/// <summary>
/// Per-field quality rollup for one UTC day inside a <see cref="ParityDailyMetricsRecord"/>.
/// </summary>
public sealed record ParityFieldQualityCounts(
    NonNegativeLong Total,
    NonNegativeLong Valid,
    NonNegativeLong InferredDrift,
    NonNegativeLong Unrecoverable,
    NonNegativeLong Absent);

/// <summary>
/// One daily parity-metrics JSONL record emitted by <see cref="ParityMetricsObserver"/> per
/// platform per UTC day: observed capability coverage rows plus per-field quality counts.
/// The <see cref="Capabilities"/> map is directly consumable as the
/// <c>capabilities</c> block of a <see cref="MostaqlK.Core.Parity.ParityPlatformSnapshot"/>;
/// <see cref="FieldQuality"/> carries the drift side of the audit.
/// </summary>
public sealed record ParityDailyMetricsRecord(
    SourceId Platform,
    UtcInstant DayStartUtc,
    UtcInstant EmittedAtUtc,
    NonNegativeInt ProjectCount,
    IReadOnlyDictionary<CapabilityId, CapabilityCoverage> Capabilities,
    IReadOnlyDictionary<FieldKey, ParityFieldQualityCounts> FieldQuality);

/// <summary>
/// Passive observer for the normalization pipeline: hosts call
/// <see cref="TryRecordFieldObservation"/> next to <see cref="FieldDriftLogger.TryRecord"/>
/// and <see cref="TryRecordCapabilityCoverage"/> wherever empirical capability coverage is
/// measured. Observations aggregate in memory per (platform, UTC day) and flush as one JSONL
/// record per platform per day under
/// <c>{metricsRoot}/parity/{yyyy-MM-dd}/parity-metrics-NNN.jsonl</c>.
/// The observer never throws into the pipeline, never blocks callers (bounded channel,
/// drop-oldest), and is doubly opt-in: it is only active when a host constructs it AND the
/// <see cref="MostaqlKFlags.OpsDiagnosticsParityMetrics"/> flag evaluates enabled (sampled once at
/// construction — flag evaluation reads environment/settings and must not run per record).
/// </summary>
public sealed class ParityMetricsObserver : IAsyncDisposable
{
    private const string FilePrefix = "parity-metrics-";
    private const string FileExtension = ".jsonl";

    private static readonly System.Text.UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _parityRootDir;
    private readonly ParityMetricsObserverOptions _options;
    private readonly TimeProvider _clock;
    private readonly Channel<ParityMetricEvent> _channel;
    private readonly Task _writerTask;
    private readonly Lock _enqueueLock = new();

    private readonly Dictionary<SourceId, SourceDayAggregate> _dayAggregates = new();
    private string? _activeDate;
    private string? _activeDayDir;
    private StreamWriter? _activeWriter;
    private int _currentSegmentIndex = 1;
    private long _currentFileBytes;
    private bool _dayOverflowed;

    private long _droppedCount;
    private long _emittedRecordCount;
    private long _overflowSuppressedCount;
    private int _disposed;

    /// <summary>
    /// Initializes a new <see cref="ParityMetricsObserver"/> writing daily JSONL rollups under
    /// <c>{metricsRootDir}/parity/</c>. When <paramref name="featureFlags"/> is supplied, the
    /// observer is active only while <see cref="MostaqlKFlags.OpsDiagnosticsParityMetrics"/> is enabled;
    /// when omitted the observer is active by construction (host opt-in is the gate).
    /// </summary>
    public ParityMetricsObserver(
        FilePathBrand metricsRootDir,
        ParityMetricsObserverOptions? options = null,
        TimeProvider? clock = null,
        IFeatureFlagEvaluator? featureFlags = null)
    {
        _options = options ?? new ParityMetricsObserverOptions();
        _clock = clock ?? TimeProvider.System;
        IsEnabled = PlainBool.From(featureFlags is null || SafeFlagEnabled(featureFlags));
        _parityRootDir = Path.Combine(metricsRootDir.Primitive.Value, "parity");

        TryPurgeOldDirectories(_clock.GetUtcNow().UtcDateTime);

        var channelOptions = new BoundedChannelOptions(_options.ChannelCapacity.Value)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        };

        _channel = Channel.CreateBounded<ParityMetricEvent>(channelOptions, OnItemDropped);
        _writerTask = Task.Run(WriteLoopAsync);
    }

    /// <summary>Whether the observer accepts records (flag-gated at construction).</summary>
    public PlainBool IsEnabled { get; }

    /// <summary>Observations evicted because the bounded channel reached capacity.</summary>
    public NonNegativeLong DroppedCount => NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _droppedCount)));

    /// <summary>Daily platform records successfully written to disk.</summary>
    public NonNegativeLong EmittedRecordCount => NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _emittedRecordCount)));

    /// <summary>Records suppressed after reaching <see cref="ParityMetricsObserverOptions.MaxFilesPerDay"/>.</summary>
    public NonNegativeLong OverflowSuppressedCount => NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _overflowSuppressedCount)));

    /// <summary>
    /// Enqueues a normalized-field observation for daily quality rollup. Accepts every
    /// <see cref="FieldQualityStatus"/> (including <see cref="FieldQualityStatus.Absent"/> —
    /// absence is itself parity evidence); returns <see langword="false"/> when disabled,
    /// disposed, or the channel is full.
    /// </summary>
    public PlainBool TryRecordFieldObservation(FieldLineage lineage)
    {
        ArgumentNullException.ThrowIfNull(lineage);

        if (!IsEnabled.Value)
        {
            return PlainBool.False;
        }

        return TryEnqueue(new ParityMetricEvent.FieldObserved(
            lineage.Source,
            lineage.FieldKey,
            lineage.QualityStatus));
    }

    /// <summary>
    /// Enqueues an empirical capability-coverage observation
    /// (<paramref name="coverage"/> = witness_count / project_count). The emitted row's
    /// <see cref="CapabilityCoverage.SampleOk"/> is stamped from
    /// <paramref name="projectCount"/> against
    /// <see cref="ParityMetricsObserverOptions.SampleGuardMinProjects"/>.
    /// </summary>
    public PlainBool TryRecordCapabilityCoverage(
        SourceId source,
        CapabilityId capability,
        UnitIntervalDouble coverage,
        NonNegativeInt witnessCount,
        NonNegativeInt projectCount,
        CapabilityFidelity fidelity)
    {
        if (!IsEnabled.Value)
        {
            return PlainBool.False;
        }

        if (source == default || capability == default)
        {
            return PlainBool.False;
        }

        return TryEnqueue(new ParityMetricEvent.CapabilityObserved(
            source,
            capability,
            coverage,
            witnessCount,
            projectCount,
            fidelity));
    }

    /// <summary>
    /// Waits until all observations queued prior to this call have been aggregated. Daily
    /// records are emitted on UTC-day rollover or dispose — this drains the channel, it does
    /// not force an early day flush.
    /// </summary>
    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Volatile.Read(ref _disposed) != 0)
        {
            return _writerTask.WaitAsync(cancellationToken);
        }

        // The flush marker travels through the same bounded channel so ordering is preserved:
        // everything enqueued before it is aggregated before the marker completes.
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_channel.Writer.TryWrite(new ParityMetricEvent.FlushRequested(tcs)))
        {
            return Task.CompletedTask;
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

#pragma warning disable VSTHRD003 // _writerTask is intentionally drained during DisposeAsync.
        await _writerTask.ConfigureAwait(false);
#pragma warning restore VSTHRD003
    }

    private PlainBool TryEnqueue(ParityMetricEvent metricEvent)
    {
        lock (_enqueueLock)
        {
            if (_disposed != 0)
            {
                return PlainBool.False;
            }

            if (!_channel.Writer.TryWrite(metricEvent))
            {
                return PlainBool.False;
            }

            return PlainBool.True;
        }
    }

    private void OnItemDropped(ParityMetricEvent _)
    {
        Interlocked.Increment(ref _droppedCount);
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                try
                {
                    while (_channel.Reader.TryRead(out ParityMetricEvent? metricEvent) && metricEvent is not null)
                    {
                        try
                        {
                            HandleEvent(metricEvent);
                        }
                        catch
                        {
                            // Metric observation is best-effort and must never fault the loop.
                        }
                    }
                }
                finally
                {
                    // Channel drained; nothing else to settle — flush markers complete inline.
                }
            }
        }
        finally
        {
            try
            {
                EmitDayBestEffort();
            }
            catch
            {
                // Best-effort final flush.
            }
        }
    }

    private void HandleEvent(ParityMetricEvent metricEvent)
    {
        string day = DayKey(_clock.GetUtcNow().UtcDateTime);
        if (!string.Equals(_activeDate, day, StringComparison.Ordinal))
        {
            EmitDayBestEffort();
            _activeDate = day;
        }

        switch (metricEvent)
        {
            case ParityMetricEvent.FieldObserved field:
                {
                    SourceDayAggregate aggregate = AggregateFor(field.Source);
                    if (!aggregate.FieldQuality.TryGetValue(field.FieldKey, out long[]? counters))
                    {
                        counters = [0, 0, 0, 0, 0];
                        aggregate.FieldQuality[field.FieldKey] = counters;
                    }

                    counters[0]++;
                    counters[QualityIndex(field.Quality)]++;
                    break;
                }

            case ParityMetricEvent.CapabilityObserved capability:
                {
                    SourceDayAggregate aggregate = AggregateFor(capability.Source);
                    aggregate.ProjectCount = Math.Max(aggregate.ProjectCount, capability.ProjectCount.Value);
                    PlainBool sampleOk = PlainBool.From(
                        capability.ProjectCount.Value >= _options.SampleGuardMinProjects.Value);
                    aggregate.Capabilities[capability.Capability] = new CapabilityCoverage(
                        capability.Coverage,
                        capability.WitnessCount,
                        capability.Fidelity,
                        sampleOk);
                    break;
                }

            case ParityMetricEvent.FlushRequested flush:
                flush.Tcs.TrySetResult();
                break;
        }
    }

    private SourceDayAggregate AggregateFor(SourceId source)
    {
        if (!_dayAggregates.TryGetValue(source, out SourceDayAggregate? aggregate))
        {
            aggregate = new SourceDayAggregate();
            _dayAggregates[source] = aggregate;
        }

        return aggregate;
    }

    private static int QualityIndex(FieldQualityStatus status) => status switch
    {
        FieldQualityStatus.Valid => 1,
        FieldQualityStatus.InferredDrift => 2,
        FieldQualityStatus.Unrecoverable => 3,
        _ => 4,
    };

    private void EmitDayBestEffort()
    {
        if (_activeDate is null || _dayAggregates.Count == 0)
        {
            return;
        }

        try
        {
            EmitDay(_activeDate);
        }
        catch
        {
            // Daily emission is best-effort; counters still roll over.
        }
        finally
        {
            _dayAggregates.Clear();
        }
    }

    private void EmitDay(string dateFolder)
    {
        DateTime dayStart = DateTime.SpecifyKind(
            DateTime.ParseExact(dateFolder, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeKind.Utc);
        UtcInstant dayStartUtc = UtcInstant.From(new DateTimeOffset(dayStart, TimeSpan.Zero));
        UtcInstant emittedAt = UtcInstant.From(_clock.GetUtcNow());

        var lines = new List<string>(_dayAggregates.Count);
        foreach (KeyValuePair<SourceId, SourceDayAggregate> pair in _dayAggregates)
        {
            var fieldQuality = new Dictionary<FieldKey, ParityFieldQualityCounts>(pair.Value.FieldQuality.Count);
            foreach (KeyValuePair<FieldKey, long[]> field in pair.Value.FieldQuality)
            {
                fieldQuality[field.Key] = new ParityFieldQualityCounts(
                    NonNegativeLong.From(PlainLong.From(field.Value[0])),
                    NonNegativeLong.From(PlainLong.From(field.Value[1])),
                    NonNegativeLong.From(PlainLong.From(field.Value[2])),
                    NonNegativeLong.From(PlainLong.From(field.Value[3])),
                    NonNegativeLong.From(PlainLong.From(field.Value[4])));
            }

            var record = new ParityDailyMetricsRecord(
                pair.Key,
                dayStartUtc,
                emittedAt,
                NonNegativeInt.From(PlainInt.From((int)Math.Min(pair.Value.ProjectCount, int.MaxValue))),
                new Dictionary<CapabilityId, CapabilityCoverage>(pair.Value.Capabilities),
                fieldQuality);

            lines.Add(JsonSerializer.Serialize(record, JsonOptions));
        }

        if (lines.Count == 0)
        {
            return;
        }

        string dayDir = Path.Combine(_parityRootDir, dateFolder);
        Directory.CreateDirectory(dayDir);
        if (!string.Equals(_activeDayDir, dayDir, StringComparison.Ordinal))
        {
            CloseActiveWriterSafe();
            _activeDayDir = dayDir;
            InitializeDaySegmentState(dayDir);
        }

        if (_dayOverflowed)
        {
            Interlocked.Add(ref _overflowSuppressedCount, lines.Count);
            return;
        }

        foreach (string line in lines)
        {
            string jsonLine = line + "\n";
            int incomingBytes = Utf8NoBom.GetByteCount(jsonLine);

            while (_currentFileBytes > 0 && _currentFileBytes + incomingBytes > _options.MaxBytesPerFile.Value)
            {
                _currentSegmentIndex++;
                if (_currentSegmentIndex > _options.MaxFilesPerDay.Value)
                {
                    _dayOverflowed = true;
                    Interlocked.Increment(ref _overflowSuppressedCount);
                    return;
                }

                string nextPath = GetSegmentPath(dayDir, _currentSegmentIndex);
                _currentFileBytes = File.Exists(nextPath) ? new FileInfo(nextPath).Length : 0;
            }

            EnsureWriterOpen(dayDir, _currentSegmentIndex);
            if (_activeWriter is null)
            {
                continue;
            }

            _activeWriter.Write(jsonLine);
            _currentFileBytes += incomingBytes;
            Interlocked.Increment(ref _emittedRecordCount);
        }

        CloseActiveWriterSafe();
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
            if (int.TryParse(suffix, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)
                && index >= 1
                && index > highestExisting)
            {
                highestExisting = index;
            }
        }

        if (highestExisting > _options.MaxFilesPerDay.Value)
        {
            _currentSegmentIndex = _options.MaxFilesPerDay.Value + 1;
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




    private void TryPurgeOldDirectories(DateTime utcNow)
    {
        try
        {
            Directory.CreateDirectory(_parityRootDir);
            LogDirectoryPurger.Purge(
                FilePathBrand.From(PlainString.From(_parityRootDir)),
                _options.RetentionDays,
                UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)))));
        }
        catch
        {
            // Retention purge is best-effort
        }
    }

    private static string DayKey(DateTime utcNow) =>
        utcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string GetSegmentPath(string dayDir, int segmentIndex) =>
        Path.Combine(dayDir, $"{FilePrefix}{segmentIndex:D3}{FileExtension}");

    private static bool SafeFlagEnabled(IFeatureFlagEvaluator featureFlags)
    {
        try
        {
            return featureFlags.IsEnabled(MostaqlKFlags.OpsDiagnosticsParityMetrics).Value;
        }
        catch
        {
            // Flag evaluation must never break observer construction; fail closed.
            return false;
        }
    }

    private abstract record ParityMetricEvent
    {
        public sealed record FieldObserved(SourceId Source, FieldKey FieldKey, FieldQualityStatus Quality)
            : ParityMetricEvent;

        public sealed record CapabilityObserved(
            SourceId Source,
            CapabilityId Capability,
            UnitIntervalDouble Coverage,
            NonNegativeInt WitnessCount,
            NonNegativeInt ProjectCount,
            CapabilityFidelity Fidelity)
            : ParityMetricEvent;

        public sealed record FlushRequested(TaskCompletionSource Tcs) : ParityMetricEvent;
    }

    private sealed class SourceDayAggregate
    {
        public long ProjectCount { get; set; }

        public Dictionary<CapabilityId, CapabilityCoverage> Capabilities { get; } = new();

        public Dictionary<FieldKey, long[]> FieldQuality { get; } = new();
    }
}
