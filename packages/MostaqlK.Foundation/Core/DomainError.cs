using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core;

/// <summary>
/// Structured error carried inside a failing <see cref="Result{T}"/>.
/// Every module defines its own error factory (see Errors.cs per module) that produces
/// instances of this type with module-specific <see cref="Code"/> values.
/// </summary>
public sealed record DomainError(
    NonEmptyString Code,
    NonEmptyString InternalMessage,
    NonEmptyString ExternalMessage,
    NonEmptyString? FixMessage = null,
    Exception? Cause = null,
    HttpStatusCodeValue? HttpStatusCode = null)
{
    public override string ToString() => $"[{Code}] {InternalMessage}";

    /// <summary>
    /// One-line, length-bounded "CODE: message" form for persisting the last failure reason on a
    /// row (e.g. <c>projects.enrichment_error</c>). Whitespace is collapsed so the value stays a
    /// single queryable line, and the result is capped so an exception dump cannot bloat the row.
    /// </summary>
    public NonEmptyString PersistenceDetail(PositiveInt? maxLength = null)
    {
        var limit = maxLength?.Value ?? 500;
        var detail = string.Join(' ', $"{Code}: {InternalMessage}".Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var bounded = detail.Length <= limit ? detail : detail[..limit];
        return NonEmptyString.From(PlainString.From(bounded));
    }
}
