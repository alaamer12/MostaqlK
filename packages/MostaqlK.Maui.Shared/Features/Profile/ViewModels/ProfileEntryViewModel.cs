using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Profile.ViewModels;

/// <summary>One structured tag row (skill or interest) shown as a removable chip.</summary>
public sealed class ProfileTagItem
{
    public ProfileTagItem(ProfileTag tag)
    {
        Slug = tag.Slug.Value;
        Name = tag.Name.Value;
    }

    public string Slug { get; }

    public string Name { get; }
}

/// <summary>
/// One manual fact, edited in place the way the mockup does it: a value line that becomes an editor
/// when pressed and commits on selection. R2.5 makes an empty slot a row to fill, so its display text
/// is the invitation — never a dash pretending to be a read value.
/// </summary>
public sealed partial class ProfileEditCell : ObservableObject
{
    private readonly Action _onChanged;

    public ProfileEditCell(
        string key,
        string labelAr,
        string subAr,
        string sourceHintAr,
        IReadOnlyList<string> options,
        bool ltr,
        Action onChanged)
    {
        Key = key;
        LabelAr = labelAr;
        SubAr = subAr;
        SourceHintAr = sourceHintAr;
        Options = options;
        Ltr = ltr;
        _onChanged = onChanged;
        TypedNumber = string.Empty;
    }

    public string Key { get; }

    /// <summary>Grid column inside the equal-thirds cell row (0 = reading start, so RTL puts the price band rightmost as the mockup draws it).</summary>
    public int Column { get; init; }

    public string LabelAr { get; }

    /// <summary>
    /// The mockup's second line for a cell is not one thing: the price band shows the currency, the
    /// delivery shows «أيام» and availability shows what the answer is for. The page view-model fills
    /// this from the ACTIVE descriptor after loading, so a source that prices in a different currency
    /// labels its own band without shared code naming it.
    /// </summary>
    [ObservableProperty]
    public partial string SubAr { get; set; }

    public string SourceHintAr { get; }

    /// <summary>Empty means the fact is a number, so the editor is a numeric entry instead of a picker.</summary>
    public IReadOnlyList<string> Options { get; }

    public bool IsPicker => Options.Count > 0;

    public bool Ltr { get; }

    [ObservableProperty]
    public partial string? Value { get; set; }

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string? SelectedOption { get; set; }

    /// <summary>Bound two-way by the numeric editor; folded into <see cref="Value"/> on commit.</summary>
    [ObservableProperty]
    public partial string TypedNumber { get; set; }

    public bool HasValue => !string.IsNullOrWhiteSpace(Value);

    public string DisplayValue => HasValue ? Value! : "لم تُحدَّد";

    public bool IsFilled => HasValue;

    public int? NumberOrNull => int.TryParse(Value, System.Globalization.CultureInfo.InvariantCulture, out var days) && days > 0 ? days : null;

    partial void OnValueChanged(string? value)
    {
        OnPropertyChanged(nameof(HasValue));
        OnPropertyChanged(nameof(DisplayValue));
        OnPropertyChanged(nameof(IsFilled));
        OnPropertyChanged(nameof(NumberOrNull));
    }

