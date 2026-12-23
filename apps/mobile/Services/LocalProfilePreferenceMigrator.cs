using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// One-time idempotent import of the retired <c>local_profile_{display_name,headline,bio}:{source}</c>
/// <see cref="Preferences"/> keys into <c>user_profile</c> (schema v13 columns). Runs once per
/// process after the pipeline starts; each source's keys are removed only after its row is
/// persisted, and DB columns that already hold a value are never overwritten.
/// </summary>
public static class LocalProfilePreferenceMigrator
{
    private const string NamePrefix = "local_profile_display_name:";
    private const string HeadlinePrefix = "local_profile_headline:";
    private const string BioPrefix = "local_profile_bio:";

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "LocalProfilePreferenceMigrator.RunAsync")]
    public static async Task RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var repository = services.GetService<IUserProfileRepository>();
        var registry = services.GetService<SourceRegistry>();
        if (repository is null || registry is null)
        {
            return;
        }

        foreach (var sourceId in registry.All.Select(static descriptor => descriptor.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceKey = sourceId.ToString();
            var name = Read(NamePrefix + sourceKey);
            var headline = Read(HeadlinePrefix + sourceKey);
            var bio = Read(BioPrefix + sourceKey);
            if (name is null && headline is null && bio is null)
            {
                continue;
            }

            try
            {
                var existing = await repository.GetAsync(sourceId, cancellationToken).ConfigureAwait(false);
                UserProfile profile;
                if (existing.IsOk.Value && existing.Value is { } current)
                {
                    profile = current with
                    {
                        DisplayName = current.DisplayName ?? ToNonEmpty(name),
                        Headline = current.Headline ?? ToNonEmpty(headline),
                        Bio = current.Bio ?? ToNonEmpty(bio),
                    };
                }
                else
                {
                    profile = new UserProfile
                    {
                        Source = sourceId,
                        DisplayName = ToNonEmpty(name),
                        Headline = ToNonEmpty(headline),
                        Bio = ToNonEmpty(bio),
                    };
                }

                var saved = await repository.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
                if (!saved.IsOk.Value)
                {
                    InteractionLogger.Failure(PlainString.From("LocalProfilePreferenceMigrator.Upsert"), saved.Error);
                    continue;
                }

                Preferences.Default.Remove(NamePrefix + sourceKey);
                Preferences.Default.Remove(HeadlinePrefix + sourceKey);
                Preferences.Default.Remove(BioPrefix + sourceKey);
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("LocalProfilePreferenceMigrator.Run"), ex);
            }
        }
    }

    private static string? Read(string key)
    {
        var raw = Preferences.Default.Get(key, string.Empty).Trim();
        return raw.Length == 0 ? null : raw;
    }

    private static NonEmptyString? ToNonEmpty(string? value) =>
        value is not null && NonEmptyString.TryFrom(PlainString.From(value), out var parsed) ? parsed : null;
}
