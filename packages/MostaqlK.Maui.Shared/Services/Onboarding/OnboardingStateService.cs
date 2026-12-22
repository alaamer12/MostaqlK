using Microsoft.Maui.Storage;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Onboarding;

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
    private readonly SourceId _source = SourceId.LegacyDefaultSource;
    private int _completionRecorded;

    public OnboardingStateService(
        IPollService pollService,
        ISettingsRepository settings,
        SourceRegistry registry,
        IUserProfileRepository profiles)
    {
        _pollService = pollService;
        _settings = settings;
        _registry = registry;
        _profiles = profiles;
    }

    public PlainBool IsCompleted => PlainBool.From(Preferences.Get(CompletionPreferenceKey.ToString(), false));

    public PlainString QueryParams => PlainString.From(_settings.Get(_source, SettingsKeys.QueryParams, string.Empty));

    public event EventHandler? Completed;

    public void ApplySavedQuery()
    {
        _pollService.QueryParams = QueryString.From(QueryParams);
    }

    /// <summary>
    /// Persists the chosen interests as each platform's own query string (built by the platform's
    /// descriptor — the shared code never names a facet key or concatenates a query, contract §8),
    /// then the completion marker, exactly once. An empty selection means all projects for every
    /// platform. Platform enable/disable was already persisted live through PlatformEnablement while
    /// the wizard was open; the pipeline seeds both values per platform when it starts after this.
    /// <para>
    /// v4 R2.1/R2.2 makes this the FIRST writer of the profile model: the interests are stored as
    /// structured rows in <c>user_profile_tags</c> per source, and the query string becomes a derived
    /// output of that row rather than the storage format. The profile page is the second writer and
    /// re-derives the same string, so the two writers cannot disagree.
    /// </para>
    /// </summary>
    public async Task<PlainBool> CompleteAsync(IReadOnlyList<NonEmptyString> selectedInterests)
    {
        if (Interlocked.Exchange(ref _completionRecorded, 1) != 0 || IsCompleted.Value)
        {
            return PlainBool.False;
        }

        IReadOnlyList<FilterFacetValue> facetInterests =
            [.. selectedInterests.Select(static i => FilterFacetValue.From(i.AsPlain()))];
        foreach (var descriptor in _registry.All)
        {
            var existing = await _profiles.GetAsync(descriptor.Id).ConfigureAwait(false);
            var profile = (existing.IsOk.Value && existing.Value is not null
                    ? existing.Value
                    : new UserProfile { Source = descriptor.Id })
                with
            { Interests = selectedInterests.Select(value => new ProfileTag(value, value)).ToList() };

            var written = await _profiles.UpsertAsync(profile).ConfigureAwait(false);
            if (!written.IsOk.Value)
            {
                // The wizard still completes: an unwritten profile degrades to "the page has nothing
                // saved yet", which is honest. What must never happen is the failure being invisible.
                InteractionLogger.Failure(PlainString.From("Onboarding.ProfileWrite"), written.Error);
            }

            var query = OnboardingQueryComposer.BuildQueryFor(descriptor, facetInterests).ToString();
            _settings.Set(descriptor.Id, SettingsKeys.QueryParams, query);
            if (descriptor.Id == _source)
            {
                _pollService.QueryParams = QueryString.From(PlainString.From(query));
            }
        }

        Preferences.Set(CompletionPreferenceKey.ToString(), true);
        _settings.SetGlobal(SettingsKeys.IsPollingActive, true);
        Completed?.Invoke(this, EventArgs.Empty);
        return PlainBool.True;
    }
}
