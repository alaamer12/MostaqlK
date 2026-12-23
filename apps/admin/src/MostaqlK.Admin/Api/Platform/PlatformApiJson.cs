using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Shared JSON options for Platform API v1 payloads: camelCase wire names, nulls omitted only
/// where the contract marks them nullable-but-absent, and strict unmapped-member rejection on
/// inbound bodies (mass-assignment guard, H3). Outbound DTOs are projection dictionaries —
/// field masks are applied structurally before serialization.
/// </summary>
public static class PlatformApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Projects <paramref name="node"/> through <paramref name="mask"/>: a node survives when a
    /// selected path equals it, descends from it, or is its ancestor (ancestor selection includes
    /// the whole subtree). Arrays pass through whenever their parent survives.
    /// </summary>
    public static JsonNode? ApplyMask(JsonNode? node, string path, FieldMask mask)
    {
        if (node is null)
        {
            return null;
        }

        var selected = mask.Paths;
        var ancestorSelected = selected.Any(p => path.Length > 0 && path.StartsWith(p + ".", StringComparison.Ordinal));
        var descendantSelected = selected.Any(p => string.Equals(p, path, StringComparison.Ordinal)
            || p.StartsWith(path + ".", StringComparison.Ordinal));

        if (!ancestorSelected && !descendantSelected && path.Length > 0)
        {
            return null;
        }

        if (ancestorSelected || node is not JsonObject obj)
        {
            return node.DeepClone();
        }

        var projected = new JsonObject();
        foreach (var (key, value) in obj)
        {
            var childPath = path.Length == 0 ? key : $"{path}.{key}";
            var child = ApplyMask(value, childPath, mask);
            if (child is not null)
            {
                projected[key] = child;
            }
        }

        return projected;
    }
}
