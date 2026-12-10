using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Migrations;

namespace Ohrbob.Api.Tests.ServiceTests;

public class FeedFirstSeenMigrationTests
{
    private const string DatabaseName = "TestsOhrbobFeedFirstSeen";
    private MongoDbContext _dbContext = null!;

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable(ApiTestApp<Program>.MongodbConnectionStringEnvVariable)
        ?? "mongodb://localhost:27017";

    [SetUp]
    public void Setup()
    {
        _dbContext = new MongoDbContext(ConnectionString, DatabaseName);
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
    }

    private IMongoCollection<BsonDocument> RawEpisodes =>
        _dbContext.GetDatabase()!.GetCollection<BsonDocument>("EpisodeCollection");

    private IMongoCollection<BsonDocument> RawFeeds =>
        _dbContext.GetDatabase()!.GetCollection<BsonDocument>("FeedCollection");

    [Test]
    public async Task Migration_SeedsFirstSeenAtFromPublishedAt_AndInitialisesMisses_AndIsIdempotent()
    {
        var published = new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc);
        var originalFirstSeen = new DateTime(2026, 10, 2, 9, 0, 0, DateTimeKind.Utc);

        await RawEpisodes.InsertManyAsync(new[]
        {
            new BsonDocument
            {
                { "_id", "with-pubdate" }, { "PublishedAt", published }
            },
            new BsonDocument
            {
                { "_id", "already-seen" },
                { "PublishedAt", new DateTime(2026, 10, 1, 5, 0, 0, DateTimeKind.Utc) },
                { "FirstSeenAt", originalFirstSeen }
            },
            new BsonDocument
            {
                { "_id", "no-pubdate" }
            }
        });

        await RawFeeds.InsertManyAsync(new[]
        {
            new BsonDocument
            {
                { "_id", "fresh-feed" }, { "Url", "https://example.com/fresh.xml" }
            },
            new BsonDocument
            {
                { "_id", "missed-feed" }, { "Url", "https://example.com/missed.xml" },
                { "ConsecutiveMisses", 5 }
            }
        });

        var migrator = new DatabaseMigrator(
            _dbContext,
            new IMigration[] { new Migration_0_0_19_FeedFirstSeen() },
            NullLogger<DatabaseMigrator>.Instance);

        await migrator.MigrateAsync();

        var withPubdate = await RawEpisodes.Find(new BsonDocument("_id", "with-pubdate")).FirstOrDefaultAsync();
        var alreadySeen = await RawEpisodes.Find(new BsonDocument("_id", "already-seen")).FirstOrDefaultAsync();
        var noPubdate = await RawEpisodes.Find(new BsonDocument("_id", "no-pubdate")).FirstOrDefaultAsync();
        var freshFeed = await RawFeeds.Find(new BsonDocument("_id", "fresh-feed")).FirstOrDefaultAsync();
        var missedFeed = await RawFeeds.Find(new BsonDocument("_id", "missed-feed")).FirstOrDefaultAsync();

        Assert.That(withPubdate!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(published));
        Assert.That(alreadySeen!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(originalFirstSeen));
        Assert.That(noPubdate!.Contains("FirstSeenAt"), Is.False);
        Assert.That(freshFeed!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(0));
        Assert.That(missedFeed!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(5));

        // A second run must leave everything as the first run wrote it. The versioned
        // migrator skips an already-applied version, so re-run the migration directly to
        // exercise its idempotency against the same database.
        await new Migration_0_0_19_FeedFirstSeen().ApplyAsync(
            _dbContext.GetDatabase()!, CancellationToken.None);

        var withPubdateAgain = await RawEpisodes.Find(new BsonDocument("_id", "with-pubdate")).FirstOrDefaultAsync();
        var alreadySeenAgain = await RawEpisodes.Find(new BsonDocument("_id", "already-seen")).FirstOrDefaultAsync();
        var noPubdateAgain = await RawEpisodes.Find(new BsonDocument("_id", "no-pubdate")).FirstOrDefaultAsync();
        var freshFeedAgain = await RawFeeds.Find(new BsonDocument("_id", "fresh-feed")).FirstOrDefaultAsync();
        var missedFeedAgain = await RawFeeds.Find(new BsonDocument("_id", "missed-feed")).FirstOrDefaultAsync();

        Assert.That(withPubdateAgain!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(published));
        Assert.That(alreadySeenAgain!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(originalFirstSeen));
        Assert.That(noPubdateAgain!.Contains("FirstSeenAt"), Is.False);
        Assert.That(freshFeedAgain!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(0));
        Assert.That(missedFeedAgain!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(5));
    }
}
