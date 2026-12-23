using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IUserProfileRepository"/>
public sealed class UserProfileRepository : IUserProfileRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public UserProfileRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<UserProfile?>> GetAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string profileSql = """
                SELECT source_id, username, display_name, headline, bio, target_band, availability, usual_speed_days
                FROM user_profile WHERE source_id = @source;
                """;
            var row = await connection.QueryFirstOrDefaultAsync<ProfileRow>(
                new CommandDefinition(profileSql, new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (row is null)
            {
                return Result<UserProfile?>.Ok(null);
            }

            // v14 1NF: missing completeness fields are rows, not a JSON column.
            const string missingSql = "SELECT field_key FROM user_profile_missing_fields WHERE source_id = @source ORDER BY rowid;";
            var missingKeys = await connection.QueryAsync<string>(
                new CommandDefinition(missingSql, new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);

            // ORDER BY rowid: the tag list has a meaning of its own (skills are shown in the order the
            // user entered them, and the completeness list's order is the answer), so an unordered read
            // would let the same profile render its chips in a different order between launches.
            const string tagsSql = "SELECT kind, slug, name FROM user_profile_tags WHERE source_id = @source ORDER BY rowid;";
            var tags = await connection.QueryAsync<TagRow>(
                new CommandDefinition(tagsSql, new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);

            return Result<UserProfile?>.Ok(row.ToProfile(missingKeys.ToList(), tags.ToList()));
        }
        catch (SqliteException ex)
        {
            return Result<UserProfile?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Upsert failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> UpsertAsync(UserProfile profile, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            // One transaction for this source only: the profile row and its tag rows land together or
            // not at all, and the DELETE is scoped to this source so another source's profile is never
            // touched (§1 I3 — a Mostaql write cannot blank a Nafezly profile).
            using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            const string upsert = """
                INSERT INTO user_profile (source_id, username, display_name, headline, bio, target_band, availability, usual_speed_days, updated_at)
                VALUES (@source, @username, @display_name, @headline, @bio, @band, @avail, @speed, @updated_at)
                ON CONFLICT(source_id) DO UPDATE SET
                    username = excluded.username,
                    display_name = excluded.display_name,
                    headline = excluded.headline,
                    bio = excluded.bio,
                    target_band = excluded.target_band,
                    availability = excluded.availability,
                    usual_speed_days = excluded.usual_speed_days,
                    updated_at = excluded.updated_at;
                """;
            await connection.ExecuteAsync(new CommandDefinition(upsert, new
            {
                source = profile.Source.ToString(),
                username = profile.Username?.Value,
                display_name = profile.DisplayName?.Value,
                headline = profile.Headline?.Value,
                bio = profile.Bio?.Value,
                band = profile.TargetBand?.Value,
                avail = profile.Availability?.Value,
                speed = profile.UsualSpeedDays?.Primitive.Value,
                updated_at = CanonicalTimestamp.NowUtcIso(),
            }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);

            // v14 1NF: completeness-missing keys are child rows replaced atomically with the profile.
            await connection.ExecuteAsync(
                new CommandDefinition("DELETE FROM user_profile_missing_fields WHERE source_id = @source;",
                    new { source = profile.Source.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var key in profile.CompletenessMissing)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT OR IGNORE INTO user_profile_missing_fields (source_id, field_key) VALUES (@source, @key);",
                    new { source = profile.Source.ToString(), key = key.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            await connection.ExecuteAsync(
                new CommandDefinition("DELETE FROM user_profile_tags WHERE source_id = @source;",
                    new { source = profile.Source.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);

            const string insertTag = "INSERT INTO user_profile_tags (source_id, kind, slug, name) VALUES (@source, @kind, @slug, @name);";
            foreach (var t in profile.Skills)
            {
                await connection.ExecuteAsync(new CommandDefinition(insertTag,
                    new { source = profile.Source.ToString(), kind = "skill", slug = t.Slug.Value, name = t.Name.Value }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
            foreach (var t in profile.Interests)
            {
                await connection.ExecuteAsync(new CommandDefinition(insertTag,
                    new { source = profile.Source.ToString(), kind = "interest", slug = t.Slug.Value, name = t.Name.Value }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(UpsertAsync)), ex));
        }
    }

    /// <summary>
    /// Removes ONE source's profile and its tag rows. Scoped by <c>source_id</c> inside a single
    /// transaction, so it can never delete the other source's profile (§1 I3) — the parity harness's
    /// <c>--seed-design-data=off</c> cleanup is its only caller today.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Delete failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> DeleteAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(
                new CommandDefinition("DELETE FROM user_profile_tags WHERE source_id = @source;",
                    new { source = source.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await connection.ExecuteAsync(
                new CommandDefinition("DELETE FROM user_profile_missing_fields WHERE source_id = @source;",
                    new { source = source.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await connection.ExecuteAsync(
                new CommandDefinition("DELETE FROM user_profile WHERE source_id = @source;",
                    new { source = source.ToString() }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(DeleteAsync)), ex));
        }
    }

    private sealed class ProfileRow
    {
        public string source_id { get; set; } = string.Empty;
        public string? username { get; set; }
        public string? display_name { get; set; }
        public string? headline { get; set; }
        public string? bio { get; set; }
        public string? target_band { get; set; }
        public string? availability { get; set; }
        public int? usual_speed_days { get; set; }

        public UserProfile ToProfile(IReadOnlyList<string> missingFieldKeys, IReadOnlyList<TagRow> tags)
        {
            var missing = new List<ProfileCanonKey>();
            foreach (var item in missingFieldKeys)
            {
                if (ProfileCanonKey.TryFrom(PlainString.From(item), out var key))
                {
                    missing.Add(key);
                }
            }
            return new UserProfile
            {
                Source = SourceId.From(PlainString.From(source_id)),
                Username = NonEmptyString.TryFrom(PlainString.From(username), out var un) ? un : null,
                DisplayName = NonEmptyString.TryFrom(PlainString.From(display_name), out var dn) ? dn : null,
                Headline = NonEmptyString.TryFrom(PlainString.From(headline), out var hl) ? hl : null,
                Bio = NonEmptyString.TryFrom(PlainString.From(bio), out var bioVal) ? bioVal : null,
                TargetBand = NonEmptyString.TryFrom(PlainString.From(target_band), out var tb) ? tb : null,
                Availability = NonEmptyString.TryFrom(PlainString.From(availability), out var av) ? av : null,
                UsualSpeedDays = usual_speed_days is > 0 ? DurationDays.From(PlainInt.From(usual_speed_days.Value)) : null,
                Skills = tags.Where(t => string.Equals(t.kind, "skill", StringComparison.Ordinal))
                    .Select(t => new ProfileTag(NonEmptyString.From(PlainString.From(t.slug)), NonEmptyString.From(PlainString.From(t.name))))
                    .ToList(),
                Interests = tags.Where(t => string.Equals(t.kind, "interest", StringComparison.Ordinal))
                    .Select(t => new ProfileTag(NonEmptyString.From(PlainString.From(t.slug)), NonEmptyString.From(PlainString.From(t.name))))
                    .ToList(),
                CompletenessMissing = missing,
            };
        }
    }

    private sealed class TagRow
    {
        public string kind { get; set; } = string.Empty;
        public string slug { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
    }
}
