using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Replaces the local project store with the exact dataset the desktop mockups are drawn against
/// (<c>design/surfaces/desktop/pages/projects.html</c> and <c>project-details.html</c>), so a
/// design-parity capture compares real SQLite-backed rendering against the design instead of
/// whatever the live scraper happened to fetch.
/// <para>
/// Invoked from <c>App</c> when the process is started with <c>--seed-design-data</c>. It writes
/// through the normal repository layer (no bespoke SQL), and is idempotent: every run clears the
/// project tables first, so re-running produces byte-identical rows.
/// </para>
/// </summary>
public sealed class DesignDataSeeder
{
    /// <summary>Startup argument that triggers a reseed. See <c>App</c>.</summary>
    public const string StartupArgument = "--seed-design-data";

    /// <summary>
    /// Which mockup era's fixture set a <c>--seed-design-data</c> launch writes. The MVP
    /// single-source set (<see cref="SeedMode.Mvp"/>) is the historical behavior;
    /// <see cref="SeedMode.V3"/> writes the multi-source dataset drawn against
    /// <c>design/surfaces/desktop/pages/*.html</c> (both mostaql and nafezly rows).
    /// </summary>
    public enum SeedMode
    {
        Mvp,
        V3,
        /// <summary>The <c>design/surfaces/mobile/pages/*.html</c> v4 fixture set: the seven
        /// platform projects the mobile mockups draw (4 mostaql + 3 nafezly, no scroll-fill —
        /// the mobile feed renders every seeded row, so fill rows would show inside the
        /// viewport), plus the per-source stat literals the mockups print verbatim.</summary>
        V4,
    }

    /// <summary>
    /// Preference key remembering that the store currently holds design-parity data. While it is
    /// set the polling pipeline stays offline, so a later capture run (which passes only
    /// <c>--default-page</c>/<c>--theme</c>) cannot have the seeded rows buried by freshly
    /// scraped projects. Pass <c>--seed-design-data=off</c> to clear it and restore live polling.
    /// </summary>
    public const string PreferenceKey = "design_parity_mode";

    /// <summary>Status-bar total in projects.html: "147 مشروع متتبَّع".</summary>
    private const int TrackedCount = 147;

    /// <summary>Sidebar stat card in projects.html: "مشاريع مضافة اليوم" = 12.</summary>
    private const int AddedTodayCount = 12;

    /// <summary>
    /// Header rate readout in projects.html: "12 طلب / دقيقة". This is a stored setting, not a
    /// live measurement — <c>ProjectFeedViewModel</c> reads it from the same preference key the
    /// settings page writes, falling back to the rate limiter's own capacity (10) when unset,
    /// which is why an unseeded run showed "10". Seeding the preference lines the two up.
    /// </summary>
    private const int RequestsPerMinute = 12;

    /// <summary>The two projects.html feed cards plus the project-details.html project.</summary>
    private const int DesignCardCount = 3;

    private const int ArchivedCount = TrackedCount - DesignCardCount;

    private const long ArchivedIdBase = 1200000;

    // ---- v3 (postmvp multi-source) fixture literals — see the wave W0 report for the
    // mockup-literal → seeded-entity mapping. Site-local ids; the nafezly band is applied by
    // the repositories themselves (SourceRegistry.ToInternalId). ----

    /// <summary>projects.html v3 shows 7 Mostaql cards; the rest of "98 مشروعًا من مستقل" is fill.</summary>
    private const int V3MostaqlVisibleCount = 7;

    private const int V3MostaqlTrackedCount = 98;

    /// <summary>projects.html "أُضيفت اليوم" = 12 for Mostaql (all 7 visible cards are from today).</summary>
    private const int V3MostaqlAddedToday = 12;

    private const long V3MostaqlCardIdBase = 1300101;

    private const long V3MostaqlOwnerIdBase = 9300101;

    private const long V3MostaqlFillIdBase = 1200100;

    /// <summary>projects.html SOURCE_META nafezly: "49 مشروعًا من نفذلي" / today = 5.</summary>
    private const int V3NafezlyVisibleCount = 2;

    private const int V3NafezlyTrackedCount = 49;

    private const int V3NafezlyAddedToday = 5;

    /// <summary>
    /// Synthetic Nafezly site-local ids (live nafezly ids are ~56k today; a 99xxxxxxx id cannot
    /// collide with a scraped row for years, so purge ranges stay honest about "seed-shaped only").
    /// </summary>
    private const long V3NafezlyCardIdBase = 990000001;

    private const long V3NafezlyOwnerIdBase = 991000001;

    private const long V3NafezlyFillIdBase = 990000003;

    /// <summary>Purge ranges covering EVERY seed-shaped row this class can write (MVP + v3).</summary>
    private const long MostaqlPurgeMinId = 1200000;

    private const long MostaqlPurgeMaxId = 1399999;

    /// <summary>V4 mobile fixture project ids (<see cref="BuildV4MostaqlProjects"/>/
    /// <see cref="BuildV4NafezlyProjects"/> write 1400111..1400158).</summary>
    private const long MostaqlV4PurgeMinId = 1400000;

    private const long MostaqlV4PurgeMaxId = 1499999;

    private const long MostaqlOwnerPurgeMinId = 9300000;

    private const long MostaqlOwnerPurgeMaxId = 9300999;

    /// <summary>V4 mobile fixture owner ids (9400001..9400013 mostaql, 9400011..9400013 nafezly).</summary>
    private const long MostaqlV4OwnerPurgeMinId = 9400000;

    private const long MostaqlV4OwnerPurgeMaxId = 9400999;

    private const long NafezlyPurgeMinId = 990000000;

    private const long NafezlyPurgeMaxId = 990999999;

    private const long NafezlyOwnerPurgeMinId = 991000000;

    private const long NafezlyOwnerPurgeMaxId = 991999999;

    private readonly IProjectRepository _projectRepository;
    private readonly IOwnerRepository _ownerRepository;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IUserProfileRepository _profiles;
    private readonly IProjectBidderRepository _bidders;
    private readonly IProfileSnapshotRepository _snapshots;

    public DesignDataSeeder(IProjectRepository projectRepository, IOwnerRepository ownerRepository, ISettingsRepository settings, SourceRegistry registry, IUserProfileRepository profiles, IProjectBidderRepository bidders, IProfileSnapshotRepository snapshots)
    {
        _projectRepository = projectRepository;
        _ownerRepository = ownerRepository;
        _settings = settings;
        _registry = registry;
        _profiles = profiles;
        _bidders = bidders;
        _snapshots = snapshots;
    }

