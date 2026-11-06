using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Features.Profile.ViewModels;

/// <summary>One structured tag row (skill or interest) shown as a removable chip.</summary>
public sealed class ProfileTagItem
{
    public ProfileTagItem(ProfileTag tag)
    {
        Slug = tag.Slug;
        Name = tag.Name;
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

    public int? NumberOrNull => int.TryParse(Value, out var days) && days > 0 ? days : null;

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
            var days = int.TryParse((TypedNumber ?? string.Empty).Trim(), out var parsed) && parsed > 0
                ? parsed.ToString()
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
        if (HasValue)
        {
            _onChanged();
        }

        Value = null;
        SelectedOption = null;
        TypedNumber = string.Empty;
        IsEditing = false;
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

    private SourceId _source = SourceId.Default;
    private UserProfile? _loaded;

    public ProfileEntryViewModel(
        IUserProfileRepository profiles,
        ISettingsRepository settings,
        SourceRegistry registry,
        ActivePipeline activePipeline,
        GlobalAppStatusService globalStatus)
    {
        _profiles = profiles;
        _settings = settings;
        _registry = registry;
        _activePipeline = activePipeline;
        _globalStatus = globalStatus;
        StatusMessage = string.Empty;
        NewSkillText = string.Empty;
        SourceNameAr = string.Empty;
        CurrencySuffix = string.Empty;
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

    [RelayCommand]
    public Task LoadAsync() => LoadAsync(_globalStatus.ActiveSource);

    public async Task LoadAsync(SourceId source)
    {
        IsLoading = true;
        _source = source;
        var descriptor = _registry.Get(source);
        SourceNameAr = descriptor.DisplayNameAr;
        CurrencySuffix = descriptor.CurrencySuffix;
        EnsureCells();
        Cell(TargetBandKey).SubAr = descriptor.CurrencySuffix;

        try
        {
            var read = await _profiles.GetAsync(source);
            _loaded = read.IsOk ? read.Value : null;
            StatusMessage = read.IsOk ? string.Empty : read.Error.ExternalMessage;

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
            Cell(TargetBandKey).Value = _loaded?.TargetBand;
            Cell(AvailabilityKey).Value = _loaded?.Availability;
            Cell(DeliveryKey).Value = _loaded?.UsualSpeedDays?.ToString();
            foreach (var cell in Cells)
            {
                cell.TypedNumber = cell.Value ?? string.Empty;
                cell.SelectedOption = null;
                cell.IsEditing = false;
            }

            IsDirty = false;
        }
        catch (Exception ex)
        {
            // A page must never throw back into an async-void OnAppearing (the crash class the
            // animation-safety rules exist for). The repository reports failure as a value; this is
            // the unexpected path, and it is logged rather than swallowed.
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark("Profile.Load", "E", new { Error = ex.Message });
            StatusMessage = "تعذّر قراءة ملفك لهذه المنصة.";
        }
        finally
        {
            IsLoading = false;
            RaiseShape();
        }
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

        Skills.Add(new ProfileTagItem(new ProfileTag(text, text)));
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
            var next = (_loaded ?? new UserProfile { Source = _source }) with
            {
                TargetBand = Cell(TargetBandKey).Value,
                Availability = Cell(AvailabilityKey).Value,
                UsualSpeedDays = Cell(DeliveryKey).NumberOrNull,
                Skills = Skills.Select(s => new ProfileTag(s.Slug, s.Name)).ToList(),
                Interests = Interests.Select(i => new ProfileTag(i.Slug, i.Name)).ToList(),
            };

            var written = await _profiles.UpsertAsync(next);
            if (!written.IsOk)
            {
                StatusMessage = written.Error.ExternalMessage;
                return;
            }

            _loaded = next;
            DeriveQuery();
            IsDirty = false;
            StatusMessage = "حُفظ.";
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark("Profile.Save", "E", new { Error = ex.Message });
            StatusMessage = "لم يُحفظ — أعد المحاولة.";
        }
        finally
        {
            IsSaving = false;
            RaiseShape();
        }
    }

    private ProfileEditCell Cell(string key) => Cells.First(c => c.Key == key);

    /// <summary>
    /// R2.1: the per-source query string is an OUTPUT of the stored interest tags, built by the same
    /// composer the wizard uses, so the two writers cannot disagree about what the feed filters on.
    /// </summary>
    private void DeriveQuery()
    {
        var query = OnboardingQueryComposer.BuildQueryFor(
            _registry.Get(_source), Interests.Select(i => i.Slug).ToList());
        _settings.Set(_source, SettingsKeys.QueryParams, query);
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
    }

    private void RaiseShape()
    {
        OnPropertyChanged(nameof(HasSkills));
        OnPropertyChanged(nameof(HasInterests));
        OnPropertyChanged(nameof(IsNewProfile));
        OnPropertyChanged(nameof(HasAnythingToSave));
    }
}
