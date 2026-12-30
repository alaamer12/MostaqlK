using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Badges;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.Features.Projects.ViewModels;

/// <summary>XAML-bindable row projection for a single detail schema entry.</summary>
// boundary: positional record properties are bound directly by XAML {Binding} in the details layouts.
public sealed record DetailMetaRowBinding(string Key, string Section, int Order, string LabelAr, string Value, bool IsMoney);

/// <summary>XAML-bindable section group projection for detail schema entries.</summary>
// boundary: positional record properties are bound directly by XAML {Binding} in the details layouts.
public sealed record DetailSectionGroupBinding(string Section, string HeaderAr, IReadOnlyList<DetailMetaRowBinding> Rows);

/// <summary>XAML-bindable fact projection for the project details decision strip.</summary>
// boundary: positional record properties are bound directly by XAML {Binding} in the details layouts.
public sealed record DecisionFactBinding(string Key, string LabelAr, string Value, bool IsMoney, bool IsAccent, int Column = 0);

/// <summary>Per-attachment wrapper exposing a download action + live status for a single <see cref="Asset"/>.</summary>
public sealed partial class AttachmentItemViewModel : ObservableObject
{
    private readonly AssetDownloadService _assetDownloadService;
    private readonly SourceId _source;

    public Asset Asset { get; }

    public string FileName => Asset.FileName.Value;

    public string? SizeText => Asset.SizeText?.Value;

    [ObservableProperty]
    public partial AttachmentStatus? Status { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial bool IsResolving { get; set; }

    [ObservableProperty]
    public partial bool IsDownloaded { get; set; }

    private FilePathBrand? _localPath;

    public AttachmentItemViewModel(Asset asset, AssetDownloadService assetDownloadService, SourceId source)
    {
        Asset = asset;
        _assetDownloadService = assetDownloadService;
        _source = source;

        // Initial state: if Asset already has a LocalPath, it's downloaded.
        if (asset.LocalPath is { } localPath && File.Exists(localPath.Primitive.Value))
        {
            IsDownloaded = true;
            _localPath = localPath;
        }
    }

    [RelayCommand]
    public async Task BrowseAsync()
    {
        var url = Asset.RawUrl?.Value ?? Asset.Url?.ToString();
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        try
        {
            await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(url).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("AttachmentItem.BrowseFailed"), ex, new { FileName, Url = url });
        }
    }

    [RelayCommand]
    public async Task RevealAsync()
    {
        if (_localPath is not { } localPath || !File.Exists(localPath.Primitive.Value)) return;

        try
        {
            // Platform-specific reveal (Explorer /select on Windows, open folder elsewhere)
            // lives behind IFileRevealService — no ad hoc #if WINDOWS at this call site.
            await FileRevealService.Current.RevealAsync(localPath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("AttachmentItem.RevealFailed"), ex, new { FileName });
        }
    }

    [TraceInteraction("ResolveCommand")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "ResolveCommand")]
    [RelayCommand]
    public async Task ResolveAsync()
    {
        using var _ = TraceScope.Begin(PlainString.From("ResolveCommand"), new { FileName });
        IsResolving = true;
        StatusMessage = "جارٍ التحميل...";
        try
        {
            var resolution = await _assetDownloadService.ResolveAsync(_source, Asset).ConfigureAwait(false);
            Status = resolution.Status;
            StatusMessage = resolution.Message?.Primitive.Value ?? resolution.LocalPath?.Primitive.Value ?? resolution.Url?.ToString();

            // Actually act on the resolution: open the URL or the downloaded file. Launcher is a
            // UI-bound API — marshal every open onto the main thread (the awaits above resumed on
            // a pool thread under ConfigureAwait(false)).
            if (resolution.Status == AttachmentStatus.ReadyUrl && resolution.Url is { } readyUrl)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                    Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(readyUrl.ToString())).ConfigureAwait(false);
            }
            else if (resolution.Status == AttachmentStatus.Downloaded && resolution.LocalPath is { } localPath)
            {
                IsDownloaded = true;
                _localPath = localPath;

                // On Windows, we can open the file directly.
                await MainThread.InvokeOnMainThreadAsync(() =>
                    Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Microsoft.Maui.ApplicationModel.OpenFileRequest
                    {
                        File = new Microsoft.Maui.Storage.ReadOnlyFile(localPath.Primitive.Value)
                    })).ConfigureAwait(false);
            }
            else if (resolution.Status == AttachmentStatus.ManualDownloadRequired && Asset.RawUrl is { } rawUrl)
            {
                // If manual download is required, we still want to help the user by opening the link.
                await MainThread.InvokeOnMainThreadAsync(() =>
                    Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(rawUrl.Value)).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
        finally
        {
            IsResolving = false;
        }
    }
}

/// <summary>
/// XAML-bindable row for one stored offer row (<see cref="ProjectBidder"/>), hydrated with the
/// rival's <see cref="Performer"/> file when the row's key resolved to a real person id. Unresolved
/// rows (<c>offer:</c>-prefixed keys) render bare by design — they count toward depth but carry no
/// lookup-able identity (R4.13).
/// </summary>
public sealed class BidderItemViewModel
{
    public BidderItemViewModel(ProjectBidder bidder, Performer? performer = null)
    {
        Bidder = bidder;
        Performer = performer;
    }

    public ProjectBidder Bidder { get; }

    /// <summary>The rival's stored performer file, or null when unresolved/never crawled.</summary>
    public Performer? Performer { get; }

    public string DisplayName => Bidder.DisplayName?.Value ?? "مجهول";

    /// <summary>False ⇒ the row is keyed by an offer id, not a person id — show the "بلا معرّف" badge.</summary>
    public bool HasResolvedIdentity => Bidder.IsResolvedIdentity.Value;

    public bool HasBidAmount => Bidder.BidAmount is not null;

    public string BidAmountText => Bidder.BidAmount is { } amount
        ? amount.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    public bool HasDeliveredDays => Bidder.DeliveredDays is not null;

    public string DeliveredDaysText => Bidder.DeliveredDays is { } days
        ? ArabicRelativeTime.Days(days).Value
        : string.Empty;

    public string StateText => Bidder.State?.Value ?? string.Empty;

    public bool HasState => !string.IsNullOrEmpty(StateText);

    public string BidText => Bidder.BidText?.Value ?? string.Empty;

    public bool HasBidText => !string.IsNullOrEmpty(BidText);

    // ---- hydrated performer stats (all absent ⇒ section hidden, never placeholders) ----

