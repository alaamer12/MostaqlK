using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded snake_case identifier for a project or owner schema field
/// (<c>^[a-z][a-z0-9_]*$</c>).
/// </summary>
[JsonConverter(typeof(FieldKeyJsonConverter))]
public readonly partial record struct FieldKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>The normalized snake_case field identifier.</summary>
    public string Value { get; }

    private FieldKey(string value) => Value = value;

    /// <summary>Project title field (<c>"title"</c>).</summary>
    public static FieldKey Title { get; } = new("title");

    /// <summary>Project description body field (<c>"description"</c>).</summary>
    public static FieldKey Description { get; } = new("description");

    /// <summary>Project lifecycle status field (<c>"project_status"</c>).</summary>
    public static FieldKey ProjectStatus { get; } = new("project_status");

    /// <summary>Project publication timestamp/label field (<c>"published_date"</c>).</summary>
    public static FieldKey PublishedDate { get; } = new("published_date");

    /// <summary>Project contract type field (<c>"project_type"</c>).</summary>
    public static FieldKey ProjectType { get; } = new("project_type");

    /// <summary>Project budget field (<c>"budget"</c>).</summary>
    public static FieldKey Budget { get; } = new("budget");

    /// <summary>Recurring project renewal period field (<c>"renewal_period"</c>).</summary>
    public static FieldKey RenewalPeriod { get; } = new("renewal_period");

    /// <summary>Project delivery duration field (<c>"duration"</c>).</summary>
    public static FieldKey Duration { get; } = new("duration");

    /// <summary>Submitted proposal count field (<c>"proposal_count"</c>).</summary>
    public static FieldKey ProposalCount { get; } = new("proposal_count");

    /// <summary>Required skills tag collection field (<c>"skills"</c>).</summary>
    public static FieldKey Skills { get; } = new("skills");

    /// <summary>Brief attachments collection field (<c>"attachments"</c>).</summary>
    public static FieldKey Attachments { get; } = new("attachments");

    /// <summary>Project owner display name field (<c>"owner_name"</c>).</summary>
    public static FieldKey OwnerName { get; } = new("owner_name");

    /// <summary>Owner registration date field (<c>"registration_date"</c>).</summary>
    public static FieldKey RegistrationDate { get; } = new("registration_date");

    /// <summary>Owner hiring rate percentage field (<c>"hire_rate"</c>).</summary>
    public static FieldKey HireRate { get; } = new("hire_rate");

    /// <summary>Owner open projects count field (<c>"open_projects_count"</c>).</summary>
    public static FieldKey OpenProjectsCount { get; } = new("open_projects_count");

    /// <summary>Owner in-progress projects count field (<c>"in_progress_count"</c>).</summary>
    public static FieldKey InProgressCount { get; } = new("in_progress_count");

    /// <summary>Owner ongoing conversations count field (<c>"ongoing_conversations"</c>).</summary>
    public static FieldKey OngoingConversations { get; } = new("ongoing_conversations");

    /// <summary>Awarded executor display name field (<c>"executor_name"</c>).</summary>
    public static FieldKey ExecutorName { get; } = new("executor_name");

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

    /// <summary>
    /// Creates a validated <see cref="FieldKey"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> if blank or not snake_case.
    /// </summary>
    public static FieldKey From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Field key must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid snake_case field key '{value}'.", nameof(value));
        }

        return new FieldKey(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="FieldKey"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out FieldKey key)
    {
        if (Presence.IsBlank(value))
        {
            key = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            key = default;
            return false;
        }

        key = new FieldKey(normalized);
        return true;
    }

    /// <summary>Returns the canonical field key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="FieldKey"/> as a flat JSON string.
/// </summary>
public sealed class FieldKeyJsonConverter : CanonicalBrandJsonConverter<FieldKey>
{
    /// <inheritdoc />
    protected override FieldKey ParseFromJson(string raw) => FieldKey.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(FieldKey value) => value.ToString();
}
