using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>GET /api/v1/projects</c> + <c>GET /api/v1/projects/{projectId}</c> — keyset-paginated,
/// hermetically filtered, field-maskable reads over the immutable enriched feed
/// (<see cref="ApiConsumerScopes.ProjectsRead"/> scope). Project ids are Crockford Base32
/// Mod-37 wire ids; internal SQLite ids never leak.
/// </summary>
public sealed class ProjectsApiModule(
    PlatformFeedStore feed,
    EncryptedPageTokenService pageTokens,
    SourceRegistry sources) : IPlatformApiModule
{
    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Projects, ListProjectsAsync)
            .WithName("ListProjects");
        group.MapGet(V1ApiRoutes.ProjectById, GetProjectAsync)
            .WithName("GetProject");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> ListProjectsAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.ProjectsRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadPageSize(http, out var pageSize, out var sizeProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, sizeProblem!);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadFilter(http, out var filter, out var whereSql,
                out var filterParams, out var filterProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, filterProblem!);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadPageToken(http, pageTokens, filter, out var afterSeq, out var tokenProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, tokenProblem!);
            return Results.Empty;
        }

        if (!PlatformApiModuleSupport.TryReadMask(http, "projects", PlatformApiModuleSupport.ProjectFields,
                out var mask, out var maskProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, maskProblem!);
            return Results.Empty;
        }

        IReadOnlyList<PlatformFeedStore.FeedRow> rows;
        try
        {
            rows = await feed.QueryFeedAsync(whereSql, filterParams, afterSeq, pageSize, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }

        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToArray() : rows;
        var results = new JsonArray();
        foreach (var row in page)
        {
            var skills = await feed.GetProjectSkillsAsync(row.InternalProjectId, cancellationToken).ConfigureAwait(false);
            var projected = ProjectSummaryJson(row, skills, detail: false);
            var masked = PlatformApiModuleSupport.Masked(projected, string.Empty, mask);
            if (masked is JsonObject obj)
            {
                results.Add(obj);
            }
        }

        var nextToken = hasMore && page.Count > 0
            ? pageTokens.Encode(page[^1].Seq, EncryptedPageTokenService.FilterDigest(filter))
            : string.Empty;

        var payload = new JsonObject
        {
            ["results"] = results,
            ["nextPageToken"] = nextToken,
        };
        return PlatformApiModuleSupport.Json(payload);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> GetProjectAsync(
        string projectId, HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.ProjectsRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (!CrockfordBase32Id.TryDecode(PlainString.From(projectId), out var internalId))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.InvalidResourceId());
            return Results.Empty;
        }

        PlatformFeedStore.FeedRow? row;
        try
        {
            row = await feed.GetFeedRowAsync(internalId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }

        if (row is null)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound());
            return Results.Empty;
        }

        // Strong ETag over the immutable feed seq + mutable project columns.
        var etag = $"\"p{row.InternalProjectId}-s{row.Seq}-e{row.EnrichedAtUtc ?? row.DiscoveredAtUtc ?? string.Empty}\"";
        http.Response.Headers["ETag"] = etag;
        var ifNoneMatch = http.Request.Headers["If-None-Match"].FirstOrDefault();
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        if (!PlatformApiModuleSupport.TryReadMask(http, "projects", PlatformApiModuleSupport.ProjectFields,
                out var mask, out var maskProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, maskProblem!);
            return Results.Empty;
        }

        var skills = await feed.GetProjectSkillsAsync(row.InternalProjectId, cancellationToken).ConfigureAwait(false);
        var projected = ProjectSummaryJson(row, skills, detail: true);
        var masked = PlatformApiModuleSupport.Masked(projected, string.Empty, mask);
        return PlatformApiModuleSupport.Json(masked);
    }

    /// <summary>Builds the contract ProjectSummary (+ detail extensions) as a JsonObject.</summary>
    internal JsonObject ProjectSummaryJson(
        PlatformFeedStore.FeedRow row,
        IReadOnlyList<string> skills,
        bool detail)
    {
        var currency = ResolveCurrency(row.SourceId);
        var obj = new JsonObject
        {
            ["projectId"] = CrockfordBase32Id.Encode(row.InternalProjectId),
            ["sourceId"] = row.SourceId,
            ["siteProjectId"] = row.SiteProjectId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["title"] = row.Title,
            ["url"] = row.Url,
            ["publishedAtUtc"] = row.EnrichedAtUtc ?? row.DiscoveredAtUtc,
            ["description"] = row.Description,
            ["categorySlug"] = skills.Count > 0 ? skills[0] : null,
            ["budgetText"] = row.Budget,
            ["budgetMin"] = row.BudgetMin,
            ["budgetMax"] = row.BudgetMax,
            ["currencyIso"] = currency.Iso,
            ["currencyPlacement"] = currency.Placement,
            ["proposalCount"] = row.ProposalCount,
            ["proposalCountText"] = row.ProposalCountText,
            ["durationText"] = row.DeliveryDays?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ownerRating"] = null,
            ["skills"] = new JsonArray([.. skills.Select(s => (JsonNode?)JsonValue.Create(s))]),
            ["firstEnrichedAtUtc"] = row.FirstEnrichedAtUtc,
        };

        if (detail)
        {
            obj["clientName"] = row.ClientName;
            obj["projectStatus"] = row.ProjectStatus;
            obj["projectType"] = row.ProjectType;
            obj["renewalPeriod"] = row.RenewalPeriod;
            obj["deliveryDays"] = row.DeliveryDays;
            obj["executorName"] = row.ExecutorName;
            obj["discoveredAtUtc"] = row.DiscoveredAtUtc;
            obj["enrichedAtUtc"] = row.EnrichedAtUtc;
        }

        return obj;
    }

    private (string Iso, string Placement) ResolveCurrency(string sourceId)
    {
        if (SourceId.TryFrom(PlainString.From(sourceId), out var id)
            && sources.TryGet(id, out var descriptor).Value)
        {
            return (descriptor.CurrencyIsoCode.Value,
                descriptor.CurrencyPlacement == CurrencyPlacement.Prefix ? "prefix" : "suffix");
        }

        return ("USD", "suffix");
    }

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();

    private static async Task<IResult> PlatformFailure(HttpContext http, Exception exception)
    {
        var logger = http.RequestServices.GetService<ILogger<ProjectsApiModule>>();
        logger?.LogError(exception, "Platform API store failure on {Path}", http.Request.Path.Value);
        await PlatformApiProblemMapper.WriteAsync(http, StoreUnavailableProblem());
        return Results.Empty;
    }
}
