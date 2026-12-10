using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Ohrbob.Player.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Player.Services;

/// <summary>
/// Accumulates real playback time into the Rewind rollup. The player reports its
/// playhead every few seconds while playing; this service turns the gap between two
/// reports into listening seconds and attributes them to the account, profile, day,
/// station, feed and episode.
/// </summary>
public class ListeningStatsService
{
    private const double MaxWallSeconds = 6 * 60 * 60;
    private const double StaleHeartbeatGraceSeconds = 30;

    private readonly IMongoCollection<ListeningDay> _days;
    private readonly IMongoCollection<Episode> _episodes;
    private readonly ILogger<ListeningStatsService> _logger;

    public ListeningStatsService(MongoDbContext dbContext, ILogger<ListeningStatsService> logger)
    {
        _days = dbContext.GetCollection<ListeningDay>("ListeningDayCollection");
        _episodes = dbContext.GetCollection<Episode>("EpisodeCollection");
        _logger = logger;
    }

    /// <summary>
    /// Seconds of real playback between the previous report and this one. Unchanged
    /// positions are treated as paused. A forward seek cannot claim more time than
    /// actually elapsed, and a backward seek gets the normal heartbeat grace.
    /// </summary>
    public static int MeasureElapsedSeconds(ListenState? previous, int positionSeconds, DateTime now)
    {
        if (previous?.LastPlaybackReportAt is not { } lastReport)
            return 0;
        if (positionSeconds == previous.PositionSeconds)
            return 0;

        var wall = (AsUtc(now) - AsUtc(lastReport)).TotalSeconds;
        if (wall <= 0)
            return 0;
        wall = Math.Min(wall, MaxWallSeconds);

        var forward = positionSeconds - previous.PositionSeconds;
        var allowed = forward > 0 ? forward + StaleHeartbeatGraceSeconds : StaleHeartbeatGraceSeconds;
        var elapsed = Math.Min(wall, allowed);

        return elapsed < 1 ? 0 : (int)Math.Floor(elapsed);
    }

    public async Task RecordAsync(
        string accountId, string profileId, string stationId, string episodeId, int seconds, DateTime now)
    {
        if (seconds <= 0 || string.IsNullOrEmpty(accountId) || string.IsNullOrEmpty(profileId) ||
            string.IsNullOrEmpty(episodeId))
            return;

        try
        {
            var episode = await _episodes
                .Find(e => e.Id == episodeId)
                .FirstOrDefaultAsync();

            var day = AsUtc(now).Date;
            var update = Builders<ListeningDay>.Update
                .Inc(d => d.ListenSeconds, seconds)
                .Inc("EpisodeSeconds." + episodeId, seconds)
                .SetOnInsert(d => d.Id, Guid.NewGuid().ToString())
                .SetOnInsert(d => d.CreatedAt, now);

            if (!string.IsNullOrEmpty(episode?.FeedId))
                update = update.Set("EpisodeFeeds." + episodeId, episode.FeedId);
            if (!string.IsNullOrEmpty(stationId))
                update = update.Set("EpisodeStations." + episodeId, stationId);

            await _days.UpdateOneAsync(
                d => d.AccountId == accountId && d.ProfileId == profileId && d.Day == day,
                update,
                new UpdateOptions { IsUpsert = true });
        }
        catch (Exception ex)
        {
            // Stats are a side feature: never let a failed rollup break playback.
            _logger.LogWarning(ex, "Could not record listening time for episode {EpisodeId}", episodeId);
        }
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
