using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// A competitor/rival freelancer's file on one monitored site (v4 R3, the <c>performers</c> table).
/// Distinct from <see cref="Owner"/> (the client) — this is who bids AGAINST the user.
/// <para>
/// Identity is <see cref="PerformerKey"/>: the numeric avatar-prefix id on Nafezly (R3.2/D26) and the
/// username on anonymous Mostaql (D37, because Mostaql's numeric id is session-only). It is unique
/// only within <see cref="Source"/>; the composite <c>(Source, PerformerKey)</c> is the storage key,
/// so a Mostaql and a Nafezly performer never collide (R3, §1 isolation I2).
/// </para>
/// </summary>
public sealed class Performer
{
    public required SourceId Source { get; init; }

    /// <summary>Site-local stable key (numeric id for Nafezly, username for Mostaql). Never a global id.</summary>
    public required PerformerKey PerformerKey { get; init; }

    public PlainString DisplayName { get; init; } = PlainString.Empty;

    public HttpUrl? ProfileUrl { get; init; }
    public HttpUrl? AvatarUrl { get; init; }

    public RatingScore? Rating { get; init; }
    public NonNegativeInt? CompletedProjectsCount { get; init; }

    /// <summary>Completion rate (Mostaql catalog exposes this; a distinct signal from hire rate).</summary>
    public PercentageDecimal? CompletionRate { get; init; }

    /// <summary>Live presence text as the site prints it (Mostaql «متصل الآن»); null = absent/offline.</summary>
    public NonEmptyString? LivePresence { get; init; }

    public UtcTimestamp LastSeenAt { get; init; } = UtcTimestamp.Now();
}
