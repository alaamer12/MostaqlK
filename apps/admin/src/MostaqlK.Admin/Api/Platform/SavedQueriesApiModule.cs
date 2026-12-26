using System.Text.Json;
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
    SavedQueryValidationCoordinator validations,
    PlatformFeedStore feed,
    EncryptedPageTokenService pageTokens,
    SourceRegistry registry,
    PlatformEnablement enablement) : IPlatformApiModule
{
    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapPost(V1ApiRoutes.Queries, (Delegate)RegisterQueryAsync).WithName("RegisterQuery");
        group.MapPost(V1ApiRoutes.QuerySubscribers, (Delegate)AdjustSubscribersAsync).WithName("AdjustQuerySubscribers");
        group.MapGet(V1ApiRoutes.QueryProjects, (Delegate)ListQueryProjectsAsync).WithName("ListQueryProjects");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "validation/store failures are logged and mapped to sanitized problems")]
    private async Task<IResult> RegisterQueryAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.QueriesWrite))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        var bodyRead = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!bodyRead.Ok)
        {
            return Results.Empty; // 413 already written
        }

        SavedQueryRegisterRequest? body;
        try
        {
            body = JsonSerializer.Deserialize<SavedQueryRegisterRequest>(
                bodyRead.Text ?? string.Empty, PlatformApiJson.Options);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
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
            // A source-disabled platform gets no cached shortcut either: the row falls through
            // to the validation path, whose enablement check refuses it (network silence).
            if (existing is { Status: "active" } && enablement.IsEnabled(query.Source).Value)
            {
                return PlatformApiModuleSupport.Json(Project(existing, validated: true, cached: true));
            }

            // The validation ping queues behind the source's serialized request gate and can
            // take minutes under ingestion load — never run it on the request path. Answer
            // 202 immediately; consumers re-poll (fresh Idempotency-Key per attempt) until the
            // row flips active or the hash lands in the coordinator's refused cache.
            switch (validations.GetState(query.QueryHash))
            {
                case SavedQueryValidationCoordinator.QueryValidationState.Rejected:
                    await PlatformApiProblemMapper.WriteAsync(http,
                        PlatformApiErrors.QueryRejected("The source could not serve this query."));
                    return Results.Empty;

                case SavedQueryValidationCoordinator.QueryValidationState.None:
                    _ = validations.EnsureStarted(query);
                    break;
            }

            return Results.Json(
                Pending(query, existing), PlatformApiJson.Options,
                statusCode: StatusCodes.Status202Accepted);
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

        var bodyRead = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!bodyRead.Ok)
        {
            return Results.Empty; // 413 already written
        }

        SubscriberDeltaRequest? body;
        try
        {
            body = JsonSerializer.Deserialize<SubscriberDeltaRequest>(
                bodyRead.Text ?? string.Empty, PlatformApiJson.Options);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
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

    /// <summary>
    /// <c>GET /api/v1/queries/{queryId}/projects</c> — the per-saved-query feed: projects the
    /// query's listing surfaced (<c>api_project_query_hits</c>) that have reached the immutable
    /// enriched feed, keyset-paginated exactly like <c>/projects</c>. Scope:
    /// <see cref="ApiConsumerScopes.ProjectsRead"/>; page tokens are digest-bound to
    /// <c>savedquery:{queryId}</c> so a cursor cannot be replayed across queries or endpoints.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> ListQueryProjectsAsync(
        HttpContext http, string queryId, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.ProjectsRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        try
        {
            if (await store.FindByIdAsync(queryId, cancellationToken).ConfigureAwait(false) is null)
            {
                await PlatformApiProblemMapper.WriteAsync(http,
                    PlatformApiErrors.NotFound("The saved query does not exist."));
                return Results.Empty;
            }
        }
        catch (Exception exception)
        {
            return await PlatformFailure(http, exception);
        }

        if (!PlatformApiModuleSupport.TryReadPageSize(http, out var pageSize, out var sizeProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, sizeProblem!);
            return Results.Empty;
        }

        var cursorScope = $"savedquery:{queryId}";
        if (!PlatformApiModuleSupport.TryReadPageToken(http, pageTokens, cursorScope, out var afterSeq, out var tokenProblem))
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
            rows = await feed.QuerySavedQueryFeedAsync(queryId, afterSeq, pageSize, cancellationToken)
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
            var projected = PlatformApiModuleSupport.ProjectSummaryJson(row, skills, detail: false, registry);
            var masked = PlatformApiModuleSupport.Masked(projected, string.Empty, mask);
            if (masked is JsonObject obj)
            {
                results.Add(obj);
            }
        }

        var nextToken = hasMore && page.Count > 0
            ? pageTokens.Encode(page[^1].Seq, EncryptedPageTokenService.FilterDigest(cursorScope))
            : string.Empty;

        var payload = new JsonObject
        {
            ["results"] = results,
            ["nextPageToken"] = nextToken,
        };
        return PlatformApiModuleSupport.Json(payload);
    }

    /// <summary>
    /// The 202 body while a validation ping is in flight. <c>queryId</c> is empty until the
    /// first successful validation materializes the row — consumers must treat it as opaque
    /// and only read it from the terminal <c>active</c> response.
    /// </summary>
    private static JsonObject Pending(SavedQueryInput query, SavedQueryStore.SavedQueryRow? existing) => new()
    {
        ["queryId"] = existing?.QueryId ?? string.Empty,
        ["sourceId"] = query.Source.AsPlain().ToString(),
        ["query"] = query.CanonicalQuery,
        ["status"] = "validating",
        ["projectCount"] = existing?.ProjectCount ?? 0,
        ["subscriberCount"] = existing?.SubscriberCount ?? 0,
        ["validated"] = false,
        ["cached"] = false,
    };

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
