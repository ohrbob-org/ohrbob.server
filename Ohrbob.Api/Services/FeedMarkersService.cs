using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Extensions.Logger;
using Ohrbob.Api.Extensions.MongoDb;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Services;

/// <summary>
/// Stores each account's marker pair for a feed and keeps the per-feed
/// "most likely" suggestion in sync with the mean of all active overrides.
/// </summary>
public class FeedMarkersService : MongoDbService<FeedMarker>
{
    /// <summary>Sanity ceiling for a marker pair; the API does not know episode lengths.</summary>
    private const double MaxMarkerSeconds = 12 * 60 * 60;

    private readonly IMongoCollection<FeedMarkerSuggestion> _suggestions;

    public FeedMarkersService(MongoDbContext dbContext, ILogger<MongoDbService<FeedMarker>> logger)
        : base(dbContext, logger)
    {
        _suggestions = dbContext.GetCollection<FeedMarkerSuggestion>(
            nameof(FeedMarkerSuggestion) + "Collection");
    }

    public override UpdateDefinition<FeedMarker> GetUpdateDefinition(FeedMarker entryIn)
    {
        return Builders<FeedMarker>.Update
            .Set(m => m.FeedId, entryIn.FeedId)
            .Set(m => m.FeedUrl, entryIn.FeedUrl)
            .Set(m => m.AccountId, entryIn.AccountId)
            .Set(m => m.StartSeconds, entryIn.StartSeconds)
            .Set(m => m.EndOffsetSeconds, entryIn.EndOffsetSeconds);
    }

    public async Task<FeedMarkersDto> GetAsync(string feedId, string feedUrl, string accountId)
    {
        var own = await FindOverrideAsync(feedId, accountId);
        var suggestion = await FindSuggestionAsync(feedId);
        return BuildDto(feedId, feedUrl, own, suggestion);
    }

    public async Task<FeedMarkersDto> SaveAsync(
        string feedId,
        string feedUrl,
        string accountId,
        double startSeconds,
        double endOffsetSeconds)
    {
        Validate(startSeconds, endOffsetSeconds);

        var existing = await Collection
            .Find(Builders<FeedMarker>.Filter.And(
                Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId),
                Builders<FeedMarker>.Filter.Eq(m => m.FeedId, feedId)))
            .FirstOrDefaultAsync();

        if (existing == null)
        {
            try
            {
                await Collection.InsertOneAsync(new FeedMarker
                {
                    Id = Guid.NewGuid().ToString(),
                    CreatedAt = DateTime.Now,
                    FeedId = feedId,
                    FeedUrl = feedUrl,
                    AccountId = accountId,
                    StartSeconds = startSeconds,
                    EndOffsetSeconds = endOffsetSeconds
                });
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // A concurrent save won the insert; fall through to the update.
                existing = await FindOverrideAsync(feedId, accountId);
            }
        }

        if (existing != null)
        {
            await Collection.UpdateOneAsync(
                Builders<FeedMarker>.Filter.Eq(m => m.Id, existing.Id),
                Builders<FeedMarker>.Update
                    .Set(m => m.FeedUrl, feedUrl)
                    .Set(m => m.StartSeconds, startSeconds)
                    .Set(m => m.EndOffsetSeconds, endOffsetSeconds)
                    .Set(m => m.DeletedAt, null));
        }

        Logger.LogAudit("SaveFeedMarkers", accountId, new { feedId, startSeconds, endOffsetSeconds });

