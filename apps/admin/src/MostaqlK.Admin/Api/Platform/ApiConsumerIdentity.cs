using System.Security.Claims;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>Scope names grantable to Platform API consumers (contract §8).</summary>
public static class ApiConsumerScopes
{
    public const string ProjectsRead = "projects:read";
    public const string SourcesRead = "sources:read";
    public const string QueriesRead = "queries:read";
    public const string QueriesWrite = "queries:write";
    public const string ConsumersManage = "consumers:manage";
    public const string WebhooksManage = "webhooks:manage";
    public const string FlagsRead = "flags:read";
    public const string AccessRead = "access:read";
    public const string AccessWrite = "access:write";

    /// <summary>All scopes the provisioning CLI accepts.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        ProjectsRead,
        SourcesRead,
        QueriesRead,
        QueriesWrite,
        ConsumersManage,
        WebhooksManage,
        FlagsRead,
        AccessRead,
        AccessWrite,
    };
}

/// <summary>
/// Authenticated Platform API consumer resolved from <c>api_consumers</c> +
/// <c>api_consumer_scopes</c>. Stashed on <see cref="Microsoft.AspNetCore.Http.HttpContext.Items"/>
/// by the authentication handler so rate limiting and audit never re-query the store.
/// </summary>
public sealed record ApiConsumerContext(
    ApiConsumerId ConsumerId,
    NonEmptyString Name,
    IReadOnlySet<string> Scopes,
    PositiveInt RateLimitPerMinute)
{
    /// <summary>HttpContext.Items key for the resolved consumer.</summary>
    public const string ItemsKey = "MostaqlK.PlatformApi.Consumer";

    public PlainBool HasScope(string scope) => PlainBool.From(Scopes.Contains(scope));
}

/// <summary>Builds the <see cref="ClaimsPrincipal"/> for an authenticated consumer.</summary>
public static class ApiConsumerPrincipal
{
    public const string AuthenticationType = "ApiConsumer";

    /// <summary>Creates claims carrying the consumer id, display name, and one claim per scope.</summary>
    public static ClaimsPrincipal Create(ApiConsumerContext consumer)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, consumer.ConsumerId.ToString()),
            new(ClaimTypes.Name, consumer.Name.Value),
            new("consumer_id", consumer.ConsumerId.ToString()),
        };
        foreach (var scope in consumer.Scopes.OrderBy(s => s, StringComparer.Ordinal))
        {
            claims.Add(new Claim("scope", scope));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationType));
    }
}
