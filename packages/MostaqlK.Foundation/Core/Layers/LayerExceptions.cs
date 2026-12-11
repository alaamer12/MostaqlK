using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>Base for all layer-resolution failures. Resolution never falls back silently.</summary>
public abstract class LayerException(NonEmptyString message) : Exception(message.Value);

/// <summary>
/// Two matching layers claim the same seam with equal specificity and no tie-breaker layer names
/// both. The build/startup must fail loudly until someone registers the resolution as a decision.
/// </summary>
public sealed class AmbiguousLayerException(NonEmptyString seamId, IReadOnlyList<LayerKey> matchingKeys)
    : LayerException(NonEmptyString.From(PlainString.From(
        $"Layer collision on seam '{seamId}': {string.Join(" vs ", matchingKeys)} match with equal specificity and no tie-breaker layer exists.")));

/// <summary>Two registrations occupy the same cell (same key) for the same seam.</summary>
public sealed class DuplicateLayerException(NonEmptyString seamId, LayerKey key)
    : LayerException(NonEmptyString.From(PlainString.From($"Duplicate layer registration on seam '{seamId}' in cell {key}.")));

/// <summary>A seam has no base layer, so a build with no matching override would resolve to nothing.</summary>
public sealed class MissingBaseException(NonEmptyString seamId)
    : LayerException(NonEmptyString.From(PlainString.From($"Seam '{seamId}' has no base layer (empty key).")));
