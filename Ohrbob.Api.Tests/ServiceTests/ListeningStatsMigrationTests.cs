using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Migrations;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ServiceTests;

public class ListeningStatsMigrationTests
{
    private const string DatabaseName = "TestsOhrbobListeningStats";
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

    [Test]
    public async Task Migration_CreatesIndexes_BackfillsAndIsIdempotent()
    {
        var day = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        await _dbContext.GetCollection<Profile>("ProfileCollection").InsertOneAsync(new Profile
        {
            Id = "profile-1",
            AccountId = "account-1",
            Name = "Listener",
            CreatedAt = day
        });
        await _dbContext.GetCollection<Episode>("EpisodeCollection").InsertManyAsync(new[]
        {
            new Episode { Id = "episode-1", FeedId = "feed-1", Title = "One" },
            new Episode { Id = "episode-2", FeedId = "feed-2", Title = "Two" }
        });
        await _dbContext.GetCollection<ListenState>("ListenStateCollection").InsertManyAsync(new[]
        {
            new ListenState
            {
                Id = "state-1",
                UserId = "profile-1",
                EpisodeId = "episode-1",
                StationId = "station-1",
                PositionSeconds = 120,
                IsListened = false,
                CreatedAt = day.AddHours(10)
            },
            new ListenState
            {
                Id = "state-2",
                UserId = "profile-1",
                EpisodeId = "episode-2",
                StationId = "station-2",
                PositionSeconds = 0,
                IsListened = true,
                CreatedAt = day.AddHours(11)
            }
        });

        var migrator = new DatabaseMigrator(
            _dbContext,
            new IMigration[] { new Migration_0_0_20_ListeningStats() },
            NullLogger<DatabaseMigrator>.Instance);

        await migrator.MigrateAsync();

        var days = _dbContext.GetCollection<ListeningDay>("ListeningDayCollection");
        var rollup = await days.Find(d => d.AccountId == "account-1").SingleAsync();

        Assert.That(rollup.ProfileId, Is.EqualTo("profile-1"));
        Assert.That(rollup.Day, Is.EqualTo(day));
        Assert.That(rollup.ListenSeconds, Is.EqualTo(180));
        Assert.That(rollup.EpisodeSeconds["episode-1"], Is.EqualTo(120));
        Assert.That(rollup.EpisodeSeconds["episode-2"], Is.EqualTo(60),
            "a completed episode with a reset playhead still counts as one minute");
        Assert.That(rollup.EpisodeFeeds["episode-1"], Is.EqualTo("feed-1"));
        Assert.That(rollup.EpisodeStations["episode-2"], Is.EqualTo("station-2"));

        var indexNames = (await days.Indexes.ListAsync()).ToList()
            .Select(i => i["name"].AsString)
            .ToList();
        Assert.That(indexNames, Contains.Item("ux_listening_day_account_profile_day"));
        Assert.That(indexNames, Contains.Item("ix_listening_day_account_day"));

        // Re-run the same migration against the same data: totals must not change.
        await new Migration_0_0_20_ListeningStats().ApplyAsync(
            _dbContext.GetDatabase()!, CancellationToken.None);

        var rollupAgain = await days.Find(d => d.AccountId == "account-1").SingleAsync();
        Assert.That(rollupAgain.ListenSeconds, Is.EqualTo(180));
        Assert.That(rollupAgain.EpisodeSeconds["episode-1"], Is.EqualTo(120));
        Assert.That(rollupAgain.EpisodeSeconds["episode-2"], Is.EqualTo(60));
    }
}
