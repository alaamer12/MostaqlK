using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// The set of sources this build watches. Rail tiles, pipeline instances, settings
/// sections, and status aggregation all enumerate this — which is why a disabled or
/// removed source can never leave a ghost tile or a dead feed behind.
/// </summary>
public sealed class SourceRegistry
{
    private readonly Dictionary<SourceId, ISourceDescriptor> _byId;

    public SourceRegistry(IEnumerable<ISourceDescriptor> descriptors)
    {
        _byId = new Dictionary<SourceId, ISourceDescriptor>();
        foreach (var descriptor in descriptors)
        {
            long band = descriptor.InternalIdBand.Value;
            long capacity = descriptor.InternalIdCapacity.Value;

            // Internal row ids are band + site id, so two sources with overlapping windows would
            // write each other's rows. A registry that overlaps cannot be trusted with a database.
            foreach (var other in _byId.Values)
            {
                long otherBand = other.InternalIdBand.Value;
                long otherCapacity = other.InternalIdCapacity.Value;
                bool overlaps = band < otherBand + otherCapacity
                    && otherBand < band + capacity;
                if (overlaps)
                {
                    throw new InvalidOperationException(
                        $"Sources '{other.Id}' and '{descriptor.Id}' claim overlapping internal id windows " +
                        $"(bands {otherBand}+{otherCapacity} and {band}+{capacity}); " +
                        "their rows would overwrite each other.");
                }
            }

            _byId[descriptor.Id] = descriptor;
        }

        All = new List<ISourceDescriptor>(_byId.Values).AsReadOnly();
    }

    /// <summary>Every registered source, in registration order.</summary>
    public IReadOnlyList<ISourceDescriptor> All { get; }

    public ISourceDescriptor Get(SourceId id) => _byId.TryGetValue(id, out var descriptor)
        ? descriptor
        : throw new KeyNotFoundException($"Source '{id}' is not registered.");

    public PlainBool TryGet(SourceId id, out ISourceDescriptor descriptor)
    {
        var found = _byId.TryGetValue(id, out var value);
        descriptor = value!;
        return PlainBool.From(found);
    }

    public PlainBool Contains(SourceId id) => PlainBool.From(_byId.ContainsKey(id));

    /// <summary>
    /// Site-local id → globally-unique internal row id (see <see cref="ISourceDescriptor.InternalIdBand"/>).
    /// Refuses an id outside the source's own window instead of letting it wrap into another source's rows.
    /// </summary>
    public InternalProjectId ToInternalProjectId(SourceProjectId key)
    {
        var descriptor = Get(key.Source);
        long rawSiteId = key.ProjectId.Primitive.Value;
        long band = descriptor.InternalIdBand.Value;
        long capacity = descriptor.InternalIdCapacity.Value;
        if (rawSiteId >= capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(key), rawSiteId,
                $"'{key.Source}' site id {rawSiteId} does not fit its internal id window " +
                $"[{band}, {band} + {capacity}).");
        }

        return InternalProjectId.From(PlainLong.From(band + rawSiteId));
    }

    /// <summary>
    /// Attempts to map a <see cref="SourceProjectId"/> to its <see cref="InternalProjectId"/>.
    /// Returns <see langword="false"/> if the source is unregistered or the site ID exceeds its capacity.
    /// </summary>
    public PlainBool TryToInternalProjectId(SourceProjectId key, out InternalProjectId internalId)
    {
        if (!TryGet(key.Source, out var descriptor).Value)
        {
            internalId = default;
            return PlainBool.False;
        }

        long rawSiteId = key.ProjectId.Primitive.Value;
        long band = descriptor.InternalIdBand.Value;
        long capacity = descriptor.InternalIdCapacity.Value;
        if (rawSiteId >= capacity || band > long.MaxValue - rawSiteId)
        {
            internalId = default;
            return PlainBool.False;
        }

        return PlainBool.From(InternalProjectId.TryFrom(PlainLong.From(band + rawSiteId), out internalId));
    }

    /// <summary>
    /// Attempts to resolve an <see cref="InternalProjectId"/> back to its owning
    /// <see cref="SourceId"/> and <see cref="SiteProjectId"/>.
    /// </summary>
    public PlainBool TryFromInternalProjectId(InternalProjectId internalId, out (SourceId Source, SiteProjectId ProjectId) result)
    {
        long rawInternal = internalId.Primitive.Value;
        foreach (var descriptor in All)
        {
            long band = descriptor.InternalIdBand.Value;
            long capacity = descriptor.InternalIdCapacity.Value;
            long offset = rawInternal - band;
            if (offset > 0 && offset < capacity && SiteProjectId.TryFrom(PlainLong.From(offset), out var siteId))
            {
                result = (descriptor.Id, siteId);
                return PlainBool.True;
            }
        }

        result = default;
        return PlainBool.False;
    }

    /// <summary>Internal row id → the composite key.</summary>
    public SourceProjectId FromInternalProjectId(SourceId source, InternalProjectId internalId) =>
        new(source, ToSiteProjectId(source, internalId));

    /// <summary>Internal row id → the site-local numeric id (what parsers emit and URLs carry).</summary>
    public SiteProjectId ToSiteProjectId(SourceId source, InternalProjectId internalId) =>
        SiteProjectId.From(PlainLong.From(internalId.Primitive.Value - Band(source)));

    private long Band(SourceId source) => Get(source).InternalIdBand.Value;
}
