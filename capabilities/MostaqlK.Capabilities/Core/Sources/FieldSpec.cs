using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Languages;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// One entry of a source's <see cref="ISourceDescriptor.SchemaMap"/>: which parsed field the
/// UI renders, inside which section, in what order, WHAT IT IS CALLED and HOW ITS VALUE IS READ.
/// Pure data — each source seeds the order its details/card UI assumes today, so schema-driven
/// rendering (v3 UI) reproduces the current layout without a single <c>if (source)</c> branch.
/// (backend-ui-contract §1/§8.1)
/// <para>
/// v4 D57 is why the last three parameters exist. Before them, a new rendered field kind needed
/// <c>FieldSpec</c> data **plus** two edits to shared UI — a <c>FieldLabels</c> entry and a
/// <c>ResolveValue</c> case whose <c>_ =&gt; null</c> silently dropped any key someone forgot to
/// register. The label and the retrieval now travel with the field, so the renderer is a pure
/// walker and a source that invents a section or a field changes only its own module.
/// </para>
/// </summary>
public sealed record FieldSpec
{
    /// <summary>
    /// Initializes a <see cref="FieldSpec"/> using typed <see cref="FieldKey"/>,
    /// <see cref="SectionKey"/>, and optional <see cref="Types.Brands.LabelKey"/> brands.
    /// </summary>
    /// <param name="key">Stable field key.</param>
    /// <param name="section">Section id the field belongs to.</param>
    /// <param name="order">Render position within the source, lower first.</param>
    /// <param name="labelKey">Optional dictionary <see cref="Types.Brands.LabelKey"/> used for multi-language label resolution.</param>
    /// <param name="resolve">Reads the display string for this field off the project, or null when the project carries nothing for it (the row is then omitted, never blank).</param>
    /// <param name="isMoney">Marks a currency figure so the host can isolate it LTR — data, because the shared renderer has no business knowing which key happens to be money.</param>
    /// <param name="requiresExecutorInfo">Skips the row on a source whose capabilities lack executor info. Replaces the renderer's old hardcoded <c>key == "executor_name"</c> branch.</param>
    /// <param name="requiredCapability">Optional capability required for this field to render or populate.</param>
    /// <param name="labelAr">The row's Arabic label, supplied by the source that owns the field (or resolved via <paramref name="labelKey"/> when omitted). Null on a structural key (title/description/skills/attachments), which the renderer never walks.</param>
    public FieldSpec(
        FieldKey key,
        SectionKey section,
        NonNegativeInt order,
        LabelKey? labelKey = null,
        Func<ProjectDetails, NonEmptyString?>? resolve = null,
        PlainBool isMoney = default,
        PlainBool requiresExecutorInfo = default,
        CapabilityId? requiredCapability = null,
        NonEmptyString? labelAr = null)
    {
        TypedKey = key;
        TypedSection = section;
        Key = key;
        Section = section;
        Order = order;
        LabelKey = labelKey;
        LabelAr = labelAr ?? (labelKey is { } lk
            && NonEmptyString.TryFrom(LanguageDictionaryService.Default.ResolveLabel(lk, LanguageTag.Arabic), out var resolvedAr)
            ? resolvedAr
            : null);
        Resolve = resolve;
        IsMoney = isMoney;
        RequiresExecutorInfo = requiresExecutorInfo;
        RequiredCapability = requiredCapability;
    }

    /// <summary>Stable field key.</summary>
    public FieldKey Key { get; init; }

    /// <summary>Section id the field belongs to.</summary>
    public SectionKey Section { get; init; }

    /// <summary>Branded field identifier.</summary>
    public FieldKey TypedKey { get; init; }

    /// <summary>Branded section identifier.</summary>
    public SectionKey TypedSection { get; init; }

    /// <summary>Render position within the source, lower first.</summary>
    public NonNegativeInt Order { get; init; }

    /// <summary>Optional dictionary key resolving localized field labels.</summary>
    public LabelKey? LabelKey { get; init; }

    /// <summary>The row's Arabic label, supplied explicitly or resolved via <see cref="LabelKey"/>. Null on structural keys.</summary>
    public NonEmptyString? LabelAr { get; init; }

    /// <summary>Reads the display string for this field off the project, or null when absent.</summary>
    public Func<ProjectDetails, NonEmptyString?>? Resolve { get; init; }

    /// <summary>Marks a currency figure so the host can isolate it LTR.</summary>
    public PlainBool IsMoney { get; init; }

    /// <summary>Skips the row on a source whose capabilities lack executor info.</summary>
    public PlainBool RequiresExecutorInfo { get; init; }

    /// <summary>Optional capability required for this field to render or populate.</summary>
    public CapabilityId? RequiredCapability { get; init; }

    /// <summary>
    /// Resolves the localized label for <paramref name="language"/> through
    /// <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>),
    /// falling back to <see cref="LabelAr"/> or <see cref="Key"/> when <see cref="LabelKey"/> is unset.
    /// </summary>
    public NonEmptyString ResolveLabel(LanguageTag language, LanguageDictionaryService? dictionary = null)
    {
        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        if (LabelKey is { } labelKey
            && NonEmptyString.TryFrom(service.ResolveLabel(labelKey, language), out var resolved))
        {
            return resolved;
        }

        return LabelAr ?? NonEmptyString.From(PlainString.From(Key.ToString()));
    }
}
