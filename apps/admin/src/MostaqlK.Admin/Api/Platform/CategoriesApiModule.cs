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
        "slug", "labels", "label",
    };

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Categories, (Delegate)ListCategoriesAsync).WithName("ListCategories");
    }

    private async Task<IResult> ListCategoriesAsync(HttpContext http)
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

        var preferEnglish = AcceptsEnglish(http);
        var array = new JsonArray();
        foreach (var option in SharedFilterVocabulary.CommonCategoryOptions(sources))
        {
            var slug = option.Value.ToString();
            var labelAr = option.LabelAr.Value;
            var labelEn = option.LabelEn?.Value ?? labelAr;
            var full = new JsonObject
            {
                ["slug"] = slug,
                ["label"] = preferEnglish ? labelEn : labelAr,
                ["labels"] = new JsonObject
                {
                    ["ar"] = labelAr,
                    ["en"] = labelEn,
                },
            };

            if (PlatformApiModuleSupport.Masked(full, string.Empty, mask) is JsonObject projected)
            {
                array.Add(projected);
            }
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["categories"] = array });
    }

    /// <summary>
    /// <c>Accept-Language</c> negotiation: English wins only when the header lists an
    /// <c>en</c> tag and no earlier <c>ar</c> tag outranks it; absent/malformed headers
    /// default to Arabic (the product's primary locale).
    /// </summary>
    private static bool AcceptsEnglish(HttpContext http)
    {
        var header = http.Request.Headers.AcceptLanguage.ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return false;
        }

        var arIndex = header.IndexOf("ar", StringComparison.OrdinalIgnoreCase);
        var enIndex = header.IndexOf("en", StringComparison.OrdinalIgnoreCase);
        return enIndex >= 0 && (arIndex < 0 || enIndex < arIndex);
    }
}
