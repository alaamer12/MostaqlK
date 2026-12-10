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
    /// Initializes a <see cref="FieldSpec"/> using raw key/section strings while validating
    /// and exposing typed <see cref="TypedKey"/> and <see cref="TypedSection"/> brands.
    /// </summary>
    /// <param name="Key">Stable field key (e.g. "budget", "project_status", "owner_name").</param>
    /// <param name="Section">Section id the field belongs to (e.g. "summary", "project", "owner").</param>
    /// <param name="Order">Render position within the source, lower first.</param>
    /// <param name="LabelAr">The row's Arabic label, supplied by the source that owns the field (or resolved via <paramref name="LabelKey"/> when omitted). Null on a structural key (title/description/skills/attachments), which the renderer never walks.</param>
    /// <param name="Resolve">Reads the display string for this field off the project, or null when the project carries nothing for it (the row is then omitted, never blank).</param>
    /// <param name="IsMoney">Marks a currency figure so the host can isolate it LTR — data, because the shared renderer has no business knowing which key happens to be money.</param>
    /// <param name="RequiresExecutorInfo">Skips the row on a source whose capabilities lack executor info. Replaces the renderer's old hardcoded <c>key == "executor_name"</c> branch.</param>
    /// <param name="RequiredCapability">Optional capability required for this field to render or populate.</param>
    /// <param name="LabelKey">Optional dictionary <see cref="Types.Brands.LabelKey"/> used for multi-language label resolution.</param>
    public FieldSpec(
        string Key,
        string Section,
        int Order,
        string? LabelAr = null,
        Func<ProjectDetails, string?>? Resolve = null,
        bool IsMoney = false,
        bool RequiresExecutorInfo = false,
        CapabilityId? RequiredCapability = null,
        LabelKey? LabelKey = null)
    {
        TypedKey = FieldKey.From(PlainString.From(Key));
        TypedSection = SectionKey.From(PlainString.From(Section));
        this.Key = TypedKey.ToString();
        this.Section = TypedSection.ToString();
        this.Order = Order;
        this.LabelKey = LabelKey;
        this.LabelAr = LabelAr ?? (LabelKey is { } labelKey
            ? LanguageDictionaryService.Default.ResolveLabel(labelKey, LanguageTag.Arabic)
            : null);
        this.Resolve = Resolve;
        this.IsMoney = IsMoney;
        this.RequiresExecutorInfo = RequiresExecutorInfo;
        this.RequiredCapability = RequiredCapability;
    }

    /// <summary>
    /// Initializes a <see cref="FieldSpec"/> using typed <see cref="FieldKey"/>,
    /// <see cref="SectionKey"/>, and optional <see cref="Types.Brands.LabelKey"/> brands.
    /// </summary>
    public FieldSpec(
        FieldKey key,
        SectionKey section,
        int order,
        LabelKey? labelKey = null,
        Func<ProjectDetails, string?>? resolve = null,
        bool isMoney = false,
        bool requiresExecutorInfo = false,
        CapabilityId? requiredCapability = null,
        string? labelAr = null)
        : this(
            key.ToString(),
            section.ToString(),
            order,
            labelAr,
            resolve,
            isMoney,
            requiresExecutorInfo,
            requiredCapability,
            labelKey)
    {
    }

    /// <summary>Stable field key string (e.g. "budget", "project_status", "owner_name").</summary>
    public string Key { get; init; }

    /// <summary>Section id string the field belongs to (e.g. "summary", "project", "owner").</summary>
    public string Section { get; init; }

    /// <summary>Branded field identifier.</summary>
    public FieldKey TypedKey { get; init; }

    /// <summary>Branded section identifier.</summary>
    public SectionKey TypedSection { get; init; }

    /// <summary>Render position within the source, lower first.</summary>
    public int Order { get; init; }

    /// <summary>Optional dictionary key resolving localized field labels.</summary>
    public LabelKey? LabelKey { get; init; }

    /// <summary>The row's Arabic label, supplied explicitly or resolved via <see cref="LabelKey"/>. Null on structural keys.</summary>
    public string? LabelAr { get; init; }

    /// <summary>Reads the display string for this field off the project, or null when absent.</summary>
    public Func<ProjectDetails, string?>? Resolve { get; init; }

    /// <summary>Marks a currency figure so the host can isolate it LTR.</summary>
    public bool IsMoney { get; init; }

    /// <summary>Skips the row on a source whose capabilities lack executor info.</summary>
    public bool RequiresExecutorInfo { get; init; }

    /// <summary>Optional capability required for this field to render or populate.</summary>
    public CapabilityId? RequiredCapability { get; init; }

    /// <summary>
    /// Resolves the localized label for <paramref name="language"/> through
    /// <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>),
    /// falling back to <see cref="LabelAr"/> or <see cref="Key"/> when <see cref="LabelKey"/> is unset.
    /// </summary>
    public string ResolveLabel(LanguageTag language, LanguageDictionaryService? dictionary = null)
    {
        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        if (LabelKey is { } labelKey)
        {
            return service.ResolveLabel(labelKey, language);
        }

        return LabelAr ?? Key;
    }
}
