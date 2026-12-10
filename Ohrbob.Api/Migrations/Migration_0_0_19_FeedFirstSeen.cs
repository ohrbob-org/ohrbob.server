using MongoDB.Driver;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Migrations;

/// <summary>
/// 0.0.19 seeds observation tracking for existing data. Episodes that predate
/// <see cref="Episode.FirstSeenAt"/> are treated as first observed when they were published,
/// which gives the adaptive scheduler a usable history. Feeds get
/// <see cref="Feed.ConsecutiveMisses"/> initialised to zero. Idempotent: episodes that
/// already have a value and feeds that already have the field are skipped.
/// </summary>
public class Migration_0_0_19_FeedFirstSeen : IMigration
{
    public string Version => "0.0.19";

    public async Task ApplyAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        var episodes = database.GetCollection<Episode>(typeof(Episode).Name + "Collection");
        var withoutFirstSeen = Builders<Episode>.Filter.And(
            Builders<Episode>.Filter.Eq(e => e.FirstSeenAt, null),
            Builders<Episode>.Filter.Ne(e => e.PublishedAt, null));
        var pendingEpisodes = await episodes.Find(withoutFirstSeen).ToListAsync(cancellationToken);

        foreach (var episode in pendingEpisodes)
        {
            var update = Builders<Episode>.Update.Set(e => e.FirstSeenAt, episode.PublishedAt);
            await episodes.UpdateOneAsync(
                Builders<Episode>.Filter.Eq(e => e.Id, episode.Id),
                update,
                cancellationToken: cancellationToken);
        }

        var feeds = database.GetCollection<Feed>(typeof(Feed).Name + "Collection");
        var withoutMisses = Builders<Feed>.Filter.Exists(f => f.ConsecutiveMisses, false);
        var pendingFeeds = await feeds.Find(withoutMisses).ToListAsync(cancellationToken);

        foreach (var feed in pendingFeeds)
        {
            var update = Builders<Feed>.Update.Set(f => f.ConsecutiveMisses, 0);
            await feeds.UpdateOneAsync(
                Builders<Feed>.Filter.Eq(f => f.Id, feed.Id),
                update,
                cancellationToken: cancellationToken);
        }
    }
}
