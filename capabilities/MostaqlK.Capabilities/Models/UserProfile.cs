using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// A structured skill or interest tag on <see cref="UserProfile"/>.
/// </summary>
public sealed record ProfileTag(NonEmptyString Slug, NonEmptyString Name);

/// <summary>
/// The user's OWN profile facts on one source (v4 R2.2 "one model, two writers"): the first-run
/// wizard writes it, the profile page edits it, and a scrape fills the same shape (R1.6 — scraped
/// and manual values cannot disagree because they populate this one derived record). Skills and
/// interests are structured records (R2.1), not a query string; <c>SettingsKeys.QueryParams</c> is
/// demoted to a derived output of <c>OnboardingQueryComposer</c>.
/// <para>Per-source by construction (R1.1): there is no merged cross-source profile.</para>
/// </summary>
public sealed record UserProfile
{
    public required SourceId Source { get; init; }

    public NonEmptyString? Username { get; init; }

    /// <summary>Display name shown across chrome, profile and notifications (schema v13 column).</summary>
    public NonEmptyString? DisplayName { get; init; }

    /// <summary>One-line professional headline under the display name.</summary>
    public NonEmptyString? Headline { get; init; }

    /// <summary>Free-text bio paragraph.</summary>
    public NonEmptyString? Bio { get; init; }

    /// <summary>Self-declared target price band, e.g. "25-50" — a thin global-ish fact but stored per source.</summary>
    public NonEmptyString? TargetBand { get; init; }

    public NonEmptyString? Availability { get; init; }
    public DurationDays? UsualSpeedDays { get; init; }

    public IReadOnlyList<ProfileTag> Skills { get; init; } = Array.Empty<ProfileTag>();
    public IReadOnlyList<ProfileTag> Interests { get; init; } = Array.Empty<ProfileTag>();

    /// <summary>R2.6 maturity: the exact canon fields still missing — a key list, never a quality verdict.</summary>
    public IReadOnlyList<ProfileCanonKey> CompletenessMissing { get; init; } = Array.Empty<ProfileCanonKey>();
}
