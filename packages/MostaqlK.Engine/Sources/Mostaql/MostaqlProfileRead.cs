using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Sources.Mostaql.Parsing;
using MostaqlK.Types.Brands;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Reads the user's own Mostaql profile (v4 R1.4 / R2.8), which is the surface that finally makes the
/// token bootstrap do something: <c>/u/{username}</c> answers 202 to a plain client and 200 with real
/// content to one carrying a minted token, and <see cref="MostaqlFetcher"/> is the half that already
/// knows how to ask for one.
/// <para>
/// One page, one request. The four-page read in §4.8 belongs to Nafezly's layout, not Mostaql's, and
/// inflating it here would spend quota on pages whose fields are on this one.
/// </para>
/// <para>
/// Expiry is classified from the body the read already paid for, via <see cref="MostaqlSessionSignal"/>,
/// rather than by firing the probe as a second request. The probe answers «is the session alive» for the
/// page; this answers «why did the crawl not produce a profile», and both must not disagree, so they
/// share one signal class instead of two thresholds.
/// </para>
/// </summary>
public sealed class MostaqlProfileRead : ISourceProfileRead
{
    private readonly MostaqlFetcher _fetcher;
    private readonly IUserProfileRepository _profiles;

    public MostaqlProfileRead(MostaqlFetcher fetcher, IUserProfileRepository profiles)
    {
        _fetcher = fetcher;
        _profiles = profiles;
    }

    public SourceId Source => MostaqlSource.Instance.Id;

    public async Task<ProfileReadResult?> ReadOwnProfileAsync(CancellationToken cancellationToken = default)
    {
        // The stored username IS the identity the page is read as. Without it there is nothing to
        // crawl, and that is a different fact from a crawl that failed — so it returns null and writes
        // no row, rather than inventing an ErrorKind the R2.8 enum does not have.
        var stored = await _profiles.GetAsync(Source, cancellationToken);
        var username = stored.IsOk ? stored.Value?.Username : null;
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var url = MostaqlProfileRoute.For(username);
        if (url is null)
        {
            return null;
        }
        var fetched = await _fetcher.GetStringAsync(url, cancellationToken);
        if (fetched.IsError)
        {
            return Failure(fetched.Error, url);
        }

        var body = fetched.Value;
        var bytes = System.Text.Encoding.UTF8.GetByteCount(body);

        // A logged-out Mostaql session is HTTP 200 carrying the SPA shell, so the status line cannot
        // tell a dead cookie from an empty profile (§3, D10). The body can.
        if (MostaqlSessionSignal.Classify(body) == SessionProbeState.Expired)
        {
            return new ProfileReadResult(false, Empty, "session_expired", 200, bytes, PagesRead: 1);
        }

        Dictionary<string, string?> fields;
        try
        {
            fields = MostaqlProfileParser.Parse(body);
        }
        catch (ParseException)
        {
            return new ProfileReadResult(false, Empty, "parse_empty", 200, bytes, PagesRead: 1);
        }

        if (fields.Count == 0)
        {
            return new ProfileReadResult(false, Empty, "parse_empty", 200, bytes, PagesRead: 1);
        }

        return new ProfileReadResult(true, fields, null, 200, bytes, PagesRead: 1);
    }

    private static readonly IReadOnlyDictionary<string, string?> Empty =
        new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>
    /// Maps the fetcher's typed error onto one of R2.8's five kinds. The distinction that matters is
    /// <c>waf_challenge</c> versus <c>network</c>: the first means the bootstrap is off or failing and is
    /// actionable from Settings, the second means nothing about the account. D33's point is that a
    /// challenge recorded as a network blip becomes an unexplainable empty profile.
    /// </summary>
    private static ProfileReadResult Failure(DomainError error, string url)
    {
        var kind = error.Code switch
        {
            HttpErrors.WafChallengeCode => "waf_challenge",
            HttpErrors.NotFoundCode => "not_found",
            _ => "network",
        };

        InteractionLogger.Mark("Mostaql.ProfileRead", kind, new { error = error.Code });
        return new ProfileReadResult(false, Empty, kind, HttpStatus: null, BodyBytes: null, PagesRead: 1);
    }
}