    /// <summary>
    /// Reads <c>--seed-design-data</c> / <c>--seed-design-data=off</c> out of the process
    /// arguments. Returns <c>null</c> when the flag is absent (leave the store untouched).
    /// Any explicit value other than <c>off</c>/<c>false</c> (including <c>=v3</c>) requests seeding.
    /// </summary>
    public static PlainBool? ParseArguments(IReadOnlyList<PlainString> args)
    {
        var match = args.Where(arg => arg.Value.StartsWith(StartupArgument, StringComparison.OrdinalIgnoreCase))
            .Select(arg => (PlainString?)arg)
            .FirstOrDefault();
        if (match is null)
        {
            return null;
        }

        var value = match.Value.Value.Length > StartupArgument.Length ? match.Value.Value[(StartupArgument.Length + 1)..] : string.Empty;
        return PlainBool.From(!value.Equals("off", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("false", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Which fixture set the <c>--seed-design-data</c> argument asks for: <c>=v3</c> selects
    /// <see cref="SeedMode.V3"/>, anything else that counts as a seed request selects
    /// <see cref="SeedMode.Mvp"/>. Returns <c>null</c> when no seeding is requested at all.
    /// </summary>
    public static SeedMode? ParseSeedMode(IReadOnlyList<PlainString> args)
    {
        var requested = ParseArguments(args);
        if (requested?.Value != true)
        {
            return null;
        }

        var match = args.Where(arg => arg.Value.StartsWith(StartupArgument, StringComparison.OrdinalIgnoreCase))
            .Select(arg => (PlainString?)arg)
            .FirstOrDefault();
        if (match is null)
        {
            return SeedMode.Mvp;
        }

        // Same bounds guard as ParseArguments: the bare flag has no '=' suffix at all.
        var value = match.Value.Value.Length > StartupArgument.Length ? match.Value.Value[(StartupArgument.Length + 1)..] : string.Empty;
        if (value.Equals("v3", StringComparison.OrdinalIgnoreCase))
        {
            return SeedMode.V3;
        }

        return value.Equals("v4", StringComparison.OrdinalIgnoreCase) ? SeedMode.V4 : SeedMode.Mvp;
    }

    /// <summary>The v3 Nafezly identity (fixture data only — this seeder is parity harness
    /// infrastructure, its rows are explicitly the mockups' two platforms). The id is built
    /// through the canonical <see cref="SourceId"/> factory, never compared as a string.</summary>
    private static SourceId V3Nafezly => SourceId.From(PlainString.From("nafezly"));

    /// <summary>TraceScope fault reporting needs an <see cref="Exception"/>; a DomainError's own
    /// cause wins, otherwise the structured error text becomes the exception message.</summary>
    private static Exception AsException(DomainError error) =>
        error.Cause ?? new InvalidOperationException(error.ToString());

    public Task<Result<PlainInt>> SeedAsync(CancellationToken cancellationToken = default)
        => SeedAsync(SeedMode.Mvp, cancellationToken);

    public async Task<Result<PlainInt>> SeedAsync(SeedMode mode, CancellationToken cancellationToken = default)
    {
        return mode switch
        {
            SeedMode.Mvp => await SeedMvpAsync(cancellationToken).ConfigureAwait(false),
            SeedMode.V3 => await SeedV3Async(cancellationToken).ConfigureAwait(false),
            SeedMode.V4 => await SeedV4Async(cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown design-data seed mode."),
        };
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "SeedMvpAsync")]
    private async Task<Result<PlainInt>> SeedMvpAsync(CancellationToken cancellationToken)
    {
        _settings.Set(SourceId.LegacyDefaultSource, SettingsKeys.MaxRequestsPerMinute, RequestsPerMinute);

        var cleared = await _projectRepository.ClearAllAsync(cancellationToken).ConfigureAwait(false);
        if (!cleared.IsOk.Value)
        {
            return Result<PlainInt>.Err(cleared.Error);
        }

        // Cards render newest-first (ORDER BY discovered_at DESC), so the anchor timestamps are
        // laid out to reproduce the mockup's order: card 1 is the most recent.
        var now = DateTimeOffset.UtcNow;
        var seeded = 0;

        foreach (var project in BuildProjects(now))
        {
            var ownerResult = await _ownerRepository.UpsertAsync(project.Owner, cancellationToken).ConfigureAwait(false);
            if (!ownerResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(ownerResult.Error);
            }

            var summaryResult = await _projectRepository.InsertSummaryAsync(project.Summary, cancellationToken).ConfigureAwait(false);
            if (!summaryResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(summaryResult.Error);
            }

            var detailsResult = await _projectRepository.UpsertDetailsAsync(project.Details, cancellationToken).ConfigureAwait(false);
            if (!detailsResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(detailsResult.Error);
            }

            seeded++;
        }

        foreach (var archived in BuildArchivedHistory(now))
        {
            var archivedResult = await _projectRepository.InsertSummaryAsync(archived, cancellationToken).ConfigureAwait(false);
            if (!archivedResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(archivedResult.Error);
            }

            seeded++;
        }

        return Result<PlainInt>.Ok(PlainInt.From(seeded));
    }

    /// <summary>
    /// Deletes only the rows this seeder itself would have written — every seed-shaped id range
    /// for both sources (the Mostaql range covers the MVP archived rows + design cards AND the
    /// v3 cards/fill; the Nafezly range covers the v3 synthetic fixture ids) — through the real
    /// repository layer, leaving any other (real, scraped) rows untouched. Invoked from
    /// <c>App</c> when the process is started with <c>--seed-design-data=off</c>, so turning the
    /// flag off on a mixed store actually cleans it up instead of merely disabling the preference.
    /// </summary>
    [TraceInteraction("DesignDataSeeder.PurgeSeededRows")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "PurgeSeededRowsAsync")]
    public async Task<Result<PlainInt>> PurgeSeededRowsAsync(CancellationToken cancellationToken = default)
    {
        using var scope = TraceScope.Begin(PlainString.From("DesignDataSeeder.PurgeSeededRows"));

        var mostaqlResult = await _projectRepository.DeleteByProjectIdRangeAsync(
            SourceId.Mostaql,
            SiteProjectId.From(PlainLong.From(MostaqlPurgeMinId)),
            SiteProjectId.From(PlainLong.From(MostaqlPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!mostaqlResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(mostaqlResult.Error));
            return Result<PlainInt>.Err(mostaqlResult.Error);
        }

        var mostaqlV4Result = await _projectRepository.DeleteByProjectIdRangeAsync(
            SourceId.Mostaql,
            SiteProjectId.From(PlainLong.From(MostaqlV4PurgeMinId)),
            SiteProjectId.From(PlainLong.From(MostaqlV4PurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!mostaqlV4Result.IsOk.Value)
        {
            scope.MarkFaulted(AsException(mostaqlV4Result.Error));
            return Result<PlainInt>.Err(mostaqlV4Result.Error);
        }

        var nafezlySource = V3Nafezly;
        var nafezlyV4Result = await _projectRepository.DeleteByProjectIdRangeAsync(
            nafezlySource,
            SiteProjectId.From(PlainLong.From(MostaqlV4PurgeMinId)),
            SiteProjectId.From(PlainLong.From(MostaqlV4PurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!nafezlyV4Result.IsOk.Value)
        {
            scope.MarkFaulted(AsException(nafezlyV4Result.Error));
            return Result<PlainInt>.Err(nafezlyV4Result.Error);
        }

        var nafezlyResult = await _projectRepository.DeleteByProjectIdRangeAsync(
            nafezlySource,
            SiteProjectId.From(PlainLong.From(NafezlyPurgeMinId)),
            SiteProjectId.From(PlainLong.From(NafezlyPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!nafezlyResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(nafezlyResult.Error));
            return Result<PlainInt>.Err(nafezlyResult.Error);
        }

        var ownersResult = await _ownerRepository.DeleteByIdRangeAsync(
            SourceId.Mostaql,
            OwnerId.From(PlainLong.From(MostaqlOwnerPurgeMinId)),
            OwnerId.From(PlainLong.From(MostaqlOwnerPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!ownersResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(ownersResult.Error));
            return Result<PlainInt>.Err(ownersResult.Error);
        }

        var mostaqlV4OwnersResult = await _ownerRepository.DeleteByIdRangeAsync(
            SourceId.Mostaql,
            OwnerId.From(PlainLong.From(MostaqlV4OwnerPurgeMinId)),
            OwnerId.From(PlainLong.From(MostaqlV4OwnerPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!mostaqlV4OwnersResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(mostaqlV4OwnersResult.Error));
            return Result<PlainInt>.Err(mostaqlV4OwnersResult.Error);
        }

        var nafezlyV4OwnersResult = await _ownerRepository.DeleteByIdRangeAsync(
            nafezlySource,
            OwnerId.From(PlainLong.From(MostaqlV4OwnerPurgeMinId)),
            OwnerId.From(PlainLong.From(MostaqlV4OwnerPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!nafezlyV4OwnersResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(nafezlyV4OwnersResult.Error));
            return Result<PlainInt>.Err(nafezlyV4OwnersResult.Error);
        }

        var nafezlyOwnersResult = await _ownerRepository.DeleteByIdRangeAsync(
            nafezlySource,
            OwnerId.From(PlainLong.From(NafezlyOwnerPurgeMinId)),
            OwnerId.From(PlainLong.From(NafezlyOwnerPurgeMaxId)),
            cancellationToken).ConfigureAwait(false);
        if (!nafezlyOwnersResult.IsOk.Value)
        {
            scope.MarkFaulted(AsException(nafezlyOwnersResult.Error));
            return Result<PlainInt>.Err(nafezlyOwnersResult.Error);
        }

        // The v4 profile fixture is keyed by source, not by an id range, so the cleanup deletes both
        // seeded sources' rows. That is exactly the row set the seed writes: --seed-design-data is a
        // dev/parity launch flag on the canary store, and no real profile row is outside it.
        // The bidder fixture lives on one capture target only, so the cleanup clears exactly that
        // project's set on that source; real crawls of other projects are untouched.
        var bidderPurge = await _bidders.ReplaceForProjectAsync(
            V3Nafezly, SiteProjectId.From(PlainLong.From(V3DetailsNafezlyProjectId)), [], cancellationToken).ConfigureAwait(false);
        if (!bidderPurge.IsOk.Value)
        {
            scope.MarkFaulted(AsException(bidderPurge.Error));
            return Result<PlainInt>.Err(bidderPurge.Error);
        }

        var profileMostaql = await _profiles.DeleteAsync(SourceId.Mostaql, cancellationToken).ConfigureAwait(false);
        var profileNafezly = await _profiles.DeleteAsync(V3Nafezly, cancellationToken).ConfigureAwait(false);
        if (!profileMostaql.IsOk.Value || !profileNafezly.IsOk.Value)
        {
            var profileError = profileMostaql.IsOk.Value ? profileNafezly.Error : profileMostaql.Error;
            scope.MarkFaulted(AsException(profileError));
            return Result<PlainInt>.Err(profileError);
        }

        // Minimum PositiveInt (1) prunes seeded reads down to at most one row per source.
        var purgeMostaqlReads = await _snapshots.PruneToNewestAsync(SourceId.Mostaql, PositiveInt.From(PlainInt.From(1)), cancellationToken).ConfigureAwait(false);
        var purgeNafezlyReads = await _snapshots.PruneToNewestAsync(V3Nafezly, PositiveInt.From(PlainInt.From(1)), cancellationToken).ConfigureAwait(false);
        if (!purgeMostaqlReads.IsOk.Value || !purgeNafezlyReads.IsOk.Value)
        {
            var snapshotError = purgeMostaqlReads.IsOk.Value ? purgeNafezlyReads.Error : purgeMostaqlReads.Error;
            scope.MarkFaulted(AsException(snapshotError));
            return Result<PlainInt>.Err(snapshotError);
        }

        var purgedProjectRows = mostaqlResult.Value.Value + mostaqlV4Result.Value.Value + nafezlyResult.Value.Value + nafezlyV4Result.Value.Value;
        InteractionLogger.Mark(PlainString.From("DesignDataSeeder.PurgeSeededRows.Completed"), PlainString.From("A"), new { purgedProjectRows, purgedOwnerRows = ownersResult.Value.Value + mostaqlV4OwnersResult.Value.Value + nafezlyV4OwnersResult.Value.Value + nafezlyOwnersResult.Value.Value });

        return Result<PlainInt>.Ok(PlainInt.From(purgedProjectRows));
    }

    /// <summary>
    /// Writes the v3 multi-source dataset the <c>postmvp/v3-multisource</c> mockups are drawn
    /// against: 7 Mostaql feed cards + fill to "98 مشروعًا من مستقل" (12 added today), 2 Nafezly
    /// cards + fill to "49 مشروعًا من نفذلي" (5 added today), the per-source cadence/rate settings
    /// the header caption and settings rows show, and full details for the two stable
    /// details-capture targets (<see cref="V3DetailsMostaqlProjectId"/> /
    /// <see cref="V3DetailsNafezlyProjectId"/>). Idempotent: clears the store first, exactly like
    /// the MVP seed; everything goes through the real repositories.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "SeedV3Async")]
    private async Task<Result<PlainInt>> SeedV3Async(CancellationToken cancellationToken)
    {
        var cleared = await _projectRepository.ClearAllAsync(cancellationToken).ConfigureAwait(false);
        if (!cleared.IsOk.Value)
        {
            return Result<PlainInt>.Err(cleared.Error);
        }

        // System/Platform split: فاصل الفحص and تجميع التنبيهات are SYSTEM values now (one flat
        // value every platform obeys), while حد الطلبات stays per platform — mostaql 12, nafezly 8 —
        // because each pipeline owns its own limiter. Nafezly's header still reads "كل 60 ثانية":
        // the site's MinSafePollIntervalSeconds floors the shared 30, and the header reports the
        // cadence actually in force, not the raw setting.
        _settings.SetGlobal(SettingsKeys.PollIntervalSeconds, 30);
        _settings.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 12);
        _settings.Set(V3Nafezly, SettingsKeys.MaxRequestsPerMinute, 8);
        _settings.SetGlobal(SettingsKeys.NotificationGroupingEnabled, true);
        _settings.SetGlobal(SettingsKeys.StartupEnabled, false);

        var now = DateTimeOffset.UtcNow;
        var seeded = 0;

        foreach (var group in new (SourceId Source, IEnumerable<SeedProject> Projects, IEnumerable<ProjectSummary> Fill)[]
        {
            (SourceId.Mostaql, BuildV3MostaqlProjects(now),
                BuildV3Fill(SourceId.Mostaql, V3MostaqlFillIdBase, V3MostaqlTrackedCount - V3MostaqlVisibleCount, V3MostaqlAddedToday - V3MostaqlVisibleCount, now)),
            (V3Nafezly, BuildV3NafezlyProjects(now),
                BuildV3Fill(V3Nafezly, V3NafezlyFillIdBase, V3NafezlyTrackedCount - V3NafezlyVisibleCount, V3NafezlyAddedToday - V3NafezlyVisibleCount, now)),
        })
        {
            foreach (var project in group.Projects)
            {
                var ownerResult = await _ownerRepository.UpsertAsync(project.Owner, cancellationToken).ConfigureAwait(false);
                if (!ownerResult.IsOk.Value)
                {
                    return Result<PlainInt>.Err(ownerResult.Error);
                }

                var summaryResult = await _projectRepository.InsertSummaryAsync(project.Summary, cancellationToken).ConfigureAwait(false);
                if (!summaryResult.IsOk.Value)
                {
                    return Result<PlainInt>.Err(summaryResult.Error);
                }

                var detailsResult = await _projectRepository.UpsertDetailsAsync(project.Details, cancellationToken).ConfigureAwait(false);
                if (!detailsResult.IsOk.Value)
                {
                    return Result<PlainInt>.Err(detailsResult.Error);
                }

                seeded++;
            }

            foreach (var filler in group.Fill)
            {
                var fillerResult = await _projectRepository.InsertSummaryAsync(filler, cancellationToken).ConfigureAwait(false);
                if (!fillerResult.IsOk.Value)
                {
                    return Result<PlainInt>.Err(fillerResult.Error);
                }

                seeded++;
            }
        }

        // bidders.html is drawn against the CV project, and its list is the mockup's own names.
        // They are seeded for NAFEZLY ONLY: Mostaql does not claim HasBidderRows (R4.9), so its
        // details page must show no such section even with rows on file — the capture proves the
        // gate by having data on one source and none on the other. The last row is keyed by offer
        // id, which is how the real fixture's 1-in-72 unresolved rival renders.
        var bidderSeed = await _bidders.ReplaceForProjectAsync(
            V3Nafezly, SiteProjectId.From(PlainLong.From(V3DetailsNafezlyProjectId)), BuildV4Bidders(), cancellationToken).ConfigureAwait(false);
        if (!bidderSeed.IsOk.Value)
        {
            return Result<PlainInt>.Err(bidderSeed.Error);
        }

        // The first capture of the bidder section showed «العروض المقدمة 4» beside a list of five, so
        // the fixture was holding two truths about one project. The real parser cannot do that (it
        // counts and reads identities off the same node), but the fixture can — hence the guard that
        // fails loudly at seed time instead of waiting for someone to notice in a screenshot.
        if (bidderSeed.Value.Value != V3NafezlyDetailsProposalCount)
        {
            var mismatch = $"bidder fixture {bidderSeed.Value} != seeded proposal count {V3NafezlyDetailsProposalCount}";
            InteractionLogger.Mark(PlainString.From("DesignDataSeeder.BidderCountMismatch"), PlainString.From("E"), new { detail = mismatch });
            throw new InvalidOperationException(mismatch);
        }

        // v4 profile.html is drawn against a FILLED form, so parity needs the same fixture rows. The
        // two sources deliberately get DIFFERENT values: identical fixture content would let a
        // cross-source leak pass the capture unnoticed, while two different profiles make the
        // per-source read (R1.1) visible in the screenshot itself.
        foreach (var profile in BuildV4Profiles())
        {
            var profileResult = await _profiles.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
            if (!profileResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(profileResult.Error);
            }
        }

        // v4 D62: the reference ring measures a READ, so the parity fixture needs one on file — without a
        // snapshot row the path that reads it never runs in the app, and the ring would only ever show
        // the manual half. These rows are mock reads holding the mockup's own fixture numbers, and the
        // deliberately different field sets are what makes the two sources' denominators visible in a
        // screenshot rather than asserted in prose.
        foreach (var snapshot in BuildV4Reads())
        {
            var inserted = await _snapshots.InsertAsync(snapshot, cancellationToken).ConfigureAwait(false);
            if (!inserted.IsOk.Value)
            {
                return Result<PlainInt>.Err(inserted.Error);
            }
        }

        return Result<PlainInt>.Ok(PlainInt.From(seeded));
    }

    /// <summary>
    /// Writes the dataset <c>design/surfaces/mobile/pages/*.html</c> is drawn against: the seven
    /// platform projects verbatim (titles, budgets, clients, abbreviated times, unread flags,
    /// enrichment states, awarded marker on m3), NO scroll-fill — the mobile feed renders every
    /// seeded row inside the viewport — plus the per-source stat literals and the shared v4
    /// profile/read fixtures. Project ids are chosen so the app's
    /// <c>30 + id % 65</c> score-pill formula lands on the mockup's SCORES map exactly.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "SeedV4Async")]
    private async Task<Result<PlainInt>> SeedV4Async(CancellationToken cancellationToken)
    {
        var cleared = await _projectRepository.ClearAllAsync(cancellationToken).ConfigureAwait(false);
        if (!cleared.IsOk.Value)
        {
            return Result<PlainInt>.Err(cleared.Error);
        }

        _settings.SetGlobal(SettingsKeys.PollIntervalSeconds, 30);
        _settings.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 12);
        _settings.Set(V3Nafezly, SettingsKeys.MaxRequestsPerMinute, 8);
        _settings.SetGlobal(SettingsKeys.NotificationGroupingEnabled, true);
        _settings.SetGlobal(SettingsKeys.StartupEnabled, false);

        var now = DateTimeOffset.UtcNow;
        var seeded = 0;
        foreach (var project in BuildV4MostaqlProjects(now).Concat(BuildV4NafezlyProjects(now)))
        {
            var ownerResult = await _ownerRepository.UpsertAsync(project.Owner, cancellationToken).ConfigureAwait(false);
            if (!ownerResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(ownerResult.Error);
            }

            var summaryResult = await _projectRepository.InsertSummaryAsync(project.Summary, cancellationToken).ConfigureAwait(false);
            if (!summaryResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(summaryResult.Error);
            }

            var detailsResult = await _projectRepository.UpsertDetailsAsync(project.Details, cancellationToken).ConfigureAwait(false);
            if (!detailsResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(detailsResult.Error);
            }

            seeded++;
        }

        foreach (var profile in BuildV4Profiles())
        {
            var profileResult = await _profiles.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
            if (!profileResult.IsOk.Value)
            {
                return Result<PlainInt>.Err(profileResult.Error);
            }
        }

        foreach (var snapshot in BuildV4Reads())
        {
            var inserted = await _snapshots.InsertAsync(snapshot, cancellationToken).ConfigureAwait(false);
            if (!inserted.IsOk.Value)
            {
                return Result<PlainInt>.Err(inserted.Error);
            }
        }

        return Result<PlainInt>.Ok(PlainInt.From(seeded));
    }

    /// <summary>The four mostaql rows of v4-shell.js SOURCES.mostaql.projects, verbatim.</summary>
    private IEnumerable<SeedProject> BuildV4MostaqlProjects(DateTimeOffset now)
    {
        var mostaql = SourceId.Mostaql;

        yield return BuildV3(
            source: mostaql, projectId: 1400144,
            title: "تصميم موقع تعليمي تفاعلي",
            description: "موقع دورات أونلاين مع لوحة للمدرب والطلاب واختبارات وشهادات.",
            skills: ["تصميم واجهات", "PHP"],
            ownerId: 9400001, ownerName: "أحمد العتيبي", ownerMeta: null,
            postedRelative: "منذ 3 د", budget: "2,500 – 5,500 $",
            deliveryDays: 12, proposalCount: 7, isUnread: true,
            status: EnrichmentStatus.Enriched, discoveredAt: now.AddMinutes(-3));

        yield return BuildV3(
            source: mostaql, projectId: 1400111,
            title: "تطبيق جوال لإدارة المخازن ونقاط البيع",
            description: "تطبيق Flutter مع مزامنة offline وربط بنظام المحاسبة وتقارير يومية.",
            skills: ["Flutter", "Firebase"],
            ownerId: 9400002, ownerName: "خالد م", ownerMeta: null,
            postedRelative: "منذ 18 د", budget: "8,000 – 12,000 $",
            deliveryDays: 38, proposalCount: 3, isUnread: true,
            status: EnrichmentStatus.Enriched, discoveredAt: now.AddMinutes(-18));

        yield return BuildV3(
            source: mostaql, projectId: 1400158,
            title: "ترجمة 12 مقالًا طبيًا من الإنجليزية للعربية",
            description: string.Empty,
            skills: [],
            ownerId: 9400003, ownerName: "رنا · السعودية", ownerMeta: null,
            postedRelative: "منذ 40 د", budget: "300 – 450 $",
            deliveryDays: 5, proposalCount: 14, isUnread: false,
            status: EnrichmentStatus.Enriched, discoveredAt: now.AddMinutes(-40),
            projectStatus: "awarded");

        yield return BuildV3(
            source: mostaql, projectId: 1400139,
            title: "تدقيق حساب متجر إلكتروني (زد · سلة)",
            description: string.Empty,
            skills: [],
            ownerId: 9400004, ownerName: "سلطان · السعودية", ownerMeta: null,
            postedRelative: "منذ 3 س", budget: "ملخص أولي",
            deliveryDays: null, proposalCount: 0, isUnread: false,
            status: EnrichmentStatus.Failed, discoveredAt: now.AddHours(-3));
    }

    /// <summary>The three nafezly rows of v4-shell.js SOURCES.nafezly.projects, verbatim.</summary>
    private IEnumerable<SeedProject> BuildV4NafezlyProjects(DateTimeOffset now)
    {
        var nafezly = V3Nafezly;

        yield return BuildV3(
            source: nafezly, projectId: 1400132,
            title: "أتمتة تحسين السير الذاتية لمرشحين التوظيف",
            description: "بناء أداة ذكية لمراجعة السير الذاتية وتنسيقها تلقائياً باللغة العربية.",
            skills: ["Python", "أتمتة"],
            ownerId: 9400011, ownerName: "دوحة · مصر", ownerMeta: null,
            postedRelative: "منذ 1 س", budget: "10 – 25 $",
            deliveryDays: 5, proposalCount: 4, isUnread: true,
            status: EnrichmentStatus.Enriched, discoveredAt: now.AddHours(-1));

        yield return BuildV3(
            source: nafezly, projectId: 1400151,
            title: "ربط API لبوابة دفع مع متجر Laravel",
            description: string.Empty,
            skills: [],
            ownerId: 9400012, ownerName: "كريم", ownerMeta: null,
            postedRelative: "منذ 2 س", budget: "150 – 300 $",
            deliveryDays: 7, proposalCount: 9, isUnread: false,
            status: EnrichmentStatus.Enriched, discoveredAt: now.AddHours(-2));

        yield return BuildV3(
            source: nafezly, projectId: 1400117,
            title: "تحليل بيانات حملات التسويق وبناء داشبورد",
            description: string.Empty,
            skills: [],
            ownerId: 9400013, ownerName: "نور", ownerMeta: null,
            postedRelative: "منذ 4 س", budget: "ملخص أولي",
            deliveryDays: null, proposalCount: 0, isUnread: false,
            status: EnrichmentStatus.Failed, discoveredAt: now.AddHours(-4));
    }

    /// <summary>
    /// The two mock profile reads behind the completeness ring. <c>fields_json</c> keys are the canon
    /// slugs of <c>MostaqlProfileCanon</c> / <c>NafezlyProfileCanon</c>, which is the point: the same
    /// vocabulary the missing list stores, so a value written by a future extractor is found by today's
    /// measurement.
    /// <para>
    /// Only the field set is mocked. <c>http_status</c>, <c>body_bytes</c> and <c>pages_read</c> stay
    /// null on purpose, because those columns exist to record real attempt evidence (§3, R1.4) and a
    /// fabricated number there would poison the diagnostics they were added for. Nothing scraped from a
    /// person's actual file lives here — the values are <c>profile.html</c>'s own fiction.
    /// </para>
    /// </summary>
    private static IEnumerable<ProfileSnapshot> BuildV4Reads()
    {
        var crawledAt = new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

        yield return new ProfileSnapshot(
            Id: default,
            Source: SourceId.Mostaql,
            Ok: PlainBool.True,
            FieldsJson: PlainString.From("""
                {"title":"مهندس برمجيات","category":"برمجة","location":"مصر","bio":"أتمتة وتقارير وبيانات.",
                 "registration_date":"20 سبتمبر 2024","last_seen":"منذ دقيقتين","portfolio_count":"3",
                 "verifications":["email","phone"],"badges":["featured"],
                 "rating":"4.8","reviews_count":"2","total_completed_projects":"12","active_projects":"1",
                 "completion_rate":"100.00%","ontime_delivery_rate":"100.00%","rehire_rate":"0.00%",
                 "communication_success_rate":"20.00%","avg_response_time_minutes":"109"}
                """),
            ErrorKind: null,
            HttpStatus: null,
            BodyBytes: null,
            PagesRead: null,
            CrawledAt: UtcTimestamp.From(UtcInstant.From(crawledAt)));

        // Shorter on purpose: this site publishes less about a freelancer (§3), and its offers feed is
        // left unread so the two rings show different denominators AND different gaps.
        yield return new ProfileSnapshot(
            Id: default,
            Source: V3Nafezly,
            Ok: PlainBool.True,
            FieldsJson: PlainString.From("""
                {"bio":"أدقّق البيانات وأنظّفها ثم أكتب التقرير.",
                 "portfolio_count":"4","completed_offers_count":"2"}
                """),
            ErrorKind: null,
            HttpStatus: null,
            BodyBytes: null,
            PagesRead: null,
            CrawledAt: UtcTimestamp.From(UtcInstant.From(crawledAt)));
    }

    /// <summary>
    /// The profile-page fixture, literal from <c>postmvp/v4-analysis/profile.html</c>: the six skill
    /// chips (<c>SKILLS</c>, :527), the price band and delivery the mockup's <c>EDITABLE</c> cells show
    /// (:518-523) and the availability answer. Nafezly's row differs on every field on purpose.
    /// Nothing here is scraped: <c>Username</c> stays null and <c>CompletenessMissing</c> empty, because
    /// a fixture must not assert that a site read happened.
    /// </summary>
    /// <summary>
    /// Four offer rows — deliberately the SAME number the seeded CV project's «العروض المقدمة» fact
    /// shows. A first capture exposed the alternative: five rows beside a strip that said four, i.e.
    /// one page holding two truths about one project. The list is the mockup's own names, and one of
    /// them is keyed by offer id because the real page produced exactly that case. No amounts: the
    /// mockup's price column is what an anonymous offer row does NOT expose (§4.3), so the fixture
    /// leaves it null like the real parser does rather than teaching the UI to expect a read it
    /// cannot make.
    /// </summary>
    private static IReadOnlyList<ProjectBidder> BuildV4Bidders()
    {
        var siteProjectId = SiteProjectId.From(PlainLong.From(V3DetailsNafezlyProjectId));
        return
        (global::MostaqlK.Models.ProjectBidder[])[
            new()
            {
                Source = V3Nafezly, SiteProjectId = siteProjectId,
                PerformerKey = PerformerKey.From(PlainString.From("318530")),
                DisplayName = NonEmptyString.From(PlainString.From("Andrew Emil")),
                BidText = NonEmptyString.From(PlainString.From("قرأت تفاصيل مشروعك بدقة، وجاهز للتنفيذ بمختبر Cisco Packet Tracer باحترافية عالية.")),
            },
            new()
            {
                Source = V3Nafezly, SiteProjectId = siteProjectId,
                PerformerKey = PerformerKey.From(PlainString.From("402117")),
                DisplayName = NonEmptyString.From(PlainString.From("غدير دواس")),
                BidText = NonEmptyString.From(PlainString.From("أتمتة السير الذاتية تحتاج تدقيقًا لغويًا قبل التصميم؛ أبدأ بالمحتوى ثم التنسيق.")),
            },
            new()
            {
                Source = V3Nafezly, SiteProjectId = siteProjectId,
                PerformerKey = PerformerKey.From(PlainString.From("276540")),
                DisplayName = NonEmptyString.From(PlainString.From("Ahmed Gomaa")),
                BidText = NonEmptyString.From(PlainString.From("لدي تجربة سابقة مع مشروع مشابه، أستطيع تسليم نسخة أولى خلال يومين للمراجعة.")),
            },
            // The unresolved case, exactly as the real page produced it: a name and an offer, no id.
            new()
            {
                Source = V3Nafezly, SiteProjectId = siteProjectId,
                PerformerKey = PerformerKey.From(PlainString.From(ProjectBidder.UnresolvedKeyPrefix.Value + "422149")),
                DisplayName = NonEmptyString.From(PlainString.From("Shenouda Tharwat")),
                BidText = NonEmptyString.From(PlainString.From("سأربط التحليل بالنتائج: نسخة قابلة للقياس قبل التسليم النهائي.")),
            },
        ];
    }

    private static IEnumerable<UserProfile> BuildV4Profiles()
    {
        static IReadOnlyList<ProfileTag> Tags(params string[] names) =>
            (global::MostaqlK.Models.ProfileTag[])[.. names.Select(name =>
            {
                var nonEmpty = NonEmptyString.From(PlainString.From(name));
                return new ProfileTag(nonEmpty, nonEmpty);
            })];

        yield return new UserProfile
        {
            Source = SourceId.Mostaql,
            TargetBand = NonEmptyString.From(PlainString.From("25–50")),
            Availability = NonEmptyString.From(PlainString.From("نعم")),
            UsualSpeedDays = DurationDays.From(PlainInt.From(5)),
            Skills = Tags("Python", "Excel", "أتمتة", "تقارير", "تنظيف بيانات", "Pandas"),
            Interests = Tags("برمجة", "تصميم"),
        };

        yield return new UserProfile
        {
            Source = V3Nafezly,
            TargetBand = NonEmptyString.From(PlainString.From("10–25")),
            Availability = NonEmptyString.From(PlainString.From("بعد أسبوع")),
            UsualSpeedDays = DurationDays.From(PlainInt.From(7)),
            Skills = Tags("Excel", "تنظيف بيانات"),
            Interests = Tags("تدقيق بيانات"),
        };
    }

    /// <summary>
    /// The two stable details-capture targets wired to <c>--project-id</c>/<c>--source-id</c>:
    /// the Mostaql feed's first card, and the Nafezly CV project project-details.html is drawn
    /// against (budget "10 - 25 $", 4 عروض, مفتوح, 5 أيام, owner دوحة with the 7 / 61٪ / 4.6
    /// stat cells, executor محمد. أ).
    /// </summary>
    public const long V3DetailsMostaqlProjectId = 1300101;

    public const long V3DetailsNafezlyProjectId = 990000001;

    /// <summary>
    /// The CV project's offer count, stated ONCE. The bidder fixture is checked against it at seed
    /// time, so the details page can never show «4 عروض» beside a list of five again — the mismatch a
    /// real capture caught.
    /// </summary>
    public const int V3NafezlyDetailsProposalCount = 4;

    /// <summary>
    /// Read/older rows that make the per-source footer totals ("98 مشروعًا من مستقل" /
    /// "49 مشروعًا من نفذلي") and today counters (12 / 5) true. They are Enriched with old
    /// <c>enriched_at</c>, so they sort below the visible cards and only exist as scroll history.
    /// </summary>
    private IEnumerable<ProjectSummary> BuildV3Fill(SourceId source, long idBase, int count, int addedToday, DateTimeOffset now)
    {
        var descriptor = _registry.Get(source);
        for (var index = 0; index < count; index++)
        {
            var discoveredAt = index < addedToday
                ? now.AddHours(-4 - index)
                : now.AddDays(-1 - ((index - addedToday) / 20));

            var siteId = SiteProjectId.From(PlainLong.From(idBase + index));
            var discoveredUtc = UtcTimestamp.From(UtcInstant.From(discoveredAt));
            yield return new ProjectSummary
            {
                Source = source,
                ProjectId = siteId,
                Title = ProjectTitle.From(PlainString.From("مشروع سابق")),
                Url = descriptor.BuildProjectUrl(siteId),
                ClientName = PlainString.From("عميل"),
                Budget = BudgetText.From(PlainString.From("1000 - 2500")),
                DeliveryDays = DurationDays.From(PlainInt.From(14)),
                ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح")),
                ProposalCount = ProposalCount.From(PlainInt.From(0)),
                IsUnread = PlainBool.False,
                EnrichmentStatus = EnrichmentStatus.Enriched,
                DiscoveredAt = discoveredUtc,
                EnrichedAt = discoveredUtc,
            };
        }
    }

    /// <summary>
    /// The discovery instant <c>project-details.html</c> prints in its header caption
    /// ("· اكتُشف 21 أكتوبر 2026 14:32"). The details page renders the stored
    /// <c>ProjectDetails.discovered_at</c> verbatim, so the two stable details-capture targets
    /// carry this fixed literal (their <c>ProjectSummary.discovered_at</c> stays relative, so feed
    /// ordering is untouched). D2 seed-literal alignment.
    /// </summary>
    private static DateTimeOffset V3DetailsDiscoveredAt =>
        new(new DateTime(2026, 10, 21, 14, 32, 0, DateTimeKind.Unspecified));

    /// <summary>
    /// The seven Mostaql cards of <c>postmvp/v3-multisource/projects.html</c>, verbatim: titles,
    /// descriptions, budgets, owners, elapsed-time texts, proposal counts, skills, unread flags
    /// (cards 1/3/6) and enrichment badges (Enriched / Pending / Failed).
    /// </summary>
    private IEnumerable<SeedProject> BuildV3MostaqlProjects(DateTimeOffset now)
    {
        var mostaql = SourceId.Mostaql;

        yield return BuildV3(
            source: mostaql,
            projectId: 1300101,
            title: "تصميم موقع تعليمي تفاعلي",
            description: "أحتاج إلى تصميم وتطوير موقع تعليمي تفاعلي للدورات اونلاين مع لوحة تحكم للمدرب والطلاب، يدعم المحتوى المرئي والاختبارات والشهادات.",
            skills: ["تصميم واجهات", "تطوير ويب", "PHP"],
            ownerId: 9300101,
            ownerName: "أحمد العتيبي",
            ownerMeta: "السعودية · عضو منذ 2021",
            postedRelative: "منذ 3 دقائق",
            budget: "2500 - 5500",
            deliveryDays: 20,
            proposalCount: 69,
            isUnread: true,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddMinutes(-3),
            detailsDiscoveredAt: V3DetailsDiscoveredAt);

        yield return BuildV3(
            source: mostaql,
            projectId: 1300102,
            title: "كتابة محتوى تسويقي لمتجر إلكتروني",
            description: "مطلوب كتابة أوصاف منتجات احترافية وجذابة لمتجر إلكتروني متخصص في العناية بالبشرة مع تحسين المحتوى لمحركات البحث.",
            skills: ["كتابة محتوى", "سيو", "تسويق إلكتروني"],
            ownerId: 9300102,
            ownerName: "سارة المطيري",
            ownerMeta: null,
            postedRelative: "منذ 8 دقائق",
            budget: "500 - 1000",
            deliveryDays: 7,
            proposalCount: 69,
            isUnread: false,
            status: EnrichmentStatus.Pending,
            discoveredAt: now.AddMinutes(-8));

        yield return BuildV3(
            source: mostaql,
            projectId: 1300103,
            title: "تطوير تطبيق جوال لإدارة المخازن",
            description: "مطلوب تطبيق Android/iOS لنقاط البيع مع ربطه بنظام المحاسبة، ومزامنة offline للمخازن الفرعية وتقارير يومية.",
            skills: ["Flutter", "Firebase", "نقاط بيع"],
            ownerId: 9300103,
            ownerName: "خالد م",
            ownerMeta: "الإمارات · عضو منذ 2019",
            postedRelative: "منذ 18 دقيقة",
            budget: "8000 - 12000",
            deliveryDays: 14,
            proposalCount: 12,
            isUnread: true,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddMinutes(-18));

        yield return BuildV3(
            source: mostaql,
            projectId: 1300104,
            title: "ترجمة محتوى طبي من الإنجليزية إلى العربية",
            description: "ترجمة 12 مقالًا طبيًا (300 كلمة للمقال) بأسلوب مبسط مع الحفاظ على المصطلحات المعتمدة.",
            skills: ["ترجمة", "محتوى طبي"],
            ownerId: 9300104,
            ownerName: "رنا",
            ownerMeta: "السعودية",
            postedRelative: "منذ 40 دقيقة",
            budget: "300 - 450",
            deliveryDays: 7,
            proposalCount: 23,
            isUnread: false,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddMinutes(-40));

        yield return BuildV3(
            source: mostaql,
            projectId: 1300105,
            title: "إعداد حملة إعلانات ممولة على إنستغرام",
            description: "مطلوب مسوّق لجمهور مهتم باللياقة البدنية، الميزانية الإعلانية 500 ر.س لمدة أسبوعين.",
            skills: ["تسويق إلكتروني", "إعلانات ممولة"],
            ownerId: 9300105,
            ownerName: "عبدالله",
            ownerMeta: "الكويت",
            postedRelative: "منذ ساعة",
            budget: null,
            deliveryDays: null,
            proposalCount: 0,
            isUnread: false,
            status: EnrichmentStatus.Pending,
            discoveredAt: now.AddHours(-1));

        yield return BuildV3(
            source: mostaql,
            projectId: 1300106,
            title: "دورة تدريبية مسجلة لمصممين مبتدئين",
            description: "إنتاج دورة فيديو (8-10 وحدات) تغطي أساسيات تصميم واجهات المستخدم في Figma، مع ملفات تمارين للمشتركين.",
            skills: ["Figma", "تدريب", "مونتاج فيديو"],
            ownerId: 9300106,
            ownerName: "ميار",
            ownerMeta: "مصر · عضو جديد منذ 2026",
            postedRelative: "منذ ساعتين",
            budget: "1500 - 2500",
            deliveryDays: 30,
            proposalCount: 3,
            isUnread: true,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddHours(-2));

        yield return BuildV3(
            source: mostaql,
            projectId: 1300107,
            title: "تدقيق حساب متجر إلكتروني (زد · سلة)",
            description: "مراجعة إعدادات المتجر وتكامل الشحن والدفع، وتقرير بتحسينات متوقعة لمتوسط التحويل.",
            skills: ["تجارة إلكترونية", "محاسبة"],
            ownerId: 9300107,
            ownerName: "سلطان",
            ownerMeta: "السعودية",
            postedRelative: "منذ 3 ساعات",
            budget: null,
            deliveryDays: null,
            proposalCount: 0,
            isUnread: false,
            status: EnrichmentStatus.Failed,
            discoveredAt: now.AddHours(-3));
    }

    /// <summary>
    /// The two Nafezly cards of <c>postmvp/v3-multisource/projects.html</c>, the first with the
    /// full details project-details.html is drawn against.
    /// </summary>
    private IEnumerable<SeedProject> BuildV3NafezlyProjects(DateTimeOffset now)
    {
        var nafezly = V3Nafezly;

        yield return BuildV3(
            source: nafezly,
            projectId: 990000001,
            title: "أتمتة تحسين السير الذاتية (CV) لمرشحين التوظيف",
            description: V3NafezlyDetailsDescription,
            skills: ["تسويق إلكتروني", "أتمتة", "Python", "Excel"],
            ownerId: 991000001,
            ownerName: "دوحة",
            ownerMeta: "مصر · صاحبة مشروع \"لبسك علينا\"",
            postedRelative: "منذ ساعة",
            budget: "10 - 25",
            deliveryDays: 5,
            proposalCount: V3NafezlyDetailsProposalCount,
            isUnread: true,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddHours(-1),
            projectStatus: "مفتوح",
            executorName: "محمد. أ",
            ownerRegisteredAt: "على نفذلي منذ 2023",
            ownerOpenProjects: 7,
            ownerHiringRatePercent: 61,
            ownerRating: 4.6,
            detailsDiscoveredAt: V3DetailsDiscoveredAt);

        yield return BuildV3(
            source: nafezly,
            projectId: 990000002,
            title: "تحليل بيانات حملات التسويق وبناء لوحة تفاعلية",
            description: "تحليل بيانات حملات التسويق وبناء داشبورد تفاعلي باستخدام Tableau مع ربط المصادر وتحديث تلقائي دوري.",
            skills: ["Tableau", "تحليل بيانات"],
            ownerId: 991000002,
            ownerName: "عميل",
            ownerMeta: null,
            postedRelative: "منذ ساعتين",
            budget: null,
            deliveryDays: null,
            proposalCount: 0,
            isUnread: false,
            status: EnrichmentStatus.Failed,
            discoveredAt: now.AddHours(-2),
            projectStatus: "مفتوح");
    }

    /// <summary>Verbatim description body from project-details.html § الوصف (Nafezly CV project).</summary>
    private const string V3NafezlyDetailsDescription = """
        أحتاج إلى مسوّق إلكتروني أو جهة تسويق متخصصة لزيادة مبيعات مشروعي "لبسك علينا" الذي يضم:
        ملابس بيتي، ملابس خروج، ملابس أطفال كاجوال، وأدوات منزلية متنوعة.
        يرجى توضيح خطة التسويق، القنوات التي سيُعمل عليها، والمؤشرات التي سيتم الإبلاغ بها أسبوعيًا.
        """;

    /// <summary>
    /// v3-shaped variant of <see cref="Build"/>: the same repository models, but source-aware
    /// URLs built through the source descriptor (no literal domain), an optional owner meta line
    /// for the card, and the extra detail fields the details mockup binds (project state,
    /// executor name, owner stat cells).
    /// </summary>
    private SeedProject BuildV3(
        SourceId source,
        long projectId,
        string title,
        string description,
        string[] skills,
        long ownerId,
        string ownerName,
        string? ownerMeta,
        string postedRelative,
        string? budget,
        int? deliveryDays,
        int proposalCount,
        bool isUnread,
        EnrichmentStatus status,
        DateTimeOffset discoveredAt,
        string? projectStatus = null,
        string? executorName = null,
        string? ownerRegisteredAt = null,
        int? ownerOpenProjects = null,
        double? ownerHiringRatePercent = null,
        double? ownerRating = null,
        DateTimeOffset? detailsDiscoveredAt = null)
    {
        var descriptor = _registry.Get(source);
        var typedProjectId = SiteProjectId.From(PlainLong.From(projectId));
        var url = descriptor.BuildProjectUrl(typedProjectId);
        var owner = new Owner
        {
            Source = source,
            OwnerId = OwnerId.From(PlainLong.From(ownerId)),
            Name = PlainString.From(ownerName),
            ProfileUrl = descriptor.BuildAbsoluteUrl(PlainString.From($"/u/{ownerId}")),
            RegisteredAt = NonEmptyString.TryFrom(PlainString.From(ownerRegisteredAt), out var regAt) ? regAt : null,
            HiringRatePercent = ownerHiringRatePercent is { } hire ? PercentageDecimal.From(PlainDecimal.From((decimal)hire)) : null,
            OpenProjectsCount = ownerOpenProjects is { } open ? NonNegativeInt.From(PlainInt.From(open)) : null,
            Rating = ownerRating is { } rating ? RatingScore.From(PlainDouble.From(rating)) : null,
        };

        var typedTitle = ProjectTitle.From(PlainString.From(title));
        var typedDesc = PlainString.From(description);
        var typedBudget = BudgetText.TryFrom(PlainString.From(budget), out var budgetVal) ? budgetVal : (BudgetText?)null;
        var typedDelivery = deliveryDays is { } days ? DurationDays.From(PlainInt.From(days)) : (DurationDays?)null;
        var typedProposals = ProposalCount.From(PlainInt.From(proposalCount));
        var typedProposalText = MostaqlK.Core.Formatting.ArabicProposalParser.Format(typedProposals).AsPlain();
        var typedPublishNumber = MostaqlK.Core.Formatting.ArabicRelativeTime.ParseRelativeNumber(PlainString.From(postedRelative));
        var typedPublishText = PlainString.From(postedRelative);
        var typedStatus = ProjectStatusText.TryFrom(PlainString.From(projectStatus), out var statusVal) ? statusVal : (ProjectStatusText?)null;
        var typedDiscovered = UtcTimestamp.From(UtcInstant.From(discoveredAt));

        return new SeedProject(
            owner,
            new ProjectSummary
            {
                Source = source,
                ProjectId = typedProjectId,
                Title = typedTitle,
                Url = url,
                ClientName = PlainString.From(ownerName),
                ClientMeta = ClientMetaText.TryFrom(PlainString.From(ownerMeta), out var metaVal) ? metaVal : null,
                PublishTimeNumber = typedPublishNumber,
                PublishTimeText = typedPublishText,
                ProposalCount = typedProposals,
                ProposalCountText = typedProposalText,
                Budget = typedBudget,
                DeliveryDays = typedDelivery,
                SkillsText = PlainString.From(string.Join(", ", skills)),
                Description = typedDesc,
                ProjectStatus = typedStatus ?? ProjectStatusText.From(PlainString.From("مفتوح")),
                IsUnread = PlainBool.From(isUnread),
                EnrichmentStatus = status,
                DiscoveredAt = typedDiscovered,
                EnrichedAt = status == EnrichmentStatus.Enriched ? typedDiscovered : null,
            },
            new ProjectDetails
            {
                Source = source,
                ProjectId = typedProjectId,
                Title = typedTitle,
                Url = url,
                Description = typedDesc,
                Budget = typedBudget,
                DeliveryDays = typedDelivery,
                ProjectStatus = typedStatus ?? ProjectStatusText.From(PlainString.From("مفتوح")),
                ExecutorName = PersonName.TryFrom(PlainString.From(executorName), out var execVal) ? execVal : null,
                PublishTimeNumber = typedPublishNumber,
                PublishTimeText = typedPublishText,
                ProposalCount = typedProposals,
                ProposalCountText = typedProposalText,
                Skills = [.. skills.Select(s => new ProjectSkill { Name = SkillName.From(PlainString.From(s)) })],
                Owner = owner,
                Attachments = [],
                EnrichmentStatus = status,
                DiscoveredAt = UtcTimestamp.From(UtcInstant.From(detailsDiscoveredAt ?? discoveredAt)),
                EnrichedAt = status == EnrichmentStatus.Enriched ? typedDiscovered : null,
            });
    }


    /// <summary>
    /// Older, already-read rows that make the status-bar totals match projects.html
    /// ("147 مشروع متتبَّع" / "1 غير مقروء") and the sidebar's "مشاريع مضافة اليوم" = 12.
    /// They sort below the two design cards, so they only exist as scroll history and never
    /// occupy the visible viewport.
    /// </summary>
    private static IEnumerable<ProjectSummary> BuildArchivedHistory(DateTimeOffset now)
    {
        for (var index = 0; index < ArchivedCount; index++)
        {
            // The first ten stay inside today's date so "added today" totals 12 with the two cards.
            var discoveredAt = index < AddedTodayCount - 2
                ? now.AddMinutes(-20 - index)
                : now.AddDays(-1 - ((index - (AddedTodayCount - 2)) / 20));

            var archivedId = ArchivedIdBase + index;
            yield return new ProjectSummary
            {
                ProjectId = SiteProjectId.From(PlainLong.From(archivedId)),
                Title = ProjectTitle.From(PlainString.From("مشروع سابق")),
                Url = ProjectUrl.From(PlainString.From($"https://mostaql.com/project/{archivedId}")),
                ClientName = PlainString.From("عميل"),
                Budget = BudgetText.From(PlainString.From("1000 - 2500")),
                DeliveryDays = DurationDays.From(PlainInt.From(14)),
                ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح")),
                ProposalCount = ProposalCount.From(PlainInt.From(0)),
                IsUnread = PlainBool.False,
                EnrichmentStatus = EnrichmentStatus.Enriched,
                DiscoveredAt = UtcTimestamp.From(UtcInstant.From(discoveredAt)),
                EnrichedAt = UtcTimestamp.From(UtcInstant.From(discoveredAt)),
            };
        }
    }

    private static IEnumerable<SeedProject> BuildProjects(DateTimeOffset now)
    {
        // ---- Card 1 in projects.html: unread, enriched. ----
        yield return Build(
            projectId: 1300001,
            title: "تصميم موقع تعليمي تفاعلي",
            description: "أحتاج إلى تصميم وتطوير موقع تعليمي تفاعلي للدورات اونلاين مع لوحة تحكم للمدرب والطلاب، يدعم المحتوى المرئي والاختبارات والشهادات.",
            skills: ["تصميم واجهات", "تطوير ويب", "PHP", "MySQL"],
            ownerId: 9300001,
            ownerName: "أحمد العتيبي",
            postedRelative: "منذ 3 دقائق",
            budget: "2500 - 5500",
            deliveryDays: 20,
            proposalCount: 69,
            isUnread: true,
            status: EnrichmentStatus.Enriched,
            discoveredAt: now.AddMinutes(-3));

        // ---- Card 2 in projects.html: read, still pending enrichment (amber badge). ----
        yield return Build(
            projectId: 1300002,
            title: "كتابة محتوى تسويقي لمتجر إلكتروني",
            description: "مطلوب كتابة أوصاف منتجات احترافية وجذابة لمتجر إلكتروني متخصص في العناية بالبشرة مع تحسين المحتوى لمحركات البحث.",
            skills: ["كتابة محتوى", "سيو", "تسويق إلكتروني"],
            ownerId: 9300002,
            ownerName: "سارة المطيري",
            postedRelative: "منذ 8 دقائق",
            budget: "500 - 1000",
            deliveryDays: 7,
            proposalCount: 69,
            isUnread: false,
            status: EnrichmentStatus.Pending,
            discoveredAt: now.AddMinutes(-8));

        // ---- The project project-details.html is drawn against. It is deliberately older than
        // the two feed cards (so it sits below the fold on projects.html) but carries the most
        // recent `enriched_at`, which is what the details route opens when no id is supplied. ----
        yield return Build(
            projectId: 1300000,
            title: "تصميم وتطوير نظام SaaS لوكالات السياحة",
            description: DetailsDescription,
            skills:
            [
                "تطوير قاعدة بيانات", "تطوير البرمجيات", "تطوير الويب", "SaaS",
                "خدمات الويب", "تطوير الويب الكامل", "تصميم مواقع", "برمجة مواقع",
            ],
            ownerId: 9300000,
            ownerName: "مشعل ا.",
            postedRelative: "منذ 8 ساعات",
            budget: "$1000.00 - $2500.00",
            deliveryDays: 60,
            proposalCount: 16,
            isUnread: false,
            status: EnrichmentStatus.Enriched,
            // Yesterday, so it neither reaches the visible feed nor inflates "added today"; the
            // "منذ 8 ساعات" wording comes from the stored posted_relative string, as it does for
            // every scraped row.
            discoveredAt: now.AddDays(-1).AddHours(-8),
            enrichedAt: now,
            hiringRatePercent: 23,
            attachments:
            [
                new Asset { FileName = PlainString.From("mockup-vendor-dashboard.png"), Extension = FileExtension.From(PlainString.From("png")) },
                new Asset { FileName = PlainString.From("نطاق-العمل.pdf"), Extension = FileExtension.From(PlainString.From("pdf")) },
            ]);
    }

    /// <summary>Verbatim description body from project-details.html § تفاصيل المشروع.</summary>
    private const string DetailsDescription = """
        السلام عليكم

        لدي فكرة نظام SaaS لانشاء مواقع للمشتركين معنا لعرض رحلات السفر الخاص بهم وامكانية حجزها عن طريق الموقع الالكتروني مع تواجد صفحات فرعية يمكن تعديلها لكل مشترك، كل مشترك يستطيع انشاء صب دومين على منصتنا او اختيار رابط خاص لحجزه. طبعا احتاج ادارة لاسعار الباقات والمزايا، وسوف يتم مشاركة واجهات المستخدم مع المبرمج بعد رؤية اعمال مشابهه للتسعير النهائي عبر المنصة.

        1. لوحة تحكم وكالات السياحة (Vendor Dashboard):
        • إدارة العروض: إمكانية إضافة وتعديل البكجات السياحية (مثل: رحلة فرنسا) مع تفاصيل الجدول الزمني والصور والأسعار.
        • إدارة الخدمات التكميلية: قسم خاص لإضافة خدمات إصدار التأشيرات، وتأجير السيارات، والتأمين السفر.
        • نظام التحليلات (Analytics): لوحة بيانات توضح إحصائيات العروض (عدد المشاهدات، عدد الإضافات للسلة، عدد الحجوزات المؤكدة).
        • إدارة الطلبات: نظام لاستقبال طلبات العملاء وتحديث حالتها (قيد المعالجة، مؤكد، ملغي).
        • إدارة الصفحات: اضافة صفحات مخصصة وتعديل محتويات الصفحات.

        3. لوحة تحكم الإدارة العامة (Admin Panel):
        • إدارة واعتماد الوكالات المسجلة.
        • التحكم في العمولات والتحويلات المالية.
        • إدارة محتوى المنصة العام.
        """;

    private static SeedProject Build(
        long projectId,
        string title,
        string description,
        string[] skills,
        long ownerId,
        string ownerName,
        string postedRelative,
        string budget,
        int deliveryDays,
        int proposalCount,
        bool isUnread,
        EnrichmentStatus status,
        DateTimeOffset discoveredAt,
        DateTimeOffset? enrichedAt = null,
        double? hiringRatePercent = null,
        Asset[]? attachments = null)
    {
        var url = ProjectUrl.From(PlainString.From($"https://mostaql.com/project/{projectId}"));
        var owner = new Owner
        {
            OwnerId = OwnerId.From(PlainLong.From(ownerId)),
            Name = PlainString.From(ownerName),
            ProfileUrl = HttpUrl.From(PlainString.From($"https://mostaql.com/u/{ownerId}")),
            HiringRatePercent = hiringRatePercent is { } hire ? PercentageDecimal.From(PlainDecimal.From((decimal)hire)) : null,
        };

        var typedProjectId = SiteProjectId.From(PlainLong.From(projectId));
        var typedTitle = ProjectTitle.From(PlainString.From(title));
        var typedDesc = PlainString.From(description);
        var typedBudget = BudgetText.TryFrom(PlainString.From(budget), out var budgetVal) ? budgetVal : (BudgetText?)null;
        var typedDelivery = DurationDays.From(PlainInt.From(deliveryDays));
        var typedProposals = ProposalCount.From(PlainInt.From(proposalCount));
        var typedProposalText = MostaqlK.Core.Formatting.ArabicProposalParser.Format(typedProposals).AsPlain();
        var typedPublishNumber = MostaqlK.Core.Formatting.ArabicRelativeTime.ParseRelativeNumber(PlainString.From(postedRelative));
        var typedPublishText = PlainString.From(postedRelative);
        var typedDiscovered = UtcTimestamp.From(UtcInstant.From(discoveredAt));

        return new SeedProject(
            owner,
            new ProjectSummary
            {
                ProjectId = typedProjectId,
                Title = typedTitle,
                Url = url,
                ClientName = PlainString.From(ownerName),
                PublishTimeNumber = typedPublishNumber,
                PublishTimeText = typedPublishText,
                ProposalCount = typedProposals,
                ProposalCountText = typedProposalText,
                Budget = typedBudget,
                DeliveryDays = typedDelivery,
                SkillsText = PlainString.From(string.Join(", ", skills)),
                Description = typedDesc,
                ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح")),
                IsUnread = PlainBool.From(isUnread),
                EnrichmentStatus = status,
                DiscoveredAt = typedDiscovered,
                EnrichedAt = status == EnrichmentStatus.Enriched ? UtcTimestamp.From(UtcInstant.From(enrichedAt ?? discoveredAt)) : null,
            },
            new ProjectDetails
            {
                ProjectId = typedProjectId,
                Title = typedTitle,
                Url = url,
                Description = typedDesc,
                Budget = typedBudget,
                DeliveryDays = typedDelivery,
                ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح")),
                PublishTimeNumber = typedPublishNumber,
                PublishTimeText = typedPublishText,
                ProposalCount = typedProposals,
                ProposalCountText = typedProposalText,
                Skills = [.. skills.Select(s => new ProjectSkill { Name = SkillName.From(PlainString.From(s)) })],
                Owner = owner,
                Attachments = [.. attachments ?? []],
                EnrichmentStatus = status,
                DiscoveredAt = typedDiscovered,
                EnrichedAt = status == EnrichmentStatus.Enriched ? UtcTimestamp.From(UtcInstant.From(enrichedAt ?? discoveredAt)) : null,
            });
    }

    private sealed record SeedProject(Owner Owner, ProjectSummary Summary, ProjectDetails Details);
}
