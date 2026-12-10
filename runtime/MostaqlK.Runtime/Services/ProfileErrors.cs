using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services;

/// <summary>
/// Error codes for the profile surface (v4). Codes are constants here, per
/// <c>.repertoire/.steering/base/tech/errors-handling.md</c>: the module owns its own prefix, and
/// <c>PROF-*</c> is not claimed anywhere else.
/// </summary>
public static class ProfileErrors
{
    public const string AvatarSourceMissingCode = "PROF-001";
    public const string AvatarCopyFailedCode = "PROF-002";
    public const string AvatarDeleteFailedCode = "PROF-003";

    /// <summary>The picked file is gone or was never a path. Nothing was written; the old photo stands.</summary>
    public static DomainError AvatarSourceMissing(string? pickedFilePath) => new(
        Code: AvatarSourceMissingCode,
        InternalMessage: $"Avatar source file not found: '{pickedFilePath ?? "(null)"}'",
        ExternalMessage: "لم يجد التطبيق الصورة التي اخترتها.",
        FixMessage: "اختر ملفًا موجودًا على هذا الجهاز؛ الصورة الحالية لم تتغيّر.",
        Cause: null);

    /// <summary>Copying into the per-source slot failed (disk, permissions, or a cancel mid-write).</summary>
    public static DomainError AvatarCopyFailed(SourceId source, string reason) => new(
        Code: AvatarCopyFailedCode,
        InternalMessage: $"Failed to store the avatar for source '{source.ToString()}': {reason}",
        ExternalMessage: "تعذّر حفظ الصورة.",
        FixMessage: "الصورة الحالية لم تتغيّر؛ أعد المحاولة أو اختر ملفًا أصغر.",
        Cause: null);

    /// <summary>Removing the slot failed, so the picture will still show even though the user asked for none.</summary>
    public static DomainError AvatarDeleteFailed(SourceId source, string reason) => new(
        Code: AvatarDeleteFailedCode,
        InternalMessage: $"Failed to delete the avatar for source '{source.ToString()}': {reason}",
        ExternalMessage: "تعذّر حذف الصورة.",
        FixMessage: "قد تبقى الصورة القديمة ظاهرة حتى يُسمح للتطبيق بالحذف.",
        Cause: null);
}
