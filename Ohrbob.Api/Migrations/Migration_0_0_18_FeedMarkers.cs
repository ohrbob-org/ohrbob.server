using MongoDB.Driver;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Migrations;

/// <summary>
/// 0.0.18 introduces per-account feed markers and the stored per-feed marker
/// suggestion. Index creation is idempotent, so the migration can be re-run.
/// </summary>
public class Migration_0_0_18_FeedMarkers : IMigration
{
    public string Version => "0.0.18";

    public async Task ApplyAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        var markers = database.GetCollection<FeedMarker>(nameof(FeedMarker) + "Collection");
        await markers.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<FeedMarker>(
                Builders<FeedMarker>.IndexKeys
                    .Ascending(m => m.AccountId)
                    .Ascending(m => m.FeedId),
                new CreateIndexOptions { Unique = true, Name = "ux_feed_marker_account_feed" }),
            new CreateIndexModel<FeedMarker>(
                Builders<FeedMarker>.IndexKeys
                    .Ascending(m => m.FeedId)
                    .Ascending(m => m.DeletedAt),
                new CreateIndexOptions { Name = "ix_feed_marker_feed_deleted" })
        }, cancellationToken);

        var suggestions = database.GetCollection<FeedMarkerSuggestion>(nameof(FeedMarkerSuggestion) + "Collection");
        await suggestions.Indexes.CreateOneAsync(
            new CreateIndexModel<FeedMarkerSuggestion>(
                Builders<FeedMarkerSuggestion>.IndexKeys.Ascending(s => s.FeedId),
                new CreateIndexOptions { Unique = true, Name = "ux_feed_marker_suggestion_feed" }),
            cancellationToken: cancellationToken);
    }
}
