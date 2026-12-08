using System.Globalization;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;

namespace MostaqlK.Core.Shorthands;

/// <summary>
/// Single-origin composite identity keys for cross-source entities.
/// </summary>
public static class CanonicalEntityKey
{
    /// <summary>
    /// Builds the canonical composite key for a project (<c>"{canonicalSourceId}:{siteProjectId}"</c>).
    /// </summary>
    public static string ProjectKey(SourceId sourceId, long siteProjectId) =>
        $"{sourceId.Value}:{siteProjectId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Builds the canonical composite key for a project (<c>"{canonicalSourceId}:{siteProjectId}"</c>).
    /// </summary>
    public static string ProjectKey(string sourceId, long siteProjectId) =>
        $"{TextNormalization.CanonicalKey(sourceId)}:{siteProjectId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Builds the canonical composite key for an owner (<c>"{canonicalSourceId}:owner:{ownerId}"</c>).
    /// </summary>
    public static string OwnerKey(SourceId sourceId, long ownerId) =>
        $"{sourceId.Value}:owner:{ownerId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Builds the canonical composite key for an owner (<c>"{canonicalSourceId}:owner:{ownerId}"</c>).
    /// </summary>
    public static string OwnerKey(string sourceId, long ownerId) =>
        $"{TextNormalization.CanonicalKey(sourceId)}:owner:{ownerId.ToString(CultureInfo.InvariantCulture)}";
}
