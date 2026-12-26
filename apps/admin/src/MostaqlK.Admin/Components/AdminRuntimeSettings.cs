using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

public sealed class AdminRuntimeSettings
{
    public const string StorageKey = "admin.runtime.settings";
    public static readonly SettingKey StorageSettingKey = SettingKey.From(PlainString.From(StorageKey));

    public int SteadyMaxRpm { get; set; } = 28;
    public int WorkerCount { get; set; } = 4;
    public int MinSpacingMs { get; set; } = 1500;
    public int BackoffMinutes { get; set; } = 10;
    public int P1FloorSeconds { get; set; } = 60;
    public int P2HotMinutes { get; set; } = 2;
    public int ActiveCutoffDays { get; set; } = 14;
    public double AutoCloseCheckDays { get; set; } = 21.5;
    public double PostCloseAuditDays { get; set; } = 45.5;
    public int JitterPercent { get; set; } = 10;

    public IReadOnlyList<DiagnosticMessage> Validate() => AdminRuntimeSettingsValidator.Validate(this);

    public RateLimitRpm SteadyMaxRpmTyped => RateLimitRpm.From(PlainInt.From(SteadyMaxRpm));
    public PositiveInt WorkerCountTyped => PositiveInt.From(PlainInt.From(WorkerCount));
    public PositiveInt MinSpacingMsTyped => PositiveInt.From(PlainInt.From(MinSpacingMs));
    public PositiveInt BackoffMinutesTyped => PositiveInt.From(PlainInt.From(BackoffMinutes));
    public PollIntervalSeconds P1FloorSecondsTyped => PollIntervalSeconds.From(PlainInt.From(P1FloorSeconds));
    public PositiveInt P2HotMinutesTyped => PositiveInt.From(PlainInt.From(P2HotMinutes));
    public DurationDays ActiveCutoffDaysTyped => DurationDays.From(PlainInt.From(ActiveCutoffDays));
    public PositiveDouble AutoCloseCheckDaysTyped => PositiveDouble.From(PlainDouble.From(AutoCloseCheckDays));
    public PositiveDouble PostCloseAuditDaysTyped => PositiveDouble.From(PlainDouble.From(PostCloseAuditDays));
    public PercentageDecimal JitterPercentTyped => PercentageDecimal.From(PlainDecimal.From(JitterPercent));

    public AdminRuntimeSettings Clone() => new()
    {
        SteadyMaxRpm = SteadyMaxRpm,
        WorkerCount = WorkerCount,
        MinSpacingMs = MinSpacingMs,
        BackoffMinutes = BackoffMinutes,
        P1FloorSeconds = P1FloorSeconds,
        P2HotMinutes = P2HotMinutes,
        ActiveCutoffDays = ActiveCutoffDays,
        AutoCloseCheckDays = AutoCloseCheckDays,
        PostCloseAuditDays = PostCloseAuditDays,
        JitterPercent = JitterPercent,
    };
}

public static class AdminRuntimeSettingsValidator
{
    private static DiagnosticMessage Message(string text) => DiagnosticMessage.From(PlainString.From(text));

    public static IReadOnlyList<DiagnosticMessage> Validate(AdminRuntimeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = new List<DiagnosticMessage>();

        // Feasible ranges come from the Admin surface envelope (ADR-0021) — the
        // same data EffectiveConfigResolver enforces at consumption. Per-source
        // and plan ceilings narrow further at resolve time; they never widen.
        var (rpmMin, rpmMax) = EnvelopeBounds(SettingsKeys.MaxRequestsPerMinute);
        if (settings.SteadyMaxRpm < rpmMin.Value || settings.SteadyMaxRpm > rpmMax.Value)
            errors.Add(Message($"Steady RPM must be between {rpmMin.Value} and {rpmMax.Value}."));
        var (workerMin, workerMax) = EnvelopeBounds(SurfaceConfigEnvelopes.AdminWorkerCountKey);
        if (settings.WorkerCount < workerMin.Value || settings.WorkerCount > workerMax.Value)
            errors.Add(Message($"Worker count must be between {workerMin.Value} and {workerMax.Value}."));
        if (settings.MinSpacingMs is < 1500 or > 60_000)
            errors.Add(Message("Minimum spacing must be between 1,500 and 60,000 ms."));
        if (settings.BackoffMinutes is < 1 or > 120)
            errors.Add(Message("429/403 cooldown must be between 1 and 120 minutes."));
        if (settings.P1FloorSeconds is < 10 or > 3600)
            errors.Add(Message("The P1 discovery floor must be between 10 and 3,600 seconds."));
        if (settings.P2HotMinutes is < 1 or > 60)
            errors.Add(Message("The P2 start interval must be between 1 and 60 minutes."));
        if (settings.ActiveCutoffDays is < 1 or > 60)
            errors.Add(Message("The active cutoff must be between 1 and 60 days."));
        if (settings.AutoCloseCheckDays <= settings.ActiveCutoffDays || settings.AutoCloseCheckDays > 60)
            errors.Add(Message("The auto-close check must be after the active cutoff and no later than day 60."));
        if (settings.PostCloseAuditDays < settings.AutoCloseCheckDays || settings.PostCloseAuditDays > 120)
            errors.Add(Message("The post-close audit checkpoint must be on or after the auto-close check and no later than day 120."));
        if (settings.JitterPercent is < 0 or > 50)
            errors.Add(Message("Jitter must be between 0% and 50%."));

        return errors;
    }

