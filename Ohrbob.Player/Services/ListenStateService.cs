using MongoDB.Driver;
using Ohrbob.Player.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Player.Services;

public class ListenStateService : MongoDbService<ListenState>
{
    public ListenStateService(MongoDbContext dbContext) : base(dbContext, null!)
    {
    }

    public override UpdateDefinition<ListenState> GetUpdateDefinition(ListenState entryIn)
    {
        return Builders<ListenState>.Update
            .Set(s => s.IsListened, entryIn.IsListened)
            .Set(s => s.PositionSeconds, entryIn.PositionSeconds)
            .Set(s => s.LastPlaybackReportAt, entryIn.LastPlaybackReportAt);
    }

    public async Task<ListenState?> GetStateAsync(string userId, string episodeId)
    {
        var filter = Builders<ListenState>.Filter.And(
            Builders<ListenState>.Filter.Eq(s => s.UserId, userId),
            Builders<ListenState>.Filter.Eq(s => s.EpisodeId, episodeId)
        );
        filter = Builders<ListenState>.Filter.And(filter, Builders<ListenState>.Filter.Eq(x => x.DeletedAt, null));
        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<ListenState?> GetLastStateAsync(string userId)
    {
        var filter = Builders<ListenState>.Filter.Eq(s => s.UserId, userId);
        filter = Builders<ListenState>.Filter.And(filter, Builders<ListenState>.Filter.Eq(x => x.DeletedAt, null));
        // Sort by CreatedAt as a proxy for "last updated" if no UpdatedAt exists.
        var sort = Builders<ListenState>.Sort.Descending(s => s.CreatedAt);
        return await Collection.Find(filter).Sort(sort).FirstOrDefaultAsync();
    }

    public async Task<List<string>> GetListenedEpisodeIdsAsync(string userId)
    {
        var filter = Builders<ListenState>.Filter.And(
            Builders<ListenState>.Filter.Eq(s => s.UserId, userId),
            Builders<ListenState>.Filter.Eq(s => s.IsListened, true),
            Builders<ListenState>.Filter.Eq(x => x.DeletedAt, null)
        );
        var states = await Collection.Find(filter).Project(s => s.EpisodeId).ToListAsync();
        return states;
    }

    public async Task<List<string>> GetListenedEpisodeIdsAsync(string userId, IEnumerable<string> episodeIds)
    {
        var ids = episodeIds.Distinct().ToList();
        if (ids.Count == 0) return new List<string>();

        var filter = Builders<ListenState>.Filter.And(
            Builders<ListenState>.Filter.Eq(s => s.UserId, userId),
            Builders<ListenState>.Filter.Eq(s => s.IsListened, true),
            Builders<ListenState>.Filter.In(s => s.EpisodeId, ids),
            Builders<ListenState>.Filter.Eq(x => x.DeletedAt, null)
        );
        return await Collection.Find(filter).Project(s => s.EpisodeId).ToListAsync();
    }

    public async Task<HashSet<string>> GetHostCompletedEpisodeIdsAsync(
        Station station, IEnumerable<Episode> stationEpisodes)
    {
        if (!station.HostPaceEnabled || string.IsNullOrEmpty(station.HostProfileId))
            return new HashSet<string>();

        var episodeIds = stationEpisodes.Select(e => e.Id);
        var listened = await GetListenedEpisodeIdsAsync(station.HostProfileId, episodeIds);
        return listened.ToHashSet();
    }

    public async Task UpsertStateAsync(string userId, string stationId, string episodeId, int positionSeconds,
        bool isListened, DateTime? reportedAt = null)
    {
        var existing = await GetStateAsync(userId, episodeId);
        if (existing != null)
        {
            existing.PositionSeconds = positionSeconds;
            existing.IsListened = isListened;
            existing.StationId = stationId;
            existing.LastPlaybackReportAt = reportedAt ?? existing.LastPlaybackReportAt;
            await UpdateAsync(existing);
        }
        else
        {
            await CreateAsync(new ListenState
            {
                UserId = userId,
                StationId = stationId,
                EpisodeId = episodeId,
                PositionSeconds = positionSeconds,
                IsListened = isListened,
                LastPlaybackReportAt = reportedAt
            });
        }
    }
}
