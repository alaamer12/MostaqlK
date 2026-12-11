using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// An attachment/asset linked to a project (e.g. a brief document or reference image),
/// captured when <c>include_assets</c> is enabled.
/// </summary>
public sealed class Asset
{
    public AssetId AssetId { get; set; }

    public SiteProjectId ProjectId { get; set; }

    public PlainString FileName { get; set; } = PlainString.Empty;

    public HttpUrl? Url { get; set; }

    public FilePathBrand? LocalPath { get; set; }

    public ByteSize? SizeBytes { get; set; }

    /// <summary>File extension (e.g. "docx", "pdf"), resolved from data-file-type, an ext badge, or the filename suffix.</summary>
    public FileExtension? Extension { get; set; }

    /// <summary>The original, unresolved href from the source page (kept even when <see cref="Url"/> is nulled out due to <see cref="RequiresAuth"/>).</summary>
    public NonEmptyString? RawUrl { get; set; }

    /// <summary>True when the link actually points at a login/register wall instead of the real file (anonymous session).</summary>
    public PlainBool RequiresAuth { get; set; } = PlainBool.False;

    /// <summary>Human-readable size text as displayed on the page (e.g. "(15.99KB)"), when available.</summary>
    public NonEmptyString? SizeText { get; set; }
}