        await RecomputeSuggestionAsync(feedId, feedUrl);
        return await GetAsync(feedId, feedUrl, accountId);
    }

    public async Task<FeedMarkersDto> ClearOverrideAsync(string feedId, string feedUrl, string accountId)
    {
        await Collection.UpdateOneAsync(
            Builders<FeedMarker>.Filter.And(
                Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId),
                Builders<FeedMarker>.Filter.Eq(m => m.FeedId, feedId),
                Builders<FeedMarker>.Filter.Eq(m => m.DeletedAt, null)),
            Builders<FeedMarker>.Update.Set(m => m.DeletedAt, DateTime.Now));

        Logger.LogAudit("ClearFeedMarkers", accountId, new { feedId });

        await RecomputeSuggestionAsync(feedId, feedUrl);
        return await GetAsync(feedId, feedUrl, accountId);
    }

    /// <summary>
    /// Removes every marker owned by an account (account deletion) and
    /// recomputes the affected feed suggestions so the dead account stops
    /// influencing them.
    /// </summary>
    public async Task DeleteByAccountIdAsync(string accountId)
    {
        var affected = await Collection
            .Find(Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId))
            .ToListAsync();
        if (affected.Count == 0) return;

        await Collection.DeleteManyAsync(Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId));
        Logger.LogAudit("DeleteFeedMarkersForAccount", accountId, new { Count = affected.Count });

        foreach (var feed in affected.Select(m => new { m.FeedId, m.FeedUrl }).Distinct())
            await RecomputeSuggestionAsync(feed.FeedId, feed.FeedUrl);
    }

    private static void Validate(double startSeconds, double endOffsetSeconds)
    {
        if (!double.IsFinite(startSeconds) || startSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(startSeconds), "The start marker must be a non-negative number of seconds.");
        if (!double.IsFinite(endOffsetSeconds) || endOffsetSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(endOffsetSeconds), "The end marker must be a non-negative number of seconds.");
        if (startSeconds + endOffsetSeconds >= MaxMarkerSeconds)
            throw new ArgumentOutOfRangeException(nameof(startSeconds), "The marker pair is implausibly long.");
    }

    private async Task<FeedMarker?> FindOverrideAsync(string feedId, string accountId)
    {
        return await Collection
            .Find(Builders<FeedMarker>.Filter.And(
                Builders<FeedMarker>.Filter.Eq(m => m.FeedId, feedId),
                Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId))
                .ExcludeDeleted())
            .FirstOrDefaultAsync();
    }

    private async Task<FeedMarkerSuggestion?> FindSuggestionAsync(string feedId)
    {
        return await _suggestions
            .Find(Builders<FeedMarkerSuggestion>.Filter.Eq(s => s.FeedId, feedId))
            .FirstOrDefaultAsync();
    }

    private async Task RecomputeSuggestionAsync(string feedId, string feedUrl)
    {
        var active = await Collection
            .Find(Builders<FeedMarker>.Filter.Eq(m => m.FeedId, feedId).ExcludeDeleted())
            .ToListAsync();

        if (active.Count == 0)
        {
            await _suggestions.DeleteManyAsync(
                Builders<FeedMarkerSuggestion>.Filter.Eq(s => s.FeedId, feedId));
            return;
        }

        var update = Builders<FeedMarkerSuggestion>.Update
            .Set(s => s.FeedUrl, feedUrl)
            .Set(s => s.StartSeconds, active.Average(m => m.StartSeconds))
            .Set(s => s.EndOffsetSeconds, active.Average(m => m.EndOffsetSeconds))
            .Set(s => s.SampleCount, active.Count)
            .Set(s => s.ComputedAt, DateTime.Now)
            .SetOnInsert(s => s.Id, Guid.NewGuid().ToString())
            .SetOnInsert(s => s.CreatedAt, DateTime.Now);
        var filter = Builders<FeedMarkerSuggestion>.Filter.Eq(s => s.FeedId, feedId);

        try
        {
            await _suggestions.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another request inserted the suggestion between our filter and
            // the upsert; the document exists now, so a plain update succeeds.
            await _suggestions.UpdateOneAsync(filter, update);
        }
    }

    private static FeedMarkersDto BuildDto(
        string feedId,
        string feedUrl,
        FeedMarker? own,
        FeedMarkerSuggestion? suggestion)
    {
        var dto = new FeedMarkersDto
        {
            FeedId = feedId,
            FeedUrl = feedUrl,
            HasOverride = own != null,
            SuggestedStartSeconds = suggestion?.StartSeconds,
            SuggestedEndOffsetSeconds = suggestion?.EndOffsetSeconds,
            SuggestionSampleCount = suggestion?.SampleCount ?? 0
        };

        if (own != null)
        {
            dto.StartSeconds = own.StartSeconds;
            dto.EndOffsetSeconds = own.EndOffsetSeconds;
        }
        else if (suggestion != null)
        {
            dto.StartSeconds = suggestion.StartSeconds;
            dto.EndOffsetSeconds = suggestion.EndOffsetSeconds;
        }

        return dto;
    }
}
