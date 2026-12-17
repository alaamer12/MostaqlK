using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// The closed set of row shapes the settings renderer knows how to build. Adding a shape means
/// adding one enum member plus one <c>SettingsRow</c> branch — never a new XAML row in a layout.
/// The catalog of every shape in every state lives in
/// <c>design/surfaces/desktop/pages/settings-shapes.html</c>.
/// </summary>
public enum SettingsShape
{
    Toggle,
    NumericBounded,
    TextEntry,
    EnumPicker,
    CookieEditor,
    // One switch per registered platform, enumerated from the source registry — the row that lets a
    // user switch a platform off without deleting its data. Composite like CookieEditor: several
    // controls in one row, all of them existing units.
    PlatformSwitches,
    ReadOnlyStat,
    ActionButton,
    LinkOut,
    InfoBanner,
    SectionHeader,
    Slider,
    MultiChoiceChips,
    SegmentedButtons,
    FilePicker,
}

/// <summary>The CLR type the row reads/writes through <c>ISettingsRepository</c>.</summary>
public enum SettingsValueKind { Bool, Int, String, Enum }

/// <summary>Which centralized validator runs before a write is queued.</summary>
public enum SettingsValidationKind { None, IntRange, IntMin, EnumIndex, CookieParse }

/// <summary>
/// A default supplied by the source descriptor itself instead of a literal, so a per-platform
/// cadence fact lives in exactly one place (the module) and the VM stops duplicating constants.
/// Only per-platform rows may use it — a system row's default must not depend on which platform
/// happens to be projected (that is why <c>PollIntervalSeconds</c> left this enum with the
/// System/Platform split).
/// </summary>
public enum DefaultFact { None, RequestsPerMinute }

/// <summary>
/// How the row's secondary line is painted. The mockup gives the same slot three meanings
/// (<c>.set-sub</c> neutral, <c>.clamp-note</c> brand, <c>.cookie-ok</c> positive), and which one
/// applies is data the descriptor knows, not something the renderer may infer from the text.
/// </summary>
public enum SettingsHintTone { Muted, Brand, Success }

/// <summary>
/// One settings row, fully self-describing: shape, storage, constraints, Arabic copy,
/// validation message, defaults, AutomationIds for both platforms, and visibility.
/// Descriptors are data — sources add or override them (see <see cref="SettingsDescriptorPatch"/>)
/// and the settings page renders whatever the composed list contains with zero shared-UI edits.
/// </summary>
public sealed record SettingsDescriptor(
    SettingKey Key,
    SettingsShape Shape,
    SettingsScope Scope,
    NonEmptyString LabelAr,
    NonEmptyString Section,
    NonNegativeInt Order)
{
    public NonEmptyString? HintAr { get; init; }
    public NonEmptyString? PlaceholderAr { get; init; }

    /// <summary>Paint of <see cref="HintAr"/> — neutral note, auto-clamp notice, or saved-session success.</summary>
    public SettingsHintTone HintTone { get; init; } = SettingsHintTone.Muted;

    /// <summary>
    /// Text of the row's primary control when it is not the row label: the ActionButton's button,
    /// the LinkOut's link, the FilePicker's browse button, the CookieEditor's upload button.
    /// </summary>
    public NonEmptyString? ActionLabelAr { get; init; }

    /// <summary>Text of the secondary, link-styled control next to the primary one (إلغاء الربط، تغيير…).</summary>
    public NonEmptyString? SecondaryLabelAr { get; init; }

    /// <summary>
    /// <c>AppIconGlyph</c> name for the shapes that carry an icon (a section header's plug/sliders
    /// mark). Data, because which mark a section wears is a design fact the renderer must not own.
    /// </summary>
    public NonEmptyString? IconName { get; init; }

    /// <summary>
    /// AutomationIds for the extra controls a composite shape builds (the cookie editor's paste
    /// entry, save and clear buttons). Keyed by control role, values are the ids the UI tests have
    /// always used — they live here because a composite's control set is descriptor data, and the
    /// renderer must not hardcode either the names or a derivation of them.
    /// </summary>
    public IReadOnlyDictionary<NonEmptyString, NonEmptyString>? ControlAutomationIds { get; init; }

    /// <summary>Unit rendered after a numeric/text value (ثانية، طلب/دقيقة…).</summary>
    public NonEmptyString? UnitAr { get; init; }

    public NonNegativeInt? Min { get; init; }
    public PositiveInt? Max { get; init; }
    public PositiveInt Step { get; init; } = PositiveInt.From(PlainInt.From(1));

    /// <summary>Choices for EnumPicker/SegmentedButtons/MultiChoiceChips (Value + Arabic label).</summary>
    public IReadOnlyList<FilterFacetOption>? Options { get; init; }

    public SettingsValueKind Value { get; init; } = SettingsValueKind.String;
    public SettingsValidationKind Validation { get; init; } = SettingsValidationKind.None;

    /// <summary>Error template; {0}=min, {1}=max, {2}=offending value.</summary>
    public NonEmptyString? ErrorAr { get; init; }

    public PlainString? DefaultLiteral { get; init; }
    public DefaultFact DefaultFrom { get; init; } = DefaultFact.None;

    /// <summary>Windows AutomationId (the UI tests' selectors).</summary>
    public PlainString AutomationId { get; init; } = PlainString.Empty;

    /// <summary>Mobile AutomationId; the two platforms' historical names do not follow one rule.</summary>
    public NonEmptyString? AutomationIdMobile { get; init; }

    public PlainBool Visible { get; init; } = PlainBool.True;

    /// <summary>
    /// Named condition evaluated against the live <see cref="ISourceDescriptor"/>
    /// (e.g. NeedsSessionForFullEnrichment, HasSupervisedFlag, HasCurrencySuffix).
    /// Empty means always visible.
    /// </summary>
    public PlainString VisibilityFlag { get; init; } = PlainString.Empty;

    /// <summary>Render the editable value LTR-isolated (URLs, cookie names, numbers).</summary>
    public PlainBool IsLtr { get; init; }

    /// <summary>
    /// <c>false</c> (the gallery default): the editable value sits in its own hairline field
    /// (<c>settings-shapes.html .num-input</c>). <c>true</c>: the value reads as the row's own bold
    /// text with no field chrome, and the <c>تغيير</c> link focuses it — which is how
    /// <c>settings.html</c> draws the same shape. The shipped page is bare because a bordered
    /// MAUI entry beside a 13px label both fights the typography and adds ~14px to every row.
    /// </summary>
    public PlainBool BareEditor { get; init; }

    public PlainBool IsPassword { get; init; }

    /// <summary>Action/stat rows bind a named command instead of a stored value.</summary>
    public NonEmptyString? CommandName { get; init; }

    /// <summary>
    /// Optional host-surface restriction (e.g. <see cref="AppSurface.Desktop"/> for tray/close
    /// rows). <see langword="null"/> means the setting applies on every host surface.
    /// </summary>
    public AppSurface? OnlyForSurface { get; init; }
}

