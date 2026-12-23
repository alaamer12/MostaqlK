using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>GET /api/v1/categories</c> — the canonical shared filter vocabulary
/// (<see cref="SharedFilterVocabulary"/>) localized by <c>Accept-Language</c>
/// (<c>ar</c>/<c>en</c>, English falls back to the Arabic label when a source ships none).
/// Scope: <see cref="ApiConsumerScopes.SourcesRead"/>.
/// </summary>
public sealed class CategoriesApiModule(SourceRegistry sources) : IPlatformApiModule
{
    private static readonly IReadOnlySet<string> Fields = new HashSet<string>(StringComparer.Ordinal)
    {
        "slug", "labels",
    };

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Categories, ListCategoriesAsync).WithName("ListCategories");
    }

    private async Task<IResult> ListCategoriesAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.SourcesRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadMask(http, "categories", Fields, out var mask, out var maskProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, maskProblem!);
            return Results.Empty;
        }

        var array = new JsonArray();
        foreach (var option in SharedFilterVocabulary.CommonCategoryOptions(sources))
        {
            var slug = option.Value.ToString();
            var label = option.LabelAr.Value;
            var full = new JsonObject
            {
                ["slug"] = slug,
                ["labels"] = new JsonObject
                {
                    ["ar"] = label,
                    ["en"] = label,
                },
            };

            if (PlatformApiModuleSupport.Masked(full, string.Empty, mask) is JsonObject projected)
            {
                array.Add(projected);
            }
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["categories"] = array });
    }
}
