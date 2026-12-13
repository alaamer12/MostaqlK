using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Parity;

/// <summary>
/// Sample-size guard from the baseline header (<c>sample_guard.min_projects_per_platform</c>).
/// A platform whose observed project count is below this floor cannot support regression
/// judgments; only structural transitions (capability added/removed, drift block) are still
/// evaluated. Default floor in the committed baseline is 100.
/// </summary>
public sealed record ParitySampleGuard(
    NonNegativeInt MinProjectsPerPlatform);

/// <summary>
/// Fidelity classification thresholds from the baseline header
/// (<c>fidelity_thresholds</c>): coverage at or above <see cref="Exact"/> is Exact,
/// coverage at or above <see cref="PartialProxy"/> (but below Exact) is PartialProxy,
/// anything lower is Unsupported.
/// </summary>
public sealed record ParityFidelityThresholds(
    UnitIntervalDouble Exact,
    UnitIntervalDouble PartialProxy);

/// <summary>
/// Platform-level metadata block (<c>meta</c>) of a parity platform entry.
/// </summary>
/// <param name="ProjectCount">Number of projects observed for the platform (the coverage denominator).</param>
/// <param name="DiscoveredMin">Earliest discovery timestamp, or <see langword="null"/> when unsampled.</param>
/// <param name="DiscoveredMax">Latest discovery timestamp, or <see langword="null"/> when unsampled.</param>
/// <param name="Note">Optional free-text note (for example "not scraped locally").</param>
public sealed record ParityPlatformMeta(
    NonNegativeInt ProjectCount,
    UtcInstant? DiscoveredMin,
    UtcInstant? DiscoveredMax,
    NonEmptyString? Note);

/// <summary>
/// Empirical coverage of one capability on one platform
/// (<c>capabilities.{cap}</c> block of schema v1).
/// </summary>
/// <param name="Coverage">Measured coverage ratio in <c>[0,1]</c> (witness_count / project_count).</param>
/// <param name="WitnessCount">Number of projects witnessing the capability.</param>
/// <param name="Fidelity">Empirical fidelity class; <see cref="CapabilityFidelity.Unsupported"/>
/// carries NULL semantics — its <see cref="Coverage"/> value must be ignored, never treated as zero.</param>
/// <param name="SampleOk">Whether the platform sample met the guard when this row was recorded.</param>
public sealed record CapabilityCoverage(
    UnitIntervalDouble Coverage,
    NonNegativeInt WitnessCount,
    CapabilityFidelity Fidelity,
    PlainBool SampleOk);

/// <summary>
/// One counted bucket series inside a <see cref="ParityTaxonomy"/> — for example
/// <c>raw_values</c>, <c>shapes</c>, <c>currencies</c>, or <c>patterns</c>.
/// </summary>
/// <param name="Group">Series group name exactly as it appears on the wire.</param>
/// <param name="Counts">Bucket label to observed count.</param>
public sealed record ParityTaxonomySeries(
    NonEmptyString Group,
    IReadOnlyDictionary<NonEmptyString, NonNegativeLong> Counts);

/// <summary>
/// Value-taxonomy block of a platform (<c>taxonomies.{name}</c>) — the "Values" axis of the
/// parity audit. The taxonomy name is the dictionary key on
/// <see cref="ParityPlatformSnapshot.Taxonomies"/>; the block itself is schema v1's
/// heterogeneous shape kept as a typed view:
/// <list type="bullet">
/// <item><see cref="CanonicalMap"/> mirrors <c>canonical_map</c> (raw value → canonical target).</item>
/// <item><see cref="Series"/> mirrors the counted blocks (<c>raw_values</c>, <c>shapes</c>,
/// <c>currencies</c>, <c>patterns</c>, and flat status maps such as <c>enrichment_status</c>,
/// which round-trip under the synthetic group name <c>"values"</c>).</item>
/// <item><see cref="UnmappedRawValues"/> mirrors <c>unmapped_raw</c>.</item>
/// <item><see cref="NullCount"/>, <see cref="Lossy"/>, <see cref="CrossPlatformComparable"/>,
/// <see cref="UnparseableCount"/>, and <see cref="NumericColumnNonNull"/> mirror the remaining
/// scalar fields when present.</item>
/// </list>
/// </summary>
[JsonConverter(typeof(ParityTaxonomyJsonConverter))]
public sealed record ParityTaxonomy(
    IReadOnlyDictionary<NonEmptyString, NonEmptyString> CanonicalMap,
    IReadOnlyList<ParityTaxonomySeries> Series,
    IReadOnlyList<NonEmptyString> UnmappedRawValues,
    NonNegativeLong? NullCount,
    PlainBool Lossy,
    PlainBool CrossPlatformComparable,
    NonNegativeLong? UnparseableCount,
    NonNegativeLong? NumericColumnNonNull);

