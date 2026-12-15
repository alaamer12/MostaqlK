using MostaqlK.Core;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline.DiffEngine;

/// <summary>
/// Error factory for diff-engine failures. Codes use the "DIFF" domain
/// (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class DiffErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError KnownStateUnavailable(Exception cause)
    {
        // A schema mismatch is not a "cannot compare" problem - the database itself is
        // unreadable by this build. Surface the real cause instead of the generic message,
        // which previously sent users hunting through the diff pipeline for a DB issue.
        for (var ex = cause; ex is not null; ex = ex.InnerException)
        {
            if (ex is DatabaseSchemaException)
            {
                return new DomainError(
                    Code: Text("DIFF-002"),
                    InternalMessage: Text($"Known-state unavailable: database schema mismatch - {cause.Message}"),
                    ExternalMessage: Text("قاعدة البيانات غير متوافقة مع هذا الإصدار من التطبيق."),
                    FixMessage: Text("حدّث التطبيق إلى أحدث إصدار، أو انقل ملفات mostaqlk*.db جانباً ثم أعد تشغيل التطبيق."),
                    Cause: cause);
            }
        }

        return new DomainError(
            Code: Text("DIFF-001"),
            InternalMessage: Text($"Failed to load known-state for diffing: {cause.Message}"),
            ExternalMessage: Text("تعذر مقارنة المشاريع الجديدة بالمشاريع المعروفة."),
            Cause: cause);
    }
}
