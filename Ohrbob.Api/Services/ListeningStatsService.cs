using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Services;

/// <summary>
/// Read and maintenance access to the Rewind listening rollups written by the Player.
/// </summary>
public class ListeningStatsService : MongoDbService<ListeningDay>
{
    public ListeningStatsService(MongoDbContext dbContext, ILogger<ListeningStatsService> logger)
        : base(dbContext, logger)
    {
    }

    public override UpdateDefinition<ListeningDay> GetUpdateDefinition(ListeningDay entryIn)
    {
        return Builders<ListeningDay>.Update
            .Set(d => d.AccountId, entryIn.AccountId)
            .Set(d => d.ProfileId, entryIn.ProfileId)
            .Set(d => d.Day, entryIn.Day)
            .Set(d => d.ListenSeconds, entryIn.ListenSeconds)
            .Set(d => d.EpisodeSeconds, entryIn.EpisodeSeconds)
            .Set(d => d.EpisodeFeeds, entryIn.EpisodeFeeds)
            .Set(d => d.EpisodeStations, entryIn.EpisodeStations);
    }

    public async Task<List<ListeningDay>> GetForAccountAsync(string accountId, DateTime fromDay, DateTime toDay)
    {
        var from = DateTime.SpecifyKind(fromDay.Date, DateTimeKind.Utc);
        var to = DateTime.SpecifyKind(toDay.Date, DateTimeKind.Utc);
        var filter = Builders<ListeningDay>.Filter.And(
            Builders<ListeningDay>.Filter.Eq(d => d.AccountId, accountId),
            Builders<ListeningDay>.Filter.Eq(d => d.DeletedAt, null),
            Builders<ListeningDay>.Filter.Gte(d => d.Day, from),
            Builders<ListeningDay>.Filter.Lte(d => d.Day, to));

        return await Collection.Find(filter).ToListAsync();
    }

    public async Task<DateTime?> GetEarliestDayAsync(string accountId)
    {
        var filter = Builders<ListeningDay>.Filter.And(
            Builders<ListeningDay>.Filter.Eq(d => d.AccountId, accountId),
            Builders<ListeningDay>.Filter.Eq(d => d.DeletedAt, null));

        var day = await Collection
            .Find(filter)
            .Sort(Builders<ListeningDay>.Sort.Ascending(d => d.Day))
            .Project(d => d.Day)
            .FirstOrDefaultAsync();

        return day == default ? null : day;
    }

    public async Task DeleteByAccountIdAsync(string accountId)
    {
        await Collection.DeleteManyAsync(d => d.AccountId == accountId);
    }
}
