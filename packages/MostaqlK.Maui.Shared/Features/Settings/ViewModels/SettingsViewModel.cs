using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Services.Pipeline.WorkerPool;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.PlatformComponents.SettingsRow;

namespace MostaqlK.Features.Settings.ViewModels;

/// <summary>
/// View-model for the settings panel (settings.html): poll interval/rate, notification
/// grouping mode/threshold, dark mode, and the "مشاريع مضافة اليوم" stat card.
/// Values are persisted through <see cref="ISettingsRepository"/> (per-source for the pipeline
/// knobs, global for dark mode/startup) and, on every valid change, pushed live into the running
/// <see cref="IPollService"/>/<see cref="TokenBucketRateLimiter"/>/<see cref="NotificationGrouper"/>
/// instances so changes apply without an app restart. The persistence WRITE is deferred through
/// <see cref="MostaqlK.Core.Platform.DeferredPreferences"/> (ordered last-wins queue): a keystroke
/// never blocks on the settings-file round-trip; the flush lands on Save or app teardown.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    // The per-source values are stored in this source's namespaced settings container, read back
    // through the repository's legacy flat-key fallback (see ISettingsRepository). Dark mode,
    // startup, and polling-active stay deliberately global (app behavior, not per-source).
    /// <summary>
    /// The source whose namespaced preferences this transient VM edits — the live ACTIVE source
    /// (v3 morph), not a startup snapshot: the page is reconstructed per opening, so it always
    /// edits what the rail currently projects (contract §4).
    /// </summary>
    private SourceId _source => _globalStatus?.ActiveSource ?? SourceId.LegacyDefaultSource;

    // No bounds, no defaults, no Arabic messages here any more: every one of them is declared on
    // the setting's descriptor in `SettingsCatalog.Builtin` and read back through the composed
    // catalog (see `DefaultOf` / `SettingsValidator`). This screen used to keep its own copies of
    // all four, which is how it came to advertise a 60s cadence while `PollService` defaulted to
    // 30, and a parallel-fetch ceiling of 16 that `WorkerPool` never enforced.

    /// <summary>Floor for how long the cookie drop zone's spinner stays visible, in milliseconds.</summary>
    private const int SpinnerMinimumVisibleMilliseconds = 500;

    /// <summary>
    /// The catalog key of the session-cookie composite. A row identity in the composed list, not a
    /// persisted preference (the cookie itself lives in <c>CookieStore</c>), so it is not a
    /// <c>SettingsKeys</c> member.
    /// </summary>
    private static readonly SettingKey SessionCookieRowKey = SettingKey.From(PlainString.From("session-cookie"));

    private readonly IPollService _pollService;
    private readonly WorkerPool _workerPool;
    private readonly NotificationGrouper _grouper;
    private readonly IEnrichmentService _enrichmentService;
    private readonly IProjectRepository _projectRepository;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ICookieStoreProvider _cookieStores;
    private readonly ICloseBehaviorService _closeBehaviorService;
    private readonly IStartupService _startupService;
    private readonly ISettingsRepository _settings;
    private readonly PlatformEnablement _enablement;
    private readonly SourceRegistry _registry;
    private readonly SourceContributionRegistry _contributions;
    private readonly IServiceProvider _services;
    private readonly IAuthorityBus? _authorityBus;
    private readonly IFeatureFlagEvaluator? _featureFlags;
    private PlainBool _isLoading;

    [ObservableProperty]
    public partial bool StartupEnabled { get; set; }

    /// <summary>Whether the Launch on Startup setting is supported and visible on this platform.</summary>
    public bool IsStartupVisible => _startupService.IsSupported.Value;

    [ObservableProperty]
    public partial int PollIntervalSeconds { get; set; }

    [ObservableProperty]
    public partial int RequestsPerMinute { get; set; }

    [ObservableProperty]
    public partial int MaxConcurrentDetailFetches { get; set; }

    [ObservableProperty]
    public partial string QueryParams { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IncludeAssets { get; set; }

    [ObservableProperty]
    public partial bool NotificationGroupingEnabled { get; set; }

    /// <summary>
    /// "الطلبات الآمنة" - when on (the default), <see cref="RequestsPerMinute"/> is enforced exactly
    /// as <c>worker-pool-and-rate-limiter.md</c> describes: the bucket holds at most that many
    /// tokens, refills at <c>rpm / 60</c> per second and spaces consecutive requests by one second.
    /// When off, the limiter allows the same <see cref="RequestsPerMinute"/> burst but refills
    /// <see cref="TokenBucketRateLimiter.FastModeRefillMultiplier"/> times faster with no spacing,
    /// which drains a large backlog much faster but sends far more traffic to the monitored site in a
    /// short window.
    /// </summary>
    [ObservableProperty]
    public partial bool SafeRequests { get; set; } = true;

    /// <summary>Tooltip body for the "الطلبات الآمنة" row's (i) affordance.</summary>
    public string SafeRequestsHintText => SafeRequests
        ? $"مُفعّل: يتم توزيع الطلبات على مدار الدقيقة بحد {RequestsPerMinute} طلب/دقيقة مع فاصل ثانية واحدة بين كل طلبين، وهو السلوك الموصى به لتجنّب الحجب من الموقع."
        : $"مُعطّل: يُسمح بإرسال حتى {RequestsPerMinute} طلبات دفعة واحدة ثم تعبئتها من جديد بمعدل أسرع ({TokenBucketRateLimiter.FastModeRefillMultiplier.Value:0}×)، فتُعالج القائمة أسرع بكثير لكن مع خطر أعلى للحجب.";

    /// <summary>Helper copy under the query-params input; the source name comes from its descriptor.</summary>
    public string QueryParamsHelperText =>
        $"معاملات URL إضافية تُمرَّر لصفحة المشاريع في {SourceName} (مثل: category=software-dev)";

    /// <summary>Session-cookie section header; Arabic + Latin source names both come from the descriptor.</summary>
    public string CookieSectionTitle =>
        $"كوكي جلسة {SourceName} ({SourceNameLatin} Session Cookie)";

    /// <summary>
    /// Cosmetic sentence-case of the descriptor's session cookie name for placeholder copy
    /// (the storage/parsing fact stays the exact lowercase value).
    /// </summary>
    private string SessionCookieNameDisplay
    {
        get
        {
            var name = MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(_source)?.SessionCookieName?.Primitive.Value;
            if (string.IsNullOrEmpty(name))
            {
                return "Cookie";
            }

            return char.ToUpperInvariant(name[0]) + name[1..];
        }
    }

    /// <summary>Input hint naming just the session cookie key ("Mostaql_session...").</summary>
    public string SessionKeyPlaceholder => $"{SessionCookieNameDisplay}...";

    /// <summary>Full paste instruction for the cookie field.</summary>
    public string CookiePastePlaceholder => $"الصق قيمة {SessionCookieNameDisplay} هنا...";

    private string SourceName => MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(_source)?.DisplayNameAr.Value ?? "المصدر";
    private string SourceNameLatin => MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(_source)?.DisplayNameLatin.Value ?? SourceName;

    [ObservableProperty]
    public partial NotificationGroupingMode GroupingMode { get; set; }

    [ObservableProperty]
    public partial int GroupingThreshold { get; set; }

    [ObservableProperty]
    public partial bool IsDarkMode { get; set; }

    /// <summary>
    /// "تذكر آخر منصة مفتوحة" — a deliberately-GLOBAL bool (default on). Persisting the flag is the
    /// settings page's whole job here; the startup-restore that honours it (re-projecting the
    /// remembered <see cref="SettingsKeys.ActiveSource"/>) lives outside this VM and is wired by the
    /// parent, so this file must never touch App startup. Read/written through the single
    /// <see cref="ISettingsRepository"/> global path exactly like dark mode / startup.
    /// </summary>
    [ObservableProperty]
    public partial bool RememberLastSource { get; set; } = true;

    /// <summary>
    /// "تنبيهات هذه المنصة" — the per-source notifications on/off switch (v3 mockup). Persisted in
    /// the active source's namespaced container. NOTE: the toast dispatcher does not yet read this
    /// flag; it is exposed cleanly (key + property) so the parent can wire dispatch-side gating.
    /// </summary>
    [ObservableProperty]
    public partial bool SourceNotificationsEnabled { get; set; } = true;

    /// <summary>Number of projects stored for the active source ("الأرشيف" row count).</summary>
    [ObservableProperty]
    public partial int ArchiveCount { get; set; }

    /// <summary>Reveals the inline session-cookie editor behind the "جلسة الإثراء" row's "ربط" link.</summary>
    [ObservableProperty]
    public partial bool IsCookieEditorOpen { get; set; }


    /// <summary>Total stored projects for the active source, for the "الأرشيف" row's "{n} مشروعًا".</summary>
    public string ArchiveCountText => $"{ArchiveCount} مشروعًا";

    partial void OnArchiveCountChanged(int value) => OnPropertyChanged(nameof(ArchiveCountText));

    // -----------------------------------------------------------------
    // Descriptor-driven row visibility (v3 §9: platform-scoped settings).
    // Every flag reads the ACTIVE source's ISourceDescriptor (capabilities / currency), so a
    // source that lacks a capability never renders its row (absent = never rendered, never empty)
    // — zero source-id branches (contract §10 hard rule).
    // -----------------------------------------------------------------

    private MostaqlK.Core.Sources.ISourceDescriptor? ActiveDescriptor =>
        _registry.TryGet(_source, out var descriptor).Value
            ? descriptor
            : MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(_source);

    // -----------------------------------------------------------------
    // /fc adaptive terminology & capability availability
    // -----------------------------------------------------------------

    private LocalizedTerm ResolveLocalizedTerm(SemanticTerm term)
    {
        IReadOnlyList<ISourceDescriptor> selected = ActiveDescriptor is { } descriptor
            ? (global::MostaqlK.Core.Sources.ISourceDescriptor[])[descriptor]
            : [];
        return LexiconShortcuts.LocalizedTerm(term, selected, LanguageTag.Arabic);
    }

    /// <summary>Evaluates <paramref name="capabilityId"/> for the active source through <see cref="FeatureAccess"/> and optional <see cref="IFeatureFlagEvaluator"/>.</summary>
    public FeatureAvailability EvaluateCapability(CapabilityId capabilityId, FeatureFlagKey? gateFlag = null)
    {
        IReadOnlyList<ISourceDescriptor> allSources = _registry.All;
        IReadOnlyList<ISourceDescriptor> selectedSources = ActiveDescriptor is { } descriptor
            ? (global::MostaqlK.Core.Sources.ISourceDescriptor[])[descriptor]
            : [];
        return FeatureAccess.Check(selectedSources, allSources, capabilityId, gateFlag, _featureFlags);
    }

    /// <summary>Evaluates <paramref name="capabilityId"/> coverage for the active source against all registered sources.</summary>
    public CapabilityEvaluation EvaluateActiveSourceCoverage(CapabilityId capabilityId)
    {
        IReadOnlyList<ISourceDescriptor> allSources = _registry.All;
        IReadOnlyList<ISourceDescriptor> selectedSources = ActiveDescriptor is { } descriptor
            ? (global::MostaqlK.Core.Sources.ISourceDescriptor[])[descriptor]
            : [];
        return CapabilityEvaluator.Evaluate(selectedSources, capabilityId, allSources);
    }

    /// <summary>Adaptive singular Arabic term for performer/freelancer on the active source.</summary>
    public string ActivePerformerTerm => ResolveLocalizedTerm(SemanticTerm.Performer).Singular.Value;

    /// <summary>Adaptive plural Arabic term for performers/freelancers on the active source.</summary>
    public string ActivePerformerPluralTerm => ResolveLocalizedTerm(SemanticTerm.Performer).Plural.Value;

    /// <summary>Adaptive singular Arabic term for work opportunity/item on the active source.</summary>
    public string ActiveWorkItemTerm => ResolveLocalizedTerm(SemanticTerm.WorkItem).Singular.Value;

    /// <summary>Adaptive plural Arabic term for work opportunities/items on the active source.</summary>
    public string ActiveWorkItemPluralTerm => ResolveLocalizedTerm(SemanticTerm.WorkItem).Plural.Value;

    /// <summary>Adaptive singular Arabic term for offer/bid on the active source.</summary>
    public string ActiveOfferTerm => ResolveLocalizedTerm(SemanticTerm.Offer).Singular.Value;

    /// <summary>Adaptive singular Arabic term for client/project owner on the active source.</summary>
    public string ActiveClientTerm => ResolveLocalizedTerm(SemanticTerm.Client).Singular.Value;

    /// <summary>Availability of project brief attachments for the active source.</summary>
    public FeatureAvailability AttachmentsCapability => EvaluateCapability(CapabilityCatalog.Attachments);

    /// <summary>Whether the active source supports project attachments.</summary>
    public bool IsAttachmentsSupported => AttachmentsCapability.IsUsable.Value;

    /// <summary>Combined /fc and /ff availability of bidder profiles for the active source.</summary>
    public FeatureAvailability BidderProfilesCapability => EvaluateCapability(CapabilityCatalog.BidderProfiles);

    /// <summary>Whether bidder profiles are usable for the active source under active feature flags.</summary>
    public bool IsBidderProfilesAvailable => BidderProfilesCapability.IsUsable.Value;

    /// <summary>Combined /fc and /ff availability of sniper personalization scoring for the active source.</summary>
    public FeatureAvailability SniperScoringCapability => EvaluateCapability(CapabilityCatalog.SniperScoring);

    /// <summary>Availability of packaged services catalog for the active source.</summary>
    public FeatureAvailability CatalogServicesCapability => EvaluateCapability(CapabilityCatalog.CatalogServices);

    /// <summary>Coverage mode of packaged services catalog on the active source.</summary>
    public CapabilityCoverageMode CatalogServicesCoverage => EvaluateActiveSourceCoverage(CapabilityCatalog.CatalogServices).CoverageMode;

    /// <summary>Arabic platform name for the header caption "إعدادات النظام وإعدادات المنصة الحالية: …".</summary>
    public string ActiveSourceName => ActiveDescriptor?.DisplayNameAr.Value ?? "المنصة";

    /// <summary>Single-letter rail glyph for the header caption's tile.</summary>
    public string ActiveSourceGlyph => ActiveDescriptor?.RailGlyph.Value ?? "•";

    /// <summary>Baked tile icon for the header caption's tile (descriptor data; null → letter fallback).</summary>
    public Microsoft.Maui.Controls.ImageSource? ActiveSourceGlyphImage =>
        MostaqlK.UI.PlatformComponents.SourceRail.SourceGlyphImage.TryLoad(ActiveDescriptor);

    /// <summary>The letter tile shows only when the source's baked icon is absent.</summary>
    public bool ShowsSourceGlyphLetter => ActiveSourceGlyphImage is null;

    partial void OnHasSessionCookieChanged(bool value)
    {
        NotifyCookieLinkCommands();
        if (_isLoading.Value)
        {
            return;
        }

        // The composite's status tone (green when a session exists) is part of its descriptor copy,
        // so the row is rebuilt with it.
        ComposeGroups();
    }

    partial void OnIsCookieEditorOpenChanged(bool value)
    {
        if (_rowsByKey.TryGetValue(SessionCookieRowKey, out var row))
        {
            row.IsExpanded = value;
        }
    }

    /// <summary>
    /// Programmatic clears (close editor, successful save, cookie wipe) empty
    /// <see cref="SessionCookieInput"/>; the row's transient <c>EditText</c> follows so a reopened
    /// editor never resurrects text the store no longer holds. The reverse direction
    /// (<c>EditTextChanged</c> → this property) is wired per-row in <see cref="BuildRow"/>.
    /// </summary>
    partial void OnSessionCookieInputChanged(string value)
    {
        if (_rowsByKey.TryGetValue(SessionCookieRowKey, out var row))
        {
            row.EditText = value;
        }
    }


    public GlobalAppStatusService GlobalStatus => _globalStatus;

    // -----------------------------------------------------------------
    // Catalog-driven surface (settings plugin step 4).
    // `Groups` is what the page will render once the hardcoded layouts are deleted: one row per
    // composed descriptor, built by the `SettingsRow` unit from its descriptor alone. Until step 7
    // the same values are ALSO exposed as the historic per-setting properties (the shipped layouts
    // bind them), so the row callbacks read and write through those properties rather than opening
    // a second persistence path — one mutation route, one live-apply route, no chance for the two
    // surfaces to disagree. The key switch below is that temporary bridge and is deleted with the
    // properties, not grown.
    // -----------------------------------------------------------------

    /// <summary>Sections + rows in catalog order, recomposed on every source switch.</summary>
    public IReadOnlyList<SettingsGroupViewModel> Groups { get; private set; } = [];

    private ComposedSettings _composed = new([], []);
    private readonly Dictionary<SettingKey, SettingsRowViewModel> _rowsByKey = [];

    /// <summary>The composed descriptor for a key, or null when this source does not show it.</summary>
    private SettingsDescriptor? DescriptorOf(SettingKey key) => _composed.Descriptors.FirstOrDefault(d => d.Key == key);

    /// <summary>
    /// Which container a key's value lives in: the composed descriptor's <see cref="SettingsScope"/>
    /// when the row is on the page, the base catalog's when it is hidden, and per-source for a key
    /// neither knows (a module's own key). No call site in this file picks a container by hand any
    /// more — the same answer decides the read, the write, and the "was it ever stored" test, so a row
    /// that changes scope can never leave one of the three reading the old container. That last class
    /// of drift (a row advertising "on all platforms" while its value sat in one platform's container)
    /// is what this seam exists to make impossible.
    /// </summary>
    private SettingsScope ScopeOf(SettingKey key) =>
        DescriptorOf(key)?.Scope
        ?? (SettingsCatalog.TryGetBuiltin(key, out var builtin) ? builtin.Scope : SettingsScope.PerSource);

    private T ReadSetting<T>(SettingKey key, T fallback) => _settings.ReadScoped(ScopeOf(key), _source, key, fallback);

    private void WriteSetting<T>(SettingKey key, T value) => DeferredPreferences.SetScoped(_settings, ScopeOf(key), _source, key, value);

    private PlainBool HasStoredValue(SettingKey key) => _settings.HasValueScoped(ScopeOf(key), _source, key);

    /// <summary>
    /// The default a setting falls back to when nothing is stored: the descriptor's literal, or the
    /// fact it points at on the source descriptor (cadence/rate), so the number exists once.
    /// </summary>
    private int IntDefaultOf(SettingKey key, int fallback)
    {
        var d = DescriptorOf(key);
        if (d is null)
        {
            return fallback;
        }

        return d.DefaultFrom switch
        {
            DefaultFact.RequestsPerMinute => ActiveDescriptor?.DefaultRequestsPerMinute.Primitive.Value ?? fallback,
            _ => int.TryParse(d.DefaultLiteral?.Value, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback,
        };
    }

    private bool BoolDefaultOf(SettingKey key, bool fallback)
    {
        var d = DescriptorOf(key);
        return d is null || !bool.TryParse(d.DefaultLiteral?.Value, out var parsed) ? fallback : parsed;
    }

    private string StringDefaultOf(SettingKey key, string fallback)
    {
        var d = DescriptorOf(key);
        return d?.DefaultLiteral?.Value ?? fallback;
    }

    private void RefreshComposedCatalog()
    {
        var descriptor = ActiveDescriptor;
        _composed = descriptor is null
            ? new ComposedSettings([], [])
            : SettingsCatalog.Compose(descriptor, _contributions.SettingsContribsFor(_source));
    }

    private void ComposeGroups()
    {
        RefreshComposedCatalog();
        if (ActiveDescriptor is null)
        {
            Groups = [];
            _rowsByKey.Clear();
            OnPropertyChanged(nameof(Groups));
            return;
        }

        _rowsByKey.Clear();
        Groups = _composed.Descriptors
            .GroupBy(d => d.Section.Value, StringComparer.Ordinal)
            .Select(group =>
            {
                // A section's Arabic caption is data too: the module that invents a section
                // contributes a SectionHeader row for it, and that row renders first in the group —
                // the shared page holds no key→label map and names no source.
                var header = group.FirstOrDefault(d => d.Shape == SettingsShape.SectionHeader);
                var rows = new List<SettingsRowViewModel>();
                foreach (var descriptor in group)
                {
                    // The section band owns the divider under itself, so the row right after it
                    // must not draw a second line.
                    rows.Add(BuildRow(descriptor, isFirstInSection: rows.Count == 0));
                }

                return new SettingsGroupViewModel(PlainString.From(header?.LabelAr.Value ?? group.Key), rows);
            })
            .ToList();

        OnPropertyChanged(nameof(Groups));
    }

    private SettingsRowViewModel BuildRow(SettingsDescriptor d, bool isFirstInSection = false)
    {
        // The cookie composite's status line is green only when a session actually exists, and the
        // editor band is open only while the user is pasting — both are live state, so the row gets
        // its own copy of the descriptor rather than the catalog mutating per source.
        if (d.Shape == SettingsShape.CookieEditor)
        {
            d = d with { HintTone = HasSessionCookie ? SettingsHintTone.Success : SettingsHintTone.Muted };
        }

        var row = new SettingsRowViewModel(
            d,
            read: () => RowValueOf(d),
            write: v => RowWrite(d, v),
            command: RowCommandOf(d),
            valueText: RowValueTextOf(d),
            commands: RowCommandsOf(d))
        {
            // Position facts, decided here rather than guessed by the renderer.
            ShowTopDivider = d.Shape != SettingsShape.SectionHeader && !isFirstInSection,
            LastScanAt = string.Equals(d.CommandName?.Value, "last-scan", StringComparison.Ordinal) ? _globalStatus.LastScanCompletedAt?.Primitive.Value : null,
            // The platform switcher's lines are enumerated from the registry here, so the renderer
            // never asks which platforms exist and a new source appears without touching shared code.
            PlatformItems = d.Shape == SettingsShape.PlatformSwitches ? BuildPlatformSwitchItems() : [],
        };

        if (d.Shape == SettingsShape.PlatformSwitches)
        {
            row.PlatformSwitchToggled += OnPlatformSwitchToggled;
        }

        if (d.Shape == SettingsShape.CookieEditor)
        {
            row.IsExpanded = IsCookieEditorOpen;
            // The paste field edits the row's transient EditText; the save command reads
            // SessionCookieInput, so the two are bridged here — the only place both are visible.
            row.EditTextChanged += () => SessionCookieInput = row.EditText;
        }

        _rowsByKey[d.Key] = row;
        return row;
    }

    /// <summary>
    /// The cookie row's four affordances as named commands. Which of the two links is visible is
    /// decided by their <c>CanExecute</c> (a session exists or not), so the renderer asks no question
    /// about cookies at all.
    /// </summary>
    private IReadOnlyDictionary<NonEmptyString, System.Windows.Input.ICommand>? RowCommandsOf(SettingsDescriptor d)
    {
        if (d.Shape != SettingsShape.CookieEditor)
        {
            return null;
        }

        return new Dictionary<NonEmptyString, System.Windows.Input.ICommand>
        {
            [NonEmptyString.From(PlainString.From("Open"))] = _cookieConnectCommand,
            [NonEmptyString.From(PlainString.From("Close"))] = CloseCookieEditorCommand,
            [NonEmptyString.From(PlainString.From("Save"))] = SaveSessionCookieCommand,
            [NonEmptyString.From(PlainString.From("Clear"))] = _cookieClearCommand,
            [NonEmptyString.From(PlainString.From("Unlink"))] = _cookieClearCommand,
        };
    }

    private readonly CommunityToolkit.Mvvm.Input.RelayCommand _cookieConnectCommand;
    private readonly CommunityToolkit.Mvvm.Input.RelayCommand _cookieClearCommand;
    private readonly CommunityToolkit.Mvvm.Input.AsyncRelayCommand _openArchiveCommand;

    private void NotifyCookieLinkCommands()
    {
        _cookieConnectCommand.NotifyCanExecuteChanged();
        _cookieClearCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// One line per registered platform: its Arabic name, its state, and whether the user may change
    /// it. The last enabled platform is reported locked (the renderer draws it ON and un-togglable and
    /// the row's hint states the rule), because refusing a click the UI should never have offered is
    /// worse than never offering it.
    /// </summary>
    private IReadOnlyList<SettingsPlatformSwitchItem> BuildPlatformSwitchItems()
    {
        var locked = _enablement.LockedSource;
        return _enablement.AllSources.Select(source => new SettingsPlatformSwitchItem(
            source,
            _registry.Get(source).DisplayNameAr,
            _enablement.IsEnabled(source),
            PlainBool.From(locked is not null && locked == source),
            PlainString.From($"Settings_PlatformSwitch_{source.ToString()}"))).ToList();
    }

    /// <summary>
    /// Applies a platform switch: the invariant is decided by <see cref="PlatformEnablement"/>, the
    /// running pipeline is re-pointed live (no restart), and the row is rebuilt on the next dispatcher
    /// turn so the locked/unlocked state repaints without swapping the visual tree from inside the
    /// toggle event that asked for it.
    /// </summary>
    private void OnPlatformSwitchToggled(SourceId source, PlainBool enabled)
    {
        var result = _enablement.TrySetEnabled(source, enabled);

        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("SettingsViewModel.PlatformSwitch"), PlainString.From("A"), new
        {
            Source = source.ToString(),
            Enabled = enabled.Value,
            Applied = result.Applied.Value,
            ReasonKey = result.ReasonKey?.Value,
        });

        if (result.Applied.Value && _authorityBus is null)
        {
            // PlatformEnablement.TrySetEnabled already publishes SourceEnablementChanged on the
            // shared bus — publishing again here double-fires every subscriber. The direct call
            // is only the no-bus fallback for hosts without IAuthorityBus wired.
            _services.GetService<MostaqlK.Services.Pipeline.SourcePipelineOrchestrator>()
                ?.SetPlatformEnabled(source, enabled);
        }

        MainThread.BeginInvokeOnMainThread(ComposeGroups);
    }

    private object? RowValueOf(SettingsDescriptor d)
    {
        var key = d.Key;
        if (key == SettingsKeys.PollIntervalSeconds) return PollIntervalSeconds;
        if (key == SettingsKeys.MaxRequestsPerMinute) return RequestsPerMinute;
        if (key == SettingsKeys.MaxConcurrentDetailFetches) return MaxConcurrentDetailFetches;
        if (key == SettingsKeys.SafeRequests) return SafeRequests;
        if (key == SettingsKeys.QueryParams) return QueryParams;
        if (key == SettingsKeys.IncludeAssets) return IncludeAssets;
        if (key == SettingsKeys.NotificationGroupingEnabled) return NotificationGroupingEnabled;
        if (key == SettingsKeys.EnableSourceNotifications) return SourceNotificationsEnabled;
        if (key == SettingsKeys.GroupingMode) return GroupingMode.ToString();
        if (key == SettingsKeys.GroupingThreshold) return GroupingThreshold;
        if (key == SettingsKeys.IsDarkMode) return IsDarkMode;
        if (key == SettingsKeys.StartupEnabled) return StartupEnabled;
        if (key == SettingsKeys.RememberLastSource) return RememberLastSource;
        if (key == SettingsKeys.CloseBehaviorRemembered) return RememberCloseBehavior;
        // The close-behavior row's authority is the service the window-closing path reads, not the
        // repository: "ask every time" is a cleared flag rather than a stored action.
        if (key == SettingsKeys.CloseBehaviorAction)
        {
            return SelectedCloseBehaviorIndex switch
            {
                1 => "MinimizeToTray",
                2 => "Exit",
                _ => "Ask",
            };
        }

        // A contributed (module-local) key: read straight through the repository with the CLR type
        // the descriptor declares — which is how a row the view-model has never heard of works.
        return d.Value switch
        {
            SettingsValueKind.Bool => ReadSetting(d.Key, BoolDefaultOf(d.Key, false)),
            SettingsValueKind.Int => ReadSetting(d.Key, IntDefaultOf(d.Key, 0)),
            SettingsValueKind.Enum => ReadSetting(d.Key, StringDefaultOf(d.Key, string.Empty)),
            _ => ReadSetting(d.Key, StringDefaultOf(d.Key, string.Empty)),
        };
    }

    private void RowWrite(SettingsDescriptor d, object? value)
    {
        var key = d.Key;
        if (key == SettingsKeys.PollIntervalSeconds) { PollIntervalSeconds = ToInt(value, PollIntervalSeconds); return; }
        if (key == SettingsKeys.MaxRequestsPerMinute) { RequestsPerMinute = ToInt(value, RequestsPerMinute); return; }
        if (key == SettingsKeys.MaxConcurrentDetailFetches) { MaxConcurrentDetailFetches = ToInt(value, MaxConcurrentDetailFetches); return; }
        if (key == SettingsKeys.GroupingThreshold) { GroupingThreshold = ToInt(value, GroupingThreshold); return; }
        if (key == SettingsKeys.GroupingMode)
        {
            if (CanonicalEnum.TryParse<NotificationGroupingMode>(PlainString.From(value?.ToString()), out var parsedMode, ignoreCase: PlainBool.False))
            {
                GroupingMode = parsedMode;
            }
            return;
        }
        if (key == SettingsKeys.SafeRequests) { SafeRequests = ToBool(value); return; }
        if (key == SettingsKeys.IncludeAssets) { IncludeAssets = ToBool(value); return; }
        if (key == SettingsKeys.NotificationGroupingEnabled) { NotificationGroupingEnabled = ToBool(value); return; }
        if (key == SettingsKeys.EnableSourceNotifications) { SourceNotificationsEnabled = ToBool(value); return; }
        if (key == SettingsKeys.IsDarkMode) { IsDarkMode = ToBool(value); return; }
        if (key == SettingsKeys.StartupEnabled) { StartupEnabled = ToBool(value); return; }
        if (key == SettingsKeys.RememberLastSource) { RememberLastSource = ToBool(value); return; }
        if (key == SettingsKeys.QueryParams) { QueryParams = value?.ToString() ?? string.Empty; return; }
        if (key == SettingsKeys.CloseBehaviorRemembered) { RememberCloseBehavior = ToBool(value); return; }
        if (key == SettingsKeys.CloseBehaviorAction)
        {
            SelectedCloseBehaviorIndex = value?.ToString() switch
            {
                "MinimizeToTray" => 1,
                "Exit" => 2,
                _ => 0,
            };
            return;
        }

        // Anything the view-model has no property for (a source's own contributed row, a future
        // setting) persists straight through the repository and validates through the shared
        // checker — the path every new setting takes from step 7 onward.
        var error = SettingsValidator.Validate(d, value is null ? null : PlainString.From(value.ToString() ?? string.Empty));
        if (error is { } message)
        {
            SetRowError(d.Key, message);
            return;
        }

        ClearRowError(d.Key);
        WriteSetting(d.Key, value);
    }

    private static int ToInt(object? value, int fallback) => value switch
    {
        int i => i,
        string s when int.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => fallback,
    };

    private static bool ToBool(object? value) => value switch
    {
        bool b => b,
        string s when bool.TryParse(s, out var parsed) => parsed,
        _ => false,
    };

    private System.Windows.Input.ICommand? RowCommandOf(SettingsDescriptor d) => d.Shape switch
    {
        SettingsShape.ActionButton when string.Equals(d.CommandName?.Value, "Save", StringComparison.Ordinal) => SaveCommand,
        SettingsShape.CookieEditor => UploadSessionCookieCommand,
        SettingsShape.ReadOnlyStat when string.Equals(d.CommandName?.Value, "open-archive", StringComparison.Ordinal) => _openArchiveCommand,
        _ => null,
    };

    private string? RowValueTextOf(SettingsDescriptor d) => d.Shape switch
    {
        SettingsShape.ReadOnlyStat when string.Equals(d.Key.AsPlain().Value, "archive", StringComparison.Ordinal) => ArchiveCountText,
        SettingsShape.CookieEditor => SessionCookieStatusText,
        _ => null,
    };

    public void SetRowError(SettingKey key, DiagnosticMessage message)
    {
        if (_rowsByKey.TryGetValue(key, out var row))
        {
            row.ErrorText = message.ToString();
        }
    }

    public void ClearRowError(SettingKey key)
    {
        if (_rowsByKey.TryGetValue(key, out var row))
        {
            row.ErrorText = null;
        }
    }

    /// <summary>
    /// Validation feedback surfaced to the UI (reusing <c>LabelWithSubText</c>'s
    /// external/fix message shape). Empty when every field is currently valid.
    /// </summary>
    [ObservableProperty]
    public partial string ValidationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasValidationError { get; set; }

    public SettingsViewModel(
        IPollService pollService,
        TokenBucketRateLimiter rateLimiter,
        WorkerPool workerPool,
        NotificationGrouper grouper,
        IEnrichmentService enrichmentService,
        IProjectRepository projectRepository,
        GlobalAppStatusService globalStatus,
        ICookieStoreProvider cookieStoreProvider,
        ICloseBehaviorService closeBehaviorService,
        IStartupService startupService,
        ISettingsRepository settings,
        SourceContributionRegistry contributions,
        PlatformEnablement enablement,
        SourceRegistry registry,
        IServiceProvider services)
    {
        _cookieStores = cookieStoreProvider;
        _pollService = pollService;
        // Retained in constructor signature for DI compatibility; live rate mutations publish FlowPolicyChanged on IAuthorityBus (FLW-W06).
        _ = rateLimiter;
        _workerPool = workerPool;
        _grouper = grouper;
        _enrichmentService = enrichmentService;
        _projectRepository = projectRepository;
        _globalStatus = globalStatus;
        _closeBehaviorService = closeBehaviorService;
        _startupService = startupService;
        _settings = settings;
        _contributions = contributions;
        _enablement = enablement;
        _registry = registry;
        _services = services;
        _authorityBus = services.GetService<IAuthorityBus>();
        _featureFlags = services.GetService<IFeatureFlagEvaluator>();

        // The cookie row's links are the only controls whose visibility is a state question rather
        // than a data one; CanExecute carries the state so the renderer stays source-blind.
        _cookieConnectCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
            () => OpenCookieEditorCommand.Execute(null), () => !HasSessionCookie);
        _cookieClearCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
            () => ClearSessionCookieCommand.Execute(null), () => HasSessionCookie);
        // The archive stat's "view" affordance jumps to the projects feed — the same destination the
        // retired desktop-only click handler used (OnViewArchiveClicked → AppRoutes.Projects).
        _openArchiveCommand = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(
            () => AppRoutes.NavigateAsync(AppRoutes.Projects));

        // Refresh the composed catalog first so LoadFromPreferences reads the active source's
        // defaults and scopes, then compose the UI rows once all loaded values are in place.
        RefreshComposedCatalog();
        LoadFromPreferences();
        _isLoading = PlainBool.True;
        RefreshCookieStatus();
        _isLoading = PlainBool.False;
        ComposeGroups();

        // Guarded the same way LoadFromPreferences guards its own initial reads: setting
        // RememberCloseBehavior here must not itself trigger OnRememberCloseBehaviorChanged
        // (which would otherwise call ForgetRememberedAction() on every VM construction whenever
        // nothing is currently remembered).
        _isLoading = PlainBool.True;
        RefreshCloseBehaviorStatus();
        _isLoading = PlainBool.False;

        _ = LoadProjectsAddedTodayAsync();
        _ = LoadArchiveCountAsync();
    }

    /// <summary>
    /// Re-points the settings surface after a source morph (the rail tiles or the header
    /// <see cref="MostaqlK.UI.PlatformComponents.SourceRail.SourceSwitchTiles"/> switched the active
    /// platform). The global projection is already applied inside the tiles unit
    /// (<see cref="MostaqlK.Services.SourceMorph.ApplyOptimistic"/>); this only repaints what reads
    /// <see cref="_source"/>: the per-source preference rows, the contributed sections, the session
    /// cookie read-out, and the descriptor-driven visibility/name/currency display properties (plain
    /// getters over <c>ActiveDescriptor</c>, so they must be re-raised explicitly). Reuses the exact
    /// private loads the constructor runs — no new mutation paths, no source-id branch.
    /// </summary>
    public void RefreshForActiveSource()
    {
        // Refresh the composed catalog before reading preferences so LoadFromPreferences uses the
        // new source's defaults/scopes, then rebuild Groups so every SettingsRow binds fresh values.
        RefreshComposedCatalog();
        LoadFromPreferences();
        _isLoading = PlainBool.True;
        RefreshCookieStatus();
        _isLoading = PlainBool.False;
        ComposeGroups();

        foreach (var name in new[]
                 {
                     nameof(ActiveSourceName),
                     nameof(ActiveSourceGlyph),
                     nameof(ActiveSourceGlyphImage),
                     nameof(ShowsSourceGlyphLetter),
                     nameof(ActivePerformerTerm),
                     nameof(ActivePerformerPluralTerm),
                     nameof(ActiveWorkItemTerm),
                     nameof(ActiveWorkItemPluralTerm),
                     nameof(ActiveOfferTerm),
                     nameof(ActiveClientTerm),
                     nameof(AttachmentsCapability),
                     nameof(IsAttachmentsSupported),
                     nameof(BidderProfilesCapability),
                     nameof(IsBidderProfilesAvailable),
                     nameof(SniperScoringCapability),
                     nameof(CatalogServicesCapability),
                     nameof(CatalogServicesCoverage),
                     nameof(QueryParamsHelperText),
                     nameof(CookieSectionTitle),
                     nameof(SessionKeyPlaceholder),
                     nameof(CookiePastePlaceholder),
                     nameof(ShowDevelopmentCookieNote),
                     nameof(SafeRequestsHintText),
                     nameof(HasSessionCookie),
                     nameof(SessionCookieStatusText),
                     nameof(ArchiveCountText),
                 })
        {
            OnPropertyChanged(name);
        }

        _ = LoadProjectsAddedTodayAsync();
        _ = LoadArchiveCountAsync();
    }

    // -----------------------------------------------------------------
    // Session cookie ("ملف الجلسة")
    // -----------------------------------------------------------------

    /// <summary>
    /// The session store for the LIVE active source (v3 morph). The cookie card's copy already
    /// follows <see cref="_source"/>; the operations now do too, so switching the rail makes the
    /// card manage the other source's session while each store stays bound to its own descriptor's
    /// keys/jar (Mostaql keeps <c>cookie_mostaql</c> and its legacy migration untouched).
    /// </summary>
    private CookieStore ActiveCookieStore => _cookieStores.For(_source);

    /// <summary>True once a session cookie is stored, which switches the row to its "active" copy.</summary>
    [ObservableProperty]
    public partial bool HasSessionCookie { get; set; }

    /// <summary>Human-readable state of the stored cookie, shown under the upload button.</summary>
    [ObservableProperty]
    public partial string SessionCookieStatusText { get; set; } = string.Empty;

    /// <summary>Bound to the session cookie entry text box in settings layouts.</summary>
    [ObservableProperty]
    public partial string SessionCookieInput { get; set; } = string.Empty;

    /// <summary>
    /// True while the picked file is being parsed and encrypted. Drives the drop zone's spinner
    /// and disables the command, so the (short but non-instant) DPAPI round-trip is visible
    /// feedback rather than an unexplained frozen frame.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UploadSessionCookieCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearSessionCookieCommand))]
    public partial bool IsCookieBusy { get; set; }

    /// <summary>Transient "saved" state of the drop zone (green outline + check).</summary>
    [ObservableProperty]
    public partial bool IsCookieSuccess { get; set; }

    /// <summary>Transient "rejected" state of the drop zone (red outline + cross).</summary>
    [ObservableProperty]
    public partial bool IsCookieError { get; set; }

    /// <summary>Result line under the drop zone; empty while idle.</summary>
    [ObservableProperty]
    public partial string CookieFeedbackText { get; set; } = string.Empty;

    /// <summary>The upload affordance is inert while a previous upload is still being encrypted.</summary>
    public bool IsCookieIdle => !IsCookieBusy;

    partial void OnIsCookieBusyChanged(bool value) => OnPropertyChanged(nameof(IsCookieIdle));

    /// <summary>
    /// Only true in development builds, where this source's cookie jar still accepts a plaintext
    /// <c>cookies.txt</c> next to the repo / an env var. A shipped build reads the cookie solely
    /// from the encrypted store, so this note must not appear there.
    /// </summary>
    public bool ShowDevelopmentCookieNote => ActiveCookieStore.DevelopmentFallbacksEnabled.Value;

    private void RefreshCookieStatus()
    {
        HasSessionCookie = ActiveCookieStore.HasCookie.Value;
        SessionCookieStatusText = ActiveCookieStore.HasCookie.Value
            ? $"جلسة محفوظة ({ActiveCookieStore.CookieCount.Value} كوكيز) - آخر تحديث {ActiveCookieStore.UpdatedAtUtc?.Primitive.Value.ToLocalTime():yyyy/MM/dd HH:mm}"
            : "لا توجد جلسة محفوظة. بدون ملف الجلسة لن يتمكن التطبيق من تنزيل مرفقات المشاريع.";
    }

    /// <summary>
    /// Lets the user pick a browser-exported cookie file and stores it encrypted in the local
    /// database. Only the parsed header is kept - the picked file itself is never copied anywhere.
    /// </summary>
    [TraceInteraction("UploadSessionCookieCommand")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "Picker/IO failure surfaced as a validation message")]
    [RelayCommand(CanExecute = nameof(IsCookieIdle))]
    public async Task UploadSessionCookieAsync()
    {
        using var _ = TraceScope.Begin(PlainString.From("UploadSessionCookieCommand"));
        try
        {
            var picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "اختر ملف الجلسة (cookies.txt)",
            }).ConfigureAwait(false);

            if (picked is null)
            {
                return;
            }

            IsCookieSuccess = false;
            IsCookieError = false;
            IsCookieBusy = true;
            CookieFeedbackText = "جارٍ التحقق من الملف وتشفيره...";

            var content = await File.ReadAllTextAsync(picked.FullPath).ConfigureAwait(false);

            // Parsing + DPAPI encryption + the SQLite write take a few hundred milliseconds; keep
            // the spinner on screen for at least that long so the state change reads as a
            // deliberate step rather than a flicker.
            var save = ActiveCookieStore.SaveFromFileContentAsync(PlainString.From(content));
            await Task.WhenAll(save, Task.Delay(SpinnerMinimumVisibleMilliseconds)).ConfigureAwait(false);
            var saveResult = save.Result;

            IsCookieBusy = false;

            if (saveResult.IsError.Value || saveResult.Value.Value == 0)
            {
                IsCookieError = true;
                CookieFeedbackText = "تعذّر قراءة أي كوكيز صالحة من الملف المحدد.";
                SetValidationError("تعذّر قراءة أي كوكيز صالحة من الملف المحدد.");
                return;
            }

            var count = saveResult.Value.Value;
            IsCookieSuccess = true;
            CookieFeedbackText = $"تم حفظ {count} كوكيز مُشفّرة بنجاح.";
            ClearValidationError();
            RefreshCookieStatus();
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            IsCookieBusy = false;
            IsCookieError = true;
            CookieFeedbackText = "تعذّر حفظ ملف الجلسة.";
            SetValidationError("تعذّر حفظ ملف الجلسة.");
        }
    }

    /// <summary>Deletes the stored session so the app goes back to anonymous scraping.</summary>
    [TraceInteraction("ClearSessionCookieCommand")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "Delete failure logged inside CookieStore")]
    [RelayCommand(CanExecute = nameof(IsCookieIdle))]
    public async Task ClearSessionCookieAsync()
    {
        using var _ = TraceScope.Begin(PlainString.From("ClearSessionCookieCommand"));

        // Destructive action — ask first. Secondary = "مسح" (proceed); Primary/dismiss = cancel.
        var nativeWindow = ConfirmationBox.TryGetActiveNativeWindow();
        if (nativeWindow is not null)
        {
            var confirm = await ConfirmationBox.ShowAsync(
                nativeWindow,
                title: PlainString.From("مسح الجلسة"),
                message: PlainString.From("سيتم مسح بيانات الجلسة المخزنة. هل تريد المتابعة؟"),
                primaryText: PlainString.From("إلغاء"),
                secondaryText: PlainString.From("مسح")).ConfigureAwait(false);

            if (!confirm.IsSecondary.Value)
            {
                return;
            }
        }

        var clearResult = await ActiveCookieStore.ClearAsync().ConfigureAwait(false);
        if (clearResult.IsError.Value)
        {
            IsCookieError = true;
            CookieFeedbackText = "تعذّر مسح بيانات الجلسة.";
            SetValidationError("تعذّر مسح بيانات الجلسة.");
            return;
        }

        IsCookieSuccess = false;
        IsCookieError = false;
        CookieFeedbackText = string.Empty;
        SessionCookieInput = string.Empty;
        ClearValidationError();
        RefreshCookieStatus();
    }

    /// <summary>
    /// Saves the raw cookie string entered in the text box.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsCookieIdle))]
    public async Task SaveSessionCookieAsync()
    {
        if (string.IsNullOrWhiteSpace(SessionCookieInput))
        {
            SetValidationError("يرجى إدخال قيمة الكوكي.");
            return;
        }

        try
        {
            IsCookieBusy = true;
            var content = SessionCookieInput.Trim();
            // If just a raw value or header was entered, format appropriately for saving — the
            // session cookie NAME is the source's own fact, taken from its descriptor.
            var sessionName = MostaqlK.Core.Sources.SourceRegistryProvider.DescriptorFor(_source)?.SessionCookieName?.Primitive.Value;
            if (sessionName is not null && !content.Contains(sessionName) && !content.Contains("Cookie:"))
            {
                content = $"{sessionName}={content}";
            }

            var save = ActiveCookieStore.SaveFromFileContentAsync(PlainString.From(content));
            await Task.WhenAll(save, Task.Delay(SpinnerMinimumVisibleMilliseconds)).ConfigureAwait(false);
            var saveResult = save.Result;

            IsCookieBusy = false;

            if (saveResult.IsError.Value || saveResult.Value.Value == 0)
            {
                IsCookieError = true;
                SetValidationError("تعذّر قراءة كوكي صالح من النص المدخل.");
                return;
            }

            IsCookieSuccess = true;
            SessionCookieInput = string.Empty;
            ClearValidationError();
            RefreshCookieStatus();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SettingsViewModel.SaveSessionCookieAsync"), ex);
            IsCookieBusy = false;
            IsCookieError = true;
            SetValidationError("تعذّر حفظ الكوكي.");
        }
    }

    // -----------------------------------------------------------------
    // "جلسة الإثراء" inline editor (v3 settings row)
    // -----------------------------------------------------------------

    /// <summary>Opens the compact cookie editor behind the session row's "ربط كوكيز" link.</summary>
    [RelayCommand]
    private void OpenCookieEditor() => IsCookieEditorOpen = true;

    /// <summary>Closes the editor back to the row's compact value + "ربط/إلغاء الربط" link.</summary>
    [RelayCommand]
    private void CloseCookieEditor()
    {
        IsCookieEditorOpen = false;
        SessionCookieInput = string.Empty;
    }

    // -----------------------------------------------------------------
    // Close-to-tray confirmation ("إغلاق التطبيق" / CloseBehaviorService)
    // -----------------------------------------------------------------

    /// <summary>
    /// True once the user has ticked "remember my choice" on the X-button confirmation dialog
    /// (see <see cref="ICloseBehaviorService"/>), so every later click silently repeats the same
    /// action without asking again. Toggling this row off is the settings-side equivalent of the
    /// standalone <c>tools/reset-close-behavior-preference.ps1</c> script.
    /// </summary>
    [ObservableProperty]
    public partial bool RememberCloseBehavior { get; set; }

    /// <summary>Human-readable summary of the remembered choice, or that none is remembered.</summary>
    [ObservableProperty]
    public partial string CloseBehaviorStatusText { get; set; } = string.Empty;

    /// <summary>
    /// Index corresponding to: 0 = Ask every time, 1 = Minimize to tray, 2 = Exit.
    /// Bound to the CloseBehavior Picker in settings layouts.
    /// </summary>
    [ObservableProperty]
    public partial int SelectedCloseBehaviorIndex { get; set; }

    private void RefreshCloseBehaviorStatus()
    {
        var remembered = _closeBehaviorService.GetRememberedAction();
        RememberCloseBehavior = remembered is not null;
        SelectedCloseBehaviorIndex = remembered switch
        {
            CloseAction.MinimizeToTray => 1,
            CloseAction.Exit => 2,
            _ => 0
        };
        CloseBehaviorStatusText = remembered switch
        {
            CloseAction.Exit => "سيتم إغلاق التطبيق نهائيًا عند الضغط على X دون سؤالك مرة أخرى.",
            CloseAction.MinimizeToTray => "سيستمر التطبيق بالعمل في الخلفية عند الضغط على X دون سؤالك مرة أخرى.",
            _ => "سيُسألك التطبيق عن السلوك المطلوب في كل مرة تضغط فيها على X.",
        };
    }

    partial void OnSelectedCloseBehaviorIndexChanged(int value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        switch (value)
        {
            case 1:
                _closeBehaviorService.RememberAction(CloseAction.MinimizeToTray);
                break;
            case 2:
                _closeBehaviorService.RememberAction(CloseAction.Exit);
                break;
            default:
                _closeBehaviorService.ForgetRememberedAction();
                break;
        }

        RefreshCloseBehaviorStatus();
    }

    partial void OnRememberCloseBehaviorChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        if (!value)
        {
            // Turning the toggle off is the only direction settable from here - it forgets the
            // remembered choice so the confirmation dialog is shown again next time. There is no
            // stored choice to "remember" from this row alone (that only happens via the dialog's
            // own checkbox), so flipping it back on would have nothing to persist.
            _closeBehaviorService.ForgetRememberedAction();
        }

        RefreshCloseBehaviorStatus();
    }

    private void LoadFromPreferences()
    {
        _isLoading = PlainBool.True;

        // Every fallback is the descriptor's own default (resolved through the composed catalog), so
        // an untouched install agrees with the service that consumes the value — the disagreement
        // this replace removes was: screen said 60s, PollService said 30; screen said parallel max
        // 16, WorkerPool enforces none; screen said threshold 5, catalog said 3.
        PollIntervalSeconds = ReadSetting(SettingsKeys.PollIntervalSeconds, IntDefaultOf(SettingsKeys.PollIntervalSeconds, 30));
        RequestsPerMinute = ReadSetting(SettingsKeys.MaxRequestsPerMinute, IntDefaultOf(SettingsKeys.MaxRequestsPerMinute, 2));
        MaxConcurrentDetailFetches = ReadSetting(SettingsKeys.MaxConcurrentDetailFetches, IntDefaultOf(SettingsKeys.MaxConcurrentDetailFetches, 2));
        QueryParams = ReadSetting(SettingsKeys.QueryParams, StringDefaultOf(SettingsKeys.QueryParams, string.Empty));
        IncludeAssets = ReadSetting(SettingsKeys.IncludeAssets, BoolDefaultOf(SettingsKeys.IncludeAssets, false));
        NotificationGroupingEnabled = ReadSetting(SettingsKeys.NotificationGroupingEnabled, BoolDefaultOf(SettingsKeys.NotificationGroupingEnabled, false));
        SourceNotificationsEnabled = ReadSetting(SettingsKeys.EnableSourceNotifications, BoolDefaultOf(SettingsKeys.EnableSourceNotifications, true));
        SafeRequests = ReadSetting(SettingsKeys.SafeRequests, BoolDefaultOf(SettingsKeys.SafeRequests, true));
        // The OS is the authority for "يبدأ مع النظام": the registry can be edited outside the app
        // (or a write can fail), and IStartupService.IsStartupEnabled reads it directly, so the row
        // cannot show a state Windows will not honor. Where the platform has no startup API at all,
        // the stored preference is the only answer there is.
        StartupEnabled = _startupService.IsSupported.Value
            ? _startupService.IsStartupEnabled.Value
            : ReadSetting(SettingsKeys.StartupEnabled, false);
        RememberLastSource = ReadSetting(SettingsKeys.RememberLastSource, true);
        GroupingThreshold = ReadSetting(SettingsKeys.GroupingThreshold, IntDefaultOf(SettingsKeys.GroupingThreshold, 5));
        // Seed from the theme the app already resolved at startup (App.xaml.cs, which honours a
        // `--theme=light|dark` argument over the stored preference) and only fall back to the
        // preference / effective theme when no explicit theme was applied. Reading the preference unconditionally
        // here would silently undo that startup override the moment this page is constructed.
        IsDarkMode = Application.Current?.UserAppTheme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => HasStoredValue(SettingsKeys.IsDarkMode).Value
                ? ReadSetting(SettingsKeys.IsDarkMode, false)
                : Application.Current?.RequestedTheme == AppTheme.Dark,
        };

        var storedMode = ReadSetting(SettingsKeys.GroupingMode, nameof(NotificationGroupingMode.EndOfMinute));
        GroupingMode = CanonicalEnum.TryParseOrDefault(
            PlainString.From(storedMode),
            NotificationGroupingMode.EndOfMinute,
            ignoreCase: PlainBool.False);

        _isLoading = PlainBool.False;

        // The Picker bridges the enum as an index; refresh it once the mode is seeded so the
        // control shows the stored row on first paint (same guarded pattern as every other load).

        // Apply the loaded values to the live pipeline services right away, so the running
        // instances always reflect whatever was last persisted (e.g. after an app restart).
        ApplyPollSettings();
        ApplyWorkerSettings();
        ApplyGroupingSettings();
        ApplyAssetSettings();
    }

    private async Task LoadProjectsAddedTodayAsync()
    {
        var result = await _projectRepository.CountAddedTodayAsync(_source).ConfigureAwait(false);
        if (!result.IsError.Value)
        {
            _globalStatus.SetProjectsAddedToday(result.Value);
        }
    }

    /// <summary>Loads the active source's total stored-project count for the "الأرشيف" row.</summary>
    private async Task LoadArchiveCountAsync()
    {
        var result = await _projectRepository.CountTrackedAsync(_source).ConfigureAwait(false);
        if (!result.IsError.Value)
        {
            ArchiveCount = result.Value.Tracked.Value;
        }
    }

    partial void OnPollIntervalSecondsChanged(int value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        if (!TryValidate(SettingsKeys.PollIntervalSeconds, value))
        {
            return;
        }

        WriteSetting(SettingsKeys.PollIntervalSeconds, value);
        ApplyPollSettings();
    }

    partial void OnRequestsPerMinuteChanged(int value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        if (!TryValidate(SettingsKeys.MaxRequestsPerMinute, value))
        {
            return;
        }

        WriteSetting(SettingsKeys.MaxRequestsPerMinute, value);
        ApplyPollSettings();
    }

    partial void OnMaxConcurrentDetailFetchesChanged(int value)
    {
        if (_isLoading.Value) return;
        if (!TryValidate(SettingsKeys.MaxConcurrentDetailFetches, value))
        {
            return;
        }

        WriteSetting(SettingsKeys.MaxConcurrentDetailFetches, value);
        ApplyWorkerSettings();
    }

    partial void OnQueryParamsChanged(string value)
    {
        if (_isLoading.Value) return;
        WriteSetting(SettingsKeys.QueryParams, value ?? string.Empty);
        ApplyPollSettings();
    }

    partial void OnIncludeAssetsChanged(bool value)
    {
        if (_isLoading.Value) return;
        WriteSetting(SettingsKeys.IncludeAssets, value);
        ApplyAssetSettings();
    }

    partial void OnNotificationGroupingEnabledChanged(bool value)
    {
        if (_isLoading.Value) return;
        WriteSetting(SettingsKeys.NotificationGroupingEnabled, value);
        ApplyGroupingSettings();
        // Grouping alters global delivery batching rather than muting notifications; signal global policy refresh with IsMuted=false.
        _authorityBus?.Publish(new NotificationPolicyChanged(null, PlainBool.False));
    }

    partial void OnSafeRequestsChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        WriteSetting(SettingsKeys.SafeRequests, value);
        ApplyPollSettings();
    }

    partial void OnStartupEnabledChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        WriteSetting(SettingsKeys.StartupEnabled, value);
        _startupService.SetStartupEnabled(PlainBool.From(value));
    }

    partial void OnGroupingModeChanged(NotificationGroupingMode value)
    {

        if (_isLoading.Value)
        {
            return;
        }

        WriteSetting(SettingsKeys.GroupingMode, value.ToString());
        ApplyGroupingSettings();
    }

    partial void OnGroupingThresholdChanged(int value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        // EndOfMinute ignores the threshold, so a non-positive value is only invalid for the
        // modes that actually consume it (AfterMinutes / AfterCount). This cross-key condition is
        // the one rule a descriptor cannot state on its own (it depends on ANOTHER row's value),
        // so it stays here explicitly rather than being smuggled into the contract as a flag.
        if (GroupingMode != NotificationGroupingMode.EndOfMinute
            && !TryValidate(SettingsKeys.GroupingThreshold, value))
        {
            return;
        }

        ClearValidationError();
        WriteSetting(SettingsKeys.GroupingThreshold, value);
        ApplyGroupingSettings();
    }

    partial void OnIsDarkModeChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        WriteSetting(SettingsKeys.IsDarkMode, value);
        ApplyTheme();
    }

    partial void OnRememberLastSourceChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        // Global (not per-source) like dark mode / startup — the same single mutation path. The
        // restore consumer lives outside this VM (parent-wired at startup); here we only persist.
        WriteSetting(SettingsKeys.RememberLastSource, value);
    }

    partial void OnSourceNotificationsEnabledChanged(bool value)
    {
        if (_isLoading.Value)
        {
            return;
        }

        // Per-source, namespaced container — every other pipeline knob uses the same path.
        WriteSetting(SettingsKeys.EnableSourceNotifications, value);
        _authorityBus?.Publish(new NotificationPolicyChanged(_source, PlainBool.From(!value)));
    }

    private ActivePipeline? CurrentActivePipeline => _services.GetService<ActivePipeline>();

    private void ApplyPollSettings()
    {
        var orchestrator = _services.GetService<SourcePipelineOrchestrator>();
        var pipelines = orchestrator?.All;
        if (pipelines is not { Count: > 0 })
        {
            // No orchestrator (headless/tests): publish FlowPolicyChanged on the authority bus
            // instead of mutating any concrete rate limiter directly (FLW-W06).
            var pollService = CurrentActivePipeline?.Poll ?? _pollService;
            pollService.PollIntervalSeconds = ActiveDescriptor is { } fallbackDescriptor
                ? fallbackDescriptor.ClampPollInterval(MostaqlK.Types.Brands.PollIntervalSeconds.From(PlainInt.From(Math.Max(1, PollIntervalSeconds))))
                : MostaqlK.Types.Brands.PollIntervalSeconds.From(PlainInt.From(Math.Max(1, PollIntervalSeconds)));
            pollService.QueryParams = QueryString.From(PlainString.From(QueryParams));
            _authorityBus?.Publish(new FlowPolicyChanged(
                _source,
                RateLimitRpm.From(PlainInt.From(Math.Max(1, RequestsPerMinute))),
                RequestedConcurrency: null,
                SafeRequests: PlainBool.From(SafeRequests)));
            return;
        }

        // Global rows (cadence + spacing policy) reach EVERY pipeline — each clamps the shared
        // number against its own site floor, so saving cannot bypass a platform's minimum.
        // Per-source rows (rpm budget, query params) stay on the pipeline they belong to.
        var interval = MostaqlK.Types.Brands.PollIntervalSeconds.From(PlainInt.From(Math.Max(1, PollIntervalSeconds)));
        var safe = PlainBool.From(SafeRequests);
        var boundsResolver = _services.GetService<MostaqlK.Core.Configuration.EffectiveConfigResolver>();
        foreach (var pipeline in pipelines)
        {
            pipeline.Poll.PollIntervalSeconds = pipeline.Descriptor.ClampPollInterval(interval);
            var requestedRpm = pipeline.Source == _source
                ? Math.Max(1, RequestsPerMinute)
                : _settings.Get(
                    pipeline.Source,
                    SettingsKeys.MaxRequestsPerMinute,
                    pipeline.Descriptor.DefaultRequestsPerMinute.Primitive.Value);
            var effectiveRpm = boundsResolver is not null
                ? boundsResolver.Resolve(new MostaqlK.Core.Configuration.ConfigResolutionRequest(
                    SettingsKeys.MaxRequestsPerMinute,
                    PlainInt.From(requestedRpm),
                    ResolveFeatureSurface(),
                    ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
                    MostaqlK.Core.Environment.EnvironmentContext.Mode,
                    pipeline.Source,
                    Entitlement: null,
                    ConfigBoundDirection.LowerIsSafer)).Effective.Value
                : pipeline.Descriptor.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(requestedRpm))).Primitive.Value;
            _authorityBus?.Publish(new FlowPolicyChanged(
                pipeline.Source,
                RateLimitRpm.From(PlainInt.From(Math.Max(1, effectiveRpm))),
                RequestedConcurrency: null,
                SafeRequests: safe));
            if (pipeline.Source == _source)
            {
                pipeline.Poll.QueryParams = QueryString.From(PlainString.From(QueryParams));
            }
        }
    }

    private static FeatureSurface ResolveFeatureSurface() => CurrentPlatform.Current switch
    {
        AppPlatform.Android => FeatureSurface.MauiAndroid,
        AppPlatform.iOS => FeatureSurface.MauiIos,
        _ => FeatureSurface.MauiDesktop,
    };

    private void ApplyGroupingSettings()
    {
        _grouper.Mode = GroupingMode;
        _grouper.Enabled = PlainBool.From(NotificationGroupingEnabled);

        if (GroupingMode == NotificationGroupingMode.AfterMinutes)
        {
            _grouper.AfterMinutesThreshold = PositiveInt.From(PlainInt.From(Math.Max(1, GroupingThreshold)));
        }
        else if (GroupingMode == NotificationGroupingMode.AfterCount)
        {
            _grouper.AfterCountThreshold = PositiveInt.From(PlainInt.From(Math.Max(1, GroupingThreshold)));
        }

        if (!NotificationGroupingEnabled)
        {
            // Disabled grouping must not strand already-buffered items in memory.
            _grouper.FlushNow();
        }
    }

    private void ApplyWorkerSettings()
    {
        var requestedFetches = Math.Max(1, MaxConcurrentDetailFetches);
        var boundsResolver = _services.GetService<MostaqlK.Core.Configuration.EffectiveConfigResolver>();
        var orchestrator = _services.GetService<SourcePipelineOrchestrator>();
        if (orchestrator?.All is { Count: > 0 } pipelines)
        {
            // Global concurrency budget: every pipeline's pool reconfigures through EffectiveConfigResolver.
            foreach (var pipeline in pipelines)
            {
                var effectiveFetches = boundsResolver is not null
                    ? boundsResolver.Resolve(new MostaqlK.Core.Configuration.ConfigResolutionRequest(
                        SettingsKeys.MaxConcurrentDetailFetches,
                        PlainInt.From(requestedFetches),
                        ResolveFeatureSurface(),
                        ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
                        MostaqlK.Core.Environment.EnvironmentContext.Mode,
                        pipeline.Source,
                        Entitlement: null,
                        ConfigBoundDirection.LowerIsSafer)).Effective.Value
                    : requestedFetches;
                pipeline.Pool.Reconfigure(PositiveInt.From(PlainInt.From(Math.Max(1, effectiveFetches))));
            }

            return;
        }

        var fallbackFetches = boundsResolver is not null
            ? boundsResolver.Resolve(new MostaqlK.Core.Configuration.ConfigResolutionRequest(
                SettingsKeys.MaxConcurrentDetailFetches,
                PlainInt.From(requestedFetches),
                ResolveFeatureSurface(),
                ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
                MostaqlK.Core.Environment.EnvironmentContext.Mode,
                _source,
                Entitlement: null,
                ConfigBoundDirection.LowerIsSafer)).Effective.Value
            : requestedFetches;
        (CurrentActivePipeline?.Pool ?? _workerPool).Reconfigure(PositiveInt.From(PlainInt.From(Math.Max(1, fallbackFetches))));
    }

    private void ApplyAssetSettings()
    {
        (CurrentActivePipeline?.Enrichment ?? _enrichmentService)
            .DownloadAssets = PlainBool.From(IncludeAssets);
    }

    private void ApplyTheme()
    {
        // Dark-mode gets applied via MAUI's built-in per-app theme switch. The sidebar's own
        // dark-mode row (AppSidebar.OnDarkModeToggleToggled) applies the same UserAppTheme/
        // Preferences write directly so it works from every page, not just Settings; both stay
        // in sync via Application.RequestedThemeChanged.
        if (Application.Current is { } app)
        {
            app.UserAppTheme = IsDarkMode ? AppTheme.Dark : AppTheme.Light;
        }
    }

    /// <summary>
    /// The one validation entry point for a numeric row: the rule (bounds + message) is read off
    /// the setting's descriptor by <see cref="SettingsValidator"/>, so a source that overrides
    /// `Min`/`Max`/`ErrorAr` changes what is accepted without any code knowing it exists. The
    /// offending message is shown both in the page-level banner (historic) and on the row itself
    /// (what the catalog-driven renderer uses).
    /// </summary>
    private bool TryValidate(SettingKey key, int value)
    {
        var descriptor = DescriptorOf(key);
        var error = descriptor is null ? null : SettingsValidator.Validate(descriptor, PlainString.From(value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        if (error is { } message)
        {
            SetValidationError(message.ToString());
            SetRowError(key, message);
            return false;
        }

        ClearValidationError();
        ClearRowError(key);
        return true;
    }

    private void SetValidationError(string message)
    {
        ValidationMessage = message;
        HasValidationError = true;
    }

    private void ClearValidationError()
    {
        ValidationMessage = string.Empty;
        HasValidationError = false;
    }

    [TraceInteraction("SaveCommand")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SaveCommand surfaces persistence failure in ValidationMessage")]
    [RelayCommand]
    public async Task SaveAsync()
    {
        using var _ = TraceScope.Begin(PlainString.From("SaveCommand"));
        try
        {
            // Every field already applies live on change and persists through the DEFERRED
            // last-wins queue (v3 frame decoupling: keystroke-rate edits never block-write the
            // settings store on the UI thread). Save = confirm nothing is pending: drain the
            // queue so the click guarantees durability before any teardown.
            await DeferredPreferences.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            ValidationMessage = "تعذر حفظ الإعدادات. لم يتم استبدال ملف الإعدادات؛ راجع سجل الأحداث ثم أعد المحاولة.";
            HasValidationError = true;
        }
    }
}