    public bool HasPerformer => Performer is not null;

    public string RatingText => Performer?.Rating is { } rating
        ? rating.Primitive.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    public bool HasRating => !string.IsNullOrEmpty(RatingText);

    public string CompletedProjectsText => Performer?.CompletedProjectsCount is { } count
        ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    public bool HasCompletedProjects => !string.IsNullOrEmpty(CompletedProjectsText);

    public string CompletionRateText => Performer?.CompletionRate is { } rate
        ? $"{rate.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%"
        : string.Empty;

    public bool HasCompletionRate => !string.IsNullOrEmpty(CompletionRateText);

    public string LivePresenceText => Performer?.LivePresence is { } presence ? presence.Value : string.Empty;

    public bool HasLivePresence => !string.IsNullOrEmpty(LivePresenceText);

    public string? ProfileUrl => Performer?.ProfileUrl?.ToString();

    public bool HasProfileUrl => !string.IsNullOrWhiteSpace(ProfileUrl);
}

/// <summary>
/// View-model for the project details page (project-details.html): loads a
/// <see cref="ProjectDetails"/> by id and exposes skills/budget/owner-stats/attachments, each
/// attachment wrapped in an <see cref="AttachmentItemViewModel"/> wired to
/// <see cref="AssetDownloadService"/>.
/// </summary>
public sealed partial class ProjectDetailsViewModel : ObservableObject
{
    private readonly IProjectRepository _projectRepository;
    private readonly AssetDownloadService _assetDownloadService;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly SourceFeedStore _store;
    private readonly IProjectBidderRepository _bidderRepository;
    private readonly SourcePipelineOrchestrator _orchestrator;
    private readonly IPerformerRepository _performerRepository;

    /// <summary>The id of the last load request — the Broken state's retry re-issues exactly this.</summary>
    private SourceProjectId _lastRequested;

    public ObservableCollection<ProjectSkill> Skills { get; } = [];

