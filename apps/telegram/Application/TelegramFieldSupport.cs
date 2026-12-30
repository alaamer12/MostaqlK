using System.Collections.Concurrent;
using System.Collections.Immutable;
using MostaqlK.Core.Capabilities;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Single-origin map from alert-card fields to the /fc capability that governs them.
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
/// /fc resolver driven by the admin <c>GET /api/v1/sources</c> capability manifest.
/// Caches successful snapshots for <see cref="SnapshotTtl"/>; never pins empty
/// sources for 5 minutes after a startup fetch failure (retries after <see cref="FailureBackoff"/>).
/// </summary>
public sealed class CapabilityFieldSupportResolver(
    IPlatformApiClient platformApi,
    TimeProvider? timeProvider = null) : IFieldSupportResolver
{
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private ImmutableDictionary<SourceId, SourceDescriptorDto> _sources = ImmutableDictionary<SourceId, SourceDescriptorDto>.Empty;
    private DateTimeOffset _nextRefreshAtUtc = DateTimeOffset.MinValue;

    private readonly ConcurrentDictionary<(SourceId Source, TelegramProjectField Field), FieldSupport> _cache = new();

    /// <inheritdoc/>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_time.GetUtcNow() < _nextRefreshAtUtc)
        {
            return;
        }

        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            if (_time.GetUtcNow() < _nextRefreshAtUtc)
            {
                return;
            }

            var result = await platformApi.FetchSourcesAsync(cancellationToken);
            if (result.Success && result.Value is { } list)
            {
                _sources = list.Sources.ToImmutableDictionary(s => s.SourceId);
                _cache.Clear();
                _nextRefreshAtUtc = _time.GetUtcNow() + SnapshotTtl;
            }
            else if (!_sources.IsEmpty)
            {
                // Keep existing good snapshot during transient outages.
                _nextRefreshAtUtc = _time.GetUtcNow() + FailureBackoff;
            }
            else
            {
                // Do not cache empty sources for 5 minutes after startup failure.
                _nextRefreshAtUtc = _time.GetUtcNow() + FailureBackoff;
            }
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

    /// <inheritdoc/>
    public PlainString? SourceDisplayName(SourceId sourceId, LanguageTag languageTag)
    {
        if (!_sources.TryGetValue(sourceId, out var descriptor))
        {
            return null;
        }

        var isArabic = languageTag == LanguageTag.Arabic || languageTag.Parent == LanguageTag.Arabic;
        return isArabic
            ? descriptor.DisplayName.AsPlain()
            : descriptor.DisplayNameEn is { } en && !string.IsNullOrWhiteSpace(en.Value)
                ? en
                : descriptor.DisplayName.AsPlain();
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
            && capabilities.TryGetValue(TelegramFieldCapabilities.For(field), out var availability))
        {
            level = availability switch
            {
                CapabilityAvailability.Public => FieldSupport.Full,
                CapabilityAvailability.AuthenticatedOnly or CapabilityAvailability.Partial => FieldSupport.Partial,
                _ => FieldSupport.Unavailable,
            };
        }

        _cache[(sourceId, field)] = level;
        return level;
    }
}
