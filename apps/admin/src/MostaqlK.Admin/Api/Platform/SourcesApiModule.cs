using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>GET /api/v1/sources</c> — OCP discovery feed: every registered
/// <see cref="ISourceDescriptor"/> projected to the contract shape (id, display name, currency,
/// full <c>/fc</c> capability manifest, and ar/en lexicon). A new source module appears here
/// with zero edits — the consumer onboarding surface stays source-agnostic.
/// </summary>
public sealed class SourcesApiModule(SourceRegistry sources, PlatformFeedStore feed) : IPlatformApiModule
{
    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Sources, ListSourcesAsync).WithName("ListSources");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> ListSourcesAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.SourcesRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        // Only sources that actually have enriched feed rows are consumer-visible — a
        // registered-but-empty source would advertise capabilities with no data behind them.
        IReadOnlyList<string> feedSourceIds;
        try
        {
            feedSourceIds = await feed.ListFeedSourceIdsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var logger = http.RequestServices.GetService<ILogger<SourcesApiModule>>();
            logger?.LogError(exception, "Platform API store failure on {Path}", http.Request.Path.Value);
            await PlatformApiProblemMapper.WriteAsync(http, StoreUnavailableProblem());
            return Results.Empty;
        }

        var feedSet = new HashSet<string>(feedSourceIds, StringComparer.Ordinal);
        var array = new JsonArray();
        foreach (var descriptor in sources.All)
        {
            if (!feedSet.Contains(descriptor.Id.ToString()))
            {
                continue;
            }

            array.Add(DescriptorJson(descriptor));
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["sources"] = array });
    }

    private static JsonObject DescriptorJson(ISourceDescriptor descriptor)
    {
        var capabilities = new JsonObject();
        foreach (var declaration in descriptor.CapabilityManifest.Declarations
                     .OrderBy(d => d.Id.ToString(), StringComparer.Ordinal))
        {
            capabilities[declaration.Id.ToString()] = declaration.Availability switch
            {
                CapabilityAvailability.Unsupported => "Unavailable",
                CapabilityAvailability.AuthenticatedOnly => "Partial",
                _ => "Full",
            };
        }

        var lexicon = new JsonObject
        {
            ["ar"] = LexiconJson(descriptor.Lexicon, ar: true),
            ["en"] = LexiconJson(descriptor.Lexicon, ar: false),
        };

        return new JsonObject
        {
            ["sourceId"] = descriptor.Id.ToString(),
            ["displayName"] = descriptor.DisplayNameAr.Value,
            ["currencyIso"] = descriptor.CurrencyIsoCode.Value,
            ["currencyPlacement"] = descriptor.CurrencyPlacement == CurrencyPlacement.Prefix ? "prefix" : "suffix",
            ["capabilities"] = capabilities,
            ["lexicon"] = lexicon,
        };
    }

    private static JsonObject LexiconJson(SourceLexicon lexicon, bool ar)
    {
        var map = new JsonObject();
        foreach (var (term, form) in lexicon.Terms.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal))
        {
            map[term.ToString()] = (ar ? form.SingularAr : form.SingularEn).Value;
        }

        return map;
    }

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();
}