/// <summary>
/// A partial override of an existing descriptor: only the set fields merge onto the base row,
/// everything else (shape, bounds, ids, validation) stays global. This is how Nafezly changes
/// just the cookie row's Arabic without touching the row's behavior. Contributing a complete
/// <see cref="SettingsDescriptor"/> for the same key instead is a full replace.
/// </summary>
public sealed record SettingsDescriptorPatch(SettingKey Key)
{
    public SettingsShape? Shape { get; init; }
    public SettingsScope? Scope { get; init; }
    public NonEmptyString? LabelAr { get; init; }
    public NonEmptyString? HintAr { get; init; }
    public NonEmptyString? PlaceholderAr { get; init; }
    public SettingsHintTone? HintTone { get; init; }
    public NonEmptyString? ActionLabelAr { get; init; }
    public NonEmptyString? SecondaryLabelAr { get; init; }
    public NonEmptyString? IconName { get; init; }
    public PlainBool? BareEditor { get; init; }
    public IReadOnlyDictionary<NonEmptyString, NonEmptyString>? ControlAutomationIds { get; init; }
    public NonEmptyString? UnitAr { get; init; }
    public NonNegativeInt? Min { get; init; }
    public PositiveInt? Max { get; init; }
    public PositiveInt? Step { get; init; }
    public IReadOnlyList<FilterFacetOption>? Options { get; init; }
    public SettingsValueKind? Value { get; init; }
    public SettingsValidationKind? Validation { get; init; }
    public NonEmptyString? ErrorAr { get; init; }
    public PlainString? DefaultLiteral { get; init; }
    public DefaultFact? DefaultFrom { get; init; }
    public PlainString? AutomationId { get; init; }
    public NonEmptyString? AutomationIdMobile { get; init; }
    public PlainBool? Visible { get; init; }
    public PlainString? VisibilityFlag { get; init; }
    public PlainBool? IsLtr { get; init; }
    public PlainBool? IsPassword { get; init; }
    public NonEmptyString? CommandName { get; init; }
    public NonEmptyString? Section { get; init; }
    public NonNegativeInt? Order { get; init; }

