using System.Collections.Concurrent;
using System.Collections.Immutable;
using MostaqlK.Core.Capabilities;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Single-origin map from alert-card fields to the /fc capability that governs them.
/// Adding a card field means adding a row here — never an inline capability id.
/// </summary>
public static class TelegramFieldCapabilities
{
    public static CapabilityId For(TelegramProjectField field) => field switch
    {
        TelegramProjectField.Budget => CapabilityCatalog.Economics,
        TelegramProjectField.ProposalCount => CapabilityCatalog.MarketPulse,
        TelegramProjectField.Duration => CapabilityCatalog.Timing,
        TelegramProjectField.Skills => CapabilityCatalog.Skills,
        TelegramProjectField.OwnerRating => CapabilityCatalog.Clients,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unmapped card field."),
    };
}

/// <summary>
/// /fc resolver driven by the admin <c>GET /api/v1/sources</c> capability manifest
/// (ancestor-walked server-side). The bot holds no source assemblies: support levels
/// arrive over the wire as Full|Partial|Unavailable and are cached for
/// <see cref="SnapshotTtl"/>. Unknown source or missing capability fails closed to
/// <see cref="FieldSupport.Unavailable"/> — a line is omitted, never guessed.
/// </summary>
public sealed class CapabilityFieldSupportResolver(
    IPlatformApiClient platformApi,
    TimeProvider? timeProvider = null) : IFieldSupportResolver
{
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private ImmutableDictionary<SourceId, SourceDescriptorDto> _sources = ImmutableDictionary<SourceId, SourceDescriptorDto>.Empty;
    private DateTimeOffset _refreshedAtUtc = DateTimeOffset.MinValue;

    private readonly ConcurrentDictionary<(SourceId Source, TelegramProjectField Field), FieldSupport> _cache = new();

    /// <inheritdoc/>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_time.GetUtcNow() - _refreshedAtUtc < SnapshotTtl)
        {
            return;
        }

        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            if (_time.GetUtcNow() - _refreshedAtUtc < SnapshotTtl)
            {
                return;
            }

            var result = await platformApi.FetchSourcesAsync(cancellationToken);
            if (result.Success && result.Value is { } list)
            {
                _sources = list.Sources.ToImmutableDictionary(s => s.SourceId);
                _cache.Clear();
            }

            // Stamp even on failure: a down API must not turn every card render into a fetch.
            _refreshedAtUtc = _time.GetUtcNow();
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId)
    {
        var result = new Dictionary<TelegramProjectField, FieldSupport>();
        foreach (TelegramProjectField field in Enum.GetValues<TelegramProjectField>())
        {
            result[field] = Resolve(sourceId, field);
        }

        return result;
    }

    private FieldSupport Resolve(SourceId sourceId, TelegramProjectField field)
    {
        if (_cache.TryGetValue((sourceId, field), out var cached))
        {
            return cached;
        }

        var level = FieldSupport.Unavailable;
        if (_sources.TryGetValue(sourceId, out var descriptor)
            && descriptor.Capabilities is { } capabilities
            && capabilities.TryGetValue(TelegramFieldCapabilities.For(field).ToString(), out var wire))
        {
            level = wire switch
            {
                "Full" => FieldSupport.Full,
                "Partial" => FieldSupport.Partial,
                _ => FieldSupport.Unavailable,
            };
        }

        _cache[(sourceId, field)] = level;
        return level;
    }
}