    public ObservableCollection<AttachmentItemViewModel> Attachments { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnrichmentStatus))]
    [NotifyPropertyChangedFor(nameof(EnrichmentBadgeText))]
    [NotifyPropertyChangedFor(nameof(EnrichmentBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(EnrichmentBadgeForeground))]
    [NotifyPropertyChangedFor(nameof(EnrichmentBadgeIcon))]
    [NotifyPropertyChangedFor(nameof(Budget))]
    [NotifyPropertyChangedFor(nameof(Duration))]
    [NotifyPropertyChangedFor(nameof(PublishTimeText))]
    [NotifyPropertyChangedFor(nameof(ProposalCountText))]
    [NotifyPropertyChangedFor(nameof(OwnerName))]
    [NotifyPropertyChangedFor(nameof(OwnerRegisteredAt))]
    [NotifyPropertyChangedFor(nameof(OwnerHiringRateText))]
    [NotifyPropertyChangedFor(nameof(OwnerOpenProjectsText))]
    [NotifyPropertyChangedFor(nameof(OwnerInProgressProjectsText))]
    [NotifyPropertyChangedFor(nameof(OwnerOngoingCommunicationsText))]
    [NotifyPropertyChangedFor(nameof(OwnerCompletedProjectsText))]
    [NotifyPropertyChangedFor(nameof(ShowExecutorSection))]
    [NotifyPropertyChangedFor(nameof(ExecutorName))]
    [NotifyPropertyChangedFor(nameof(ShowRetryAffordance))]
    [NotifyPropertyChangedFor(nameof(SourceNameAr))]
    [NotifyPropertyChangedFor(nameof(OpenOnSourceLabel))]
    [NotifyPropertyChangedFor(nameof(ShowSourceChip))]
    [NotifyPropertyChangedFor(nameof(DiscoveredAtText))]
    [NotifyPropertyChangedFor(nameof(BudgetIsMoney))]
    [NotifyPropertyChangedFor(nameof(OwnerInitials))]
    [NotifyPropertyChangedFor(nameof(OwnerSubLine))]
    [NotifyPropertyChangedFor(nameof(HasOwnerSub))]
    [NotifyPropertyChangedFor(nameof(ClientMeta))]
    [NotifyPropertyChangedFor(nameof(HasClientMeta))]
    [NotifyPropertyChangedFor(nameof(OwnerProfileUrl))]
    [NotifyPropertyChangedFor(nameof(HasOwnerProfileUrl))]
    [NotifyPropertyChangedFor(nameof(OwnerAvatarUrl))]
    [NotifyPropertyChangedFor(nameof(OwnerRatingText))]
    [NotifyPropertyChangedFor(nameof(HasOwnerRating))]
    [NotifyPropertyChangedFor(nameof(HasOwnerCompletedProjects))]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    [NotifyPropertyChangedFor(nameof(ShowDescriptionToggle))]
    public partial ProjectDetails? Details { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// True while the page shows the Provisional shell built from the feed store's in-memory
    /// summary (v3 plan Step 3: a cold details open paints an item shell the same frame, the
    /// awaited <c>GetDetailsAsync</c> only refines it). Never a spinner gate: navigation has
    /// already happened and this page's items always exist — shell → Confirmed, or → Broken with
    /// the retry affordance, never a blocked/blank page.
    /// </summary>
    [ObservableProperty]
    public partial bool IsProvisional { get; set; }

    /// <summary>Broken details state: load failed while navigation already completed — show honest error + retry, keep the UI interactive.</summary>
    public bool IsBroken => HasError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBroken))]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    /// <summary>
    /// Whether the description paragraph is fully expanded (v3 mockup: clamped to a couple of lines
    /// with a "عرض المزيد" toggle). Drives <see cref="DescriptionLineBreakMode"/>,
    /// <see cref="DescriptionMaxLines"/>, <see cref="DescriptionToggleText"/> and the toggle's own
    /// visibility via <see cref="ShowDescriptionToggle"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionLineBreakMode))]
    [NotifyPropertyChangedFor(nameof(DescriptionMaxLines))]
    [NotifyPropertyChangedFor(nameof(DescriptionToggleText))]
    [NotifyPropertyChangedFor(nameof(ShowDescriptionToggle))]
    public partial bool IsDescriptionExpanded { get; set; }

    /// <summary>True once loading has finished with no error — drives the success-state ScrollView.</summary>
    public bool ShowDetails => !IsLoading && !HasError && Details is not null;

    public GlobalAppStatusService GlobalStatus => _globalStatus;

    public EnrichmentStatus EnrichmentStatus => Details?.EnrichmentStatus ?? EnrichmentStatus.Pending;

    public string EnrichmentBadgeText => EnrichmentBadgeStyle.GetText(EnrichmentStatus).Value;

    public string EnrichmentBadgeBackground => EnrichmentBadgeStyle.GetBackgroundHex(EnrichmentStatus).Value;

    public string EnrichmentBadgeForeground => EnrichmentBadgeStyle.GetForegroundHex(EnrichmentStatus).Value;

    public AppIconGlyph EnrichmentBadgeIcon => EnrichmentBadgeStyle.GetIcon(EnrichmentStatus);

    /// <summary>Formatted budget with the project source's currency suffix (e.g., "2,500 - 5,500" + suffix).</summary>
    public string Budget => Details?.Budget is { } rawBudget ? BudgetFormatter.Format(
                rawBudget.AsPlain(),
                MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(Details.Source)?.CurrencySuffix.AsPlain() ?? PlainString.Empty,
                MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(Details.Source)?.CurrencyPlacement
                    ?? MostaqlK.Core.Sources.CurrencyPlacement.Suffix).Value : Placeholder.Unknown;

    /// <summary>Formatted delivery duration in canonical Arabic plural form.</summary>
    public string Duration => Details?.DeliveryDays is { } days ? ArabicRelativeTime.Days(days).Value : Placeholder.Unknown;

    /// <summary>Relative publish time computed dynamically from discovered timestamp.</summary>
    public string PublishTimeText => Details is not null ? ArabicRelativeTime.Since(Details.DiscoveredAt).Value : Placeholder.Unknown;

    /// <summary>Formatted proposal count in canonical Arabic plural form.</summary>
    public string ProposalCountText => Details is not null ? ArabicProposalParser.Format(Details.ProposalCount).Value : Placeholder.Unknown;

    /// <summary>Owner name or fallback.</summary>
    public string OwnerName => Details?.Owner?.Name is { } name && !name.IsNullOrWhiteSpace ? name.Value : Placeholder.Unknown;

    /// <summary>Owner registration date or fallback.</summary>
    public string OwnerRegisteredAt => Details?.Owner?.RegisteredAt is { } reg ? reg.Value : Placeholder.Unknown;

    /// <summary>Formatted owner hiring rate (e.g., "50%", "6.25%" or "لم يحسب بعد").</summary>
    public string OwnerHiringRateText => Details?.Owner?.HiringRatePercent is { } rate
        ? $"{rate.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%"
        : "لم يحسب بعد";

    /// <summary>Owner open projects count or fallback.</summary>
    public string OwnerOpenProjectsText => Details?.Owner?.OpenProjectsCount is { } count ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Placeholder.Unknown;

    /// <summary>Owner in-progress projects count or fallback.</summary>
    public string OwnerInProgressProjectsText => Details?.Owner?.InProgressProjectsCount is { } count ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Placeholder.Unknown;

    /// <summary>Owner ongoing communications count or fallback.</summary>
    public string OwnerOngoingCommunicationsText => Details?.Owner?.OngoingCommunicationsCount is { } count ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Placeholder.Unknown;

    /// <summary>Owner completed projects count or fallback.</summary>
    public string OwnerCompletedProjectsText => Details?.Owner?.CompletedProjectsCount is { } count ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Placeholder.Unknown;

    // -----------------------------------------------------------------
    // v3 details header / decision strip / owner card / description clamp
    // (project-details.html visual truth; all data-driven, zero source-id branches)
    // -----------------------------------------------------------------

    /// <summary>The active source's Arabic display name, for the header caption chip (from the descriptor, never a literal).</summary>
    public string SourceNameAr => SourceDescriptor?.DisplayNameAr.Value ?? string.Empty;

    /// <summary>
    /// Header CTA copy: the mockup's "عرض في {المنصة}" names the PROJECT's own source, not whatever
    /// identity the shell happens to be morphed to (the details page can be opened for a peer
    /// source's project). Pure display text over <see cref="SourceNameAr"/>.
    /// </summary>
    public string OpenOnSourceLabel => string.IsNullOrEmpty(SourceNameAr) ? "عرض في الموقع" : $"عرض في {SourceNameAr}";

    /// <summary>Header source chip is shown only when the descriptor carries a display name.</summary>
    public bool ShowSourceChip => !string.IsNullOrWhiteSpace(SourceNameAr);

    /// <summary>
    /// Discovery timestamp rendered for the header "· اكتُشف {date}" caption. Empty ⇒ the caption is
    /// omitted. Mockup wording is Arabic-month style ("21 أكتوبر 2026 14:32"), so the month name comes
    /// from the shared Arabic month vocabulary instead of an ISO "2026-10-21" string.
    /// </summary>
    public string DiscoveredAtText => Details is null
        ? string.Empty
        : $"{Details.DiscoveredAt.Primitive.Value.DateTime:dd} {ArabicMonth(Details.DiscoveredAt.Primitive.Value.Month)} {Details.DiscoveredAt.Primitive.Value.DateTime:yyyy HH:mm}";

    private static string ArabicMonth(int month) => month is >= 1 and <= 12
        ? MonthNamesAr[month - 1]
        : month.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static readonly string[] MonthNamesAr =
    [
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر",
    ];

    /// <summary>
    /// True when the loaded project's budget is a Latin-currency figure (nafezly "$") that the decision
    /// strip must isolate in <c>FlowDirection=LeftToRight</c>; an Arabic currency stays in the RTL flow.
    /// Pure function of descriptor data (reuses <see cref="DetailSchemaRenderer.MoneyNeedsLtr"/>).
    /// </summary>
    public bool BudgetIsMoney => Details is not null && DetailSchemaRenderer.MoneyNeedsLtr(SourceDescriptor?.CurrencySuffix ?? PlainString.Empty).Value;

    /// <summary>
    /// The DECISION STRIP facts (الميزانية · مدة التسليم · العروض المقدمة · الحالة · نُشر), in the fixed
    /// approved order. Each entry is emitted ONLY when its underlying value is present, so a source that
    /// does not carry one of the fields simply shows fewer facts — never a placeholder, never a branch.
    /// </summary>
    public IReadOnlyList<DecisionFactBinding> DecisionFacts { get; private set; } = [];

    /// <summary>Whether the decision strip has any fact to render (drives the strip + its divider visibility).</summary>
    public bool HasDecisionFacts => DecisionFacts.Count > 0;

    /// <summary>
    /// The owner card's inline stat cells — the descriptor's <c>owner</c>-section rows minus the name and
    /// registration-date fields (which the card renders as the identity line). Absent fields never appear,
    /// so nafezly (name-only owner schema) renders an owner card with no stat cells.
    /// </summary>
    public IReadOnlyList<DetailMetaRowBinding> OwnerStats { get; private set; } = [];

    /// <summary>Whether the owner card has any inline stat cell to render.</summary>
    public bool HasOwnerStats => OwnerStats.Count > 0;

    /// <summary>Whether the owner card renders at all — true when the project carries any owner data.</summary>
    public bool ShowOwnerCard =>
        (Details?.Owner?.Name is { } ownerName && !ownerName.IsNullOrWhiteSpace)
        || Details?.Owner?.RegisteredAt is not null
        || OwnerStats.Count > 0;

    /// <summary>Whether the collapsible "other projects by this client" section has rows.</summary>
    public bool HasOwnerRecentProjects => OwnerRecentProjects.Count > 0;

    /// <summary>First letters of the owner's name for the brand-avatar (two-word names give two letters).</summary>
    public string OwnerInitials => Details?.Owner?.Name is { } name && !name.IsNullOrWhiteSpace
        ? ArabicNameFormatter.GetInitials(name).Value
        : string.Empty;

    /// <summary>Owner sub-line (member-since, as scraped). No country field exists, so none is invented.</summary>
    public string OwnerSubLine => Details?.Owner?.RegisteredAt?.Value ?? string.Empty;

    /// <summary>Whether the owner sub-line has data to show.</summary>
    public bool HasOwnerSub => Details?.Owner?.RegisteredAt is not null;

    /// <summary>Owner meta line scraped from the detail page (profession on mostaql, country on nafezly).</summary>
    public string ClientMeta => Details?.ClientMeta is { } meta ? meta.Primitive.Value : string.Empty;

    /// <summary>Whether the owner card has a meta line to show.</summary>
    public bool HasClientMeta => !string.IsNullOrWhiteSpace(ClientMeta);

    /// <summary>The owner's profile page URL on the source site, when scraped.</summary>
    public string? OwnerProfileUrl => Details?.Owner?.ProfileUrl?.ToString();

    /// <summary>Whether the owner card offers a "view client profile" affordance.</summary>
    public bool HasOwnerProfileUrl => !string.IsNullOrWhiteSpace(OwnerProfileUrl);

    /// <summary>True while the feed store still flags the loaded project unread — the page marks read once on open.</summary>
    public bool IsLoadedUnread => Details is { } d
        && _store.Peek(d.Source)?.Items.Any(i => i.ProjectId == d.ProjectId && i.Summary?.IsUnread.Value == true) == true;

    /// <summary>
    /// True when opening this project should mark it read: either the feed store explicitly lists
    /// it unread, or the row sits outside the store's top-100 slice (e.g. opened from Saved/Search)
    /// where the store cannot know whether it was already read.
    /// </summary>
    public bool ShouldMarkReadOnOpen => Details is { } d
        && (_store.Peek(d.Source)?.Items.FirstOrDefault(i => i.ProjectId == d.ProjectId) is not { } item
            || item.Summary?.IsUnread.Value == true);

    /// <summary>The owner's avatar image URL on the source site, when scraped.</summary>
    public string? OwnerAvatarUrl => Details?.Owner?.AvatarUrl?.ToString();

    /// <summary>Formatted owner rating (e.g. "4.8"), or empty when the site did not rate the owner.</summary>
    public string OwnerRatingText => Details?.Owner?.Rating is { } rating
        ? rating.Primitive.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>Whether the owner carries a rating to display.</summary>
    public bool HasOwnerRating => !string.IsNullOrEmpty(OwnerRatingText);

    /// <summary>Whether the owner carries a completed-projects count to display.</summary>
    public bool HasOwnerCompletedProjects => Details?.Owner?.CompletedProjectsCount is not null;

    /// <summary>
    /// Other projects by the same owner (collapsible "مشاريع أخرى لهذا العميل" section), loaded via
    /// <see cref="IProjectRepository.GetByOwnerAsync"/> and excluding the project on screen.
    /// </summary>
    public ObservableCollection<ProjectSummary> OwnerRecentProjects { get; } = [];

    /// <summary>Whether the project carries any description text (drives the الوصف section).</summary>
    public bool HasDescription => Details?.Description is { } desc && !desc.IsNullOrWhiteSpace;

    /// <summary>Line-break mode for the description: truncated when clamped, wrapping when expanded.</summary>
    public LineBreakMode DescriptionLineBreakMode => IsDescriptionExpanded ? LineBreakMode.WordWrap : LineBreakMode.TailTruncation;

    /// <summary>Max rendered description lines: a short clamp when collapsed, unlimited (0) when expanded.</summary>
    public int DescriptionMaxLines => IsDescriptionExpanded ? 0 : 2;

    /// <summary>The toggle only appears when there is a description long enough that clamping actually hides text.</summary>
    public bool ShowDescriptionToggle =>
        HasDescription && (IsDescriptionExpanded || (NonEmptyString.TryFrom(Details!.Description, out var nonEmptyDesc) && LooksLongEnoughToClamp(nonEmptyDesc).Value));

    /// <summary>Toggle caption: "عرض المزيد" while clamped, "عرض أقل" while expanded.</summary>
    public string DescriptionToggleText => IsDescriptionExpanded ? "عرض أقل" : "عرض المزيد";

    /// <summary>
    /// Heuristic for whether the description exceeds the collapsed 2-line budget on a desktop width.
    /// Approximate by character run + explicit line breaks; a false positive only shows a harmless
    /// "عرض المزيد" that reveals the same short text.
    /// </summary>
    private static PlainBool LooksLongEnoughToClamp(NonEmptyString text) =>
        PlainBool.From(text.Value.Length > 220 || text.Value.Split('\n').Count(l => l.Trim().Length > 0) >= 3);

    [RelayCommand]
    private void ToggleDescription() => IsDescriptionExpanded = !IsDescriptionExpanded;

    /// <summary>
    /// Footer "تحديد كمقروء والعودة": the read flip is OPTIMISTIC — the store overlay marks the
    /// feed row read now and the command returns immediately, so the back-navigation the layout
    /// performs right after this call never waits on the DB. The repository write (the same path
    /// the notification/feed read uses) is deferred through the last-wins queue; the store's read
    /// overlay keeps the row unflagged until the DB truth lands.
    /// </summary>
    [RelayCommand]
    public Task MarkAsReadAsync()
    {
        if (Details is not { } details)
        {
            return Task.CompletedTask;
        }

        var identity = new SourceProjectId(details.Source, details.ProjectId);
        _store.ApplyOptimisticRead(identity.Source, identity.ProjectId);
        DeferredPreferences.Enqueue(NonEmptyString.From(PlainString.From($"read:{identity.Source.ToString()}:{identity.ProjectId.Primitive.Value}")), async () =>
        {
            var result = await _projectRepository.MarkAsReadAsync(identity).ConfigureAwait(false);
            if (!result.IsOk.Value)
            {
                InteractionLogger.Fault(PlainString.From("ProjectDetailsViewModel.MarkAsRead"), new InvalidOperationException(result.Error.InternalMessage.Value));
            }
        });

        return Task.CompletedTask;
    }

    // -----------------------------------------------------------------
    // Schema-driven / capability-gated composition (B4, contract §1/§7/§9)
    // -----------------------------------------------------------------

    /// <summary>
    /// The meta rows for every source section, grouped by the descriptor's <c>SchemaMap</c> section
    /// and ordered within each group by its <c>Order</c>. Built by <see cref="DetailSchemaRenderer"/>
    /// straight from <c>descriptor.SchemaMap</c> + the loaded <see cref="Details"/>; a field with no
    /// value is omitted, and the executor group only appears when the source's
    /// <see cref="SourceCapabilities.HasExecutorInfo"/> holds AND the project carries an executor name.
    /// Empty ⇒ no section is rendered (never an empty header).
    /// </summary>
    public IReadOnlyList<DetailSectionGroupBinding> MetaSections { get; private set; } = [];

    /// <summary>
    /// The Windows details layout's generic schema block: every <see cref="MetaSections"/> group EXCEPT
    /// <c>project</c> (rendered specially as the DECISION STRIP) and <c>owner</c> (rendered specially as
    /// the owner CARD). In practice this is the nafezly-only <c>executor</c> group — kept fully
    /// schema/capability-driven per backend-ui-contract §7 — plus any future generic section. Both the
    /// Windows and Mobile details layouts render this filtered set (decision strip + owner card +
    /// generic schema sections); this filter is by section id (schema data), never a source id.
    /// </summary>
    public IReadOnlyList<DetailSectionGroupBinding> SchemaSections { get; private set; } = [];

    /// <summary>Whether any generic schema section (nafezly's executor block, etc.) is present.</summary>
    public bool HasSchemaSections => SchemaSections.Count > 0;

    /// <summary>
    /// The v15 lossless attribute layer (ADR-0022): every scraped fact without a canonical
    /// column, grouped by <see cref="AttributeSectionKind"/> wire name. Project and owner
    /// attributes share a group when their section kind matches — the section is semantic,
    /// not per-entity. Empty ⇒ the generic block renders nothing extra.
    /// </summary>
    public IReadOnlyList<DetailSectionGroupBinding> AttributeSections { get; private set; } = [];

    /// <summary>Whether the project carries any persisted attribute rows.</summary>
    public bool HasAttributeSections => AttributeSections.Count > 0;

    /// <summary>
    /// Real UI read of <see cref="SourceCapabilities.HasExecutorInfo"/> (contract §1): the executor
    /// affordance is present iff the active source's capability says so AND the row carries a name.
    /// The layout binds section visibility to this so an absent capability never renders empty.
    /// </summary>
    public bool ShowExecutorSection =>
        SourceDescriptor?.Capabilities.HasExecutorInfo.Value == true
        && Details?.ExecutorName is not null;

    /// <summary>The executor name for the gated block (only meaningful when <see cref="ShowExecutorSection"/>).</summary>
    public string ExecutorName => Details?.ExecutorName?.Primitive.Value ?? string.Empty;

    /// <summary>
    /// §9 retry affordance: shown only on a project whose enrichment failed (reachable-but-gated page).
    /// Retrying resets the row to Pending and re-enqueues it through the queue of the project's OWN
    /// source (<see cref="SourcePipelineOrchestrator.For"/> — never the active pipeline, which may be
    /// morphed to a different source when details opened cross-source). Returns whether the retry was
    /// actually enqueued so callers can keep their success toast honest.
    /// </summary>
    public bool ShowRetryAffordance => Details?.EnrichmentStatus == EnrichmentStatus.Failed;

    /// <summary>Skills chip block is rendered only when the project actually has skills (absent ⇒ no section).</summary>
    public bool HasSkills => Skills.Count > 0;

    /// <summary>Attachments block is rendered only when the project actually has attachments (absent ⇒ no section).</summary>
    public bool HasAttachments => Attachments.Count > 0;

    private ISourceDescriptor? SourceDescriptor =>
        Details is null ? null : SourceRegistryProvider.DescriptorFor(Details.Source);

    [RelayCommand]
    public async Task<PlainBool> RetryEnrichmentAsync()
    {
        if (Details is not { } details || details.EnrichmentStatus != EnrichmentStatus.Failed)
        {
            return PlainBool.False;
        }

        var identity = new SourceProjectId(details.Source, details.ProjectId);
        var reset = await _projectRepository.ResetEnrichmentToPendingAsync(identity).ConfigureAwait(false);
        if (!reset.IsOk.Value || !reset.Value.Value)
        {
            return PlainBool.False;
        }

        // Enqueue on the queue belonging to the project's OWN source — the active pipeline may be
        // morphed to a different source when this page opened cross-source.
        await _orchestrator.For(details.Source).Queue.EnqueueAsync(identity).ConfigureAwait(false);

        // Optimistically drop back to Pending so the badge/affordance reflect the re-queued state
        // immediately; marshal the property flip back to the UI thread (the awaits above resumed
        // on a pool thread under ConfigureAwait(false)).
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            details.EnrichmentStatus = EnrichmentStatus.Pending;
            Details = null;
            Details = details;
        }).ConfigureAwait(false);
        return PlainBool.True;
    }

    public ProjectDetailsViewModel(
        IProjectRepository projectRepository,
        AssetDownloadService assetDownloadService,
        GlobalAppStatusService globalStatus,
        SourceFeedStore store,
        IProjectBidderRepository bidderRepository,
        SourcePipelineOrchestrator orchestrator,
        IPerformerRepository performerRepository)
    {
        _projectRepository = projectRepository;
        _bidderRepository = bidderRepository;
        _performerRepository = performerRepository;
        _orchestrator = orchestrator;
        _assetDownloadService = assetDownloadService;
        _globalStatus = globalStatus;
        _store = store;
    }

    [RelayCommand]
    public async Task<PlainBool> OpenOnSourceAsync()
    {
        var url = Details?.Url.ToString();
        if (string.IsNullOrWhiteSpace(url))
        {
            if (Details is { } d && d.ProjectId.Primitive.Value > 0)
            {
                url = MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(d.Source)?.BuildProjectUrl(d.ProjectId).ToString() ?? string.Empty;
            }
            else
            {
                return PlainBool.False;
            }
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return PlainBool.False;
        }

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => Launcher.Default.OpenAsync(url)).ConfigureAwait(false);
            return PlainBool.True;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("ProjectDetailsViewModel.OpenOnSourceAsync"), ex);
            return PlainBool.False;
        }
    }

    /// <summary>
    /// Loads one project's details. Doctrine-compliant shape (v3 plan Step 3): the page item
    /// EXISTS before any query — the shell is built synchronously from the feed store's in-memory
    /// summary when that source's snapshot holds the row — then the (off-render-loop)
    /// <c>GetDetailsAsync</c> refines it to Confirmed, or lands the Broken state with retry while
    /// navigation is already done and the rest of the UI stays interactive.
    /// </summary>
    [RelayCommand]
    public async Task LoadAsync(SourceProjectId projectId)
    {
        _lastRequested = projectId;
        HasError = false;
        ErrorMessage = null;

        // Same-frame shell paint from memory (UI items always exist): if the feed store still
        // holds this project's summary, shape the page shell from it NOW, not after the DB.
        var shell = BuildShellFromStore(projectId);
        if (shell is not null)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Details = shell;
                IsProvisional = true;
                IsLoading = false;
                RebuildMetaSections();
                OnPropertyChanged(nameof(ShowDetails));
            }).ConfigureAwait(false);
        }
        else
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                IsProvisional = false;
                IsLoading = true;
            }).ConfigureAwait(false);
        }

        try
        {
            var result = await _projectRepository.GetDetailsAsync(projectId).ConfigureAwait(false);

            // A newer navigation superseded this load (page reused): drop the stale batch — never
            // paint project A's details under project B's request.
            if (projectId != _lastRequested)
            {
                return;
            }

            if (!result.IsOk.Value)
            {
                // Broken state WITH navigation already done — honest error + retry, not a spinner block.
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    HasError = true;
                    ErrorMessage = result.Error.ExternalMessage.Value;
                }).ConfigureAwait(false);
                return;
            }

            if (result.Value is null)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    HasError = true;
                    ErrorMessage = "لم يتم العثور على تفاصيل هذا المشروع.";
                }).ConfigureAwait(false);
                return;
            }

            var loadedDetails = result.Value;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (projectId != _lastRequested)
                {
                    return;
                }

                Details = loadedDetails;
                IsProvisional = false;

                Skills.Clear();
                foreach (var skill in loadedDetails.Skills)
                {
                    Skills.Add(skill);
                }

                Attachments.Clear();
                foreach (var asset in loadedDetails.Attachments)
                {
                    Attachments.Add(new AttachmentItemViewModel(asset, _assetDownloadService, loadedDetails.Source));
                }

                // Schema-driven meta rows: read the descriptor's SchemaMap/Capabilities, never the source id.
                RebuildMetaSections();
            }).ConfigureAwait(false);

            await LoadBiddersAsync(projectId).ConfigureAwait(false);
            await LoadOwnerRecentAsync().ConfigureAwait(false);

            // Fresh project ⇒ the description clamp starts collapsed (v3 details mockup: "عرض المزيد").
            await MainThread.InvokeOnMainThreadAsync(ResetDescriptionState).ConfigureAwait(false);
        }
        finally
        {
            if (projectId == _lastRequested)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    IsLoading = false;
                    OnPropertyChanged(nameof(ShowDetails));
                    OnPropertyChanged(nameof(HasSkills));
                    OnPropertyChanged(nameof(HasAttachments));
                    OnPropertyChanged(nameof(HasOwnerRecentProjects));
                }).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Who has already offered on this project (v4 R3.4/R5). The section is capability-gated and
    /// row-gated: a source whose pages carry no offer rows (Mostaql today, R4.9) never asks, and an
    /// empty result hides the section rather than drawing an empty list — the same rule the schema
    /// rows follow (R6.9). Nothing here is inferred: the rows are what a detail crawl stored.
    /// </summary>
    private async Task LoadBiddersAsync(SourceProjectId projectId)
    {
        var items = new List<BidderItemViewModel>();
        if (SourceDescriptor?.Capabilities.HasBidderRows.Value == true)
        {
            var rows = await _bidderRepository.GetForProjectAsync(projectId.Source, projectId.ProjectId).ConfigureAwait(false);
            if (rows.IsOk.Value)
            {
                foreach (var bidder in rows.Value)
                {
                    // Hydrate resolved rivals with their stored performer file (rating, completed
                    // projects, live presence, profile/avatar URLs) — unresolved offer-keyed rows
                    // carry no person id and stay bare by design (R4.13).
                    Performer? performer = null;
                    if (bidder.IsResolvedIdentity.Value)
                    {
                        var hydrated = await _performerRepository.GetByKeyAsync(bidder.Source, bidder.PerformerKey).ConfigureAwait(false);
                        if (hydrated.IsOk.Value)
                        {
                            performer = hydrated.Value;
                        }
                    }

                    items.Add(new BidderItemViewModel(bidder, performer));
                }
            }
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (projectId != _lastRequested)
            {
                return;
            }

            Bidders.Clear();
            foreach (var item in items)
            {
                Bidders.Add(item);
            }

            OnPropertyChanged(nameof(HasBidders));
            OnPropertyChanged(nameof(BidderCountText));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads a short list of the same owner's other projects for the collapsible client section.
    /// Skipped entirely when the owner carries no usable id or the source is absent.
    /// </summary>
    private async Task LoadOwnerRecentAsync()
    {
        var details = Details;
        var recent = new List<ProjectSummary>();
        if (details is not null && details.Owner.OwnerId != default)
        {
            var rows = await _projectRepository.GetByOwnerAsync(
                details.Source,
                details.Owner.OwnerId,
                PositiveInt.From(PlainInt.From(5))).ConfigureAwait(false);
            if (rows.IsOk.Value)
            {
                foreach (var summary in rows.Value)
                {
                    if (summary.ProjectId == details.ProjectId)
                    {
                        continue;
                    }

                    recent.Add(summary);
                }
            }
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            OwnerRecentProjects.Clear();
            foreach (var summary in recent)
            {
                OwnerRecentProjects.Add(summary);
            }

            OnPropertyChanged(nameof(HasOwnerRecentProjects));
        }).ConfigureAwait(false);
    }

    /// <summary>The stored offer rows for the project on screen, in the order the page listed them.</summary>
    public ObservableCollection<BidderItemViewModel> Bidders { get; } = [];

    public bool HasBidders => Bidders.Count > 0;

    /// <summary>
    /// The site's own count stays the headline; this says how many of those offers we actually hold an
    /// identity for, because a rival whose person id the page never carried cannot be looked up later.
    /// </summary>
    public string BidderCountText => Bidders.Count == 0
        ? string.Empty
        : $"{Bidders.Count} متقدّمًا";

    /// <summary>
    /// The Broken details state's retry: re-issues the exact last load. The page never left the
    /// navigated state, so retry only re-runs the refine — the shell (if present) keeps painting.
    /// </summary>
    [RelayCommand]
    public Task RetryLoadAsync() => LoadAsync(_lastRequested);

    /// <summary>
    /// Builds the Provisional page shell from the feed store's memory (never a DB read): the
    /// summary-backed facts the decision strip/header can show this frame. Null when the store has
    /// no snapshot row for this id (true cold start) — the layout then shows its shimmer shell.
    /// </summary>
    private ProjectDetails? BuildShellFromStore(SourceProjectId projectId)
    {
        var item = _store.Peek(projectId.Source)?.Items
            .FirstOrDefault(i => i.ProjectId == projectId.ProjectId && i.Summary is not null);
        if (item?.Summary is not { } summary)
        {
            return null;
        }

        return new ProjectDetails
        {
            Source = summary.Source,
            ProjectId = summary.ProjectId,
            Title = summary.Title,
            Url = summary.Url,
            Description = summary.Description,
            Budget = summary.Budget,
            DeliveryDays = summary.DeliveryDays,
            ProjectStatus = summary.ProjectStatus,
            PublishTimeNumber = summary.PublishTimeNumber,
            PublishTimeText = summary.PublishTimeText,
            ProposalCount = summary.ProposalCount,
            ProposalCountText = summary.ProposalCountText,
            EnrichmentStatus = summary.EnrichmentStatus,
            DiscoveredAt = summary.DiscoveredAt,
            EnrichedAt = summary.EnrichedAt,
        };
    }

    /// <summary>
    /// Rebuilds <see cref="MetaSections"/> from the descriptor's <c>SchemaMap</c> + the loaded
    /// <see cref="Details"/>, grouping the renderer's rows by section (in first-appearance order)
    /// while preserving within-section <c>Order</c>. Called whenever the details/skill state changes.
    /// </summary>
    private void RebuildMetaSections()
    {
        var descriptor = SourceDescriptor;
        var details = Details;
        if (descriptor is null || details is null)
        {
            MetaSections = [];
            SchemaSections = [];
            AttributeSections = [];
            DecisionFacts = [];
            OwnerStats = [];
            OnPropertyChanged(nameof(MetaSections));
            OnPropertyChanged(nameof(SchemaSections));
            OnPropertyChanged(nameof(AttributeSections));
            OnPropertyChanged(nameof(HasSchemaSections));
            OnPropertyChanged(nameof(HasAttributeSections));
            OnPropertyChanged(nameof(DecisionFacts));
            OnPropertyChanged(nameof(HasDecisionFacts));
            OnPropertyChanged(nameof(OwnerStats));
            OnPropertyChanged(nameof(HasOwnerStats));
            OnPropertyChanged(nameof(ShowOwnerCard));
            return;
        }

        MetaSections = DetailSchemaRenderer.Render(descriptor, details)
            .GroupBy(r => r.Section)
            .Select(g => new DetailSectionGroup(
                g.Key,
                NonEmptyString.From(DetailSchemaRenderer.SectionTitleAr(PlainString.From(g.Key.ToString()))),
                g.OrderBy(r => r.Order.Value).ToList()))
            .Select(g => new DetailSectionGroupBinding(
                g.Section.ToString(),
                g.HeaderAr.Value,
                g.Rows.Select(r => new DetailMetaRowBinding(
                    r.Key.ToString(),
                    r.Section.ToString(),
                    r.Order.Value,
                    r.LabelAr.Value,
                    r.Value.Value,
                    r.IsMoney.Value)).ToList()))
            .ToList();

        // v15 attribute layer: grouped by section kind, appended to the generic block so
        // both hosts render it through the same schema-driven path (ADR-0022).
        AttributeSections = details.Attributes
            .Concat(details.Owner.Attributes)
            .GroupBy(a => a.Section.ToWire().Value, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new DetailSectionGroupBinding(
                $"attr.{g.Key}",
                AttributeSectionTitle(g.Key),
                g.OrderBy(a => a.Ordinal.Value)
                    .ThenBy(a => a.Key.ToString(), StringComparer.Ordinal)
                    .Select(AttributeRow)
                    .ToList()))
            .ToList();

        // Windows renders the project + owner sections specially (decision strip / owner card);
        // only the remaining generic groups (nafezly's executor block, attribute sections, any
        // future section) go through the generic schema block. Filtered by section id — schema
        // data, never a source id.
        SchemaSections = MetaSections
            .Where(g => g.Section is not ("project" or "owner"))
            .Concat(AttributeSections)
            .ToList();

        // The owner card's inline stat cells = the owner-section rows minus the identity fields.
        OwnerStats = MetaSections
            .FirstOrDefault(g => string.Equals(g.Section, "owner", StringComparison.Ordinal))
            ?.Rows
            .Where(r => r.Key is not ("owner_name" or "registration_date"))
            .ToList() ?? [];

        RebuildDecisionStrip();

        OnPropertyChanged(nameof(MetaSections));
        OnPropertyChanged(nameof(SchemaSections));
        OnPropertyChanged(nameof(AttributeSections));
        OnPropertyChanged(nameof(HasSchemaSections));
        OnPropertyChanged(nameof(HasAttributeSections));
        OnPropertyChanged(nameof(OwnerStats));
        OnPropertyChanged(nameof(HasOwnerStats));
        OnPropertyChanged(nameof(ShowOwnerCard));
    }

    /// <summary>
    /// One attribute value as a schema row: label resolved through the shared <c>field.*</c>
    /// dictionary when the key matches a canonical field name, humanized snake_case otherwise;
    /// display prefers the normalized value and appends the unit when present.
    /// </summary>
    private static DetailMetaRowBinding AttributeRow(ScrapedAttributeValue attribute)
    {
        var value = attribute.NormalizedValue ?? attribute.RawValue;
        var display = attribute.Unit is { } unit && value is { } v
            ? $"{v.Value} {unit.Value}"
            : value?.Value ?? string.Empty;
        return new DetailMetaRowBinding(
            attribute.Key.ToString(),
            $"attr.{attribute.Section.ToWire().Value}",
            attribute.Ordinal.Value,
            AttributeFieldLabel(attribute.Key.ToString()),
            display,
            false);
    }

    /// <summary>
    /// Arabic label for an attribute key: the <c>field.{key}</c> dictionary entry when one
    /// exists (provenance-derived keys ARE canonical field names), else a humanized key so a
    /// source-specific attribute never renders blank or raw snake_case.
    /// </summary>
    private static string AttributeFieldLabel(string key)
    {
        var labelKey = LabelKey.From(PlainString.From($"field.{key}"));
        var resolved = LanguageDictionaryService.Default.ResolveLabel(labelKey, LanguageTag.Arabic);
        return string.Equals(resolved.Value, labelKey.ToString(), StringComparison.Ordinal)
            ? HumanizeKey(key)
            : resolved.Value;
    }

    /// <summary>Arabic header for an attribute section wire name, with humanized fallback.</summary>
    private static string AttributeSectionTitle(string wire)
    {
        var labelKey = LabelKey.From(PlainString.From($"attrsection.{wire}"));
        var resolved = LanguageDictionaryService.Default.ResolveLabel(labelKey, LanguageTag.Arabic);
        return string.Equals(resolved.Value, labelKey.ToString(), StringComparison.Ordinal)
            ? HumanizeKey(wire)
            : resolved.Value;
    }

    /// <summary>snake_case → "Title Case" fallback for keys/sections with no dictionary entry.</summary>
    private static string HumanizeKey(string key)
    {
        var parts = key.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    /// <summary>
    /// Builds the fixed approved DECISION STRIP fact set from the loaded project's own values, in the mockup's
    /// order (الميزانية · مدة التسليم · العروض المقدمة · الحالة · نُشر). A fact is emitted only when its value
    /// is present, so each source shows exactly the subset it carries with no per-source branch and no "—".
    /// </summary>
    private void RebuildDecisionStrip()
    {
        var facts = new List<DecisionFact>();
        if (Details is { } d)
        {
            if (d.Budget is not null && NonEmptyString.TryFrom(PlainString.From(Budget), out var budgetText))
            {
                facts.Add(new DecisionFact(
                    FieldKey.From(PlainString.From("budget")),
                    NonEmptyString.From(PlainString.From("الميزانية")),
                    budgetText,
                    PlainBool.From(BudgetIsMoney),
                    PlainBool.True));
            }

            if (d.DeliveryDays is not null && NonEmptyString.TryFrom(PlainString.From(Duration), out var durationText))
            {
                facts.Add(new DecisionFact(
                    FieldKey.From(PlainString.From("duration")),
                    NonEmptyString.From(PlainString.From("مدة التسليم")),
                    durationText,
                    PlainBool.False,
                    PlainBool.False));
            }

            if (d.ProposalCount.Primitive.Value > 0)
            {
                facts.Add(new DecisionFact(
                    FieldKey.From(PlainString.From("proposals")),
                    NonEmptyString.From(PlainString.From("العروض المقدمة")),
                    NonEmptyString.From(PlainString.From(d.ProposalCount.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    PlainBool.False,
                    PlainBool.False));
            }

            if (d.ProjectStatus is { } status && NonEmptyString.TryFrom(PlainString.From(status.Primitive.Value), out var statusText))
            {
                facts.Add(new DecisionFact(
                    FieldKey.From(PlainString.From("status")),
                    NonEmptyString.From(PlainString.From("الحالة")),
                    statusText,
                    PlainBool.False,
                    PlainBool.True));
            }

            if (d.DiscoveredAt != default && NonEmptyString.TryFrom(PlainString.From(PublishTimeText), out var publishText))
            {
                facts.Add(new DecisionFact(
                    FieldKey.From(PlainString.From("published")),
                    NonEmptyString.From(PlainString.From("نُشر")),
                    publishText,
                    PlainBool.False,
                    PlainBool.False));
            }

            // Project-section schema rows NOT already represented by the fixed facts above
            // (FieldKey.ProjectType, FieldKey.RenewalPeriod, and any future project field) must
            // still render — append them as extra strip facts instead of silently discarding the
            // whole "project" section group.
            var coveredKeys = new HashSet<string>(StringComparer.Ordinal)
            {
                "project_status", "published_date", "budget", "duration", "proposal_count",
            };
            var projectRows = MetaSections
                .FirstOrDefault(g => string.Equals(g.Section, "project", StringComparison.Ordinal))
                ?.Rows;
            if (projectRows is not null)
            {
                foreach (var row in projectRows)
                {
                    if (coveredKeys.Contains(row.Key) || row.Value.Length == 0)
                    {
                        continue;
                    }

                    facts.Add(new DecisionFact(
                        FieldKey.From(PlainString.From(row.Key)),
                        NonEmptyString.From(PlainString.From(row.LabelAr)),
                        NonEmptyString.From(PlainString.From(row.Value)),
                        PlainBool.From(row.IsMoney),
                        PlainBool.False));
                }
            }
        }

        DecisionFacts = facts
            .Select((fact, index) => new DecisionFactBinding(
                fact.Key.ToString(),
                fact.LabelAr.Value,
                fact.Value.Value,
                fact.IsMoney.Value,
                fact.IsAccent.Value,
                index))
            .ToList();
        OnPropertyChanged(nameof(DecisionFacts));
        OnPropertyChanged(nameof(HasDecisionFacts));
    }

    /// <summary>Resets the transient UI state (description clamp) whenever a fresh project is loaded.</summary>
    private void ResetDescriptionState() => IsDescriptionExpanded = false;

    public void SetError(PlainString message)
    {
        Details = null;
        Skills.Clear();
        Attachments.Clear();
        Bidders.Clear();
        OwnerRecentProjects.Clear();
        HasError = true;
        ErrorMessage = message.Value;
        IsLoading = false;
        OnPropertyChanged(nameof(ShowDetails));
    }
}