    /// <summary>Reads the (min, max) interval the Admin surface envelope declares for <paramref name="key"/>.</summary>
    public static (PlainInt Min, PlainInt Max) EnvelopeBoundsFor(SettingKey key) => EnvelopeBounds(key);

    private static (PlainInt Min, PlainInt Max) EnvelopeBounds(SettingKey key)
    {
        var bound = SurfaceConfigEnvelopes.Admin.Bounds
            .FirstOrDefault(row => row.Key == key)?.Bound;
        return (
            bound?.Min ?? PlainInt.From(1),
            bound?.Max ?? PlainInt.From(int.MaxValue));
    }
}

/// <summary>
/// Process-wide validated snapshot of the persisted Admin runtime settings. The repository
/// remains the authority; this service gives ingestion a typed immutable-by-replacement view
/// and publishes successful saves so rate/lifecycle consumers can reconfigure without a restart.
/// </summary>
public sealed class AdminRuntimeSettingsState
{
    private readonly ISettingsRepository _settings;
    private readonly Lock _gate = new();
    private AdminRuntimeSettings _current;
    private bool _hasSavedValue;

    public AdminRuntimeSettingsState(ISettingsRepository settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        var loaded = Load();
        _current = loaded.Settings;
        _hasSavedValue = loaded.HasSavedValue;
    }

    public event EventHandler<AdminRuntimeSettings>? Changed;

    public AdminRuntimeSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current.Clone();
            }
        }
    }

    public bool HasSavedValue
    {
        get
        {
            lock (_gate)
            {
                return _hasSavedValue;
            }
        }
    }

    public AdminRuntimeSettings RefreshFromRepository()
    {
        var loaded = Load();
        var changed = false;
        lock (_gate)
        {
            changed = _hasSavedValue != loaded.HasSavedValue || !Equivalent(_current, loaded.Settings);
            _current = loaded.Settings;
            _hasSavedValue = loaded.HasSavedValue;
        }

        if (changed)
        {
            Changed?.Invoke(this, loaded.Settings);
        }

        return loaded.Settings;
    }

    public AdminRuntimeSettings Save(AdminRuntimeSettings candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var errors = candidate.Validate().Select(static e => e.ToString()).ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        var snapshot = candidate.Clone();
        _settings.SetGlobal(AdminRuntimeSettings.StorageSettingKey, snapshot);
        var changed = false;
        lock (_gate)
        {
            changed = !_hasSavedValue || !Equivalent(_current, snapshot);
            _current = snapshot;
            _hasSavedValue = true;
        }

        if (changed)
        {
            Changed?.Invoke(this, snapshot);
        }

        return snapshot;
    }

    private (AdminRuntimeSettings Settings, bool HasSavedValue) Load()
    {
        var hasSavedValue = _settings.ContainsGlobal(AdminRuntimeSettings.StorageSettingKey);
        var stored = _settings.GetGlobal<AdminRuntimeSettings?>(AdminRuntimeSettings.StorageSettingKey, null);
        var snapshot = stored?.Clone() ?? new AdminRuntimeSettings();
        var errors = snapshot.Validate().Select(static e => e.ToString()).ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                "Saved Admin runtime settings are invalid: " + string.Join(" ", errors));
        }

        return (snapshot, hasSavedValue.Value);
    }

    private static bool Equivalent(AdminRuntimeSettings left, AdminRuntimeSettings right) =>
        left.SteadyMaxRpm == right.SteadyMaxRpm
        && left.WorkerCount == right.WorkerCount
        && left.MinSpacingMs == right.MinSpacingMs
        && left.BackoffMinutes == right.BackoffMinutes
        && left.P1FloorSeconds == right.P1FloorSeconds
        && left.P2HotMinutes == right.P2HotMinutes
        && left.ActiveCutoffDays == right.ActiveCutoffDays
        && Math.Abs(left.AutoCloseCheckDays - right.AutoCloseCheckDays) < 0.000001
        && Math.Abs(left.PostCloseAuditDays - right.PostCloseAuditDays) < 0.000001
        && left.JitterPercent == right.JitterPercent;
}
