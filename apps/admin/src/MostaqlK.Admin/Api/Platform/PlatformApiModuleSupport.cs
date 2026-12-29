using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Shared request-parsing and response helpers for Platform API v1 modules: query-shape
/// validation, page-size bounds, page-token decode/encode, field-mask application, ETag/304,
/// and scope enforcement. Every helper returns a ready-to-return <see cref="IResult"/> problem
/// on failure so handlers stay flat.
/// </summary>
public static class PlatformApiModuleSupport
{
    /// <summary>Allowlisted project fields for <c>fieldMask</c> on the projects collection.</summary>
    public static readonly IReadOnlySet<string> ProjectFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "projectId", "sourceId", "siteProjectId", "title", "url", "publishedAtUtc",
        "canonicalUrlPattern",
        "description", "categorySlug", "budgetText", "budgetMin", "budgetMax",
        "currencyIso", "currencyPlacement", "proposalCount", "proposalCountText",
        "durationText", "ownerRating", "skills", "firstEnrichedAtUtc",
        "clientName", "projectStatus", "projectType", "renewalPeriod",
        "deliveryDays", "executorName", "discoveredAtUtc", "enrichedAtUtc",
        "attributes", "ownerAttributes",
    };

    /// <summary>Reads and validates <c>maxPageSize</c> (contract: strict 400 on 0/&lt;0/&gt;100/non-integer).</summary>
    public static bool TryReadPageSize(HttpContext http, out int pageSize, out PlatformApiProblem? problem)
    {
        pageSize = PlatformFeedStore.DefaultPageSize;
        problem = null;
        var raw = SingleQuery(http, V1ApiRoutes.Query.MaxPageSize);
        if (raw is null)
        {
            return true;
        }

        if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            || parsed < 1 || parsed > PlatformFeedStore.MaxPageSize)
        {
            problem = InvalidPageSizeProblem();
            return false;
        }

        pageSize = parsed;
        return true;
    }

    /// <summary>Decodes the opaque <c>pageToken</c> against the current filter digest.</summary>
    public static bool TryReadPageToken(
        HttpContext http,
        EncryptedPageTokenService tokens,
        string? filter,
        out long afterSeq,
        out PlatformApiProblem? problem)
    {
        afterSeq = 0;
        problem = null;
        var raw = SingleQuery(http, V1ApiRoutes.Query.PageToken);
        if (raw is null)
        {
            return true;
        }

        var digest = EncryptedPageTokenService.FilterDigest(filter);
        if (!tokens.TryDecode(PlainString.From(raw), digest, out afterSeq))
        {
            problem = InvalidPageTokenProblem();
            return false;
        }

        return true;
    }

    /// <summary>Reads + compiles the hermetic <c>filter</c> expression.</summary>
    public static bool TryReadFilter(
        HttpContext http,
        out string? filter,
        out string whereSql,
        out List<(string Name, object Value)> parameters,
        out PlatformApiProblem? problem)
    {
        filter = SingleQuery(http, V1ApiRoutes.Query.Filter);
        whereSql = string.Empty;
        parameters = [];
        problem = null;
        if (filter is null)
        {
            return true;
        }

        if (!HermeticFilterParser.TryCompile(filter, out whereSql, out parameters, out var errors))
        {
            problem = InvalidFilterProblem(errors);
            return false;
        }

        return true;
    }

    /// <summary>Reads + parses repeated <c>fieldMask</c> params for a collection.</summary>
    public static bool TryReadMask(
        HttpContext http,
        string collection,
        IReadOnlySet<string> allowlistedFields,
        out FieldMask? mask,
        out PlatformApiProblem? problem)
    {
        mask = null;
        problem = null;
        var masks = FieldMaskParser.ReadMasks(http.Request);
        if (!FieldMaskParser.TryParse(masks, collection, allowlistedFields, out mask, out var errors))
        {
            problem = InvalidFieldMaskProblem(errors);
            return false;
        }

        return true;
    }

    /// <summary>Returns the single query value, or <see langword="null"/> when absent/duplicated.</summary>
    public static string? SingleQuery(HttpContext http, string key)
    {
        if (!http.Request.Query.TryGetValue(key, out var values) || values.Count != 1)
        {
            return null;
        }

        return values[0];
    }

    /// <summary>Enforces a scope claim; writes API-003 and returns <see langword="false"/> on miss.</summary>
    public static bool HasScope(HttpContext http, string scope)
    {
        if (http.User.HasClaim("scope", scope))
        {
            return true;
        }

        return false;
    }

    /// <summary>Writes the API-003 problem for a scope miss.</summary>
    public static Task WriteScopeDeniedAsync(HttpContext http) =>
        PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.InsufficientScope());

    /// <summary>
    /// Emits a JSON response with the platform options. <paramref name="payload"/> is already
    /// mask-projected; pass <see langword="null"/> mask to skip projection.
    /// </summary>
    public static IResult Json(object? payload) => Results.Json(payload, PlatformApiJson.Options);

    /// <summary>Applies the field mask to a projected <see cref="JsonObject"/> at <paramref name="path"/>.</summary>
    public static JsonNode? Masked(JsonObject full, string path, FieldMask? mask) =>
        mask is null ? full : PlatformApiJson.ApplyMask(full, path, mask);

    /// <summary>
    /// Builds the contract ProjectSummary (+ detail extensions) as a JsonObject — the single
    /// projection shared by <c>/projects</c> and <c>/queries/{id}/projects</c> so both feeds
    /// emit byte-identical item shape.
    /// </summary>
    public static JsonObject ProjectSummaryJson(
        PlatformFeedStore.FeedRow row,
        IReadOnlyList<string> skills,
        bool detail,
        SourceRegistry sources,
        IReadOnlyList<PlatformFeedStore.AttributeRow>? attributes = null,
        IReadOnlyList<PlatformFeedStore.AttributeRow>? ownerAttributes = null)
    {
        var (currencyIso, placement) = ResolveCurrency(row.SourceId, sources);
        var obj = new JsonObject
        {
            ["projectId"] = CrockfordBase32Id.Encode(row.InternalProjectId),
            ["sourceId"] = row.SourceId,
            ["siteProjectId"] = row.SiteProjectId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["title"] = row.Title,
            ["url"] = row.Url,
            // The row's source canonical-path grammar, so consumers holding no source
            // assemblies can re-verify the URL is canonical rather than a fetch shortcut.
            ["canonicalUrlPattern"] = ResolveUrlPattern(row.SourceId, sources),
            ["publishedAtUtc"] = row.EnrichedAtUtc ?? row.DiscoveredAtUtc,
            ["description"] = row.Description,
            ["categorySlug"] = skills.Count > 0 ? skills[0] : null,
            ["budgetText"] = row.Budget,
            ["budgetMin"] = row.BudgetMin,
            ["budgetMax"] = row.BudgetMax,
            ["currencyIso"] = currencyIso,
            ["currencyPlacement"] = placement,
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
            obj["attributes"] = attributes is null ? null : AttributesJson(attributes);
            obj["ownerAttributes"] = ownerAttributes is null ? null : AttributesJson(ownerAttributes);
        }

        return obj;
    }

    /// <summary>Projects one attribute row list into the contract's lossless shape.</summary>
    private static JsonArray AttributesJson(IReadOnlyList<PlatformFeedStore.AttributeRow> rows) =>
        new([.. rows.Select(r => (JsonNode?)new JsonObject
        {
            ["key"] = r.Key,
            ["section"] = r.Section,
            ["ordinal"] = r.Ordinal,
            ["valueKind"] = r.ValueKind,
            ["rawValue"] = r.RawValue,
            ["normalizedValue"] = r.NormalizedValue,
            ["unit"] = r.Unit,
        })]);

    /// <summary>Resolves display currency from the source descriptor; USD/suffix fallback.</summary>
    private static (string Iso, string Placement) ResolveCurrency(string sourceId, SourceRegistry sources)
    {
        if (SourceId.TryFrom(PlainString.From(sourceId), out var id)
            && sources.TryGet(id, out var descriptor).Value)
        {
            return (descriptor.CurrencyIsoCode.Value,
                descriptor.CurrencyPlacement == CurrencyPlacement.Prefix ? "prefix" : "suffix");
        }

        return ("USD", "suffix");
    }

    /// <summary>
    /// The canonical project-path pattern of the row's source descriptor; the default
    /// <c>/project/{id}-{slug}</c> grammar when the source is unknown to this host.
    /// </summary>
    private static string ResolveUrlPattern(string sourceId, SourceRegistry sources) =>
        SourceId.TryFrom(PlainString.From(sourceId), out var id)
        && sources.TryGet(id, out var descriptor).Value
            ? descriptor.CanonicalProjectUrlPattern.AsPlain().Value
            : CanonicalProjectUrlPattern.DefaultSource.Value;

    private static PlatformApiProblem InvalidPageSizeProblem() =>
        PlatformApiErrors.BadRequest("API-004", "Invalid page size",
            $"{V1ApiRoutes.Query.MaxPageSize} must be an integer between 1 and {PlatformFeedStore.MaxPageSize}.");

    private static PlatformApiProblem InvalidPageTokenProblem() => PlatformApiErrors.InvalidPageToken();

    private static PlatformApiProblem InvalidFilterProblem(IReadOnlyList<PlatformApiErrorInfo> errors) =>
        PlatformApiErrors.InvalidFilter("The filter expression is invalid.", errors);

    private static PlatformApiProblem InvalidFieldMaskProblem(IReadOnlyList<PlatformApiErrorInfo> errors) =>
        PlatformApiErrors.InvalidFieldMask("The fieldMask parameter is invalid.", errors);
}
