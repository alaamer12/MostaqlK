using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// Upwork's project-state vocabulary as module data. Upwork job posts do not carry a persistent
/// Arabic-style state label the way Mostaql/Nafezly do — open jobs simply appear in search and
/// closed/awarded ones drop off or show "Hired". The table records the observed English strings
/// so shared code has no reason to hardcode them.
/// </summary>
public static class UpworkStates
{
    public static NonEmptyString Open { get; } = NonEmptyString.From(PlainString.From("Open"));
    public static NonEmptyString Hired { get; } = NonEmptyString.From(PlainString.From("Hired"));
    public static NonEmptyString Closed { get; } = NonEmptyString.From(PlainString.From("Closed"));

    public static IReadOnlyList<NonEmptyString> All { get; } = [Open, Hired, Closed];
}
