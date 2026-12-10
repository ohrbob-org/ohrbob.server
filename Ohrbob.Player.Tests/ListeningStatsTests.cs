using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Ohrbob.Player.Configuration;
using Ohrbob.Player.Services;
using Ohrbob.Server.Shared.Data;
using NUnit.Framework;

namespace Ohrbob.Player.Tests;

public class ListeningStatsTests
{
    private ApiTestApp<Program> _app = null!;
    private MongoDbContext _db = null!;
    private ListeningStatsService _stats = null!;

    [SetUp]
    public void Setup()
    {
        _app = new ApiTestApp<Program>(
            setupMongoDbContext: true,
            databaseName: "TestDb_" + Guid.NewGuid().ToString());
        _db = _app.MongoDbContext!;
        _stats = new ListeningStatsService(_db, NullLogger<ListeningStatsService>.Instance);
    }

    [TearDown]
    public void TearDown() => _app?.Dispose();

    [Test]
    public void Measure_ReturnsZero_WhenNoPreviousReport()
    {
        var result = ListeningStatsService.MeasureElapsedSeconds(null, 42, DateTime.UtcNow);
        Assert.That(result, Is.Zero);
    }

    [Test]
    public void Measure_ReturnsZero_WhenPositionUnchanged()
    {
        var now = DateTime.UtcNow;
        var previous = new ListenState
        {
            PositionSeconds = 42,
            LastPlaybackReportAt = now.AddSeconds(-10)
        };

        var result = ListeningStatsService.MeasureElapsedSeconds(previous, 42, now);

        Assert.That(result, Is.Zero);
    }

    [Test]
    public void Measure_UsesWallClock_ForNormalHeartbeat()
    {
        var now = DateTime.UtcNow;
        var previous = new ListenState
        {
            PositionSeconds = 100,
            LastPlaybackReportAt = now.AddSeconds(-5)
        };

        var result = ListeningStatsService.MeasureElapsedSeconds(previous, 105, now);

        Assert.That(result, Is.EqualTo(5));
    }

    [Test]
    public void Measure_CapsForwardSeek_ToWallClock()
    {
        var now = DateTime.UtcNow;
        var previous = new ListenState
        {
            PositionSeconds = 100,
            LastPlaybackReportAt = now.AddSeconds(-5)
        };

        var result = ListeningStatsService.MeasureElapsedSeconds(previous, 3100, now);

        Assert.That(result, Is.EqualTo(5));
    }

    [Test]
    public void Measure_AllowsEventOnlyForwardReports()
    {
        var now = DateTime.UtcNow;
        var previous = new ListenState
        {
            PositionSeconds = 100,
            LastPlaybackReportAt = now.AddMinutes(-30)
        };

        var result = ListeningStatsService.MeasureElapsedSeconds(previous, 1900, now);

        Assert.That(result, Is.EqualTo(1800));
    }

    [Test]
    public void Measure_CapsBackwardSeek_AtThirtySeconds()
    {
        var now = DateTime.UtcNow;
        var previous = new ListenState
        {
            PositionSeconds = 900,
            LastPlaybackReportAt = now.AddMinutes(-30)
        };

        var result = ListeningStatsService.MeasureElapsedSeconds(previous, 30, now);

        Assert.That(result, Is.EqualTo(30));
    }

    [Test]
    public async Task StreamStatus_RecordsElapsedListening()
    {
        await _db.GetCollection<Profile>("ProfileCollection").InsertOneAsync(new Profile
        {
            Id = "profile-status",
            AccountId = "account-status",
            Name = "Listener",
            StreamToken = "stream-token"
        });
        await _db.GetCollection<Episode>("EpisodeCollection").InsertOneAsync(new Episode
        {
            Id = "episode-status",
            FeedId = "feed-status",
            Title = "Episode"
        });
        await _db.GetCollection<ListenState>("ListenStateCollection").InsertOneAsync(new ListenState
        {
            Id = "state-status",
            UserId = "profile-status",
            EpisodeId = "episode-status",
            StationId = "station-status",
            PositionSeconds = 100,
            LastPlaybackReportAt = DateTime.UtcNow.AddSeconds(-6),
            CreatedAt = DateTime.UtcNow.AddMinutes(-1)
        });

        var client = _app.DefaultClient!;
        client.DefaultRequestHeaders.Add("X-Stream-Token", "stream-token");
        var response = await client.PostAsJsonAsync("/stream/status", new
        {
            episodeId = "episode-status",
            stationId = "station-status",
            positionSeconds = 106
        });
        response.EnsureSuccessStatusCode();

        var day = await _db.GetCollection<ListeningDay>("ListeningDayCollection")
            .Find(d => d.AccountId == "account-status")
            .SingleAsync();

        Assert.That(day.ListenSeconds, Is.InRange(4, 7));
        Assert.That(day.EpisodeSeconds["episode-status"], Is.InRange(4, 7));
        Assert.That(day.EpisodeFeeds["episode-status"], Is.EqualTo("feed-status"));
        Assert.That(day.EpisodeStations["episode-status"], Is.EqualTo("station-status"));
    }

    [Test]
    public async Task RecordAsync_CreatesDayRollupWithFeedAndStation()
    {
        var now = new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Utc);
        const string accountId = "account-1";
        const string profileId = "profile-1";
        const string stationId = "station-1";
        const string episodeId = "episode-1";
        const string feedId = "feed-1";

        await _db.GetCollection<Episode>("EpisodeCollection").InsertOneAsync(new Episode
        {
            Id = episodeId,
            FeedId = feedId,
            FeedUrl = "https://example.test/feed",
            Title = "Episode"
        });

        await _stats.RecordAsync(accountId, profileId, stationId, episodeId, 90, now);
        await _stats.RecordAsync(accountId, profileId, stationId, episodeId, 30, now.AddSeconds(5));

        var day = await _db.GetCollection<ListeningDay>("ListeningDayCollection")
            .Find(d => d.AccountId == accountId && d.ProfileId == profileId)
            .SingleAsync();

        Assert.That(day.Day, Is.EqualTo(now.Date));
        Assert.That(day.ListenSeconds, Is.EqualTo(120));
        Assert.That(day.EpisodeSeconds[episodeId], Is.EqualTo(120));
        Assert.That(day.EpisodeFeeds[episodeId], Is.EqualTo(feedId));
        Assert.That(day.EpisodeStations[episodeId], Is.EqualTo(stationId));
    }
}