/// <summary>
/// Platform-exclusive capability probe (<c>exclusive[]</c> entries). The wire
/// <c>fidelity</c> is kept as text because it is a free-form probe label
/// (<c>Unsupported</c>, <c>Unverified</c>, ...) rather than a measured
/// <see cref="CapabilityFidelity"/>.
/// </summary>
public sealed record ExclusiveCapabilityProbe(
    NonEmptyString Key,
    NonEmptyString Route,
    NonEmptyString Fidelity,
    NonEmptyString? Probe,
    NonNegativeLong? WitnessCount);

/// <summary>
/// One platform block shared by the committed baseline and empirical snapshots:
/// <c>meta</c> + <c>capabilities</c> + <c>taxonomies</c> + <c>exclusive</c>. The platform
/// identity is the key of <see cref="ParityBaselineDocument.Platforms"/> /
/// <see cref="ParitySnapshotDocument.Platforms"/> — schema v1 carries no in-block id.
/// Taxonomy entries are keyed by their wire name (for example <c>project_status</c>).
/// </summary>
public sealed record ParityPlatformSnapshot(
    ParityPlatformMeta Meta,
    IReadOnlyDictionary<CapabilityId, CapabilityCoverage> Capabilities,
    IReadOnlyDictionary<NonEmptyString, ParityTaxonomy> Taxonomies,
    IReadOnlyList<ExclusiveCapabilityProbe> Exclusive);

/// <summary>
/// <c>null_semantics</c> header block: unsupported capabilities record NULL semantics,
/// never zero counts.
/// </summary>
public sealed record ParityNullSemantics(
    NonEmptyString Rule,
    PlainString? UnsupportedValue);

/// <summary>
/// The committed parity baseline document (<c>docs/parity/parity-baseline.json</c>,
/// schema_version 1): header guard/thresholds plus one <see cref="ParityPlatformSnapshot"/>
/// per registered platform.
/// </summary>
public sealed record ParityBaselineDocument(
    NonNegativeInt SchemaVersion,
    UtcInstant? GeneratedAt,
    NonEmptyString? SourceDb,
    ParitySampleGuard SampleGuard,
    ParityFidelityThresholds FidelityThresholds,
    IReadOnlyList<NonEmptyString> Capabilities,
    ParityNullSemantics NullSemantics,
    IReadOnlyDictionary<SourceId, ParityPlatformSnapshot> Platforms);

/// <summary>
/// An empirical parity snapshot produced by scrape/normalization telemetry — same per-platform
/// shape as the baseline minus the audit header. Consumed by
/// <see cref="ParityGateEvaluator.EvaluateTemporal"/>.
/// </summary>
public sealed record ParitySnapshotDocument(
    UtcInstant? GeneratedAt,
    IReadOnlyDictionary<SourceId, ParityPlatformSnapshot> Platforms);

