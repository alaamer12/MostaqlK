using MostaqlK.Types.Brands;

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
            // Internal row ids are band + site id, so two sources with overlapping windows would
            // write each other's rows. A registry that overlaps cannot be trusted with a database.
            if (descriptor.InternalIdBand < 0 || descriptor.InternalIdCapacity <= 0)
            {
                throw new InvalidOperationException(
                    $"Source '{descriptor.Id}' declares an invalid internal id window " +
                    $"(band {descriptor.InternalIdBand}, capacity {descriptor.InternalIdCapacity}).");
            }

            foreach (var other in _byId.Values)
            {
                var overlaps = descriptor.InternalIdBand < other.InternalIdBand + other.InternalIdCapacity
                    && other.InternalIdBand < descriptor.InternalIdBand + descriptor.InternalIdCapacity;
                if (overlaps)
                {
                    throw new InvalidOperationException(
                        $"Sources '{other.Id}' and '{descriptor.Id}' claim overlapping internal id windows " +
                        $"(bands {other.InternalIdBand}+{other.InternalIdCapacity} and {descriptor.InternalIdBand}+{descriptor.InternalIdCapacity}); " +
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

    public bool TryGet(SourceId id, out ISourceDescriptor descriptor)
    {
        var found = _byId.TryGetValue(id, out var value);
        descriptor = value!;
        return found;
    }

    public bool Contains(SourceId id) => _byId.ContainsKey(id);

    /// <summary>
    /// Site-local id → globally-unique internal row id (see <see cref="ISourceDescriptor.InternalIdBand"/>).
    /// Refuses an id outside the source's own window instead of letting it wrap into another source's rows.
    /// </summary>
    public long ToInternalId(SourceProjectId key)
    {
        var descriptor = Get(key.Source);
        if (key.ProjectId < 0 || key.ProjectId >= descriptor.InternalIdCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(key), key.ProjectId,
                $"'{key.Source}' site id {key.ProjectId} does not fit its internal id window " +
                $"[{descriptor.InternalIdBand}, {descriptor.InternalIdBand} + {descriptor.InternalIdCapacity}).");
        }

        return descriptor.InternalIdBand + key.ProjectId;
    }

    /// <summary>Internal row id → the composite key.</summary>
    public SourceProjectId FromInternalId(SourceId source, long internalId) => new(source, internalId - Band(source));

    /// <summary>Internal row id → the site-local numeric id (what parsers emit and URLs carry).</summary>
    public long ToSiteProjectId(SourceId source, long internalId) => internalId - Band(source);

    private long Band(SourceId source) => Get(source).InternalIdBand;
}
