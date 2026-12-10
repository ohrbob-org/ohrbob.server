using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ServiceTests;

public class RewindServiceTests
{
    private const string DatabaseName = "TestsOhrbobRewindService";
    private MongoDbContext _dbContext = null!;
    private ListeningStatsService _stats = null!;
    private RewindService _service = null!;
    private IMongoCollection<ListeningDay> _days = null!;

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable(ApiTestApp<Program>.MongodbConnectionStringEnvVariable)
        ?? "mongodb://localhost:27017";

    [SetUp]
    public void Setup()
    {
        _dbContext = new MongoDbContext(ConnectionString, DatabaseName);
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
        _stats = new ListeningStatsService(_dbContext, NullLogger<ListeningStatsService>.Instance);
        var profiles = new ProfilesService(_dbContext, NullLogger<MongoDbService<Profile>>.Instance);
        var stations = new StationsService(_dbContext, NullLogger<MongoDbService<Station>>.Instance);
        var feeds = new FeedsService(_dbContext, NullLogger<MongoDbService<Feed>>.Instance, null!);
        var episodes = new EpisodesService(_dbContext, NullLogger<MongoDbService<Episode>>.Instance);
        _service = new RewindService(_stats, profiles, stations, feeds, episodes);
        _days = _dbContext.GetCollection<ListeningDay>("ListeningDayCollection");
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
    }

    [Test]
    public void CurrentPeriod_YearOne_StartsAtCreation()
    {
        var created = Utc(2026, 11, 1);
        var now = Utc(2026, 12, 10);

        var period = RewindService.CurrentPeriod(created, now);

        Assert.That(period.Start, Is.EqualTo(created));
        Assert.That(period.End, Is.EqualTo(now));
        Assert.That(RewindService.YearNumber(created, now), Is.EqualTo(1));
        Assert.That(RewindService.PreviousPeriod(created, now), Is.Null);
    }

    [Test]
    public void CurrentPeriod_YearTwo_StartsAtAnniversary()
    {
        var created = Utc(2025, 3, 14);
        var now = Utc(2026, 6, 1);

        var period = RewindService.CurrentPeriod(created, now);

        Assert.That(period.Start, Is.EqualTo(Utc(2026, 3, 14)));
        Assert.That(period.End, Is.EqualTo(now));
        Assert.That(RewindService.YearNumber(created, now), Is.EqualTo(2));
    }

    [Test]
    public void PreviousPeriod_UsesSameElapsedDuration()
    {
        var created = Utc(2025, 3, 14);
        var now = Utc(2026, 6, 1);
        var previous = RewindService.PreviousPeriod(created, now);

        Assert.That(previous, Is.Not.Null);
        Assert.That(previous!.Value.Start, Is.EqualTo(Utc(2025, 3, 14)));
        Assert.That(previous.Value.End, Is.EqualTo(Utc(2025, 6, 1)));
    }

