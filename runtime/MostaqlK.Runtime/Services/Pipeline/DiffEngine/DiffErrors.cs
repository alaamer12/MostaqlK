using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline.DiffEngine;

/// <summary>
/// Error factory for diff-engine failures. Codes use the "DIFF" domain
/// (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class DiffErrors
{
    public static DomainError KnownStateUnavailable(Exception cause) => new(
        Code: NonEmptyString.From(PlainString.From("DIFF-001")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Failed to load known-state for diffing: {cause.Message}")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر مقارنة المشاريع الجديدة بالمشاريع المعروفة.")),
        Cause: cause);
}
