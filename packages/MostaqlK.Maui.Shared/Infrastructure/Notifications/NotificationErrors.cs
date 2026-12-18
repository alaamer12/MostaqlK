using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Error factory for notification delivery failures. Reuses the "UI" domain since
/// toast delivery is a user-facing concern (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class NotificationErrors
{
    public static DomainError ToastDeliveryFailed(Exception cause) =>
        ToastDeliveryFailed(cause, PlainString.From("Windows toast"));

    public static DomainError ToastDeliveryFailed(Exception cause, PlainString backend) => new(
        Code: NonEmptyString.From(PlainString.From("UI-001")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Failed to deliver {backend.Value} notification: {cause.Message}")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر إرسال إشعار.")),
        Cause: cause);
}
