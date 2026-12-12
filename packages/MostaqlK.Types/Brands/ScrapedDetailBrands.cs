using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Shared shape rules for the Tier 2 brands describing verbatim text scraped from a source
/// detail page. Scraped attributes are untrusted input: a label that cannot contain a letter
/// (e.g. a bare float latched from the wrong node) is not a status, a name, or a renewal
/// cadence, so creation refuses it instead of letting it leak into storage.
/// </summary>
internal static class ScrapedTextRules
{
    /// <summary>Maximum length for short categorical labels (status, project type, renewal period).</summary>
    internal static readonly PositiveInt LabelMaxLength = PositiveInt.From(PlainInt.From(60));

    /// <summary>Maximum length for longer scraped values (budget range, meta line, person name).</summary>
    internal static readonly PositiveInt TextMaxLength = PositiveInt.From(PlainInt.From(120));

    /// <summary>
    /// Trimmed non-empty, length-capped creation shared by every scraped-text brand.
    /// </summary>
    internal static bool TryParse(PlainString input, PositiveInt maxLength, out NonEmptyString result)
    {
        result = default;
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || nonEmpty.Value.Length > maxLength.Value)
        {
            return false;
        }

        result = nonEmpty;
        return true;
    }

    /// <summary>
    /// <see cref="TryParse(PlainString, int, out NonEmptyString)"/> plus the
    /// label invariant: at least one Unicode letter must be present. Numeric-only or
    /// punctuation-only captures are parser misfires, not site vocabulary.
    /// </summary>
    internal static bool TryParseLabel(PlainString input, PositiveInt maxLength, out NonEmptyString result)
    {
        if (!TryParse(input, maxLength, out result)
            || !result.Value.Any(char.IsLetter))
        {
            result = default;
            return false;
        }

        return true;
    }

    internal static NonEmptyString Parse(PlainString input, PositiveInt maxLength, NonEmptyString label)
    {
        if (!TryParse(input, maxLength, out NonEmptyString result))
        {
            throw new ArgumentException($"Invalid {label} '{input}'.", nameof(input));
        }

        return result;
    }

    internal static NonEmptyString ParseLabel(PlainString input, PositiveInt maxLength, NonEmptyString label)
    {
        if (!TryParseLabel(input, maxLength, out NonEmptyString result))
        {
            throw new ArgumentException($"Invalid {label} '{input}'.", nameof(input));
        }

        return result;
    }
}

