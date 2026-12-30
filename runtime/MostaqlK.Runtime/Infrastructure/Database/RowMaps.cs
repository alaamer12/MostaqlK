using System.Runtime.CompilerServices;
using Dapper;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Global Dapper configuration plus the database-shape DTOs and their explicit
/// DTO-to-domain mappers for the SQLite repositories.
/// </summary>
/// <remarks>
/// <para>
/// Each DTO mirrors one row projection exactly: one property per selected column, named in
/// snake_case to match the column name the provider reports, and typed to the stored value
/// (<see cref="long"/> internal ids, <see cref="string"/> ISO-8601 "O"-format dates,
/// <see cref="int"/>/<see cref="long"/> 0/1 flags, nullable for NULL-able columns). Dapper is
/// configured ONCE here via <see cref="DefaultTypeMap.MatchNamesWithUnderscores"/> so
/// snake_case columns bind to these properties without any alias churn in the SELECT lists;
/// the static constructor is force-run from <see cref="ConfigureDapper"/> (a module
/// initializer) so the setting is applied before any query in the assembly can build a
/// cached row-deserializer against the old value.
/// </para>
/// <para>
/// The mappers replicate the pre-Dapper <c>SqliteDataReader</c> mapping loops line-for-line
/// (null-coalescing defaults, <c>Enum.Parse</c> call sites, internal-id band subtraction via
/// <see cref="SourceRegistry"/>) so behavior is unchanged; the non-nullable <c>string</c>
/// members are initialized to <see cref="string.Empty"/> only to satisfy nullable analysis -
/// the corresponding columns are NOT NULL in the schema and the reader path that these
/// mappers replace would historically have thrown before ever observing a null there.
/// </para>
/// </remarks>
internal static class RowMaps
{
    static RowMaps()
    {
        // Snake_case DTO properties map to same-named columns; enabling underscore matching
        // makes the binding robust for any future PascalCase member and is documented above.
        // (Dapper 2.1.89 exposes this flag on Dapper.DefaultTypeMap, not SqlMapper.Settings.)
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    // CA2255: deliberate — the flag must be set before ANY query in this assembly builds a
    // cached row deserializer, which a lazy first-use hook could not guarantee.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void ConfigureDapper() =>
        RuntimeHelpers.RunClassConstructor(typeof(RowMaps).TypeHandle);
#pragma warning restore CA2255

    /// <summary>(source_id, project_id) key pair - projects/backlog identity rows.</summary>
    internal sealed class ProjectKeyRow
    {
        public string source_id { get; set; } = string.Empty;
        public long project_id { get; set; }
    }

    internal sealed class BacklogRow
    {
        public string source_id { get; set; } = string.Empty;
        public long project_id { get; set; }
        public string discovered_at { get; set; } = string.Empty;
    }

    /// <summary><c>GetRecentAsync</c> projection (project columns + skills_text + enriched_at).</summary>
    internal sealed class ProjectSummaryRow
    {
        public long project_id { get; set; }
        public string source_id { get; set; } = string.Empty;
        public string title { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public string? client_name { get; set; }
        public string? client_meta { get; set; }
        public string? budget_shape { get; set; }
        public double? budget_min { get; set; }
        public double? budget_max { get; set; }
        public string? budget_currency { get; set; }
        public string? duration_shape { get; set; }
        public string? client_identity_state { get; set; }
        public string? bronze_synced_at_utc { get; set; }
        public int? publish_time_number { get; set; }
        public string? publish_time_text { get; set; }
        public int? proposal_count { get; set; }
        public string? proposal_count_text { get; set; }
        public string? description { get; set; }
        public string? budget { get; set; }
        public int? delivery_days { get; set; }
        public long? is_unread { get; set; }
        public string enrichment_status { get; set; } = string.Empty;
        public string discovered_at { get; set; } = string.Empty;
        public string? project_status { get; set; }
        public string? skills_text { get; set; }
        public string? enriched_at { get; set; }
    }

    /// <summary>
    /// projects LEFT JOIN owners projection (<c>GetDetailsAsync</c> / <c>GetAllDetailsAsync</c>);
    /// the <c>o.*</c> properties stay null when the join produces no owner row.
    /// </summary>
    internal sealed class ProjectDetailsRow
    {
        public long project_id { get; set; }
        public string source_id { get; set; } = string.Empty;
        public string title { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public string? description { get; set; }
        public string? budget { get; set; }
        public string? project_type { get; set; }
        public string? renewal_period { get; set; }
        public int? delivery_days { get; set; }
        public string enrichment_status { get; set; } = string.Empty;
        public string? enriched_at { get; set; }
        public string? enrichment_error { get; set; }
        public string? enrichment_error_at { get; set; }
        public string? project_status { get; set; }
        public string? client_meta { get; set; }
        public string? budget_shape { get; set; }
        public double? budget_min { get; set; }
        public double? budget_max { get; set; }
        public string? budget_currency { get; set; }
        public string? duration_shape { get; set; }
        public string? client_identity_state { get; set; }
        public string? bronze_synced_at_utc { get; set; }
        public int? publish_time_number { get; set; }
        public string? publish_time_text { get; set; }
        public int? proposal_count { get; set; }
        public string? proposal_count_text { get; set; }
        public string? discovered_at { get; set; }
        public string? executor_name { get; set; }
        public long? owner_id { get; set; }
        public string? name { get; set; }
        public string? profile_url { get; set; }
        public string? avatar_url { get; set; }
        public double? rating { get; set; }
        public int? completed_projects_count { get; set; }
        public double? hiring_rate_percent { get; set; }
        public string? registered_at { get; set; }
        public int? open_projects_count { get; set; }
        public int? in_progress_projects_count { get; set; }
        public int? ongoing_communications_count { get; set; }
    }

    /// <summary><c>owners</c> table row (<c>GetAllAsync</c>).</summary>
    internal sealed class OwnerRow
    {
        public long owner_id { get; set; }
        public string source_id { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
        public string? profile_url { get; set; }
        public string? avatar_url { get; set; }
        public double? rating { get; set; }
        public int? completed_projects_count { get; set; }
        public double? hiring_rate_percent { get; set; }
        public string? registered_at { get; set; }
        public int? open_projects_count { get; set; }
        public int? in_progress_projects_count { get; set; }
        public int? ongoing_communications_count { get; set; }
    }

    /// <summary><c>assets</c> table row (metadata only; no binary content is stored).</summary>
    internal sealed class AssetRow
    {
        public long asset_id { get; set; }
        public long project_id { get; set; }
        public string file_name { get; set; } = string.Empty;
        public string? url { get; set; }
        public string? raw_url { get; set; }
        public string? local_path { get; set; }
        public long? size_bytes { get; set; }
        public string? extension { get; set; }
        public long? requires_auth { get; set; }
        public string? size_text { get; set; }
    }

    /// <summary>
    /// <c>project_skills</c> row; <see cref="project_id"/> is only populated by the batch
    /// projection in <c>GetAllDetailsAsync</c> (the per-project query selects name/url only).
    /// </summary>
    internal sealed class SkillRow
    {
        public long project_id { get; set; }
        public string name { get; set; } = string.Empty;
        public string? url { get; set; }
    }

    /// <summary>
    /// One <c>project_attributes</c>/<c>owner_attributes</c> value row (v15, ADR-0022).
    /// <see cref="project_id"/> is only populated by the batch projection in
    /// <c>GetAllDetailsAsync</c> (per-project queries filter by id instead).
    /// </summary>
    internal sealed class AttributeValueRow
    {
        public long project_id { get; set; }
        public string attribute_key { get; set; } = string.Empty;
        public string section { get; set; } = string.Empty;
        public int ordinal { get; set; }
        public string? raw_value { get; set; }
        public string? normalized_value { get; set; }
        public string value_kind { get; set; } = string.Empty;
        public string? unit { get; set; }
    }

    /// <summary>
    /// FTS5 rank-ordered projection used by <c>FtsQueryService.SearchAsync</c>. Carries the
    /// row's <c>source_id</c> so composite identity resolves like the other readers
    /// (band-subtracted site id + Source), with the query itself scoped to one source.
    /// </summary>
    internal sealed class FtsProjectSummaryRow
    {
        public long project_id { get; set; }
        public string source_id { get; set; } = string.Empty;
        public string title { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public string? client_name { get; set; }
        public string? client_meta { get; set; }
        public string? budget_shape { get; set; }
        public double? budget_min { get; set; }
        public double? budget_max { get; set; }
        public string? budget_currency { get; set; }
        public string? duration_shape { get; set; }
        public string? client_identity_state { get; set; }
        public string? bronze_synced_at_utc { get; set; }
        public int? publish_time_number { get; set; }
        public string? publish_time_text { get; set; }
        public int? proposal_count { get; set; }
        public string? proposal_count_text { get; set; }
        public long? is_unread { get; set; }
        public string enrichment_status { get; set; } = string.Empty;
        public string discovered_at { get; set; } = string.Empty;
        public string? description { get; set; }
        public string? budget { get; set; }
        public int? delivery_days { get; set; }
        public string? project_status { get; set; }
        public string? skills_text { get; set; }
    }

    /// <summary>Single-row COUNT/SUM aggregate from <c>CountTrackedAsync</c>.</summary>
    internal sealed class CountersRow
    {
        public int tracked { get; set; }
        public int unread { get; set; }
    }

    /// <summary>Replicates the old ordinal <c>ReadSummary</c> reader, including defaults.</summary>
    internal static ProjectSummary ToSummary(this ProjectSummaryRow row, SourceRegistry registry)
    {
        var rowSource = SourceId.From(PlainString.From(row.source_id));
        return new ProjectSummary
        {
            // The row carries the internal id; the model carries the site-local id.
            ProjectId = registry.ToSiteProjectId(rowSource, InternalProjectId.From(PlainLong.From(row.project_id))),
            Source = rowSource,
            Title = ProjectTitle.From(PlainString.From(row.title)),
            Url = ProjectUrl.From(PlainString.From(row.url)),
            ClientName = PlainString.From(row.client_name),
            ClientMeta = ToClientMeta(row.client_meta),
            PublishTimeNumber = NonNegativeInt.From(PlainInt.From(Math.Max(0, row.publish_time_number ?? 0))),
            PublishTimeText = PlainString.From(row.publish_time_text),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, row.proposal_count ?? 0))),
            ProposalCountText = PlainString.From(row.proposal_count_text),
            Description = PlainString.From(row.description),
            Budget = ToBudget(row.budget),
            DeliveryDays = ToDurationDays(row.delivery_days),
            IsUnread = PlainBool.From(row.is_unread is not null && row.is_unread != 0),
            EnrichmentStatus = CanonicalEnum.TryParseOrDefault(PlainString.From(row.enrichment_status), EnrichmentStatus.Pending),
            DiscoveredAt = UtcTimestamp.From(CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(row.discovered_at), UtcInstant.Now())),
            ProjectStatus = ToProjectStatus(row.project_status),
            SkillsText = PlainString.From(row.skills_text),
            EnrichedAt = CanonicalTimestamp.TryParseUtc(row.enriched_at, out DateTimeOffset enrichedAt)
                ? UtcTimestamp.From(UtcInstant.From(enrichedAt))
                : null,
        };
    }

    /// <summary>
    /// Replicates the inline projects-LEFT-JOIN-owners reader of <c>GetDetailsAsync</c> /
    /// <c>GetAllDetailsAsync</c> exactly, including the nested <c>Owner</c> construction
    /// (fresh <c>Owner()</c> when the join is null, internal-id band subtraction for the
    /// owner id, and the un-parsed raw <c>registered_at</c> text).
    /// </summary>
    internal static ProjectDetails ToDetails(this ProjectDetailsRow row, SourceRegistry registry)
    {
        var rowSource = SourceId.From(PlainString.From(row.source_id));
        return new ProjectDetails
        {
            Source = rowSource,
            ProjectId = registry.ToSiteProjectId(rowSource, InternalProjectId.From(PlainLong.From(row.project_id))),
            Title = ProjectTitle.From(PlainString.From(row.title)),
            Url = ProjectUrl.From(PlainString.From(row.url)),
            Description = PlainString.From(row.description),
            Budget = ToBudget(row.budget),
            ProjectType = ToProjectType(row.project_type),
            RenewalPeriod = ToRenewalPeriod(row.renewal_period),
            DeliveryDays = ToDurationDays(row.delivery_days),
            EnrichmentStatus = CanonicalEnum.TryParseOrDefault(PlainString.From(row.enrichment_status), EnrichmentStatus.Pending),
            EnrichedAt = CanonicalTimestamp.TryParseUtc(row.enriched_at, out DateTimeOffset enrichedAt)
                ? UtcTimestamp.From(UtcInstant.From(enrichedAt))
                : null,
            EnrichmentError = DiagnosticMessage.TryFrom(PlainString.From(row.enrichment_error), out var enrichmentError)
                ? enrichmentError
                : null,
            EnrichmentErrorAt = CanonicalTimestamp.TryParseUtc(row.enrichment_error_at, out DateTimeOffset enrichmentErrorAt)
                ? UtcTimestamp.From(UtcInstant.From(enrichmentErrorAt))
                : null,
            ProjectStatus = ToProjectStatus(row.project_status),
            ClientMeta = ToClientMeta(row.client_meta),
            BudgetShape = row.budget_shape is not null && BudgetShapeKindExtensions.TryParse(PlainString.From(row.budget_shape), out var bShape)
                ? bShape
                : null,
            BudgetMin = row.budget_min is { } bMin && NonNegativeDecimal.TryFrom(PlainDecimal.From((decimal)bMin), out var decMin)
                ? decMin
                : null,
            BudgetMax = row.budget_max is { } bMax && NonNegativeDecimal.TryFrom(PlainDecimal.From((decimal)bMax), out var decMax)
                ? decMax
                : null,
            BudgetCurrency = row.budget_currency is not null && CurrencyIso.TryFrom(PlainString.From(row.budget_currency), out var bCur)
                ? bCur
                : null,
            DurationShape = row.duration_shape is not null && DurationShapeKindExtensions.TryParse(PlainString.From(row.duration_shape), out var dShape)
                ? dShape
                : null,
            ClientIdentityState = row.client_identity_state is not null && ClientIdentityStateExtensions.TryParse(PlainString.From(row.client_identity_state), out var cState)
                ? cState
                : null,
            BronzeSyncedAtUtc = CanonicalTimestamp.TryParseUtc(row.bronze_synced_at_utc, out DateTimeOffset bronzeSyncedAt)
                ? UtcTimestamp.From(UtcInstant.From(bronzeSyncedAt))
                : null,
            ExecutorName = ToPersonName(row.executor_name),
            PublishTimeNumber = NonNegativeInt.From(PlainInt.From(Math.Max(0, row.publish_time_number ?? 0))),
            PublishTimeText = PlainString.From(row.publish_time_text),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, row.proposal_count ?? 0))),
            ProposalCountText = PlainString.From(row.proposal_count_text),
            DiscoveredAt = UtcTimestamp.From(CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(row.discovered_at), UtcInstant.Now())),
            Owner = row.owner_id is null or <= 0
                ? new Owner()
                : new Owner
                {
                    Source = rowSource,
                    OwnerId = OwnerId.From(PlainLong.From(
                        registry.ToSiteProjectId(rowSource, InternalProjectId.From(PlainLong.From(row.owner_id.Value))).Primitive.Value)),
                    Name = PlainString.From(row.name),
                    ProfileUrl = ToHttpUrl(row.profile_url),
                    AvatarUrl = ToHttpUrl(row.avatar_url),
                    Rating = ToRatingScore(row.rating),
                    CompletedProjectsCount = ToNonNegativeInt(row.completed_projects_count),
                    HiringRatePercent = ToPercentage(row.hiring_rate_percent),
                    RegisteredAt = ToNonEmpty(row.registered_at),
                    OpenProjectsCount = ToNonNegativeInt(row.open_projects_count),
                    InProgressProjectsCount = ToNonNegativeInt(row.in_progress_projects_count),
                    OngoingCommunicationsCount = ToNonNegativeInt(row.ongoing_communications_count),
                },
        };
    }

    /// <summary>Replicates <c>OwnerRepository</c>'s readers, including the owner-id band subtraction.</summary>
    internal static Owner ToOwner(this OwnerRow row, SourceRegistry registry)
    {
        var rowSource = SourceId.From(PlainString.From(row.source_id));
        return new Owner
        {
            Source = rowSource,
            OwnerId = OwnerId.From(PlainLong.From(
                registry.ToSiteProjectId(rowSource, InternalProjectId.From(PlainLong.From(row.owner_id))).Primitive.Value)),
            Name = PlainString.From(row.name),
            ProfileUrl = ToHttpUrl(row.profile_url),
            AvatarUrl = ToHttpUrl(row.avatar_url),
            Rating = ToRatingScore(row.rating),
            CompletedProjectsCount = ToNonNegativeInt(row.completed_projects_count),
            HiringRatePercent = ToPercentage(row.hiring_rate_percent),
            RegisteredAt = ToNonEmpty(row.registered_at),
            OpenProjectsCount = ToNonNegativeInt(row.open_projects_count),
            InProgressProjectsCount = ToNonNegativeInt(row.in_progress_projects_count),
            OngoingCommunicationsCount = ToNonNegativeInt(row.ongoing_communications_count),
        };
    }

    /// <summary>Replicates the old ordinal <c>ReadAsset</c> reader, including defaults.</summary>
    internal static Asset ToAsset(this AssetRow row) => new()
    {
        AssetId = row.asset_id > 0 ? AssetId.From(PlainLong.From(row.asset_id)) : default,
        // Internal row id of the owning project (child tables key on it).
        ProjectId = row.project_id > 0 ? SiteProjectId.From(PlainLong.From(row.project_id)) : default,
        FileName = PlainString.From(row.file_name),
        Url = ToHttpUrl(row.url),
        RawUrl = ToNonEmpty(row.raw_url),
        LocalPath = ToNonEmpty(row.local_path) is { } localPath ? FilePathBrand.From(localPath) : null,
        SizeBytes = row.size_bytes is >= 0 ? ByteSize.From(PlainLong.From(row.size_bytes.Value)) : null,
        Extension = FileExtension.TryFrom(PlainString.From(row.extension), out var ext) ? ext : null,
        RequiresAuth = PlainBool.From(row.requires_auth is not null && row.requires_auth != 0),
        SizeText = ToNonEmpty(row.size_text),
    };

    /// <summary>
    /// Same composite-identity mapping as <see cref="ToSummary"/> (band subtraction via the
    /// registry, <c>Source</c> set) — the historical raw-internal-id/no-source shape was a
    /// latent multi-source bug and is fixed (plan A4).
    /// </summary>
    internal static ProjectSummary ToFtsSummary(this FtsProjectSummaryRow row, SourceRegistry registry)
    {
        var rowSource = SourceId.From(PlainString.From(row.source_id));
        return new ProjectSummary
        {
            ProjectId = registry.ToSiteProjectId(rowSource, InternalProjectId.From(PlainLong.From(row.project_id))),
            Source = rowSource,
            Title = ProjectTitle.From(PlainString.From(row.title)),
            Url = ProjectUrl.From(PlainString.From(row.url)),
            ClientName = PlainString.From(row.client_name),
            ClientMeta = ToClientMeta(row.client_meta),
            PublishTimeNumber = NonNegativeInt.From(PlainInt.From(Math.Max(0, row.publish_time_number ?? 0))),
            PublishTimeText = PlainString.From(row.publish_time_text),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, row.proposal_count ?? 0))),
            ProposalCountText = PlainString.From(row.proposal_count_text),
            IsUnread = PlainBool.From(row.is_unread is not null && row.is_unread != 0),
            EnrichmentStatus = CanonicalEnum.TryParseOrDefault(PlainString.From(row.enrichment_status), EnrichmentStatus.Pending),
            DiscoveredAt = UtcTimestamp.From(CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(row.discovered_at), UtcInstant.Now())),
            Description = PlainString.From(row.description),
            Budget = ToBudget(row.budget),
            DeliveryDays = ToDurationDays(row.delivery_days),
            ProjectStatus = ToProjectStatus(row.project_status),
            SkillsText = PlainString.From(row.skills_text),
        };
    }

    private static NonEmptyString? ToNonEmpty(string? value) =>
        NonEmptyString.TryFrom(PlainString.From(value), out var result) ? result : null;

    // Stored scraped text re-enters the model through the same ScrapedText coercion the
    // parsers use — one owner for the brand shape rules, on both write and read paths.
    private static ClientMetaText? ToClientMeta(string? value) =>
        ScrapedText.ClientMeta(PlainString.From(value));

    private static BudgetText? ToBudget(string? value) =>
        ScrapedText.Budget(PlainString.From(value));

    private static ProjectStatusText? ToProjectStatus(string? value) =>
        ScrapedText.ProjectStatus(PlainString.From(value));

    private static ProjectTypeText? ToProjectType(string? value) =>
        ScrapedText.ProjectType(PlainString.From(value));

    private static RenewalPeriodText? ToRenewalPeriod(string? value) =>
        ScrapedText.RenewalPeriod(PlainString.From(value));

    private static PersonName? ToPersonName(string? value) =>
        ScrapedText.Person(PlainString.From(value));

    private static DurationDays? ToDurationDays(int? value) =>
        value is > 0 ? DurationDays.From(PlainInt.From(value.Value)) : null;

    private static HttpUrl? ToHttpUrl(string? value) =>
        HttpUrl.TryFrom(PlainString.From(value), out var result) ? result : null;

    private static RatingScore? ToRatingScore(double? value) =>
        value is { } v && RatingScore.TryFrom(PlainDouble.From(v), out var result) ? result : null;

    private static NonNegativeInt? ToNonNegativeInt(int? value) =>
        value is >= 0 ? NonNegativeInt.From(PlainInt.From(value.Value)) : null;

    private static PercentageDecimal? ToPercentage(double? value) =>
        value is { } v && PercentageDecimal.TryFrom(PlainDecimal.From((decimal)v), out var result) ? result : null;

    /// <summary>
    /// Maps one v15 attribute row back to <see cref="ScrapedAttributeValue"/>. Rows whose
    /// key/section/value-kind fail brand validation are dropped — the write path only stores
    /// validated brands, so a malformed row indicates storage corruption, not user data.
    /// </summary>
    internal static ScrapedAttributeValue? ToAttribute(this AttributeValueRow row)
    {
        if (!AttributeKey.TryFrom(PlainString.From(row.attribute_key), out var key)
            || !AttributeSectionKindExtensions.TryParseWire(PlainString.From(row.section), out var section)
            || !AttributeValueKindExtensions.TryParseWire(PlainString.From(row.value_kind), out var valueKind))
        {
            return null;
        }

        return new ScrapedAttributeValue(
            key,
            section,
            valueKind,
            NonNegativeInt.From(PlainInt.From(Math.Max(0, row.ordinal))),
            string.IsNullOrEmpty(row.raw_value) ? null : PlainString.From(row.raw_value),
            string.IsNullOrEmpty(row.normalized_value) ? null : PlainString.From(row.normalized_value),
            string.IsNullOrEmpty(row.unit) ? null : PlainString.From(row.unit));
    }
}
