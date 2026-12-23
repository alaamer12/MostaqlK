using System.Collections.Concurrent;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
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
/// /fc resolver: evaluates each card field against the owning source's
/// <see cref="ISourceDescriptor.CapabilityManifest"/> via the declaration's
/// <see cref="CapabilityAvailability"/> — Public → Full, Exclusive/AuthenticatedOnly →
/// Partial (anonymous bot sees a caveat, never silent absence), Unsupported/missing →
/// Unavailable (line omitted entirely).
/// </summary>
public sealed class CapabilityFieldSupportResolver : IFieldSupportResolver
{
    private static readonly IReadOnlyList<ISourceDescriptor> RegisteredSources =
    [
        MostaqlSource.Instance,
        NafezlySource.Instance,
    ];

    private readonly Dictionary<SourceId, ISourceDescriptor> _byId =
        RegisteredSources.ToDictionary(s => s.Id);

    private readonly ConcurrentDictionary<(SourceId Source, TelegramProjectField Field), FieldSupport> _cache = new();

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
        if (_byId.TryGetValue(sourceId, out var descriptor))
        {
            var declaration = descriptor.CapabilityManifest.Find(TelegramFieldCapabilities.For(field));
            level = declaration?.Availability switch
            {
                CapabilityAvailability.Public => FieldSupport.Full,
                CapabilityAvailability.Exclusive or CapabilityAvailability.AuthenticatedOnly => FieldSupport.Partial,
                _ => FieldSupport.Unavailable,
            };
        }

        _cache[(sourceId, field)] = level;
        return level;
    }
}
