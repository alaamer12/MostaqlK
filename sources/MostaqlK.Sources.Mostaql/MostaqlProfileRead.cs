using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Sources.Mostaql.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
        var stored = await _profiles.GetAsync(Source, cancellationToken).ConfigureAwait(false);
        var username = stored.IsOk.Value ? stored.Value?.Username : null;
        if (username is not { } nonEmptyUsername)
        {
            return null;
        }

        var url = MostaqlProfileRoute.For(nonEmptyUsername.AsPlain());
        if (url is not { } profileUrl)
        {
            return null;
        }
        var fetched = await _fetcher.GetStringAsync(profileUrl, cancellationToken).ConfigureAwait(false);
        if (fetched.IsError.Value)
        {
            return Failure(fetched.Error);
        }

        var body = fetched.Value;
        var bytes = ByteSize.From(PlainLong.From(System.Text.Encoding.UTF8.GetByteCount(body.Value)));
        var okStatus = HttpStatusCodeValue.From(PlainInt.From(200));
        var onePage = PositiveInt.From(PlainInt.From(1));

        // A logged-out Mostaql session is HTTP 200 carrying the SPA shell, so the status line cannot
        // tell a dead cookie from an empty profile (§3, D10). The body can.
        if (MostaqlSessionSignal.Classify(body) == SessionProbeState.Expired)
        {
            return new ProfileReadResult(PlainBool.False, Empty, ProfileReadErrorKind.SessionExpired, okStatus, bytes, PagesRead: onePage);
        }

        IReadOnlyDictionary<ProfileCanonKey, PlainString?> fields;
        try
        {
            fields = MostaqlProfileParser.Parse(body);
        }
        catch (ParseException)
        {
            return new ProfileReadResult(PlainBool.False, Empty, ProfileReadErrorKind.ParseEmpty, okStatus, bytes, PagesRead: onePage);
        }

        if (fields.Count == 0)
        {
            return new ProfileReadResult(PlainBool.False, Empty, ProfileReadErrorKind.ParseEmpty, okStatus, bytes, PagesRead: onePage);
        }

        return new ProfileReadResult(PlainBool.True, fields, null, okStatus, bytes, PagesRead: onePage);
    }

    private static readonly IReadOnlyDictionary<ProfileCanonKey, PlainString?> Empty =
        new Dictionary<ProfileCanonKey, PlainString?>();

    /// <summary>
    /// Maps the fetcher's typed error onto one of R2.8's five kinds. The distinction that matters is
    /// <c>waf_challenge</c> versus <c>network</c>: the first means the bootstrap is off or failing and is
    /// actionable from Settings, the second means nothing about the account. D33's point is that a
    /// challenge recorded as a network blip becomes an unexplainable empty profile.
    /// </summary>
    private static ProfileReadResult Failure(DomainError error)
    {
        var kind = error.Code == HttpErrors.WafChallengeCode
            ? ProfileReadErrorKind.WafChallenge
            : error.Code == HttpErrors.NotFoundCode
                ? ProfileReadErrorKind.NotFound
                : ProfileReadErrorKind.Network;

        InteractionLogger.Mark(PlainString.From("Mostaql.ProfileRead"), PlainString.From(kind.ToWire().Value), new { error = error.Code.Value });
        return new ProfileReadResult(PlainBool.False, Empty, kind, HttpStatus: null, BodyBytes: null, PagesRead: PositiveInt.From(PlainInt.From(1)));
    }
}
