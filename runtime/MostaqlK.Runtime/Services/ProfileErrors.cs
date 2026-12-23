using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Error codes for the profile surface (v4). Codes are constants here, per
/// <c>docs/architecture/error-architecture.md</c>: the module owns its own prefix, and
/// <c>PROF-*</c> is not claimed anywhere else.
/// </summary>
public static class ProfileErrors
{
    public const string AvatarSourceMissingCode = "PROF-001";
    public const string AvatarCopyFailedCode = "PROF-002";
    public const string AvatarDeleteFailedCode = "PROF-003";
    public const string ProfileCrawlFailedCode = "PROF-004";

    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    /// <summary>The picked file is gone or was never a path. Nothing was written; the old photo stands.</summary>
    public static DomainError AvatarSourceMissing(FilePathBrand? pickedFilePath) => new(
        Code: Text(AvatarSourceMissingCode),
        InternalMessage: Text($"Avatar source file not found: '{pickedFilePath?.ToString() ?? "(null)"}'"),
        ExternalMessage: Text("لم يجد التطبيق الصورة التي اخترتها."),
        FixMessage: Text("اختر ملفًا موجودًا على هذا الجهاز؛ الصورة الحالية لم تتغيّر."),
        Cause: null);

    /// <summary>Copying into the per-source slot failed (disk, permissions, or a cancel mid-write).</summary>
    public static DomainError AvatarCopyFailed(SourceId source, PlainString reason) => new(
        Code: Text(AvatarCopyFailedCode),
        InternalMessage: Text($"Failed to store the avatar for source '{source.ToString()}': {reason.Value}"),
        ExternalMessage: Text("تعذّر حفظ الصورة."),
        FixMessage: Text("الصورة الحالية لم تتغيّر؛ أعد المحاولة أو اختر ملفًا أصغر."),
        Cause: null);

    /// <summary>The on-demand own-profile crawl threw before it could record a snapshot row.</summary>
    public static DomainError ProfileCrawlFailed(SourceId source, Exception cause) => new(
        Code: Text(ProfileCrawlFailedCode),
        InternalMessage: Text($"Own-profile crawl failed for source '{source}': {cause.Message}"),
        ExternalMessage: Text("تعذّرت مزامنة الملف من المنصة."),
        FixMessage: Text("أعد المحاولة بعد قليل؛ تبقى آخر قراءة ناجحة معروضة."),
        Cause: cause);

    /// <summary>Removing the slot failed, so the picture will still show even though the user asked for none.</summary>
    public static DomainError AvatarDeleteFailed(SourceId source, PlainString reason) => new(
        Code: Text(AvatarDeleteFailedCode),
        InternalMessage: Text($"Failed to delete the avatar for source '{source.ToString()}': {reason.Value}"),
        ExternalMessage: Text("تعذّر حذف الصورة."),
        FixMessage: Text("قد تبقى الصورة القديمة ظاهرة حتى يُسمح للتطبيق بالحذف."),
        Cause: null);
}