/// <summary>
/// System.Text.Json (de)serialization helpers for <see cref="ParityBaselineDocument"/> and
/// <see cref="ParitySnapshotDocument"/>. Wire format mirrors
/// <c>docs/parity/parity-baseline.json</c> schema v1 (snake_case, string enums, brand keys).
/// </summary>
public static class ParityDocumentJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>
    /// Attempts to deserialize a schema-v1 baseline JSON payload. Returns
    /// <see langword="false"/> on blank or malformed input; never throws for bad JSON.
    /// </summary>
    public static bool TryDeserializeBaseline(PlainString json, out ParityBaselineDocument? document)
    {
        document = null;
        if (json.IsNullOrWhiteSpace)
        {
            return false;
        }

        try
        {
            document = JsonSerializer.Deserialize<ParityBaselineDocument>(json.Value, Options);
            return document is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Attempts to deserialize a snapshot JSON payload (<c>{ generated_at, platforms }</c>).
    /// Returns <see langword="false"/> on blank or malformed input; never throws for bad JSON.
    /// </summary>
    public static bool TryDeserializeSnapshot(PlainString json, out ParitySnapshotDocument? document)
    {
        document = null;
        if (json.IsNullOrWhiteSpace)
        {
            return false;
        }

        try
        {
            document = JsonSerializer.Deserialize<ParitySnapshotDocument>(json.Value, Options);
            return document is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Serializes a snapshot document to snake_case JSON matching schema v1 conventions.</summary>
    public static PlainString SerializeSnapshot(ParitySnapshotDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return PlainString.From(JsonSerializer.Serialize(document, Options));
    }
}

/// <summary>
/// JSON converter for <see cref="ParityTaxonomy"/>: schema v1 taxonomy blocks are heterogeneous
/// (<c>raw_values</c>/<c>shapes</c>/<c>currencies</c>/<c>patterns</c> counted objects, a flat
/// status map, scalar drift fields, and the canonical map), so the converter routes each wire
/// property into the typed view and writes it back under its original name. Flat number-valued
/// properties (for example <c>enrichment_status</c>'s <c>"Enriched": 86</c>) round-trip through
/// the synthetic series group <c>"values"</c>.
/// </summary>
internal sealed class ParityTaxonomyJsonConverter : JsonConverter<ParityTaxonomy>
{
    /// <summary>Synthetic series group carrying flat number-valued taxonomy properties.</summary>
    internal const string FlatValuesGroup = "values";

    /// <inheritdoc />
    public override ParityTaxonomy Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected object token for {nameof(ParityTaxonomy)}.");
        }

        var canonicalMap = new Dictionary<NonEmptyString, NonEmptyString>();
        var series = new List<ParityTaxonomySeries>();
        var unmapped = new List<NonEmptyString>();
        var flatCounts = new Dictionary<NonEmptyString, NonNegativeLong>();
        NonNegativeLong? nullCount = null;
        NonNegativeLong? unparseableCount = null;
        NonNegativeLong? numericColumnNonNull = null;
        PlainBool lossy = PlainBool.False;
        PlainBool crossPlatformComparable = PlainBool.False;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected property name in {nameof(ParityTaxonomy)}.");
            }

            string property = reader.GetString() ?? string.Empty;
            reader.Read();

            switch (property)
            {
                case "canonical_map":
                    ReadStringMap(ref reader, canonicalMap);
                    break;
                case "unmapped_raw":
                    ReadStringList(ref reader, unmapped);
                    break;
                case "null_count":
                    nullCount = ReadNonNegativeLong(ref reader);
                    break;
                case "lossy":
                    lossy = PlainBool.From(reader.GetBoolean());
                    break;
                case "cross_platform_comparable":
                    crossPlatformComparable = PlainBool.From(reader.GetBoolean());
                    break;
                case "unparseable_count":
                    unparseableCount = ReadNonNegativeLong(ref reader);
                    break;
                case "numeric_column_nonnull":
                    numericColumnNonNull = ReadNonNegativeLong(ref reader);
                    break;
                default:
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        // Grouped counted block (raw_values, shapes, currencies, patterns,
                        // or any future schema addition): keep it as a named series.
                        series.Add(new ParityTaxonomySeries(
                            NonEmptyString.From(PlainString.From(property)),
                            ReadCountMap(ref reader)));
                    }
                    else if (reader.TokenType == JsonTokenType.Number)
                    {
                        // Flat status map (for example enrichment_status { "Enriched": 86 }).
                        flatCounts[NonEmptyString.From(PlainString.From(property))] =
                            NonNegativeLong.From(PlainLong.From(reader.GetInt64()));
                    }
                    else
                    {
                        reader.Skip();
                    }

                    break;
            }
        }

        if (flatCounts.Count > 0)
        {
            series.Insert(0, new ParityTaxonomySeries(
                NonEmptyString.From(PlainString.From(FlatValuesGroup)),
                flatCounts));
        }

        return new ParityTaxonomy(
            canonicalMap,
            series,
            unmapped,
            nullCount,
            lossy,
            crossPlatformComparable,
            unparseableCount,
            numericColumnNonNull);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ParityTaxonomy value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        if (value.CanonicalMap.Count > 0)
        {
            writer.WritePropertyName("canonical_map");
            writer.WriteStartObject();
            foreach (KeyValuePair<NonEmptyString, NonEmptyString> pair in value.CanonicalMap)
            {
                writer.WriteString(pair.Key.Value, pair.Value.Value);
            }

            writer.WriteEndObject();
        }

        if (value.UnmappedRawValues.Count > 0)
        {
            writer.WritePropertyName("unmapped_raw");
            writer.WriteStartArray();
            foreach (NonEmptyString raw in value.UnmappedRawValues)
            {
                writer.WriteStringValue(raw.Value);
            }

            writer.WriteEndArray();
        }

        if (value.NullCount is { } nullCount)
        {
            writer.WriteNumber("null_count", nullCount.Value);
        }

        if (value.Lossy.Value)
        {
            writer.WriteBoolean("lossy", true);
        }

        if (value.CrossPlatformComparable.Value)
        {
            writer.WriteBoolean("cross_platform_comparable", true);
        }

        if (value.UnparseableCount is { } unparseable)
        {
            writer.WriteNumber("unparseable_count", unparseable.Value);
        }

        if (value.NumericColumnNonNull is { } numericNonNull)
        {
            writer.WriteNumber("numeric_column_nonnull", numericNonNull.Value);
        }

        foreach (ParityTaxonomySeries series in value.Series)
        {
            if (string.Equals(series.Group.Value, FlatValuesGroup, StringComparison.Ordinal))
            {
                // Flat status maps write their buckets as direct properties.
                foreach (KeyValuePair<NonEmptyString, NonNegativeLong> pair in series.Counts)
                {
                    writer.WriteNumber(pair.Key.Value, pair.Value.Value);
                }

                continue;
            }

            writer.WritePropertyName(series.Group.Value);
            writer.WriteStartObject();
            foreach (KeyValuePair<NonEmptyString, NonNegativeLong> pair in series.Counts)
            {
                writer.WriteNumber(pair.Key.Value, pair.Value.Value);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void ReadStringMap(ref Utf8JsonReader reader, Dictionary<NonEmptyString, NonEmptyString> target)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            reader.Skip();
            return;
        }

        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                target[NonEmptyString.From(PlainString.From(property.Name))] =
                    NonEmptyString.From(PlainString.From(property.Value.GetString()));
            }
        }
    }

    private static void ReadStringList(ref Utf8JsonReader reader, List<NonEmptyString> target)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            reader.Skip();
            return;
        }

        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement element in doc.RootElement.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                target.Add(NonEmptyString.From(PlainString.From(element.GetString())));
            }
        }
    }

    private static IReadOnlyDictionary<NonEmptyString, NonNegativeLong> ReadCountMap(ref Utf8JsonReader reader)
    {
        var counts = new Dictionary<NonEmptyString, NonNegativeLong>();
        if (reader.TokenType == JsonTokenType.Null)
        {
            reader.Skip();
            return counts;
        }

        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return counts;
        }

        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Number
                && property.Value.TryGetInt64(out long value)
                && value >= 0)
            {
                counts[NonEmptyString.From(PlainString.From(property.Name))] =
                    NonNegativeLong.From(PlainLong.From(value));
            }
        }

        return counts;
    }

    private static NonNegativeLong? ReadNonNegativeLong(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out long value) || value < 0)
        {
            throw new JsonException("Expected non-negative integer count.");
        }

        return NonNegativeLong.From(PlainLong.From(value));
    }
}
