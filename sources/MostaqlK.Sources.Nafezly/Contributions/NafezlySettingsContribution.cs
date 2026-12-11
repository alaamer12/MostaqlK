using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Contributions;

/// <summary>
/// Module-local settings keys for nafezly's contributed section. Deliberately NOT added to the shared
/// <c>SettingsKeys</c> table — a source's own preference names belong to the module (contract §10 hard
/// rule: source constants live in the module, never in <c>Core/Sources</c> defaults).
/// </summary>
public static class NafezlySettingsKeys
{
    /// <summary>Whether the pipeline should keep retrying enrichment that failed on a 403/429.</summary>
    public static SettingKey EnrichmentRetryEnabled { get; } = SettingKey.From(PlainString.From("nafezly_enrichment_retry_enabled"));
}

/// <summary>
/// The descriptor form of the same contribution (settings plugin step 5): nafezly's module-local
/// rows are now ordinary <see cref="SettingsDescriptor"/> data folded in at the
/// <c>{source: nafezly}</c> layer, so they render through the shared <c>SettingsRow</c> unit like
/// every other row and the module never needs a view-model of its own.
/// <para>
/// The section caption is itself a row (<see cref="SettingsShape.SectionHeader"/>) rather than a
/// string the settings page would have to know about — a source that invents a section supplies
/// its header, and the shared code still names no source.
/// </para>
/// <para>
/// The session read-out is TWO mutually exclusive stat rows gated by capability flags, because the
/// wording depends on the source's own capability: contributing both with opposite
/// <see cref="SettingsDescriptor.VisibilityFlag"/>s keeps the choice in data.
/// </para>
/// </summary>
public sealed class NafezlySettingsContribution : ISourceSettingsContribution
{
    /// <summary>The module's own section key; its header row supplies the Arabic caption.</summary>
    public static NonEmptyString SectionKey { get; } = NonEmptyString.From(PlainString.From("nafezly"));

    public SourceId Source => NafezlySource.Instance.Id;

    public IReadOnlyList<SettingsDescriptor> Adds =>
    [
        // Order 12 = this section's rank in the page: right after the platform band (10) and before
        // the actions band (90). A contributed section places itself with data; the shared catalog
        // never has to know nafezly exists.
        new(SettingKey.From(PlainString.From("nafezly-section-header")), SettingsShape.SectionHeader, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("إعدادات نفذلي")), SectionKey, NonNegativeInt.From(PlainInt.From(12))),
        new(NafezlySettingsKeys.EnrichmentRetryEnabled, SettingsShape.Toggle, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("إعادة محاولة الإثراء التلقائي")), SectionKey, NonNegativeInt.From(PlainInt.From(20)))
        {
            HintAr = NonEmptyString.From(PlainString.From("يعيد محاولة إثراء المشاريع التي فشلت بسبب حظر مؤقت (403/429)")),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = PlainString.From("true"),
            AutomationId = PlainString.From("Settings_NafezlyRetryToggle"),
            AutomationIdMobile = NonEmptyString.From(PlainString.From("Settings_Mobile_NafezlyRetryToggle")),
        },
        new(SettingKey.From(PlainString.From("nafezly-session-requires-login")), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("جلسة الإثراء")), SectionKey, NonNegativeInt.From(PlainInt.From(30)))
        {
            HintAr = NonEmptyString.From(PlainString.From("يتطلب تسجيل الدخول لبيانات كاملة")),
            VisibilityFlag = PlainString.From("NeedsSessionForFullEnrichment"),
        },
        new(SettingKey.From(PlainString.From("nafezly-session-anonymous")), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("جلسة الإثراء")), SectionKey, NonNegativeInt.From(PlainInt.From(30)))
        {
            HintAr = NonEmptyString.From(PlainString.From("يعمل بدون تسجيل دخول (بيانات أساسية مجهولة المصدر)")),
            VisibilityFlag = PlainString.From("WorksWithoutSession"),
        },
    ];

    /// <summary>
    /// The owner's acceptance example, made real: nafezly overrides ONLY the cookie row's Arabic.
    /// Shape, bounds, validation, ids and storage stay global, so the row behaves identically on
    /// both platforms and reads "لموقع نفذلي" here while mostaql keeps the shared text.
    /// </summary>
    public IReadOnlyList<SettingsDescriptorPatch> Overrides =>
    [
        new(SettingKey.From(PlainString.From("session-cookie"))) { LabelAr = NonEmptyString.From(PlainString.From("ارفع ملف ال cookies الخاص بك لموقع نفذلي")) },
    ];
}
