using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Models;

/// <summary>
/// The user's OWN profile facts on one source (v4 R2.2 "one model, two writers"): the first-run
/// wizard writes it, the profile page edits it, and a scrape fills the same shape (R1.6 — scraped
/// and manual values cannot disagree because they populate this one derived record). Skills and
/// interests are structured records (R2.1), not a query string; <c>SettingsKeys.QueryParams</c> is
/// demoted to a derived output of <c>OnboardingQueryComposer</c>.
/// <para>Per-source by construction (R1.1): there is no merged cross-source profile.</para>
/// </summary>
public sealed record ProfileTag(string Slug, string Name);

public sealed record UserProfile
{
    public required SourceId Source { get; init; }

    public string? Username { get; init; }

    /// <summary>Self-declared target price band, e.g. "25-50" — a thin global-ish fact but stored per source.</summary>
    public string? TargetBand { get; init; }

    public string? Availability { get; init; }
    public int? UsualSpeedDays { get; init; }

    public IReadOnlyList<ProfileTag> Skills { get; init; } = Array.Empty<ProfileTag>();
    public IReadOnlyList<ProfileTag> Interests { get; init; } = Array.Empty<ProfileTag>();

    /// <summary>R2.6 maturity: the exact canon fields still missing — a key list, never a quality verdict.</summary>
    public IReadOnlyList<string> CompletenessMissing { get; init; } = Array.Empty<string>();
}
