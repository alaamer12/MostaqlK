using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Error factory for <see cref="IPollService"/> failures. Codes use the "POLL" domain
/// (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class PollErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError ListingFetchFailed(Exception cause) => new(
        Code: Text("POLL-001"),
        InternalMessage: Text($"Failed to fetch listing page: {cause.Message}"),
        ExternalMessage: Text("تعذر تحديث قائمة المشاريع."),
        FixMessage: Text("سيتم إعادة المحاولة عند دورة الفحص التالية."),
        Cause: cause);

    public static DomainError PollCancelled() => new(
        Code: Text("POLL-002"),
        InternalMessage: Text("Poll cycle was cancelled."),
        ExternalMessage: Text("تم إيقاف الفحص."));
}
