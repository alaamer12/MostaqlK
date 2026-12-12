using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded snake_case identifier for a project or owner schema field
/// (<c>^[a-z][a-z0-9_]*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(FieldKeyJsonConverter))]
public readonly partial record struct FieldKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("field key"));
    private readonly LowercaseString _primitive;

    private FieldKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static FieldKey Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Project title field (<c>"title"</c>).</summary>
    public static FieldKey Title { get; } = Known(PlainString.From("title"));

    /// <summary>Project description body field (<c>"description"</c>).</summary>
    public static FieldKey Description { get; } = Known(PlainString.From("description"));

    /// <summary>Project lifecycle status field (<c>"project_status"</c>).</summary>
    public static FieldKey ProjectStatus { get; } = Known(PlainString.From("project_status"));

    /// <summary>Project publication timestamp/label field (<c>"published_date"</c>).</summary>
    public static FieldKey PublishedDate { get; } = Known(PlainString.From("published_date"));

    /// <summary>Project contract type field (<c>"project_type"</c>).</summary>
    public static FieldKey ProjectType { get; } = Known(PlainString.From("project_type"));

    /// <summary>Project budget field (<c>"budget"</c>).</summary>
    public static FieldKey Budget { get; } = Known(PlainString.From("budget"));

    /// <summary>Recurring project renewal period field (<c>"renewal_period"</c>).</summary>
    public static FieldKey RenewalPeriod { get; } = Known(PlainString.From("renewal_period"));

    /// <summary>Project delivery duration field (<c>"duration"</c>).</summary>
    public static FieldKey Duration { get; } = Known(PlainString.From("duration"));

    /// <summary>Submitted proposal count field (<c>"proposal_count"</c>).</summary>
    public static FieldKey ProposalCount { get; } = Known(PlainString.From("proposal_count"));

    /// <summary>Required skills tag collection field (<c>"skills"</c>).</summary>
    public static FieldKey Skills { get; } = Known(PlainString.From("skills"));

    /// <summary>Brief attachments collection field (<c>"attachments"</c>).</summary>
    public static FieldKey Attachments { get; } = Known(PlainString.From("attachments"));

    /// <summary>Project owner display name field (<c>"owner_name"</c>).</summary>
    public static FieldKey OwnerName { get; } = Known(PlainString.From("owner_name"));

    /// <summary>Owner registration date field (<c>"registration_date"</c>).</summary>
    public static FieldKey RegistrationDate { get; } = Known(PlainString.From("registration_date"));

    /// <summary>Owner hiring rate percentage field (<c>"hire_rate"</c>).</summary>
    public static FieldKey HireRate { get; } = Known(PlainString.From("hire_rate"));

    /// <summary>Owner open projects count field (<c>"open_projects_count"</c>).</summary>
    public static FieldKey OpenProjectsCount { get; } = Known(PlainString.From("open_projects_count"));

    /// <summary>Owner in-progress projects count field (<c>"in_progress_count"</c>).</summary>
    public static FieldKey InProgressCount { get; } = Known(PlainString.From("in_progress_count"));

    /// <summary>Owner ongoing conversations count field (<c>"ongoing_conversations"</c>).</summary>
    public static FieldKey OngoingConversations { get; } = Known(PlainString.From("ongoing_conversations"));

    /// <summary>Awarded executor display name field (<c>"executor_name"</c>).</summary>
    public static FieldKey ExecutorName { get; } = Known(PlainString.From("executor_name"));

    /// <summary>All 18 canonical standard fields in schema-map order.</summary>
    public static IReadOnlyList<FieldKey> AllStandardFields { get; } =
    [
        Title,
        Description,
        ProjectStatus,
        PublishedDate,
        ProjectType,
        Budget,
        RenewalPeriod,
        Duration,
        ProposalCount,
        Skills,
        Attachments,
        OwnerName,
        RegistrationDate,
        HireRate,
        OpenProjectsCount,
        InProgressCount,
        OngoingConversations,
        ExecutorName,
    ];

    /// <summary>Creates a validated <see cref="FieldKey"/> from <paramref name="input"/>.</summary>
    public static FieldKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="FieldKey"/>.</summary>
    public static bool TryFrom(PlainString input, out FieldKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new FieldKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FieldKey"/> as a flat JSON string.</summary>
public sealed class FieldKeyJsonConverter : CanonicalBrandJsonConverter<FieldKey>
{
    /// <inheritdoc />
    protected override FieldKey ParseFromJson(PlainString raw) => FieldKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FieldKey value) => value.AsPlain();
}
