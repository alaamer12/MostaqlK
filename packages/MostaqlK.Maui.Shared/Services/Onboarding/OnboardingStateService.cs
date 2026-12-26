using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Onboarding;

/// <summary>One interest the user picked in the wizard: the shared category slug plus the
/// localized Arabic label, so <see cref="UserProfile.Interests"/> stores a real
/// <see cref="ProfileTag"/> pair instead of the slug duplicated as its own name.</summary>
public sealed record OnboardingInterestSelection(NonEmptyString Slug, NonEmptyString LabelAr);

/// <summary>Owns the first-run onboarding completion flag and the per-platform personalization writes.</summary>
public sealed class OnboardingStateService
{
    // Not a per-source settings key: a single app-global "has the user onboarded yet" latch, so it
    // stays on the raw flat Preferences store. The personalization query is a per-source setting
    // (SettingsKeys.QueryParams) and goes through the settings repository.
    public static SettingKey CompletionPreferenceKey { get; } = SettingKey.From(PlainString.From("onboarding_completed"));

    private readonly IPollService _pollService;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IUserProfileRepository _profiles;
    private readonly SourcePipelineOrchestrator? _orchestrator;
    private readonly PlatformEnablement? _enablement;
    private readonly Microsoft.Maui.Storage.IPreferences _preferences;
    private readonly SourceId _source = SourceId.LegacyDefaultSource;
    private int _completionRecorded;

    public OnboardingStateService(
        IPollService pollService,
        ISettingsRepository settings,
        SourceRegistry registry,
        IUserProfileRepository profiles,
        SourcePipelineOrchestrator? orchestrator = null,
        PlatformEnablement? enablement = null,
        Microsoft.Maui.Storage.IPreferences? preferences = null)
    {
        _pollService = pollService;
        _settings = settings;
        _registry = registry;
        _profiles = profiles;
        _orchestrator = orchestrator;
        _enablement = enablement;
        _preferences = preferences ?? Microsoft.Maui.Storage.Preferences.Default;
    }

    public PlainBool IsCompleted => PlainBool.From(_preferences.Get(CompletionPreferenceKey.ToString(), false));

    public PlainString QueryParams => PlainString.From(_settings.Get(_source, SettingsKeys.QueryParams, string.Empty));

    public event EventHandler? Completed;

    public void ApplySavedQuery()
    {
        _pollService.QueryParams = QueryString.From(QueryParams);
    }

    /// <summary>
    /// Persists the wizard's selections for EVERY registered source — interests as structured
    /// <see cref="ProfileTag"/> rows (slug + Arabic label, never slug-as-name), the optional quick
    /// profile fields merged over whatever the profile page already wrote (skills, budget band,
    /// availability and username are preserved), and the per-source composed query string. Then the
    /// composed query is pushed live to every ENABLED source's running pipeline so a re-run from the
    /// settings surface takes effect without a restart.
    /// <para>
    /// This is deliberately separate from the first-run latch: re-entering the wizard after
    /// onboarding still rewrites the profile and query params, it just does not re-fire the
    /// startup-only <see cref="Completed"/> event.
    /// </para>
    /// </summary>
    public async Task<PlainBool> SaveSelectionsAsync(
        IReadOnlyList<OnboardingInterestSelection> selections,
        NonEmptyString? displayName = null,
        NonEmptyString? headline = null,
        NonEmptyString? username = null)
    {
        var facetInterests =
            (IReadOnlyList<FilterFacetValue>)(global::MostaqlK.Types.Brands.FilterFacetValue[])[.. selections.Select(static s => FilterFacetValue.From(s.Slug.AsPlain()))];

        foreach (var descriptor in _registry.All)
        {
            var existing = await _profiles.GetAsync(descriptor.Id).ConfigureAwait(false);
            var baseProfile = existing.IsOk.Value && existing.Value is not null
                ? existing.Value
                : new UserProfile { Source = descriptor.Id };
            var profile = baseProfile with
            {
                Interests = selections
                    .Select(s => new ProfileTag(s.Slug, s.LabelAr))
                    .ToList(),
                DisplayName = displayName ?? baseProfile.DisplayName,
                Headline = headline ?? baseProfile.Headline,
                Username = username ?? baseProfile.Username,
            };

            var written = await _profiles.UpsertAsync(profile).ConfigureAwait(false);
            if (!written.IsOk.Value)
            {
                // The wizard still completes: an unwritten profile degrades to "the page has nothing
                // saved yet", which is honest. What must never happen is the failure being invisible.
                InteractionLogger.Failure(PlainString.From("Onboarding.ProfileWrite"), written.Error);
            }

            var query = OnboardingQueryComposer.BuildQueryFor(descriptor, facetInterests).ToString();
            _settings.Set(descriptor.Id, SettingsKeys.QueryParams, query);
            PushQueryToPipeline(descriptor.Id, query);
        }

        return PlainBool.True;
    }

    /// <summary>
    /// First-run completion: applies the selections, then latches the app-global completion flag and
    /// fires <see cref="Completed"/> exactly once. On re-entry (<see cref="IsCompleted"/> already
    /// true) the selections are still persisted via <see cref="SaveSelectionsAsync"/> but the
    /// startup latch and event are skipped.
    /// </summary>
    public async Task<PlainBool> CompleteAsync(
        IReadOnlyList<OnboardingInterestSelection> selections,
        NonEmptyString? displayName = null,
        NonEmptyString? headline = null,
        NonEmptyString? username = null)
    {
        await SaveSelectionsAsync(selections, displayName, headline, username).ConfigureAwait(false);

        if (Interlocked.Exchange(ref _completionRecorded, 1) != 0 || IsCompleted.Value)
        {
            return PlainBool.False;
        }

        _preferences.Set(CompletionPreferenceKey.ToString(), true);
        _settings.SetGlobal(SettingsKeys.IsPollingActive, true);
        Completed?.Invoke(this, EventArgs.Empty);
        return PlainBool.True;
    }

    /// <summary>Backward-compatible overload for callers that only carry interest slugs (no labels).</summary>
    public Task<PlainBool> CompleteAsync(IReadOnlyList<NonEmptyString> selectedInterests) =>
        CompleteAsync(
            (global::MostaqlK.Services.Onboarding.OnboardingInterestSelection[])[.. selectedInterests.Select(static i => new OnboardingInterestSelection(i, i))],
            displayName: null,
            headline: null,
            username: null);

    /// <summary>Pushes the composed query into the running pipeline of every enabled source (the
    /// orchestrator holds one <see cref="IPollService"/> per source; <see cref="_pollService"/> is
    /// only the legacy-default fallback when no orchestrator is wired).</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "OnboardingStateService.PushQueryToPipeline")]
    private void PushQueryToPipeline(SourceId source, string query)
    {
        if (_enablement is not null && !_enablement.IsEnabled(source).Value)
        {
            return;
        }

        try
        {
            var pipeline = _orchestrator?.For(source);
            if (pipeline is not null)
            {
                pipeline.Poll.QueryParams = QueryString.From(PlainString.From(query));
            }
            else if (source == _source)
            {
                _pollService.QueryParams = QueryString.From(PlainString.From(query));
            }
        }
        catch (KeyNotFoundException)
        {
            // A descriptor without a built pipeline cannot be running; the persisted setting still
            // seeds it correctly on the next StartAll.
        }
    }
}
