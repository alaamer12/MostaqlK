using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.Sources;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>POST /api/v1/queries</c> — registers a consumer-pasted saved-search query (full projects
/// URL or bare query string + <c>sourceId</c>). The text is canonicalized once
/// (<see cref="SavedQueryCanonicalizer"/>), deduped by hash, and — unless an active row already
/// exists — validated by one live listing fetch through the source's own discovery pipeline
/// (<see cref="SavedQueryValidator"/>). Scope: <see cref="ApiConsumerScopes.QueriesWrite"/>.
/// <para>
/// <c>POST /api/v1/queries/{queryId}/subscribers</c> — adjusts the global subscriber count the
/// P2 query scheduler uses to decide which queries stay worth polling. Counts only; consumer
/// chat identity never reaches the admin store.
/// </para>
/// </summary>
public sealed class SavedQueriesApiModule(
    SavedQueryStore store,
    SavedQueryValidator validator,
    SourceRegistry registry) : IPlatformApiModule
{
    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapPost(V1ApiRoutes.Queries, (Delegate)RegisterQueryAsync).WithName("RegisterQuery");
        group.MapPost(V1ApiRoutes.QuerySubscribers, (Delegate)AdjustSubscribersAsync).WithName("AdjustQuerySubscribers");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "validation/store failures are logged and mapped to sanitized problems")]
    private async Task<IResult> RegisterQueryAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.QueriesWrite))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        SavedQueryRegisterRequest? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync<SavedQueryRegisterRequest>(
                PlatformApiJson.Options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await PlatformApiProblemMapper.WriteAsync(http,
                PlatformApiErrors.InvalidQuery("The request body must be a JSON object with 'text' and optional 'sourceId'."));
            return Results.Empty;
        }

        if (body is null || string.IsNullOrWhiteSpace(body.Text))
        {
            await PlatformApiProblemMapper.WriteAsync(http,
                PlatformApiErrors.InvalidQuery("Field 'text' is required."));
            return Results.Empty;
        }

        if (!SavedQueryCanonicalizer.TryCanonicalize(
                body.Text, body.SourceId, registry, out var query, out var rejection))
        {
            var problem = rejection!.Kind == SavedQueryRejectionKind.UnknownSource
                ? PlatformApiErrors.UnknownQuerySource(rejection.Detail)
                : PlatformApiErrors.InvalidQuery(rejection.Detail);
            await PlatformApiProblemMapper.WriteAsync(http, problem);
            return Results.Empty;
        }

        try
        {
            var existing = await store.FindByHashAsync(query.Source, query.QueryHash, cancellationToken)
                .ConfigureAwait(false);

            // Dedup cache: an active row was validated before — skip the live ping entirely.
            if (existing is { Status: "active" })
            {
                return PlatformApiModuleSupport.Json(Project(existing, validated: true, cached: true));
            }

            var validation = await validator.ValidateAsync(query, cancellationToken).ConfigureAwait(false);
            var queryId = await store.UpsertAsync(
                query, validation.Accepted, validation.ProjectCount, cancellationToken).ConfigureAwait(false);

            if (!validation.Accepted.Value)
            {
                await PlatformApiProblemMapper.WriteAsync(http,
                    PlatformApiErrors.QueryRejected("The source could not serve this query."));
                return Results.Empty;
            }

            var row = await store.FindByIdAsync(queryId, cancellationToken).ConfigureAwait(false);
            return PlatformApiModuleSupport.Json(
                Project(row ?? ToRow(queryId, query, validation), validated: true, cached: false));
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "validation/store failures are logged and mapped to sanitized problems")]
    private async Task<IResult> AdjustSubscribersAsync(
        HttpContext http, string queryId, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.QueriesWrite))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        SubscriberDeltaRequest? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync<SubscriberDeltaRequest>(
                PlatformApiJson.Options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await PlatformApiProblemMapper.WriteAsync(http,
                PlatformApiErrors.BadRequest("API-004", "Invalid request", "Body must be a JSON object with 'delta'."));
            return Results.Empty;
        }

        if (body?.Delta is not { } delta || delta is < -100 or > 100 || delta == 0)
        {
            await PlatformApiProblemMapper.WriteAsync(http,
                PlatformApiErrors.BadRequest("API-004", "Invalid request", "'delta' must be a non-zero integer within ±100."));
            return Results.Empty;
        }

        try
        {
            var count = await store.AdjustSubscribersAsync(queryId, delta, cancellationToken)
                .ConfigureAwait(false);
            if (count is null)
            {
                await PlatformApiProblemMapper.WriteAsync(http,
                    PlatformApiErrors.NotFound("The saved query does not exist."));
                return Results.Empty;
            }

            return PlatformApiModuleSupport.Json(new JsonObject
            {
                ["queryId"] = queryId,
                ["subscriberCount"] = count.Value,
            });
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }
    }

    private static SavedQueryStore.SavedQueryRow ToRow(
        string queryId, SavedQueryInput query, SavedQueryValidation validation) => new(
        queryId,
        query.Source.AsPlain().ToString(),
        query.CanonicalQuery,
        "active",
        validation.ProjectCount.Value,
        0,
        0);

    private static JsonObject Project(SavedQueryStore.SavedQueryRow row, bool validated, bool cached) => new()
    {
        ["queryId"] = row.QueryId,
        ["sourceId"] = row.SourceId,
        ["query"] = row.QueryText,
        ["status"] = row.Status,
        ["projectCount"] = row.ProjectCount,
        ["subscriberCount"] = row.SubscriberCount,
        ["validated"] = validated,
        ["cached"] = cached,
    };

    /// <summary>Inbound register body; unknown members are rejected by <see cref="PlatformApiJson.Options"/>.</summary>
    private sealed record SavedQueryRegisterRequest(
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("sourceId")] string? SourceId);

    /// <summary>Inbound subscriber-delta body.</summary>
    private sealed record SubscriberDeltaRequest(
        [property: JsonPropertyName("delta")] int? Delta);

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();

    private static async Task<IResult> PlatformFailure(HttpContext http, Exception exception)
    {
        var logger = http.RequestServices.GetService<ILogger<SavedQueriesApiModule>>();
        logger?.LogError(exception, "Platform API saved-query failure on {Path}", http.Request.Path.Value);
        await PlatformApiProblemMapper.WriteAsync(http, StoreUnavailableProblem());
        return Results.Empty;
    }
}