    [Test]
    public async Task GetForAccount_AggregatesThresholdProfilesAndComparison()
    {
        var created = Utc(2025, 1, 1);
        var now = Utc(2026, 6, 1);
        var account = new Account
        {
            Id = "account-1",
            Name = "Listener",
            CreatedAt = created
        };

        await _dbContext.GetCollection<Profile>("ProfileCollection").InsertManyAsync(new[]
        {
            new Profile { Id = "p1", AccountId = "account-1", Name = "Alice" },
            new Profile { Id = "p2", AccountId = "account-1", Name = "Bob" }
        });
        await _dbContext.GetCollection<Station>("StationCollection").InsertManyAsync(new[]
        {
            new Station { Id = "s1", AccountId = "account-1", Name = "Mine", Feeds = new[] { "f1" } },
            new Station { Id = "s3", AccountId = "account-2", Name = "Theirs", Feeds = new[] { "f3" } }
        });
        await _dbContext.GetCollection<Feed>("FeedCollection").InsertManyAsync(new[]
        {
            new Feed { Id = "f1", Title = "Quiet Podcast", ImageUrl = "https://example.test/f1.jpg" },
            new Feed { Id = "f3", Title = "Big Podcast", ImageUrl = "" }
        });
        // The favorite feed has no channel image, so the episode art must be used.
        await _dbContext.GetCollection<Episode>("EpisodeCollection").InsertOneAsync(new Episode
        {
            Id = "e3",
            FeedId = "f3",
            Title = "Big Episode",
            ImageUrl = "https://example.test/e3.jpg"
        });

        // Earliest day anchors stats coverage at the previous window start.
        await _days.InsertOneAsync(Day("account-1", "p1", Utc(2025, 1, 1), 600,
            new() { ["old-episode"] = 600 },
            new() { ["old-episode"] = "old-feed" },
            new() { ["old-episode"] = "old-station" }));

        await _days.InsertOneAsync(Day("account-1", "p1", Utc(2026, 2, 1), 119,
            new() { ["e1"] = 60, ["e2"] = 59 },
            new() { ["e1"] = "f1", ["e2"] = "f2" },
            new() { ["e1"] = "s1", ["e2"] = "s2" }));

        await _days.InsertOneAsync(Day("account-1", "p2", Utc(2026, 3, 1), 3600,
            new() { ["e3"] = 3600 },
            new() { ["e3"] = "f3" },
            new() { ["e3"] = "s3" }));

        var rewind = await _service.GetForAccountAsync(account, now);

        Assert.That(rewind.YearNumber, Is.EqualTo(2));
        Assert.That(rewind.Current.ListenMinutes, Is.EqualTo(61));
        Assert.That(rewind.Current.EpisodeCount, Is.EqualTo(2), "59 seconds is below the threshold");
        Assert.That(rewind.Current.FeedCount, Is.EqualTo(2));
        Assert.That(rewind.Current.StationCount, Is.EqualTo(2));
        Assert.That(rewind.Current.OwnedStationCount, Is.EqualTo(1));
        Assert.That(rewind.Current.FollowedStationCount, Is.EqualTo(1));
        Assert.That(rewind.Profiles.Select(p => p.ProfileId), Is.EqualTo(new[] { "p2", "p1" }));
        Assert.That(rewind.Profiles[0].ListenMinutes, Is.EqualTo(60));
        Assert.That(rewind.Profiles[1].ListenMinutes, Is.EqualTo(1));
        Assert.That(rewind.FavoritePodcast, Is.Not.Null);
        Assert.That(rewind.FavoritePodcast!.Title, Is.EqualTo("Big Podcast"));
        Assert.That(rewind.FavoritePodcast.ListenMinutes, Is.EqualTo(60));
        Assert.That(rewind.FavoritePodcast.ImageUrl, Is.EqualTo("https://example.test/e3.jpg"),
            "falls back to episode art when the feed has no channel image");
        Assert.That(rewind.FavoriteStation, Is.Not.Null);
        Assert.That(rewind.FavoriteStation!.Name, Is.EqualTo("Theirs"));
        Assert.That(rewind.FavoriteStation.ListenMinutes, Is.EqualTo(60));
        Assert.That(rewind.FavoriteStation.FeedCount, Is.EqualTo(1));
        Assert.That(rewind.FavoriteStation.IsOwned, Is.False);
        Assert.That(rewind.HasComparison, Is.True);
        Assert.That(rewind.Previous!.ListenMinutes, Is.EqualTo(10));
        Assert.That(rewind.Previous.EpisodeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetForAccount_SeparatesOwnedAndFollowedStations()
    {
        var created = Utc(2026, 11, 1);
        var now = Utc(2026, 12, 10);
        var account = new Account { Id = "account-1", Name = "Listener", CreatedAt = created };
        await _dbContext.GetCollection<Profile>("ProfileCollection").InsertOneAsync(
            new Profile { Id = "p1", AccountId = "account-1", Name = "Alice" });
        await _dbContext.GetCollection<Station>("StationCollection").InsertManyAsync(new[]
        {
            new Station { Id = "owned", AccountId = "account-1", Name = "Mine" },
            new Station { Id = "followed", AccountId = "account-2", Name = "Theirs" }
        });

        await _days.InsertOneAsync(Day("account-1", "p1", Utc(2026, 12, 1), 600,
            new() { ["e1"] = 300, ["e2"] = 300 },
            new() { ["e1"] = "f1", ["e2"] = "f2" },
            new() { ["e1"] = "owned", ["e2"] = "followed" }));

        var rewind = await _service.GetForAccountAsync(account, now);

        Assert.That(rewind.Current.StationCount, Is.EqualTo(2));
        Assert.That(rewind.Current.OwnedStationCount, Is.EqualTo(1));
        Assert.That(rewind.Current.FollowedStationCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetForAccount_AllStationsFollowed()
    {
        var created = Utc(2026, 11, 1);
        var now = Utc(2026, 12, 10);
        var account = new Account { Id = "account-1", Name = "Listener", CreatedAt = created };
        await _dbContext.GetCollection<Profile>("ProfileCollection").InsertOneAsync(
            new Profile { Id = "p1", AccountId = "account-1", Name = "Alice" });
        await _dbContext.GetCollection<Station>("StationCollection").InsertOneAsync(
            new Station { Id = "followed", AccountId = "account-2", Name = "Theirs" });

        await _days.InsertOneAsync(Day("account-1", "p1", Utc(2026, 12, 1), 600,
            new() { ["e1"] = 600 },
            new() { ["e1"] = "f1" },
            new() { ["e1"] = "followed" }));

        var rewind = await _service.GetForAccountAsync(account, now);

        Assert.That(rewind.Current.OwnedStationCount, Is.Zero);
        Assert.That(rewind.Current.FollowedStationCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetForAccount_HasNoComparison_WhenStatsStartAfterPreviousWindow()
    {
        var created = Utc(2024, 1, 1);
        var now = Utc(2026, 6, 1);
        var account = new Account { Id = "account-1", Name = "Listener", CreatedAt = created };
        await _dbContext.GetCollection<Profile>("ProfileCollection").InsertOneAsync(
            new Profile { Id = "p1", AccountId = "account-1", Name = "Alice" });

        // Stats only began in the current account year.
        await _days.InsertOneAsync(Day("account-1", "p1", Utc(2026, 2, 1), 600,
            new() { ["e1"] = 600 },
            new() { ["e1"] = "f1" },
            new() { ["e1"] = "s1" }));

        var rewind = await _service.GetForAccountAsync(account, now);

        Assert.That(rewind.HasComparison, Is.False);
        Assert.That(rewind.Previous, Is.Null);
    }

    private static ListeningDay Day(
        string accountId, string profileId, DateTime day, long listenSeconds,
        Dictionary<string, int> episodeSeconds,
        Dictionary<string, string> feeds,
        Dictionary<string, string> stations) => new()
    {
        Id = Guid.NewGuid().ToString(),
        AccountId = accountId,
        ProfileId = profileId,
        Day = day,
        ListenSeconds = listenSeconds,
        EpisodeSeconds = episodeSeconds,
        EpisodeFeeds = feeds,
        EpisodeStations = stations,
        CreatedAt = day
    };

    private static DateTime Utc(int year, int month, int day) =>
        new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
