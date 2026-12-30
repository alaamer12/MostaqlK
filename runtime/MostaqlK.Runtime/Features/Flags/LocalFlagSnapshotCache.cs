using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Features.Flags;

/// <summary>
/// Offline-resilience wrapper around any <see cref="IFeatureFlagSource"/>:
/// persists the last good <see cref="FlagSnapshot"/> atomically (temp file +
/// replace) and serves it when the inner source fails. Semantics per plan §3.3:
/// fresh snapshot → serve + persist; inner failure within TTL → serve cached;
/// stale past TTL → serve stale within the configured grace window; corrupt file
/// → preserve for forensics (never destructively overwrite) and report no
/// usable cache so callers fall back to compiled safe defaults.
/// </summary>
public sealed class LocalFlagSnapshotCache : IFeatureFlagSource
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IFeatureFlagSource _inner;
    private readonly FilePathBrand _filePath;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _staleGrace;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Initializes the cache. <paramref name="filePath"/> must already be
    /// channel-isolated by the host (e.g. <c>Settings/flags[.canary].snapshot.json</c>).
    /// <paramref name="staleGrace"/> is how long past TTL a stale snapshot may
    /// still be served before the cache reports failure.
    /// </summary>
    public LocalFlagSnapshotCache(
        IFeatureFlagSource inner,
        FilePathBrand filePath,
        TimeProvider? clock = null,
        TimeSpan? staleGrace = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _filePath = filePath;
        _clock = clock ?? TimeProvider.System;
        _staleGrace = staleGrace ?? TimeSpan.FromHours(24);
        if (_staleGrace < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(staleGrace), _staleGrace, "Stale grace window must be non-negative.");
        }
    }

    /// <summary>The persisted snapshot path (diagnostics).</summary>
    public FilePathBrand FilePath => _filePath;

    /// <inheritdoc />
    public async ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        var fresh = await _inner.GetSnapshotAsync(context, cancellationToken).ConfigureAwait(false);
        if (fresh.IsOk.Value)
        {
            await PersistAsync(fresh.Value, cancellationToken).ConfigureAwait(false);
            return fresh;
        }

        // Inner failed — try the persisted snapshot.
        var cached = await TryReadAsync(cancellationToken).ConfigureAwait(false);
        if (cached is { } snapshot)
        {
            var age = _clock.GetUtcNow() - snapshot.FetchedAtUtc.Primitive.Value;
            var ttl = snapshot.TtlSeconds is { } ttlSeconds
                ? TimeSpan.FromSeconds(ttlSeconds.Value)
                : TimeSpan.MaxValue;
            var withinWindow = ttl == TimeSpan.MaxValue
                || _staleGrace == TimeSpan.MaxValue
                || (TimeSpan.MaxValue - ttl >= _staleGrace ? age <= ttl + _staleGrace : true);
            if (withinWindow)
            {
                InteractionLogger.Mark(
                    PlainString.From("LocalFlagSnapshotCache.StaleFallback"),
                    PlainString.From("Warning"),
                    new { ageSeconds = age.TotalSeconds, ttlSeconds = snapshot.TtlSeconds?.Value, error = fresh.Error.Code.Value });
                return Result<FlagSnapshot>.Ok(snapshot);
            }
        }

        return fresh; // propagate the inner error (FF-004/FF-005 already coded)
    }

    private async Task PersistAsync(FlagSnapshot snapshot, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = _filePath.Primitive.Value;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tmp = path + ".tmp";
            var dto = SnapshotDto.From(snapshot);
            var json = JsonSerializer.Serialize(dto, JsonOptions);
            await File.WriteAllTextAsync(tmp, json, cancellationToken).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Cache persistence is best-effort; a read-only profile must not
            // break flag evaluation.
            EngineCrashReporter.Report(PlainString.From("LocalFlagSnapshotCache.Persist"), ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<FlagSnapshot?> TryReadAsync(CancellationToken cancellationToken)
    {
        var path = _filePath.Primitive.Value;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var dto = JsonSerializer.Deserialize<SnapshotDto>(json, JsonOptions);
            return dto?.ToSnapshot();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Corrupt snapshot: preserve the file for forensics (FF-005) and
            // report no usable cache — callers fall back to safe defaults.
            InteractionLogger.Mark(
                PlainString.From("LocalFlagSnapshotCache.CorruptSnapshot"),
                PlainString.From("Warning"),
                new { path, error = ex.GetType().Name });
            return null;
        }
    }

    // Wire DTO: brands serialize as plain strings; the flags map becomes an
    // entry array so FeatureFlagKey needs no JSON dictionary-key converter.
    private sealed record FlagEntryDto(string Key, bool Value);

    private sealed record SnapshotDto(
        [property: JsonPropertyName("flags")] List<FlagEntryDto> Flags,
        [property: JsonPropertyName("etag")] string? ETag,
        [property: JsonPropertyName("fetchedAtUtc")] string FetchedAtUtc,
        [property: JsonPropertyName("ttlSeconds")] int? TtlSeconds)
    {
        public static SnapshotDto From(FlagSnapshot snapshot) => new(
            snapshot.Flags.Select(pair => new FlagEntryDto(pair.Key.ToString(), pair.Value.Value)).ToList(),
            snapshot.ETag?.Value,
            snapshot.FetchedAtUtc.Primitive.ToIsoString(),
            snapshot.TtlSeconds?.Value);

        public FlagSnapshot? ToSnapshot()
        {
            if (!UtcInstant.TryParse(PlainString.From(FetchedAtUtc), out var fetched))
            {
                return null;
            }

            var flags = new Dictionary<FeatureFlagKey, PlainBool>();
            foreach (var entry in Flags)
            {
                if (FeatureFlagKey.TryFrom(PlainString.From(entry.Key), out var key))
                {
                    flags[key] = PlainBool.From(entry.Value);
                }
            }

            if (TtlSeconds is { } ttl && ttl <= 0)
            {
                return null;
            }

            return new FlagSnapshot(
                flags,
                ETag is { } etag ? PlainString.From(etag) : null,
                UtcTimestamp.From(fetched),
                TtlSeconds is { } ttlPos ? PositiveInt.From(PlainInt.From(ttlPos)) : null);
        }
    }
}
