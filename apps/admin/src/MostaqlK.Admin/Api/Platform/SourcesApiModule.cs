using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// <c>GET /api/v1/sources</c> — OCP discovery feed: every registered
/// <see cref="ISourceDescriptor"/> projected through <see cref="CapabilityEvaluator.EvaluateEffective"/>
/// and <see cref="LexiconResolver"/> honoring <c>Accept-Language</c> quality weights
/// and preserving both <c>plural</c> forms and unsupported <c>reason</c> metadata.
/// </summary>
public sealed class SourcesApiModule(
    SourceRegistry sources,
    PlatformFeedStore feed,
    PlatformEnablement enablement) : IPlatformApiModule
{
    private static readonly IReadOnlySet<string> SourceFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "sourceId", "displayName", "displayNameEn", "currencyIso", "currencyPlacement",
        "capabilities", "capabilityReasons", "lexicon", "canonicalUrlPattern",
    };

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.Sources, ListSourcesAsync).WithName("ListSources");
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "store failure is logged and mapped to a sanitized problem")]
    private async Task<IResult> ListSourcesAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.SourcesRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        IReadOnlyList<string> feedSourceIds;
        try
        {
            feedSourceIds = await feed.ListFeedSourceIdsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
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

        var flagEvaluator = http.RequestServices.GetService<IFeatureFlagEvaluator>();
        var requestedLanguage = ResolveAcceptLanguage(http.Request.Headers.AcceptLanguage.ToString());

        var feedSet = new HashSet<string>(feedSourceIds, StringComparer.Ordinal);
        var array = new JsonArray();
        foreach (var descriptor in sources.All)
        {
            if (!feedSet.Contains(descriptor.Id.ToString())
                || !enablement.IsEnabled(descriptor.Id).Value)
            {
                continue;
            }

            if (PlatformApiModuleSupport.Masked(
                DescriptorJson(descriptor, sources.All, flagEvaluator, requestedLanguage),
                string.Empty,
                mask) is JsonObject projected)
            {
                array.Add(projected);
            }
        }

        return PlatformApiModuleSupport.Json(new JsonObject { ["sources"] = array });
    }

    private static JsonObject DescriptorJson(
        ISourceDescriptor descriptor,
        IReadOnlyList<ISourceDescriptor> allSources,
        IFeatureFlagEvaluator? flagEvaluator,
        LanguageTag requestedLanguage)
    {
        var capabilities = new JsonObject();
        var capabilityReasons = new JsonObject();
        var orderedIds = new SortedSet<CapabilityId>(
            descriptor.CapabilityManifest.Declarations.Select(d => d.Id)
                .Concat(CapabilityCatalog.BaselineDefinitions.Select(static d => d.Id)),
            Comparer<CapabilityId>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString())));

        foreach (var capId in orderedIds)
        {
            var eval = CapabilityEvaluator.EvaluateEffective([descriptor], capId, allSources, flagEvaluator);
            var idWire = capId.ToString();
            capabilities[idWire] = eval.CoverageMode switch
            {
                CapabilityCoverageMode.Unavailable => "Unavailable",
                CapabilityCoverageMode.Partial => "Partial",
                _ => descriptor.CapabilityManifest.Resolve(capId).EffectiveAvailability switch
                {
                    CapabilityAvailability.Unsupported => "Unavailable",
                    CapabilityAvailability.AuthenticatedOnly or CapabilityAvailability.Partial => "Partial",
                    _ => "Full",
                },
            };

            if (eval.UnsupportedSources.Count > 0)
            {
                capabilityReasons[idWire] = eval.UnsupportedSources[0].Reason.Value;
            }
            else if (eval.CoverageMode == CapabilityCoverageMode.Unavailable)
            {
                var resolution = descriptor.CapabilityManifest.Resolve(capId);
                if (resolution.Declaration?.Reason is { } declReason)
                {
                    capabilityReasons[idWire] = declReason.Value;
                }
            }
        }

        var lexicon = new JsonObject
        {
            ["ar"] = LexiconJson(descriptor, LanguageTag.Arabic),
            ["en"] = LexiconJson(descriptor, LanguageTag.English),
            ["resolved"] = LexiconJson(descriptor, requestedLanguage),
        };

        var obj = new JsonObject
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

        if (capabilityReasons.Count > 0)
        {
            obj["capabilityReasons"] = capabilityReasons;
        }

        return obj;
    }

    private static JsonObject LexiconJson(ISourceDescriptor descriptor, LanguageTag language)
    {
        var map = new JsonObject();
        foreach (var term in descriptor.Lexicon.Terms.Keys.OrderBy(t => t.ToString(), StringComparer.Ordinal))
        {
            var resolved = LexiconResolver.Resolve(term, [descriptor], language);
            map[term.ToString()] = new JsonObject
            {
                ["singular"] = resolved.Form.Singular.Value,
                ["plural"] = resolved.Form.Plural.Value,
            };
        }

        return map;
    }

    /// <summary>Parses RFC 9110 Accept-Language respecting q-weights; defaults to Arabic.</summary>
    private static LanguageTag ResolveAcceptLanguage(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return LanguageTag.Arabic;
        }

        LanguageTag bestTag = LanguageTag.Arabic;
        double bestWeight = -1.0;

        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var segments = part.Split(';', StringSplitOptions.TrimEntries);
            var tagPart = segments[0];
            double weight = 1.0;
            for (var i = 1; i < segments.Length; i++)
            {
                if (segments[i].StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(segments[i][2..], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedQ))
                {
                    weight = Math.Clamp(parsedQ, 0.0, 1.0);
                }
            }

            if (weight <= 0 || weight <= bestWeight)
            {
                continue;
            }

            if (tagPart.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                bestTag = LanguageTag.English;
                bestWeight = weight;
            }
            else if (tagPart.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
            {
                bestTag = LanguageTag.Arabic;
                bestWeight = weight;
            }
        }

        return bestTag;
    }

    private static PlatformApiProblem StoreUnavailableProblem() => PlatformApiErrors.StoreUnavailable();
}
