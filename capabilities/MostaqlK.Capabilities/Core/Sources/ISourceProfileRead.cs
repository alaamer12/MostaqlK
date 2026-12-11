using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// What one own-profile read produced (v4 R2.8). The shapes here exist so the write side can stay
/// source-blind: a module answers with a field dictionary and a reason, and the shared runner decides
/// what becomes a row.
/// <para>
/// A failed read is a normal result, not an error — that is why this is a record and not a
/// <see cref="MostaqlK.Core.Result{T}"/>. <c>Ok=false</c> still deserves its row, because the snapshot
/// table is the evidence trail that tells the profile page <i>why</i> it is showing an old read.
/// Exceptions are reserved for the read not having happened at all (cancellation, a broken
/// dependency), which the caller surfaces through the failure funnel instead.
/// </para>
/// </summary>
/// <param name="Fields">Canon-keyed values, in the same derived shape manual entry produces (R1.6) so
/// the two writers cannot disagree. Never a cookie, a token, or anything the site did not publish.</param>
/// <param name="ErrorKind">One of the five kinds R2.8 names: <c>session_expired</c>,
/// <c>waf_challenge</c>, <c>not_found</c>, <c>network</c>, <c>parse_empty</c>. Null when <c>Ok</c> is true.</param>
/// <param name="HttpStatus">Recorded because it is <b>not</b> the signal — a dead session and a live
/// profile both answer 200 (§3, C19), so the UI must never read this as a verdict.</param>
/// <param name="PagesRead">How many of the pages this source's read spans completed. Mostaql answers in
/// one page; a source that needs four reports four, and a partial read is visible as such.</param>
public sealed record ProfileReadResult(
    PlainBool Ok,
    IReadOnlyDictionary<ProfileCanonKey, PlainString?> Fields,
    ProfileReadErrorKind? ErrorKind,
    HttpStatusCodeValue? HttpStatus,
    ByteSize? BodyBytes,
    PositiveInt? PagesRead)
{
    /// <summary>Nothing to record: the read was not attempted because there was nothing to read it
    /// <i>as</i> (no username or no session stored). Deliberately distinct from a failed attempt, so a
    /// user who has never linked an account is not shown as having a broken crawl.</summary>
    public static ProfileReadResult? NotAttempted => null;

    /// <summary>
    /// The one row this read should produce (v4 R2.8 / D39). Lives on the result rather than inside the
    /// scheduler for two reasons: the mapping is the part that must never be wrong — a failed read that
    /// carries its fields forward would let one bad crawl overwrite a good profile — and it is pure, so
    /// it can be proven against a real SQLite store without dragging the pipeline's fault-reporting
    /// sinks into a headless harness.
    /// <para>
    /// Two invariants the store then relies on: <c>Ok=false</c> stores <b>no</b> fields, and
    /// <c>Ok=true</c> stores <b>no</b> error kind. The repository enforces both again at insert, which
    /// is deliberate redundancy on the side of «a failed crawl overwrites nothing».
    /// </para>
    /// </summary>
    public MostaqlK.Models.ProfileSnapshot ToSnapshot(SourceId source)
    {
        var fieldsJson = Ok.Value && Fields.Count > 0 ? SerializeFields(Fields) : null;
        bool isOk = Ok.Value && fieldsJson is not null;

        return new MostaqlK.Models.ProfileSnapshot(
            Id: default,
            Source: source,
            Ok: PlainBool.From(isOk),
            FieldsJson: fieldsJson is null ? null : PlainString.From(fieldsJson),
            ErrorKind: isOk ? null : (ErrorKind ?? ProfileReadErrorKind.ParseEmpty),
            HttpStatus: HttpStatus,
            BodyBytes: BodyBytes,
            PagesRead: PagesRead is { } pages ? (NonNegativeInt)pages : null,
            CrawledAt: UtcTimestamp.Now());
    }

    /// <summary>Canon-keyed values in the derived shape manual entry produces (R1.6), so the two
    /// writers are indistinguishable to the reader. Arabic text round-trips through escaped JSON.</summary>
    private static string SerializeFields(IReadOnlyDictionary<ProfileCanonKey, PlainString?> fields)
    {
        var raw = new Dictionary<string, string?>(fields.Count, StringComparer.Ordinal);
        foreach (var pair in fields)
        {
            raw[pair.Key.ToString()] = pair.Value?.Value;
        }

        return System.Text.Json.JsonSerializer.Serialize(raw);
    }
}

/// <summary>
/// The per-source seam for reading <b>the user's own</b> profile from the site (v4 R1.4/R2.8 —
/// «we store all data we have get from each cookies-crawling in a table, so if a crawling failed we use
/// the last one passed»).
/// <para>
/// Module-side implementations, resolved by source. Shared code may only ever hold a collection of
/// these and select from it by <see cref="Source"/>, exactly like <c>ISourceDiscovery</c> and
/// <c>ISourceEnrichment</c> — a shared file naming a site is the failure the source-blankness gate
/// already fails the build for, and the reason this seam carries the identity rather than inferring it.
/// </para>
/// <para>
/// Distinct from <c>ISourceSessionProbe</c> on purpose: the probe answers «is the session alive» for the
/// UI at page-open, cheaply, on one URL. This reads the profile itself. A crawl classifies expiry as it
/// goes, from the body it already paid for, rather than making a second request to ask a question the
/// first one answered.
/// </para>
/// </summary>
public interface ISourceProfileRead
{
    public SourceId Source { get; }

    /// <summary>
    /// Read the owner's profile once. Returns a result to record, or null when there was nothing to
    /// read as (no stored identity). Must not throw for a failed site response — that is a row with an
    /// <c>ErrorKind</c>, not an exception.
    /// </summary>
    public Task<ProfileReadResult?> ReadOwnProfileAsync(CancellationToken cancellationToken = default);
}
