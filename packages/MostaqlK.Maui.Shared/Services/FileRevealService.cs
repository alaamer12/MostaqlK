using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Platform;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Static accessor for the platform's <see cref="IFileRevealService"/> implementation.
/// Every platform has a shape (Explorer select / open containing folder), so this is resolved
/// via <see cref="PlatformCapability{T}.Resolve"/> rather than <c>WindowsOnly</c>.
/// </summary>
public static partial class FileRevealService
{
    private static readonly Lazy<IFileRevealService> Instance = new(Create);

    /// <summary>The process-wide file-reveal implementation for the current platform.</summary>
    public static IFileRevealService Current => Instance.Value;

#pragma warning disable S3251 // Deliberate no-op on non-Windows platforms; Platforms/Windows/FileRevealService.Windows.cs supplies the Windows factory.
    static partial void TryCreateWindows(ref IFileRevealService? service);
#pragma warning restore S3251

    private static IFileRevealService Create() =>
        PlatformCapability<IFileRevealService>.Resolve(
            windows: static () =>
            {
                IFileRevealService? service = null;
#pragma warning disable S3251 // Deliberate no-op outside Windows; other platforms resolve their own service below.
                TryCreateWindows(ref service);
#pragma warning restore S3251
                return service ?? new DefaultFileRevealService();
            },
            android: static () => new MobileFileRevealService(),
            ios: static () => new MobileFileRevealService(),
            macCatalyst: static () => new MobileFileRevealService())
        ?? new DefaultFileRevealService();
}

/// <summary>
/// Mobile implementation (Android/iOS/MacCatalyst): there is no "reveal in folder" on mobile, so
/// the attachment is opened with its default handler via <see cref="OpenFileRequest"/>; when no
/// app claims the file type the share sheet (<see cref="ShareFileRequest"/>) is offered instead so
/// the user can still save or open it. Replaces the former <c>file://</c> launcher call, which
/// threw <c>FileUriExposedException</c> on Android API 24+ and never worked on iOS.
/// </summary>
internal sealed class MobileFileRevealService : IFileRevealService
{
    private const string OpenTitle = "فتح المرفق";

    public async Task RevealAsync(FilePathBrand localPath)
    {
        var path = localPath.Primitive.Value;
        var checkpoint = PlainString.From("MobileFileRevealService.RevealAsync");

        if (!File.Exists(path))
        {
            InteractionLogger.Mark(checkpoint, PlainString.From("A"), new { Reason = "file-missing", Path = path });
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest(OpenTitle, new ReadOnlyFile(path))).ConfigureAwait(false);
            InteractionLogger.Mark(checkpoint, PlainString.From("C"), new { Reason = "open-requested", Path = path });
            return;
        }
        catch (Exception ex)
        {
            InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "open-failed-falling-back-to-share", Path = path });
            InteractionLogger.Fault(checkpoint, ex, new { Path = path });
        }

        try
        {
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = OpenTitle,
                File = new ShareFile(path),
            }).ConfigureAwait(false);
            InteractionLogger.Mark(checkpoint, PlainString.From("C"), new { Reason = "share-requested", Path = path });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(checkpoint, ex, new { Reason = "share-failed", Path = path });
        }
    }
}

/// <summary>
/// Cross-platform fallback: opens the file with its default handler via MAUI's <see cref="Launcher"/>.
/// Used on targets without a dedicated file-reveal implementation (and as a last-resort default).
/// </summary>
internal sealed class DefaultFileRevealService : IFileRevealService
{
    public async Task RevealAsync(FilePathBrand localPath)
    {
        var path = localPath.Primitive.Value;
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                File = new Microsoft.Maui.Storage.ReadOnlyFile(path)
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("FileRevealService.OpenFailed"), ex, new { Path = path });
        }
    }
}