    [RelayCommand]
    private void BeginEdit()
    {
        SelectedOption = IsPicker
            ? (Options.Contains(Value ?? string.Empty, StringComparer.Ordinal) ? Value : null)
            : null;
        TypedNumber = Value ?? string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void Commit()
    {
        if (IsPicker)
        {
            if (!string.IsNullOrWhiteSpace(SelectedOption))
            {
                Value = SelectedOption;
                _onChanged();
            }
        }
        else
        {
            var days = int.TryParse((TypedNumber ?? string.Empty).Trim(), System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                ? parsed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : null;
            if (!string.Equals(days, Value, StringComparison.Ordinal))
            {
                Value = days;
                _onChanged();
            }
        }

        IsEditing = false;
    }

    [RelayCommand]
    private void Cancel()
    {
        SelectedOption = null;
        TypedNumber = Value ?? string.Empty;
        IsEditing = false;
    }

    /// <summary>Clears the fact entirely — an unfilled slot stays unfilled instead of storing a placeholder.</summary>
    [RelayCommand]
    private void Clear()
    {
        var wasFilled = HasValue;
        Value = null;
        SelectedOption = null;
        TypedNumber = string.Empty;
        IsEditing = false;

        // Measured after the value is gone, because R2.5 promises the figure moves with the edit.
        if (wasFilled)
        {
            _onChanged();
        }
    }
}

/// <summary>
/// The v4 profile page: R2.2's second writer of the one profile model, and D2's ruling that this page
/// is primarily an entry form. It edits only what the platform cannot tell us — the structured skill
/// tags and the three self-declared facts the winnability factors consume (B4 budget band, B5 usual
/// delivery, C4 availability).
/// <para>
/// Nothing scraped is editable here, and nothing that has not been read is rendered at all: the
/// site-facts grid, the read log, the session-gated section and the history charts stay ABSENT while
/// their data does not exist (R6.9, D11) — an empty section reads as a broken one.
/// </para>
/// <para>
/// Saving re-derives <c>SettingsKeys.QueryParams</c> from the stored interest tags (R2.1), so the feed
/// filter becomes an output of the model rather than its storage format, and editing a skill can never
/// silently wipe the filter the wizard chose.
/// </para>
/// </summary>
public sealed partial class ProfileEntryViewModel : ObservableObject
{
    internal const string TargetBandKey = "targetBand";
    internal const string DeliveryKey = "delivery";
    internal const string AvailabilityKey = "available";

    private readonly IUserProfileRepository _profiles;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly ActivePipeline _activePipeline;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly MostaqlK.Services.IProfileAvatarStore _avatars;
    private readonly IReadOnlyDictionary<SourceId, ISourceSessionProbe> _probes;
    private readonly IProfileSnapshotRepository _snapshots;

    private SourceId _source = SourceId.LegacyDefaultSource;
    private UserProfile? _loaded;

    /// <summary>The ACTIVE source's reference file, read once per load. Null means this source declares none.</summary>
    private ProfileCanon? _canon;

    /// <summary>The field set of the newest usable crawl, keyed by canon slug. Empty until a read exists.</summary>
    private IReadOnlyDictionary<ProfileCanonKey, PlainString?> _scraped = ProfileFacts.NoScrape;

    private CompletenessResult _completeness = CompletenessResult.NoCanon;

    public ProfileEntryViewModel(
        IUserProfileRepository profiles,
        ISettingsRepository settings,
        SourceRegistry registry,
        ActivePipeline activePipeline,
        GlobalAppStatusService globalStatus,
        MostaqlK.Services.IProfileAvatarStore avatars,
        IEnumerable<ISourceSessionProbe> probes,
        IProfileSnapshotRepository snapshots)
    {
        _profiles = profiles;
        _settings = settings;
        _registry = registry;
        _activePipeline = activePipeline;
        _globalStatus = globalStatus;
        _avatars = avatars;
        // One probe per source that has proven a session-only URL. A source with no probe is
        // NotProbed, which the page reports as "unknown" rather than as a dead session — the
        // difference matters, because D10 exists precisely to stop an unknown from being read
        // as an answer.
        _probes = probes.ToDictionary(x => x.Source, x => x);
        _snapshots = snapshots;
        StatusMessage = string.Empty;
        NewSkillText = string.Empty;
        SourceNameAr = string.Empty;
        CurrencySuffix = string.Empty;
    }

    /// <summary>
    /// The user's own picture for THIS source (D22/D23/D52). It is a file, not a column: the mockup's
    /// avatar stage offers photo / initials / none, and only the photo has to live outside the profile
    /// row. Uploading never claims to be what the site shows — «من ملفي العام» stays unoffered until a
    /// profile read exists (R6.9: absent, not empty). The stage resolves the path itself, the way the
    /// rail does, because a bare string bound to <c>Image.Source</c> goes through the resource-name
    /// lookup on this unpackaged build and paints nothing.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatarPhoto))]
    public partial string? AvatarPhotoPath { get; set; }

    public bool HasAvatarPhoto => !string.IsNullOrWhiteSpace(AvatarPhotoPath);

    public string? InitialsText { get; private set; }

    [RelayCommand]
    private async Task ChoosePhotoAsync()
    {
        try
        {
            var picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "اختر صورتك",
                FileTypes = FilePickerFileType.Images,
            }).ConfigureAwait(false);
            if (picked is null)
            {
                return;
            }

            var stored = await _avatars.SetFromLocalFileAsync(_source, FilePathBrand.From(PlainString.From(picked.FullPath))).ConfigureAwait(false);
            if (!stored.IsOk.Value)
            {
                StatusMessage = stored.Error.ExternalMessage.Value;
                return;
            }

            AvatarPhotoPath = stored.Value.Primitive.Value;
            OnPropertyChanged(nameof(HasAvatarPhoto));
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Profile.AvatarPick"), PlainString.From("E"), new { error = ex.Message });
            StatusMessage = "تعذّر اختيار الصورة.";
        }
    }

