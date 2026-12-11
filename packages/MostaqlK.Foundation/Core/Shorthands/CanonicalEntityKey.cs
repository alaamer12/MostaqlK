using System.Globalization;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Shorthands;

/// <summary>
/// Single-origin composite identity keys for cross-source entities.
/// </summary>
public static class CanonicalEntityKey
{
    /// <summary>
    /// Builds the canonical composite key for a project (<c>"{canonicalSourceId}:{siteProjectId}"</c>).
    /// </summary>
    public static EntityCompositeKey ProjectKey(SourceId sourceId, SiteProjectId siteProjectId) =>
        EntityCompositeKey.From(PlainString.From(
            $"{sourceId}:{siteProjectId.Primitive.Value.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>
    /// Builds the canonical composite key for a project (<c>"{canonicalSourceId}:{siteProjectId}"</c>).
    /// </summary>
    public static EntityCompositeKey ProjectKey(NonEmptyString sourceId, SiteProjectId siteProjectId) =>
        EntityCompositeKey.From(PlainString.From(
            $"{TextNormalization.CanonicalKey(sourceId.AsPlain())}:{siteProjectId.Primitive.Value.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>
    /// Builds the canonical composite key for an owner (<c>"{canonicalSourceId}:owner:{ownerId}"</c>).
    /// </summary>
    public static EntityCompositeKey OwnerKey(SourceId sourceId, OwnerId ownerId) =>
        EntityCompositeKey.From(PlainString.From(
            $"{sourceId}:owner:{ownerId.Primitive.Value.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>
    /// Builds the canonical composite key for an owner (<c>"{canonicalSourceId}:owner:{ownerId}"</c>).
    /// </summary>
    public static EntityCompositeKey OwnerKey(NonEmptyString sourceId, OwnerId ownerId) =>
        EntityCompositeKey.From(PlainString.From(
            $"{TextNormalization.CanonicalKey(sourceId.AsPlain())}:owner:{ownerId.Primitive.Value.ToString(CultureInfo.InvariantCulture)}"));
}
