using MongoDB.Driver;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Migrations;

/// <summary>
/// 0.0.20 introduces the Rewind listening rollups. Creates the indexes used by the
/// heartbeat upsert and the account panel query, then backfills the rollup from the
/// existing ListenState snapshots. The backfill is deliberately conservative and
/// idempotent: per-episode seconds use max(existing, backfill) and the day total
/// never drops.
/// </summary>
public class Migration_0_0_20_ListeningStats : IMigration
{
    private const int CountedEpisodeSeconds = 60;

    public string Version => "0.0.20";

    public async Task ApplyAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        var days = database.GetCollection<ListeningDay>(nameof(ListeningDay) + "Collection");
        var profiles = database.GetCollection<Profile>(nameof(Profile) + "Collection");
        var episodes = database.GetCollection<Episode>(nameof(Episode) + "Collection");
        var states = database.GetCollection<ListenState>(nameof(ListenState) + "Collection");

        await days.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<ListeningDay>(
                Builders<ListeningDay>.IndexKeys
                    .Ascending(d => d.AccountId)
                    .Ascending(d => d.ProfileId)
                    .Ascending(d => d.Day),
                new CreateIndexOptions { Unique = true, Name = "ux_listening_day_account_profile_day" }),
            new CreateIndexModel<ListeningDay>(
                Builders<ListeningDay>.IndexKeys
                    .Ascending(d => d.AccountId)
                    .Ascending(d => d.Day),
                new CreateIndexOptions { Name = "ix_listening_day_account_day" })
        }, cancellationToken);

        var accountByProfile = (await profiles
                .Find(Builders<Profile>.Filter.Eq(p => p.DeletedAt, null))
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First().AccountId);

        var feedByEpisode = (await episodes
                .Find(Builders<Episode>.Filter.Empty)
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.Id)
            .ToDictionary(g => g.Key, g => g.First().FeedId);

        var listenStates = await states
            .Find(Builders<ListenState>.Filter.Eq(s => s.DeletedAt, null))
            .ToListAsync(cancellationToken);

        var backfill = new Dictionary<(string AccountId, string ProfileId, DateTime Day), BackfillDay>();

        foreach (var state in listenStates)
        {
            if (string.IsNullOrEmpty(state.UserId) || string.IsNullOrEmpty(state.EpisodeId))
                continue;
            if (!accountByProfile.TryGetValue(state.UserId, out var accountId) ||
                string.IsNullOrEmpty(accountId))
                continue;

            var seconds = state.PositionSeconds;
            if (state.IsListened && seconds < CountedEpisodeSeconds)
                seconds = CountedEpisodeSeconds;
            if (seconds <= 0)
                continue;

            var day = AsUtc(state.CreatedAt).Date;
            var key = (accountId, state.UserId, day);
            if (!backfill.TryGetValue(key, out var group))
            {
                group = new BackfillDay();
                backfill[key] = group;
            }

            group.EpisodeSeconds[state.EpisodeId] = Math.Max(
                group.EpisodeSeconds.GetValueOrDefault(state.EpisodeId), seconds);
            if (feedByEpisode.TryGetValue(state.EpisodeId, out var feedId) && !string.IsNullOrEmpty(feedId))
                group.EpisodeFeeds[state.EpisodeId] = feedId;
            if (!string.IsNullOrEmpty(state.StationId))
                group.EpisodeStations[state.EpisodeId] = state.StationId;
        }

        var now = DateTime.UtcNow;
        foreach (var ((accountId, profileId, day), group) in backfill)
        {
            var existing = await days
                .Find(d => d.AccountId == accountId && d.ProfileId == profileId && d.Day == day)
                .FirstOrDefaultAsync(cancellationToken);

            if (existing == null)
            {
                existing = new ListeningDay
                {
                    Id = Guid.NewGuid().ToString(),
                    CreatedAt = now,
                    AccountId = accountId,
                    ProfileId = profileId,
                    Day = day
                };
            }

            foreach (var (episodeId, seconds) in group.EpisodeSeconds)
            {
                existing.EpisodeSeconds[episodeId] = Math.Max(
                    existing.EpisodeSeconds.GetValueOrDefault(episodeId), seconds);
                if (group.EpisodeFeeds.TryGetValue(episodeId, out var feedId))
                    existing.EpisodeFeeds[episodeId] = feedId;
                if (group.EpisodeStations.TryGetValue(episodeId, out var stationId))
                    existing.EpisodeStations[episodeId] = stationId;
            }

            var backfilledTotal = existing.EpisodeSeconds.Values.Sum(v => (long)v);
            existing.ListenSeconds = Math.Max(existing.ListenSeconds, backfilledTotal);

            await days.ReplaceOneAsync(
                d => d.Id == existing.Id,
                existing,
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private sealed class BackfillDay
    {
        public Dictionary<string, int> EpisodeSeconds { get; } = new();
        public Dictionary<string, string> EpisodeFeeds { get; } = new();
        public Dictionary<string, string> EpisodeStations { get; } = new();
    }
}
