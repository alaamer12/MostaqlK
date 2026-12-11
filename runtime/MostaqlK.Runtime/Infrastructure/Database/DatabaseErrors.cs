using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Error factory for SQLite access failures. Codes use the "DB" domain
/// (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class DatabaseErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError ConnectionFailed(Exception cause) => new(
        Code: Text("DB-001"),
        InternalMessage: Text($"Failed to open SQLite connection: {cause.Message}"),
        ExternalMessage: Text("تعذر الوصول إلى قاعدة البيانات المحلية."),
        Cause: cause);

    public static DomainError QueryFailed(PlainString operation, Exception cause) => new(
        Code: Text("DB-002"),
        InternalMessage: Text($"Query '{operation}' failed: {cause.Message}"),
        ExternalMessage: Text("حدث خطأ أثناء الوصول إلى البيانات المحفوظة."),
        Cause: cause);

    public static DomainError CommandFailed(PlainString operation, Exception cause) => new(
        Code: Text("DB-004"),
        InternalMessage: Text($"Command '{operation}' failed: {cause.Message}"),
        ExternalMessage: Text("تعذر تنفيذ الأمر في قاعدة البيانات."),
        Cause: cause);

    public static DomainError SchemaInvalid(PlainString details) => new(
        Code: Text("DB-003"),
        InternalMessage: Text($"Database schema is invalid or out of date: {details}"),
        ExternalMessage: Text("قاعدة البيانات غير متوافقة مع هذا الإصدار من التطبيق."));

    internal static DatabaseSchemaException SchemaVersionMismatch(PlainLong currentVersion, PlainInt expectedVersion) =>
        new($"Database schema version {currentVersion.Value} does not match the version expected " +
            $"by this build ({expectedVersion.Value}) and no migration path exists yet.");
}