    /// <summary>Field names this patch sets — the catalog uses them to detect two same-specificity
    /// layers touching one field (a collision that must fail loudly, not resolve by order).</summary>
    public IEnumerable<NonEmptyString> SetFields()
    {
        if (Shape is not null) yield return NonEmptyString.From(PlainString.From(nameof(Shape)));
        if (Scope is not null) yield return NonEmptyString.From(PlainString.From(nameof(Scope)));
        if (LabelAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(LabelAr)));
        if (HintAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(HintAr)));
        if (PlaceholderAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(PlaceholderAr)));
        if (HintTone is not null) yield return NonEmptyString.From(PlainString.From(nameof(HintTone)));
        if (ActionLabelAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(ActionLabelAr)));
        if (SecondaryLabelAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(SecondaryLabelAr)));
        if (IconName is not null) yield return NonEmptyString.From(PlainString.From(nameof(IconName)));
        if (BareEditor is not null) yield return NonEmptyString.From(PlainString.From(nameof(BareEditor)));
        if (ControlAutomationIds is not null) yield return NonEmptyString.From(PlainString.From(nameof(ControlAutomationIds)));
        if (UnitAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(UnitAr)));
        if (Min is not null) yield return NonEmptyString.From(PlainString.From(nameof(Min)));
        if (Max is not null) yield return NonEmptyString.From(PlainString.From(nameof(Max)));
        if (Step is not null) yield return NonEmptyString.From(PlainString.From(nameof(Step)));
        if (Options is not null) yield return NonEmptyString.From(PlainString.From(nameof(Options)));
        if (Value is not null) yield return NonEmptyString.From(PlainString.From(nameof(Value)));
        if (Validation is not null) yield return NonEmptyString.From(PlainString.From(nameof(Validation)));
        if (ErrorAr is not null) yield return NonEmptyString.From(PlainString.From(nameof(ErrorAr)));
        if (DefaultLiteral is not null) yield return NonEmptyString.From(PlainString.From(nameof(DefaultLiteral)));
        if (DefaultFrom is not null) yield return NonEmptyString.From(PlainString.From(nameof(DefaultFrom)));
        if (AutomationId is not null) yield return NonEmptyString.From(PlainString.From(nameof(AutomationId)));
        if (AutomationIdMobile is not null) yield return NonEmptyString.From(PlainString.From(nameof(AutomationIdMobile)));
        if (Visible is not null) yield return NonEmptyString.From(PlainString.From(nameof(Visible)));
        if (VisibilityFlag is not null) yield return NonEmptyString.From(PlainString.From(nameof(VisibilityFlag)));
        if (IsLtr is not null) yield return NonEmptyString.From(PlainString.From(nameof(IsLtr)));
        if (IsPassword is not null) yield return NonEmptyString.From(PlainString.From(nameof(IsPassword)));
        if (CommandName is not null) yield return NonEmptyString.From(PlainString.From(nameof(CommandName)));
        if (Section is not null) yield return NonEmptyString.From(PlainString.From(nameof(Section)));
        if (Order is not null) yield return NonEmptyString.From(PlainString.From(nameof(Order)));
    }

    public SettingsDescriptor ApplyTo(SettingsDescriptor baseDescriptor) => baseDescriptor with
    {
        Shape = Shape ?? baseDescriptor.Shape,
        Scope = Scope ?? baseDescriptor.Scope,
        LabelAr = LabelAr ?? baseDescriptor.LabelAr,
        HintAr = HintAr ?? baseDescriptor.HintAr,
        PlaceholderAr = PlaceholderAr ?? baseDescriptor.PlaceholderAr,
        HintTone = HintTone ?? baseDescriptor.HintTone,
        ActionLabelAr = ActionLabelAr ?? baseDescriptor.ActionLabelAr,
        SecondaryLabelAr = SecondaryLabelAr ?? baseDescriptor.SecondaryLabelAr,
        IconName = IconName ?? baseDescriptor.IconName,
        BareEditor = BareEditor ?? baseDescriptor.BareEditor,
        ControlAutomationIds = ControlAutomationIds ?? baseDescriptor.ControlAutomationIds,
        UnitAr = UnitAr ?? baseDescriptor.UnitAr,
        Min = Min ?? baseDescriptor.Min,
        Max = Max ?? baseDescriptor.Max,
        Step = Step ?? baseDescriptor.Step,
        Options = Options ?? baseDescriptor.Options,
        Value = Value ?? baseDescriptor.Value,
        Validation = Validation ?? baseDescriptor.Validation,
        ErrorAr = ErrorAr ?? baseDescriptor.ErrorAr,
        DefaultLiteral = DefaultLiteral ?? baseDescriptor.DefaultLiteral,
        DefaultFrom = DefaultFrom ?? baseDescriptor.DefaultFrom,
        AutomationId = AutomationId ?? baseDescriptor.AutomationId,
        AutomationIdMobile = AutomationIdMobile ?? baseDescriptor.AutomationIdMobile,
        Visible = Visible ?? baseDescriptor.Visible,
        VisibilityFlag = VisibilityFlag ?? baseDescriptor.VisibilityFlag,
        IsLtr = IsLtr ?? baseDescriptor.IsLtr,
        IsPassword = IsPassword ?? baseDescriptor.IsPassword,
        CommandName = CommandName ?? baseDescriptor.CommandName,
        Section = Section ?? baseDescriptor.Section,
        Order = Order ?? baseDescriptor.Order,
    };
}
