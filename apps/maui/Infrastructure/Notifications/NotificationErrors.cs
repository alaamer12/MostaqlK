using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Error factory for notification delivery failures. Reuses the "UI" domain since
/// toast delivery is a user-facing concern (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class NotificationErrors
{
    public static DomainError ToastDeliveryFailed(Exception cause) => new(
        Code: NonEmptyString.From(PlainString.From("UI-001")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Failed to deliver Windows toast: {cause.Message}")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر إرسال إشعار.")),
        Cause: cause);
}
