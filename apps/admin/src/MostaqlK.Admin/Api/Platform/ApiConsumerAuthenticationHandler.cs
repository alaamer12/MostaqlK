using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>Scheme name for Platform API consumer-key authentication.</summary>
public static class ApiConsumerAuthentication
{
    public const string SchemeName = "ApiConsumer";
    public const string ApiKeyHeader = "X-Api-Key";
}

/// <summary>
/// Authenticates Platform API v1 requests via <c>X-Api-Key</c> (or
/// <c>Authorization: Bearer</c>) against the <c>api_consumers</c> registry. Completely
/// isolated from the <c>"Administrator"</c> cookie scheme — a consumer key never satisfies
/// admin policies and an admin cookie never satisfies consumer scopes (OWASP API5/BFLA).
/// </summary>
public sealed class ApiConsumerAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiConsumerStore store)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <inheritdoc />
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = ReadKey();
        if (string.IsNullOrEmpty(key))
        {
            return AuthenticateResult.NoResult();
        }

        var consumer = await store.AuthenticateAsync(key, Context.RequestAborted).ConfigureAwait(false);
        if (consumer is null)
        {
            return AuthenticateResult.Fail("Invalid or revoked consumer key.");
        }

        Context.Items[ApiConsumerContext.ItemsKey] = consumer;
        var principal = ApiConsumerPrincipal.Create(consumer);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    private string? ReadKey()
    {
        if (Request.Headers.TryGetValue(ApiConsumerAuthentication.ApiKeyHeader, out var headerValues))
        {
            var value = headerValues.ToString().Trim();
            if (value.Length > 0)
            {
                return value;
            }
        }

        var authorization = Request.Headers.Authorization.ToString();
        const string bearerPrefix = "Bearer ";
        return authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[bearerPrefix.Length..].Trim()
            : null;
    }
}
