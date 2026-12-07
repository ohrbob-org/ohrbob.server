using MongoDB.Driver;
using Ohrbob.Player.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Player.Services;

public sealed record EffectiveFeedMarkers(double StartSeconds, double EndOffsetSeconds);

/// <summary>
/// Resolves the marker pair a listener should hear for a feed: their account's
/// own override when present, otherwise the feed's averaged suggestion.
/// </summary>
public class FeedMarkersService
{
    private readonly IMongoCollection<FeedMarker> _markers;
    private readonly IMongoCollection<FeedMarkerSuggestion> _suggestions;

    public FeedMarkersService(MongoDbContext dbContext)
    {
        _markers = dbContext.GetCollection<FeedMarker>("FeedMarkerCollection");
        _suggestions = dbContext.GetCollection<FeedMarkerSuggestion>("FeedMarkerSuggestionCollection");
    }

    public async Task<IReadOnlyDictionary<string, EffectiveFeedMarkers>> GetEffectiveByFeedUrlAsync(
        string accountId,
        IEnumerable<string> feedUrls)
    {
        var urls = feedUrls
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var result = new Dictionary<string, EffectiveFeedMarkers>(StringComparer.OrdinalIgnoreCase);
        if (urls.Length == 0) return result;

        var suggestions = await _suggestions
            .Find(Builders<FeedMarkerSuggestion>.Filter.In(s => s.FeedUrl, urls))
            .ToListAsync();
        foreach (var suggestion in suggestions)
            result[suggestion.FeedUrl] = new EffectiveFeedMarkers(suggestion.StartSeconds, suggestion.EndOffsetSeconds);

        if (!string.IsNullOrWhiteSpace(accountId))
        {
            var own = await _markers
                .Find(Builders<FeedMarker>.Filter.And(
                    Builders<FeedMarker>.Filter.Eq(m => m.AccountId, accountId),
                    Builders<FeedMarker>.Filter.In(m => m.FeedUrl, urls),
                    Builders<FeedMarker>.Filter.Eq(m => m.DeletedAt, null)))
                .ToListAsync();
            foreach (var marker in own)
                result[marker.FeedUrl] = new EffectiveFeedMarkers(marker.StartSeconds, marker.EndOffsetSeconds);
        }

        return result;
    }
}
