namespace MostaqlK.Core;

/// <summary>
/// Structured error carried inside a failing <see cref="Result{T}"/>.
/// Every module defines its own error factory (see Errors.cs per module) that produces
/// instances of this type with module-specific <see cref="Code"/> values.
/// </summary>
public sealed record DomainError(
    string Code,
    string InternalMessage,
    string ExternalMessage,
    string? FixMessage = null,
    Exception? Cause = null,
    int? HttpStatusCode = null)
{
    public override string ToString() => $"[{Code}] {InternalMessage}";

    /// <summary>
    /// One-line, length-bounded "CODE: message" form for persisting the last failure reason on a
    /// row (e.g. <c>projects.enrichment_error</c>). Whitespace is collapsed so the value stays a
    /// single queryable line, and the result is capped so an exception dump cannot bloat the row.
    /// </summary>
    public string PersistenceDetail(int maxLength = 500)
    {
        var detail = string.Join(' ', $"{Code}: {InternalMessage}".Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return detail.Length <= maxLength ? detail : detail[..maxLength];
    }
}
