using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// The client/employer who posted a project, on one of the monitored sites.
/// </summary>
public sealed class Owner
{
    /// <summary>Which monitored site this owner profile belongs to.</summary>
    public SourceId Source { get; set; } = SourceId.LegacyDefaultSource;

    /// <summary>The site-local owner id (parsed or hashed per source), unique only within <see cref="Source"/>.</summary>
    public OwnerId OwnerId { get; set; }

    public PlainString Name { get; set; } = PlainString.Empty;

    public HttpUrl? ProfileUrl { get; set; }

    public HttpUrl? AvatarUrl { get; set; }

    public RatingScore? Rating { get; set; }

    public NonNegativeInt? CompletedProjectsCount { get; set; }
    public PercentageDecimal? HiringRatePercent { get; set; }

    public NonEmptyString? RegisteredAt { get; set; }
    public NonNegativeInt? OpenProjectsCount { get; set; }
    public NonNegativeInt? InProgressProjectsCount { get; set; }
    public NonNegativeInt? OngoingCommunicationsCount { get; set; }
}