/// <summary>
/// Tier 2 verbatim budget range/label scraped from a detail page («$1000.00 - $2500.00»,
/// «25$», «حسب الاتفاق»), built on <see cref="NonEmptyString"/>. Shape-checked only —
/// numeric canonicalization is <c>CanonicalMoney</c>'s job, never this brand's.
/// </summary>
[JsonConverter(typeof(BudgetTextJsonConverter))]
public readonly record struct BudgetText
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("budget text"));
    private readonly NonEmptyString _primitive;
    private BudgetText(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static BudgetText From(PlainString input) =>
        new(ScrapedTextRules.Parse(input, ScrapedTextRules.TextMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out BudgetText budget)
    {
        if (!ScrapedTextRules.TryParse(input, ScrapedTextRules.TextMaxLength, out NonEmptyString nonEmpty))
        {
            budget = default;
            return false;
        }

        budget = new BudgetText(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 verbatim project-status label scraped from a detail page («مفتوح», «Open»),
/// built on <see cref="NonEmptyString"/>. Requires at least one letter — a status is
/// site vocabulary, never a bare number.
/// </summary>
[JsonConverter(typeof(ProjectStatusTextJsonConverter))]
public readonly record struct ProjectStatusText
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("project status"));
    private readonly NonEmptyString _primitive;
    private ProjectStatusText(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static ProjectStatusText From(PlainString input) =>
        new(ScrapedTextRules.ParseLabel(input, ScrapedTextRules.LabelMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out ProjectStatusText status)
    {
        if (!ScrapedTextRules.TryParseLabel(input, ScrapedTextRules.LabelMaxLength, out NonEmptyString nonEmpty))
        {
            status = default;
            return false;
        }

        status = new ProjectStatusText(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 verbatim project-kind label scraped from a detail page (mostaql «نوع المشروع»:
/// «مبلغ ثابت» / «عقد متجدد»), built on <see cref="NonEmptyString"/>. Requires at least
/// one letter — same site-vocabulary invariant as <see cref="ProjectStatusText"/>.
/// </summary>
[JsonConverter(typeof(ProjectTypeTextJsonConverter))]
public readonly record struct ProjectTypeText
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("project type"));
    private readonly NonEmptyString _primitive;
    private ProjectTypeText(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static ProjectTypeText From(PlainString input) =>
        new(ScrapedTextRules.ParseLabel(input, ScrapedTextRules.LabelMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out ProjectTypeText projectType)
    {
        if (!ScrapedTextRules.TryParseLabel(input, ScrapedTextRules.LabelMaxLength, out NonEmptyString nonEmpty))
        {
            projectType = default;
            return false;
        }

        projectType = new ProjectTypeText(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 verbatim renewal-cadence label scraped from a detail page (mostaql «يتجدد كل»:
/// «أسبوع» / «شهر» / «3 أشهر»), built on <see cref="NonEmptyString"/>. Requires at least
/// one letter — a cadence is site vocabulary, never a bare number.
/// </summary>
[JsonConverter(typeof(RenewalPeriodTextJsonConverter))]
public readonly record struct RenewalPeriodText
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("renewal period"));
    private readonly NonEmptyString _primitive;
    private RenewalPeriodText(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static RenewalPeriodText From(PlainString input) =>
        new(ScrapedTextRules.ParseLabel(input, ScrapedTextRules.LabelMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out RenewalPeriodText renewalPeriod)
    {
        if (!ScrapedTextRules.TryParseLabel(input, ScrapedTextRules.LabelMaxLength, out NonEmptyString nonEmpty))
        {
            renewalPeriod = default;
            return false;
        }

        renewalPeriod = new RenewalPeriodText(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 verbatim owner-meta line scraped from a detail page (mostaql owner job title,
/// nafezly owner country), built on <see cref="NonEmptyString"/>. Shape-checked only —
/// the per-source semantic difference is recorded in the parity docs, not encoded here.
/// </summary>
[JsonConverter(typeof(ClientMetaTextJsonConverter))]
public readonly record struct ClientMetaText
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("client meta"));
    private readonly NonEmptyString _primitive;
    private ClientMetaText(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static ClientMetaText From(PlainString input) =>
        new(ScrapedTextRules.Parse(input, ScrapedTextRules.TextMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out ClientMetaText clientMeta)
    {
        if (!ScrapedTextRules.TryParse(input, ScrapedTextRules.TextMaxLength, out NonEmptyString nonEmpty))
        {
            clientMeta = default;
            return false;
        }

        clientMeta = new ClientMetaText(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 display name of a person scraped from a source page (project executor, freelancer
/// performer), built on <see cref="NonEmptyString"/>. Requires at least one letter — a name
/// is never a bare number or punctuation run.
/// </summary>
[JsonConverter(typeof(PersonNameJsonConverter))]
public readonly record struct PersonName
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("person name"));
    private readonly NonEmptyString _primitive;
    private PersonName(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static PersonName From(PlainString input) =>
        new(ScrapedTextRules.ParseLabel(input, ScrapedTextRules.TextMaxLength, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out PersonName personName)
    {
        if (!ScrapedTextRules.TryParseLabel(input, ScrapedTextRules.TextMaxLength, out NonEmptyString nonEmpty))
        {
            personName = default;
            return false;
        }

        personName = new PersonName(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BudgetText"/> as a JSON string.</summary>
public sealed class BudgetTextJsonConverter : CanonicalBrandJsonConverter<BudgetText>
{
    protected override BudgetText ParseFromJson(PlainString raw) => BudgetText.From(raw);
    protected override PlainString ToWire(BudgetText value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ProjectStatusText"/> as a JSON string.</summary>
public sealed class ProjectStatusTextJsonConverter : CanonicalBrandJsonConverter<ProjectStatusText>
{
    protected override ProjectStatusText ParseFromJson(PlainString raw) => ProjectStatusText.From(raw);
    protected override PlainString ToWire(ProjectStatusText value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ProjectTypeText"/> as a JSON string.</summary>
public sealed class ProjectTypeTextJsonConverter : CanonicalBrandJsonConverter<ProjectTypeText>
{
    protected override ProjectTypeText ParseFromJson(PlainString raw) => ProjectTypeText.From(raw);
    protected override PlainString ToWire(ProjectTypeText value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="RenewalPeriodText"/> as a JSON string.</summary>
public sealed class RenewalPeriodTextJsonConverter : CanonicalBrandJsonConverter<RenewalPeriodText>
{
    protected override RenewalPeriodText ParseFromJson(PlainString raw) => RenewalPeriodText.From(raw);
    protected override PlainString ToWire(RenewalPeriodText value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ClientMetaText"/> as a JSON string.</summary>
public sealed class ClientMetaTextJsonConverter : CanonicalBrandJsonConverter<ClientMetaText>
{
    protected override ClientMetaText ParseFromJson(PlainString raw) => ClientMetaText.From(raw);
    protected override PlainString ToWire(ClientMetaText value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="PersonName"/> as a JSON string.</summary>
public sealed class PersonNameJsonConverter : CanonicalBrandJsonConverter<PersonName>
{
    protected override PersonName ParseFromJson(PlainString raw) => PersonName.From(raw);
    protected override PlainString ToWire(PersonName value) => value.Primitive.AsPlain();
}