    [RelayCommand]
    private void ClearPhoto()
    {
        var cleared = _avatars.Clear(_source);
        if (!cleared.IsOk.Value)
        {
            StatusMessage = cleared.Error.ExternalMessage.Value;
            return;
        }

        AvatarPhotoPath = null;
        OnPropertyChanged(nameof(HasAvatarPhoto));
    }

    public ObservableCollection<ProfileTagItem> Skills { get; } = [];

    public ObservableCollection<ProfileTagItem> Interests { get; } = [];

    public ObservableCollection<ProfileEditCell> Cells { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewProfile))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnythingToSave))]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnythingToSave))]
    public partial bool IsDirty { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));

    [ObservableProperty]
    public partial string NewSkillText { get; set; }

    [ObservableProperty]
    public partial string SourceNameAr { get; set; }

    [ObservableProperty]
    public partial string CurrencySuffix { get; set; }

    public bool HasSkills => Skills.Count > 0;

    public bool HasInterests => Interests.Count > 0;

    public bool HasAnythingToSave => IsDirty && !IsSaving;

    /// <summary>No saved row yet, so the page says so instead of showing blanks.</summary>
    public bool IsNewProfile => _loaded is null && !IsLoading;

    /// <summary>
    /// Whether the stored session still works (v4 D10). Only ever probed on a source that declares
    /// sessions matter AND ships a probe; everywhere else it stays <see cref="SessionProbeState.NotProbed"/>.
    /// </summary>
    [ObservableProperty]
    public partial SessionProbeState SessionState { get; set; }

    /// <summary>The session-gated section renders only when the probe actually said something.</summary>
    public bool HasSessionInfo =>
        SessionState is SessionProbeState.Alive or SessionProbeState.Expired or SessionProbeState.Blocked;

    /// <summary>
    /// The portrait's edge (v4 plan §5's avatar stage): with a live session the site can be read and the
    /// disc keeps its hairline; without one the photo is the user's own to supply, which is what the
    /// mockup's <c>.stage.manual</c> outline means. Anything short of Alive is "not read", including
    /// NotProbed — the stage says what the probe knows, and nothing more.
    /// </summary>
    public bool HasLiveSession => SessionState == SessionProbeState.Alive;

    public string SessionStateAr => SessionState switch
    {
        SessionProbeState.Alive => "الجلسة تعمل",
        SessionProbeState.Expired => "الجلسة منتهية",
        SessionProbeState.Blocked => "الموقع يحجب التحقق الآن",
        SessionProbeState.Unknown => "لم يتأكد التطبيق من الجلسة",
        _ => "لا تُتحقق هذه المنصة من الجلسة",
    };

    /// <summary>
    /// The locked-section caption. R4.13's and D11's rule in one sentence: what a session has not
    /// yielded stays locked, never guessed, and the page says which of the three reasons it is locked.
    /// </summary>
    public string SessionLockHintAr => SessionState switch
    {
        SessionProbeState.Expired => "انتهت الجلسة — اربطها من جديد من الإعدادات ليقرأ التطبيق أسعارك ونتائج عروضك.",
        SessionProbeState.Blocked => "الموقع يحجب الصفحة الآن؛ البيانات المقفلة لم تُقرأ في هذه الجولة.",
        SessionProbeState.Alive => "الجلسة تعمل — ما يُقرأ بها يظهر هنا، وما لم يُقرأ يبقى مقفلًا.",
        _ => "يُقرأ فقط حين تُقبل الجلسة — وإلا يبقى مقفلًا لا مخمَّنًا.",
    };

    // ================= v4 R2.5 / R2.6 / D62: اكتمال مقابل الملف المرجعي =================

    /// <summary>
    /// The missing canon slots the user can fill on this page. R2.5 is the reason this is a live
    /// collection rather than a saved-row read: an empty reference slot is a row to fill, and filling it
    /// moves the figure before anything is written.
    /// </summary>
    public ObservableCollection<string> MissingToEnter { get; } = [];

    /// <summary>Slots only a public read of the profile page can produce — «absent, not empty» (R6.9).</summary>
    public ObservableCollection<string> MissingFromPublicRead { get; } = [];

    /// <summary>Slots the site never sends an anonymous reader (R4.13, §4.6): locked, and said so.</summary>
    public ObservableCollection<string> MissingNeedsSession { get; } = [];

    /// <summary>False when the source ships no reference file: the whole section is omitted, not zeroed.</summary>
    public bool HasCompleteness => _completeness.HasCanon.Value;

    public bool HasGaps => _completeness.Gaps.Count > 0;

    /// <summary>The three gap headings render only over the kinds this source actually has gaps in.</summary>
    public bool HasMissingToEnter => MissingToEnter.Count > 0;

    public bool HasMissingFromPublicRead => MissingFromPublicRead.Count > 0;

    public bool HasMissingNeedsSession => MissingNeedsSession.Count > 0;

    /// <summary>The swept share the ring draws — the engine's ratio, unmodified.</summary>
    public double CompletenessRatio => _completeness.Ratio.Value;

    public string CompletenessBadgeText =>
        _completeness.HasCanon.Value ? FormatScore(_completeness.ScoreOutOf10.Value) + "/10" : string.Empty;

    /// <summary>The mockup's own line («اكتمال 7.5/10 مقابل الملف المرجعي»), with this source's figure.</summary>
    public string CompletenessCaptionAr =>
        _completeness.HasCanon.Value
            ? "اكتمال " + FormatScore(_completeness.ScoreOutOf10.Value) + "/10 مقابل الملف المرجعي لهذه المنصة"
            : string.Empty;

    /// <summary>
    /// How the number was made, in one sentence, because a figure whose arithmetic is hidden is advice
    /// (R1.9). Every slot counts once and nothing is weighted — the reason this page can state a number
    /// while the winnability weights are still deferred (D44, §9.2 item 10).
    /// </summary>
    public string CompletenessLegendAr => _completeness.HasCanon.Value
        ? "كل خانة من " + _completeness.Total.Value + " خانات المرجع تُحسب مرة واحدة بلا أوزان: "
          + _completeness.Filled.Value + " موجودة = " + FormatScore(_completeness.ScoreOutOf10.Value) + " من 10. "
          + "هذا نضج الملف لا جودة صاحبه، والمرجع نفسه يختلف بين المنصتين."
        : string.Empty;

    private static string FormatScore(double score) =>
        score.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The reference slots this source marked <c>ShownAsFact</c> and a read actually filled — the
    /// mockup's top-row cards, and the reason the section is data rather than a field list: the module
    /// chooses which slots are worth a card, the read decides whether there is a value to put in it, and
    /// the page renders whatever comes back. With no read on file the whole section is absent (R6.9),
    /// because six dashes would claim a scrape that never happened.
    /// </summary>
    public IReadOnlyList<ProfileFact> SiteFacts => _completeness.Facts;

    public bool HasSiteFacts => _completeness.HasFacts.Value;

    /// <summary>How many of the cards below are the whole read, stated so the count is not a claim.</summary>
    public string SiteFactsKickerAr => HasSiteFacts
        ? $"{SiteFacts.Count} من {_completeness.Total.Value} خانات المرجع قرأها التطبيق · لا تُعدَّل هنا"
        : string.Empty;

    /// <summary>
    /// Re-measures against what the form holds right now, not against the saved row, so R2.5's promise
    /// — completing a row visibly raises اكتمال — is true while the user types.
    /// </summary>
    private void MeasureCompleteness()
    {
        _completeness = ProfileCompletenessEngine.Measure(_canon, new ProfileFacts(BuildDraft(), _scraped));
        FillGaps();
        RaiseShape();
    }

    private void FillGaps()
    {
        MissingToEnter.Clear();
        MissingFromPublicRead.Clear();
        MissingNeedsSession.Clear();

        foreach (var gap in _completeness.Gaps)
        {
            switch (gap.Fill)
            {
                case ProfileCanonFill.UserEdits:
                    MissingToEnter.Add(gap.LabelAr.Value);
                    break;
                case ProfileCanonFill.SessionRead:
                    MissingNeedsSession.Add(gap.LabelAr.Value);
                    break;
                default:
                    MissingFromPublicRead.Add(gap.LabelAr.Value);
                    break;
            }
        }
    }

    [RelayCommand]
    public Task LoadAsync() => LoadAsync(_globalStatus.ActiveSource);

    public async Task LoadAsync(SourceId source)
    {
        IsLoading = true;
        _source = source;
        var descriptor = _registry.Get(source);
        SourceNameAr = descriptor.DisplayNameAr.Value;
        CurrencySuffix = descriptor.CurrencySuffix.Value;
        _canon = descriptor.ProfileCanon;
        EnsureCells();
        Cell(TargetBandKey).SubAr = descriptor.CurrencySuffix.Value;
        AvatarPhotoPath = _avatars.TryGetPhotoPath(source)?.Primitive.Value;
        InitialsText = InitialsOf(PlainString.From(_loaded?.Username?.Value))?.Value;

        // Not yet asked, so the session section stays absent. Probing is a network call and this page
        // has everything it needs on disk — see the probe below the render, not before it.
        SessionState = SessionProbeState.NotProbed;

        try
        {
            var read = await _profiles.GetAsync(source).ConfigureAwait(false);
            _loaded = read.IsOk.Value ? read.Value : null;
            StatusMessage = read.IsOk.Value ? string.Empty : read.Error.ExternalMessage.Value;

            Skills.Clear();
            foreach (var tag in _loaded?.Skills ?? Array.Empty<ProfileTag>())
            {
                Skills.Add(new ProfileTagItem(tag));
            }

            Interests.Clear();
            foreach (var tag in _loaded?.Interests ?? Array.Empty<ProfileTag>())
            {
                Interests.Add(new ProfileTagItem(tag));
            }

            EnsureCells();
            Cell(TargetBandKey).Value = _loaded?.TargetBand?.Value;
            Cell(AvailabilityKey).Value = _loaded?.Availability?.Value;
            Cell(DeliveryKey).Value = _loaded?.UsualSpeedDays?.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var cell in Cells)
            {
                cell.TypedNumber = cell.Value ?? string.Empty;
                cell.SelectedOption = null;
                cell.IsEditing = false;
            }

            InitialsText = InitialsOf(PlainString.From(_loaded?.Username?.Value))?.Value;
            IsDirty = false;
            await LoadScrapedFieldsAsync(source).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A page must never throw back into an async-void OnAppearing (the crash class the
            // animation-safety rules exist for). The repository reports failure as a value; this is
            // the unexpected path, and it is logged rather than swallowed.
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Profile.Load"), PlainString.From("E"), new { Error = ex.Message });
            StatusMessage = "تعذّر قراءة ملفك لهذه المنصة.";
        }
        finally
        {
            IsLoading = false;
            MeasureCompleteness();
            RaiseShape();
        }

        // The probe runs AFTER the page has rendered, and it is bounded. This is the defect a parity
        // capture caught rather than a code read: the page used to await mostaql.com before showing
        // anything it already had on disk, so a slow site left the profile on its shimmer for as long as
        // the socket took — a live network call inside a local read path. The session section appears
        // when the answer arrives, which is also the honest order: the facts the app holds first, then
        // the site's opinion about the cookie.
        await ProbeSessionAsync(descriptor, source).ConfigureAwait(false);
    }

    /// <summary>
    /// The field set of the newest <em>usable</em> crawl (R2.8): a failed snapshot row is never read, and
    /// having no snapshot at all is not an error — it is the ordinary state of a profile nobody has read
    /// yet, which the ring reports as missing slots rather than as zeros.
    /// </summary>
    private async Task LoadScrapedFieldsAsync(SourceId source)
    {
        var latest = await _snapshots.GetLatestOkAsync(source).ConfigureAwait(false);
        if (!latest.IsOk.Value)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Failure(PlainString.From("Profile.Snapshots"), latest.Error);
            _scraped = ProfileFacts.NoScrape;
            return;
        }

        _scraped = latest.Value is { } snapshot
            ? ProfileFacts.ParseScrapedFields(snapshot.FieldsJson)
            : ProfileFacts.NoScrape;
    }

    [RelayCommand]
    private void AddSkill()
    {
        var text = NewSkillText.Trim();
        NewSkillText = string.Empty;
        if (text.Length == 0
            || Skills.Any(s => string.Equals(s.Name, text, StringComparison.OrdinalIgnoreCase)))
        {
            RaiseShape();
            return;
        }

        var nonEmpty = NonEmptyString.From(PlainString.From(text));
        Skills.Add(new ProfileTagItem(new ProfileTag(nonEmpty, nonEmpty)));
        MarkDirty();
        RaiseShape();
    }

    [RelayCommand]
    private void RemoveSkill(ProfileTagItem? item)
    {
        if (item is not null && Skills.Remove(item))
        {
            MarkDirty();
            RaiseShape();
        }
    }

    [RelayCommand]
    private void RemoveInterest(ProfileTagItem? item)
    {
        if (item is not null && Interests.Remove(item))
        {
            MarkDirty();
            RaiseShape();
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        IsSaving = true;
        try
        {
            var next = BuildDraft();

            // R2.6: the row stores the exact list of missing canon slots, measured over the same facts
            // the ring was drawn from, so the persisted figure and the painted one cannot diverge.
            var measured = ProfileCompletenessEngine.Measure(_canon, new ProfileFacts(next, _scraped));
            next = next with { CompletenessMissing = measured.MissingKeys };

            var written = await _profiles.UpsertAsync(next).ConfigureAwait(false);
            if (!written.IsOk.Value)
            {
                StatusMessage = written.Error.ExternalMessage.Value;
                return;
            }

            _loaded = next;
            _completeness = measured;
            FillGaps();
            DeriveQuery();
            IsDirty = false;
            StatusMessage = "حُفظ.";
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Profile.Save"), PlainString.From("E"), new { Error = ex.Message });
            StatusMessage = "لم يُحفظ — أعد المحاولة.";
        }
        finally
        {
            IsSaving = false;
            RaiseShape();
        }
    }

    /// <summary>Two letters at most — the rail cell is 40px and the mockup's stage shows two.</summary>
    private static PlainString? InitialsOf(PlainString username)
    {
        if (username.IsNullOrWhiteSpace)
        {
            return null;
        }

        var words = username.Value.Split(new[] { ' ', '-', '_', '.' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return null;
        }

        return PlainString.From(words.Length == 1
            ? words[0].Length <= 2 ? words[0] : words[0][..2]
            : new string(new[] { words[0][0], words[1][0] }));
    }

    /// <summary>
    /// How long the page waits for the site before it stops asking. Eight seconds is a decision rather
    /// than a measurement: long beside the route's own measured latency, short enough that a stalled
    /// socket cannot hold a section open indefinitely. Past it the answer is <c>Unknown</c>, which the
    /// page renders as «the app has not confirmed the session» — never as an expiry it did not observe
    /// (D10's whole point).
    /// </summary>
    internal const int ProbeBudgetSeconds = 8;

    private async Task ProbeSessionAsync(ISourceDescriptor descriptor, SourceId source)
    {
        // No probe is run where the source does not need a session at all, and none where no session
        // has been stored: probing without a cookie would report "expired" for a user who never
        // claimed to have one.
        if (!descriptor.Capabilities.NeedsSessionForFullEnrichment.Value
            || !_probes.TryGetValue(source, out ISourceSessionProbe? probe)
            || probe is not { IsAvailable.Value: true }
            || !HasStoredSession(source).Value)
        {
            SessionState = SessionProbeState.NotProbed;
            RaiseShape();
            return;
        }

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(ProbeBudgetSeconds));
        try
        {
            SessionState = await probe.ProbeAsync(budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The site did not answer inside the budget. That is not evidence about the user's cookie.
            SessionState = SessionProbeState.Unknown;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Profile.Probe"), PlainString.From("E"), new { Error = ex.Message });
            SessionState = SessionProbeState.Unknown;
        }

        RaiseShape();
    }

    /// <summary>
    /// A session is "stored" when this source's cookie jar can produce a header. Asked through the
    /// same provider the fetcher uses, so the page cannot claim a session the pipeline would not send.
    /// </summary>
    private PlainBool HasStoredSession(SourceId source)
    {
        try
        {
            var jar = IPlatformApplication.Current?.Services?
                .GetService<MostaqlK.Infrastructure.Http.ICookieJarProvider>()?.For(source);
            return PlainBool.From(jar?.Load() is not null);
        }
        catch (Exception)
        {
            // The jar reads the encrypted store; a failure here means "unknown", never "expired".
            return PlainBool.False;
        }
    }

    private ProfileEditCell Cell(string key) => Cells.First(c => string.Equals(c.Key, key, StringComparison.Ordinal));

    /// <summary>
    /// The profile as the form currently holds it, saved or not. Both the measurement and the write read
    /// this one projection, which is what lets R2.5's figure move while the user types without the page
    /// ever storing a half-edited row.
    /// </summary>
    private UserProfile BuildDraft() => (_loaded ?? new UserProfile { Source = _source }) with
    {
        TargetBand = NonEmptyString.TryFrom(PlainString.From(Cell(TargetBandKey).Value), out var targetBand)
            ? targetBand
            : null,
        Availability = NonEmptyString.TryFrom(PlainString.From(Cell(AvailabilityKey).Value), out var availability)
            ? availability
            : null,
        UsualSpeedDays = Cell(DeliveryKey).NumberOrNull is { } deliveryDays
            ? DurationDays.From(PlainInt.From(deliveryDays))
            : null,
        Skills = Skills.Select(s => new ProfileTag(
            NonEmptyString.From(PlainString.From(s.Slug)),
            NonEmptyString.From(PlainString.From(s.Name)))).ToList(),
        Interests = Interests.Select(i => new ProfileTag(
            NonEmptyString.From(PlainString.From(i.Slug)),
            NonEmptyString.From(PlainString.From(i.Name)))).ToList(),
    };

    /// <summary>
    /// R2.1: the per-source query string is an OUTPUT of the stored interest tags, built by the same
    /// composer the wizard uses, so the two writers cannot disagree about what the feed filters on.
    /// </summary>
    private void DeriveQuery()
    {
        var query = OnboardingQueryComposer.BuildQueryFor(
            _registry.Get(_source),
            Interests.Select(i => FilterFacetValue.From(PlainString.From(i.Slug))).ToList());
        var queryText = query.ToString();
        _settings.Set(_source, SettingsKeys.QueryParams, queryText);
        if (_source == _globalStatus.ActiveSource)
        {
            _activePipeline.Poll.QueryParams = query;
        }
    }

    private void EnsureCells()
    {
        if (Cells.Count > 0)
        {
            return;
        }

        Cells.Add(new ProfileEditCell(
            TargetBandKey, "نطاقك السعري", "تُعدَّل هنا", "لا يُقرأ من الموقع",
            ["10–25", "25–50", "50–100", "100–250", "+250"], true, MarkDirty)
        { Column = 0 });
        Cells.Add(new ProfileEditCell(
            DeliveryKey, "تسليمك المعتاد", "أيام", "يقارن بموعد المشروع",
            Array.Empty<string>(), true, MarkDirty)
        { Column = 1 });
        Cells.Add(new ProfileEditCell(
            AvailabilityKey, "متاح الآن", "لمشروع جديد", "بلاه أنت خارج المنافسة",
            ["نعم", "لا", "بعد أسبوع"], false, MarkDirty)
        { Column = 2 });
    }

    private void MarkDirty()
    {
        if (!IsDirty)
        {
            IsDirty = true;
        }

        // Every edit path in this page funnels through here, so this is where R2.5's promise is kept:
        // the ring and the missing list are re-measured on the keystroke, not on the save.
        MeasureCompleteness();
    }

    private void RaiseShape()
    {
        OnPropertyChanged(nameof(HasSessionInfo));
        OnPropertyChanged(nameof(HasLiveSession));
        OnPropertyChanged(nameof(SessionStateAr));
        OnPropertyChanged(nameof(SessionLockHintAr));
        OnPropertyChanged(nameof(HasSkills));
        OnPropertyChanged(nameof(HasInterests));
        OnPropertyChanged(nameof(IsNewProfile));
        OnPropertyChanged(nameof(HasAnythingToSave));
        OnPropertyChanged(nameof(InitialsText));
        OnPropertyChanged(nameof(HasCompleteness));
        OnPropertyChanged(nameof(HasGaps));
        OnPropertyChanged(nameof(CompletenessRatio));
        OnPropertyChanged(nameof(CompletenessBadgeText));
        OnPropertyChanged(nameof(CompletenessCaptionAr));
        OnPropertyChanged(nameof(CompletenessLegendAr));
        OnPropertyChanged(nameof(HasMissingToEnter));
        OnPropertyChanged(nameof(HasMissingFromPublicRead));
        OnPropertyChanged(nameof(HasMissingNeedsSession));
        OnPropertyChanged(nameof(SiteFacts));
        OnPropertyChanged(nameof(HasSiteFacts));
        OnPropertyChanged(nameof(SiteFactsKickerAr));
    }
}
