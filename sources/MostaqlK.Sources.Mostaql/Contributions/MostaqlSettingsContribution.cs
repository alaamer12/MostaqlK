using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Contributions;

/// <summary>
/// Mostaql's module-local settings keys. Deliberately absent from the shared <c>SettingsKeys</c>
/// table: a source's own preference names belong to the module (contract §10).
/// </summary>
public static class MostaqlSettingsKeys
{
    /// <summary>
    /// The WAF token bootstrap's kill switch (v4 D54). Named in the module, read by the module.
    /// The literal lives HERE rather than on the provider so the headless suite can reference the
    /// key without linking a type that reaches for the interaction log.
    /// </summary>
    public const string WafBootstrapEnabled = "mostaql_waf_bootstrap_enabled";
}

/// <summary>
/// The one row mostaql contributes: the switch that decides whether the app may pass an AWS WAF
/// JavaScript challenge at all. It is a row rather than a constant because D54 made it the owner's
/// shipped default WITH a switch available — a decision that can be reversed from Settings without a
/// build is the difference between a policy and an accident.
/// </summary>
public sealed class MostaqlSettingsContribution : ISourceSettingsContribution
{
    /// <summary>The module's own section key; its header row supplies the Arabic caption.</summary>
    public const string SectionKey = "mostaql";

    public SourceId Source => MostaqlSource.Instance.Id;

    public IReadOnlyList<SettingsDescriptor> Adds =>
    [
        new(SettingKey.From(PlainString.From("mostaql-section-header")), SettingsShape.SectionHeader, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("إعدادات مستقل")), NonEmptyString.From(PlainString.From(SectionKey)), NonNegativeInt.From(PlainInt.From(12))),
        new(SettingKey.From(PlainString.From(MostaqlSettingsKeys.WafBootstrapEnabled)), SettingsShape.Toggle, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("تجاوز فحص الحماية تلقائيًا")), NonEmptyString.From(PlainString.From(SectionKey)), NonNegativeInt.From(PlainInt.From(20)))
        {
            // The hint states what the switch does rather than how clever the code is: this row is
            // read by a person deciding whether their app should open a browser engine on their
            // machine to satisfy a bot check.
            HintAr = NonEmptyString.From(PlainString.From("يفتح نافذة داخلية لمرة واحدة للحصول على رمز التجاوز عندما يحجب الموقع الصفحة — مغلقه يعني أن صفحات الملف الشخصي ستبقى محجوبة")),
            Value = SettingsValueKind.Bool,
            // D54: the owner ruled this ON by default, against the recommended default-off.
            DefaultLiteral = PlainString.From("true"),
            AutomationId = PlainString.From("Settings_MostaqlWafToggle"),
            AutomationIdMobile = NonEmptyString.From(PlainString.From("Settings_Mobile_MostaqlWafToggle")),
            // Both mobile platforms ship a real mint (AndroidWebViewTokenMint /
            // IosWebViewTokenMint); the catalog still hides the row wherever no mint is wired
            // (e.g. a desktop host without WebView2) instead of offering a dead control.
            VisibilityFlag = PlainString.From("HasTokenMint"),
        },
    ];

    public IReadOnlyList<SettingsDescriptorPatch> Overrides => [];
}
