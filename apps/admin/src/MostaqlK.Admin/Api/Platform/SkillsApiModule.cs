using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>GET /api/v1/skills</c> — the skill vocabulary actually present in the enriched feed
/// (distinct <c>project_skills</c> names). This is the subscription vocabulary consumers
/// match projects against: <c>categorySlug</c>/<c>skills</c> on project rows carry these
/// same names, so a picked skill can really match. <c>/categories</c> stays the canonical
/// query-filter facet vocabulary — a different axis.
/// Scope: <see cref="ApiConsumerScopes.ProjectsRead"/>.
/// </summary>
public sealed class SkillsApiModule(PlatformFeedStore feed) : IPlatformApiModule
{
    private static readonly IReadOnlySet<string> Fields = new HashSet<string>(StringComparer.Ordinal)
    {
        "slug", "labels",
    };

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Skills, (Delegate)ListSkillsAsync).WithName("ListSkills");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> ListSkillsAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.ProjectsRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadMask(http, "skills", Fields, out var mask, out var maskProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, maskProblem!);
            return Results.Empty;
        }

        IReadOnlyList<string> names;
        try
        {
            names = await feed.ListFeedSkillNamesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }

        var array = new JsonArray();
        foreach (var name in names)
        {
            // Skill names are single-script labels — ar/en carry the same string; consumers
            // localize by picking the tag they need.
            var full = new JsonObject
            {
                ["slug"] = name,
                ["labels"] = new JsonObject
                {
                    ["ar"] = name,
                    ["en"] = name,
                },
            };

            if (PlatformApiModuleSupport.Masked(full, string.Empty, mask) is JsonObject projected)
            {
                array.Add(projected);
            }
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["skills"] = array });
    }

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();

    private static async Task<IResult> PlatformFailure(HttpContext http, Exception exception)
    {
        var logger = http.RequestServices.GetService<ILogger<SkillsApiModule>>();
        logger?.LogError(exception, "Platform API store failure on {Path}", http.Request.Path.Value);
        await PlatformApiProblemMapper.WriteAsync(http, StoreUnavailableProblem());
        return Results.Empty;
    }
}
