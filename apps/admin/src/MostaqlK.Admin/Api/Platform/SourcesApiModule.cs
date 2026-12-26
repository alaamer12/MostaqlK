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
public sealed class SourcesApiModule(SourceRegistry sources, PlatformFeedStore feed, PlatformEnablement enablement) : IPlatformApiModule
{
    /// <summary>Allowlisted descriptor fields for <c>fieldMask</c> on the sources collection.</summary>
    private static readonly IReadOnlySet<string> SourceFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "sourceId", "displayName", "displayNameEn", "currencyIso", "currencyPlacement",
        "capabilities", "lexicon", "canonicalUrlPattern",
    };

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

        if (!PlatformApiModuleSupport.TryReadMask(http, "sources", SourceFields, out var mask, out var maskProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, maskProblem!);
            return Results.Empty;
        }

        var feedSet = new HashSet<string>(feedSourceIds, StringComparer.Ordinal);
        var array = new JsonArray();
        foreach (var descriptor in sources.All)
        {
            // A disabled platform is network silence — consumers must not discover it here.
            if (!feedSet.Contains(descriptor.Id.ToString())
                || !enablement.IsEnabled(descriptor.Id).Value)
            {
                continue;
            }

            if (PlatformApiModuleSupport.Masked(DescriptorJson(descriptor), string.Empty, mask) is JsonObject projected)
            {
                array.Add(projected);
            }
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["sources"] = array });
    }

    private static JsonObject DescriptorJson(ISourceDescriptor descriptor)
    {
        // /fc ancestor walk: undeclared micro-capabilities inherit their nearest declared
        // ancestor (restrictive Unsupported ceiling included) instead of flat-missing.
        var capabilities = new JsonObject();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in descriptor.CapabilityManifest.Declarations
                     .OrderBy(d => d.Id.ToString(), StringComparer.Ordinal))
        {
            seen.Add(declaration.Id.ToString());
            capabilities[declaration.Id.ToString()] = AvailabilityWire(declaration.Availability);
        }

        foreach (var baselineId in CapabilityCatalog.BaselineDefinitions.Select(static d => d.Id))
        {
            var id = baselineId.ToString();
            if (!seen.Contains(id))
            {
                capabilities[id] = AvailabilityWire(
                    descriptor.CapabilityManifest.Resolve(baselineId).EffectiveAvailability);
            }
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
            ["displayNameEn"] = descriptor.DisplayNameLatin.Value,
            ["currencyIso"] = descriptor.CurrencyIsoCode.Value,
            ["currencyPlacement"] = descriptor.CurrencyPlacement == CurrencyPlacement.Prefix ? "prefix" : "suffix",
            ["capabilities"] = capabilities,
            ["lexicon"] = lexicon,
            ["canonicalUrlPattern"] = descriptor.CanonicalProjectUrlPattern.AsPlain().Value,
        };
    }

    private static string AvailabilityWire(CapabilityAvailability availability) => availability switch
    {
        CapabilityAvailability.Unsupported => "Unavailable",
        CapabilityAvailability.AuthenticatedOnly or CapabilityAvailability.Partial => "Partial",
        _ => "Full",
    };

    private static JsonObject LexiconJson(SourceLexicon lexicon, bool ar)
    {
        var map = new JsonObject();
        foreach (var (term, form) in lexicon.Terms.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal))
        {
            map[term.ToString()] = new JsonObject
            {
                ["singular"] = (ar ? form.SingularAr : form.SingularEn).Value,
                ["plural"] = (ar ? form.PluralAr : form.PluralEn).Value,
            };
        }

        return map;
    }

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();
}
