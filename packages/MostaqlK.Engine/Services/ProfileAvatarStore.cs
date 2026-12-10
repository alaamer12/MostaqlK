using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services;

/// <summary>
/// The user's own avatar image, kept as ONE FILE PER SOURCE (v4 D22/D23/D52). It is not in the
/// database and not in <c>app_secrets</c>: it is the user's picture, it is not secret, and a blob
/// column would put it outside the first-launch copy set that already protects everything else.
/// </summary>
public interface IProfileAvatarStore
{
    /// <summary>Full path of this source's avatar, or null when the user has never set one there.</summary>
    public string? TryGetPhotoPath(SourceId source);

    /// <summary>
    /// Copies a picked image into this source's slot. The source file is never moved or deleted —
    /// it belongs to whatever app the user picked it from, and this one has no claim on it.
    /// </summary>
    public Task<Result<string>> SetFromLocalFileAsync(SourceId source, string pickedFilePath,
        CancellationToken cancellationToken = default);

    public Result<bool> Clear(SourceId source);
}

/// <inheritdoc cref="IProfileAvatarStore"/>
public sealed class ProfileAvatarStore(string avatarDirectory) : IProfileAvatarStore
{
    private readonly string _avatarDirectory = string.IsNullOrWhiteSpace(avatarDirectory)
        ? throw new ArgumentException("Avatar directory is required.", nameof(avatarDirectory))
        : avatarDirectory;

    /// <summary>
    /// The extension is deliberately not preserved: the slot is one filename per source, so switching
    /// from a .png to a .jpg replaces cleanly instead of leaving two photos that both claim to be
    /// "my avatar". The bytes are copied unchanged, so the image itself is never re-encoded.
    /// </summary>
    private const string FileNameTemplate = "avatar_{0}";

    private string FilePathFor(SourceId source) =>
        Path.Combine(_avatarDirectory, string.Format(FileNameTemplate, source.ToString()) + ".img");

    public string? TryGetPhotoPath(SourceId source)
    {
        var path = FilePathFor(source);
        return File.Exists(path) ? path : null;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Avatar copy failure surfaced as Result.Err")]
    public Task<Result<string>> SetFromLocalFileAsync(SourceId source, string pickedFilePath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pickedFilePath) || !File.Exists(pickedFilePath))
            {
                return Task.FromResult(Result<string>.Err(
                    ProfileErrors.AvatarSourceMissing(pickedFilePath)));
            }

            Directory.CreateDirectory(_avatarDirectory);
            var target = FilePathFor(source);
            var temp = target + ".part";
            // Written to a side name first, then moved over: an interrupted copy cannot leave the rail
            // pointing at half an image.
            File.Copy(pickedFilePath, temp, overwrite: true);
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(target))
            {
                File.Delete(target);
            }

            File.Move(temp, target);
            return Task.FromResult(Result<string>.Ok(target));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return Task.FromResult(Result<string>.Err(
                ProfileErrors.AvatarCopyFailed(source, ex.Message)));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Avatar delete failure surfaced as Result.Err")]
    public Result<bool> Clear(SourceId source)
    {
        try
        {
            var path = FilePathFor(source);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return Result<bool>.Ok(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Err(ProfileErrors.AvatarDeleteFailed(source, ex.Message));
        }
    }
}
