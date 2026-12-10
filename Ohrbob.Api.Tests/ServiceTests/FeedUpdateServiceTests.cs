using CodeHollow.FeedReader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;
using Feed = Ohrbob.Server.Shared.Data.Feed;

namespace Ohrbob.Api.Tests.ServiceTests;

public class FeedUpdateServiceTests
{
    private static readonly DateTime Now = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);

    private ApiTestApp<Program> _app = null!;
    private FeedUpdateService _service = null!;
    private FeedsService _feedsService = null!;
    private EpisodesService _episodesService = null!;
    private StubFeedReader _reader = null!;
    private MutableTimeProvider _time = null!;
    private readonly Dictionary<string, List<(string Guid, DateTime PublishedAt)>> _seededEpisodes = new();

    [SetUp]
    public void Setup()
    {
        _reader = new StubFeedReader();
        _time = new MutableTimeProvider { UtcNow = Now };
        _app = new ApiTestApp<Program>(
            serviceOverride: services =>
            {
                services.AddSingleton<IFeedReader>(_reader);
                services.AddSingleton<TimeProvider>(_time);
            },
            configurationOverride: configuration =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    {"MongoDbLogs:ConnectionString", "mongodb://localhost:27017/TestsOhrbobLogs"},
                    {"MongoDbLogs:DatabaseName", "TestsOhrbobLogs"},
                    {"MongoDbData:ConnectionString", "mongodb://localhost:27017/TestsOhrbobData"},
                    {"MongoDbData:DatabaseName", "TestsOhrbobData"}
                });
            },
            setupMongoDbContext: true,
            createDefaultClient: true);
        _service = _app.Services.GetRequiredService<FeedUpdateService>();
        _feedsService = _app.Services.GetRequiredService<FeedsService>();
        _episodesService = _app.Services.GetRequiredService<EpisodesService>();
    }

    [TearDown]
    public void TearDown()
    {
        _app?.Dispose();
    }

    private static DateTime Utc(int month, int day, int hour, int minute = 0) =>
        new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static ParsedFeed WeeklyFeed(string title = "Weekly Show", string? xml = null)
    {
        var items = new[]
        {
            new FeedItem { Id = "ep-1", Title = "One", PublishingDate = Utc(10, 6, 6) },
            new FeedItem { Id = "ep-2", Title = "Two", PublishingDate = Utc(10, 13, 6) },
            new FeedItem { Id = "ep-3", Title = "Three", PublishingDate = Utc(10, 20, 6) },
            new FeedItem { Id = "ep-4", Title = "Four", PublishingDate = Utc(10, 27, 6) },
            new FeedItem { Id = "ep-5", Title = "Five", PublishingDate = Utc(11, 3, 6) }
        };

        return new ParsedFeed(title, "Description", "https://img/cover.png", xml, items);
    }

    [Test]
    public async Task RefreshAsync_StoresNewEpisodesAndSchedulesTheNextPublishSlot()
    {
        var feed = new Feed { Url = "https://example.com/weekly.xml", Title = "Old Title" };
        await _feedsService.CreateAsync(feed);
        _reader.Result = WeeklyFeed();

        var result = await _service.RefreshAsync(feed.Id);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Success, Is.True);
        Assert.That(result.EpisodeCount, Is.EqualTo(5));

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.Title, Is.EqualTo("Weekly Show"));
        Assert.That(stored.LastUpdated, Is.Not.Null);
        Assert.That(stored.NextUpdateAt, Is.EqualTo(Utc(11, 10, 6).AddMinutes(1)));
    }

    [Test]
    public async Task RefreshAsync_StoresTheUpdateFrequencyRruleAndPrefersItForScheduling()
    {
        var feed = new Feed { Url = "https://example.com/rrule.xml", Title = "Show" };
        await _feedsService.CreateAsync(feed);
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <rss version="2.0" xmlns:podcast="https://podcastindex.org/namespace/1.0">
              <channel>
                <title>Show</title>
                <podcast:updateFrequency rrule="FREQ=WEEKLY;BYDAY=MO,WE">twice weekly</podcast:updateFrequency>
              </channel>
            </rss>
            """;
        _reader.Result = WeeklyFeed(xml: xml);

        var result = await _service.RefreshAsync(feed.Id);

        Assert.That(result!.Success, Is.True);
        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.UpdateFrequencyRrule, Is.EqualTo("FREQ=WEEKLY;BYDAY=MO,WE"));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(Utc(11, 9, 6).AddMinutes(1)));
    }

    [Test]
    public async Task RefreshAsync_ReadFailure_ReturnsFailureAndSchedulesARetry()
    {
        var feed = new Feed { Url = "https://example.com/broken.xml", Title = "Broken" };
        await _feedsService.CreateAsync(feed);
        _reader.Failure = new InvalidOperationException("feed is down");

        var result = await _service.RefreshAsync(feed.Id);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Success, Is.False);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.NextUpdateAt, Is.EqualTo(Now.AddMinutes(15)));
        Assert.That(await _episodesService.CountByFeedIdAsync(feed.Id), Is.EqualTo(0));
    }

    [Test]
    public async Task RefreshAsync_FeedWithoutEpisodes_RetriesWithinAMinute()
    {
        // Newly added feeds that have not published yet are polled again soon, like the
        // old worker did, instead of waiting a full hour.
        var feed = new Feed { Url = "https://example.com/empty.xml", Title = "Empty" };
        await _feedsService.CreateAsync(feed);
        _reader.Result = new ParsedFeed("Empty", "Description", null, null, Array.Empty<FeedItem>());

        var result = await _service.RefreshAsync(feed.Id);

        Assert.That(result!.Success, Is.True);
        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.NextUpdateAt, Is.EqualTo(Now.AddMinutes(1)));
    }

    [Test]
    public async Task RefreshAsync_UnknownFeed_ReturnsNull()
    {
        Assert.That(await _service.RefreshAsync("64b7f9b2f1a4c3d5e6f7a8b9"), Is.Null);
    }

    [Test]
    public void IsDue_UsesTheStoredSchedule()
    {
        var feed = new Feed { NextUpdateAt = Now.AddMinutes(5) };
        Assert.That(FeedUpdateService.IsDue(feed, Now), Is.False);

        feed.NextUpdateAt = Now.AddMinutes(-1);
        Assert.That(FeedUpdateService.IsDue(feed, Now), Is.True);
    }

    [Test]
    public void IsDue_LegacyFeedWithoutSchedule_UsesTheHourlyFallback()
    {
        var feed = new Feed { LastUpdated = Now.AddMinutes(-30) };
        Assert.That(FeedUpdateService.IsDue(feed, Now), Is.False);

        feed.LastUpdated = Now.AddMinutes(-61);
        Assert.That(FeedUpdateService.IsDue(feed, Now), Is.True);
    }

    [Test]
    public async Task RefreshAsync_ExpectedSlotWithNoNewEpisode_RetriesInFiveMinutes()
    {
        // 20 days of daily episodes already stored ⇒ learned daily slot at 05:00 UTC.
        var feed = await SeedDailyFeedAsync(days: 20);
        _time.UtcNow = feed.NextUpdateAt!.Value; // due at the slot
        _reader.Result = ParseStoredEpisodes(feed); // same items, nothing new

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.EqualTo(_time.UtcNow));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.AddMinutes(5)));
    }

    [Test]
    public async Task RefreshAsync_RetryFindsEpisode_ResetsMissState()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        var slot = feed.NextUpdateAt!.Value;
        _time.UtcNow = slot;
        _reader.Result = ParseStoredEpisodes(feed);
        await _service.RefreshAsync(feed.Id); // opens the window

        _time.UtcNow = slot.AddMinutes(5);
        feed = await _feedsService.GetAsync(feed.Id);
        feed!.ConsecutiveMisses = 2;
        await _feedsService.UpdateAsync(feed);
        _reader.Result = ParseStoredEpisodes(feed, extraEpisodeAt: _time.UtcNow);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(0));
    }

    [Test]
    public async Task RefreshAsync_RetryWindowExhausted_CountsMissAndBacksOff()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        var slot = feed.NextUpdateAt!.Value;
        feed.PendingSince = slot;
        feed.ConsecutiveMisses = 2;
        feed.NextUpdateAt = slot.AddHours(2);
        await _feedsService.UpdateAsync(feed);
        _time.UtcNow = slot.AddHours(2);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(3));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.AddDays(1)));
    }

    [Test]
    public async Task RefreshAsync_ManualRefreshWhilePending_KeepsTheRetryWindow()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        var slot = feed.NextUpdateAt!.Value;
        feed.PendingSince = slot;
        feed.NextUpdateAt = slot.AddMinutes(5);
        await _feedsService.UpdateAsync(feed);
        _time.UtcNow = slot.AddMinutes(5);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id, trigger: RefreshTrigger.Manual);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.EqualTo(slot));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(slot.AddMinutes(10)));
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(0));
    }

    [Test]
    public async Task RefreshAsync_ManualRefreshWithoutPending_DoesNotOpenARetryWindow()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        _time.UtcNow = feed.NextUpdateAt!.Value;
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id, trigger: RefreshTrigger.Manual);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
    }

    [Test]
    public async Task RefreshAsync_CatchUpPollLongAfterSlot_DoesNotOpenARetryWindow()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        _time.UtcNow = feed.NextUpdateAt!.Value.AddHours(5);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
    }

    [Test]
    public async Task RefreshAsync_WeeklyLearnedSlot_DoesNotShortenCadenceAtThreeMisses()
    {
        // The step-down floor is one day, but a healthy weekly slot is already slower than
        // that: reaching three misses must leave the normal next weekly slot untouched.
        var feed = await SeedWeeklyFeedAsync();
        feed.ConsecutiveMisses = 2;
        feed.PendingSince = _time.UtcNow.AddHours(-2);
        feed.NextUpdateAt = _time.UtcNow;
        await _feedsService.UpdateAsync(feed);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(3));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.Date.AddDays(7).AddHours(6).AddMinutes(1)));
    }

    [Test]
    public async Task RefreshAsync_ScheduledCatchUpWithExpiredWindow_DoesNotCountAMiss()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        feed.PendingSince = _time.UtcNow.AddHours(-3);
        feed.NextUpdateAt = _time.UtcNow.AddHours(-2);
        feed.ConsecutiveMisses = 2;
        await _feedsService.UpdateAsync(feed);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(2));
        Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.Date.AddDays(1).AddHours(5).AddMinutes(1)));
    }

    [Test]
    public async Task RefreshAsync_ManualRefreshWithExpiredWindow_ClearsPendingWithoutCountingAMiss()
    {
        var feed = await SeedDailyFeedAsync(days: 20);
        feed.PendingSince = _time.UtcNow.AddHours(-3);
        feed.NextUpdateAt = _time.UtcNow.AddHours(-2);
        feed.ConsecutiveMisses = 1;
        await _feedsService.UpdateAsync(feed);
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id, trigger: RefreshTrigger.Manual);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.PendingSince, Is.Null);
        Assert.That(stored.ConsecutiveMisses, Is.EqualTo(1));
    }

    [Test]
    public async Task RefreshAsync_NoLearnedSlot_GoesQuietAfterTwoWeeksWithoutEpisodes()
    {
        // A feed with < 4 dated episodes stays on the hourly fallback.
        var feed = await SeedFeedWithEpisodesAsync(new[] { _time.UtcNow.AddDays(-15) });
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.NextUpdateAt, Is.GreaterThanOrEqualTo(_time.UtcNow.AddDays(1)));
    }

    [Test]
    public async Task RefreshAsync_QuietFeedSilentForOverAYear_StaysOnWeeklyQuietMode()
    {
        // The only episodes are two years old, so the learning window sees nothing and the
        // cadence is hourly. Quiet mode must still notice the silence and stay weekly instead
        // of falling back to hourly polling forever.
        var feed = await SeedFeedWithEpisodesAsync(new[] { _time.UtcNow.AddYears(-2) });
        _reader.Result = ParseStoredEpisodes(feed);

        await _service.RefreshAsync(feed.Id);

        var stored = await _feedsService.GetAsync(feed.Id);
        Assert.That(stored!.NextUpdateAt, Is.GreaterThanOrEqualTo(_time.UtcNow.AddDays(7)));
    }

    private async Task<Feed> SeedDailyFeedAsync(int days)
    {
        var published = Enumerable.Range(0, days)
            .Select(i => _time.UtcNow.Date.AddDays(-i).AddHours(5))
            .ToArray();

        return await SeedFeedWithEpisodesAsync(published, learnSchedule: true);
    }

    private async Task<Feed> SeedWeeklyFeedAsync()
    {
        var published = Enumerable.Range(0, 8)
            .Select(i => _time.UtcNow.Date.AddDays(-7 * i).AddHours(6))
            .ToArray();

        return await SeedFeedWithEpisodesAsync(published, learnSchedule: true);
    }

    private async Task<Feed> SeedFeedWithEpisodesAsync(IReadOnlyList<DateTime> published, bool learnSchedule = false)
    {
        var feed = new Feed
        {
            Url = $"https://example.com/{Guid.NewGuid():N}.xml",
            Title = "Seed",
            LastUpdated = _time.UtcNow
        };
        await _feedsService.CreateAsync(feed);

        var seeded = new List<(string Guid, DateTime PublishedAt)>();
        foreach (var publishedAt in published)
        {
            var guid = Guid.NewGuid().ToString();
            await _episodesService.CreateAsync(new Episode
            {
                Guid = guid,
                FeedId = feed.Id,
                FeedUrl = feed.Url,
                Title = $"Episode {publishedAt:O}",
                PublishedAt = publishedAt,
                FirstSeenAt = publishedAt
            });
            seeded.Add((guid, publishedAt));
        }

        _seededEpisodes[feed.Id] = seeded;

        if (learnSchedule)
        {
            var plan = FeedRefreshScheduler.Compute(
                _time.UtcNow,
                null,
                feed.LastUpdated,
                published.Select(d => new FeedEpisodeObservation(d, d)));
            feed.NextUpdateAt = plan.NextUpdateAt;
            await _feedsService.UpdateAsync(feed);
        }

        return feed;
    }

    private ParsedFeed ParseStoredEpisodes(Feed feed, DateTime? extraEpisodeAt = null)
    {
        var items = _seededEpisodes[feed.Id]
            .Select(e => new FeedItem
            {
                Id = e.Guid,
                Title = $"Episode {e.PublishedAt:O}",
                PublishingDate = e.PublishedAt
            })
            .ToList();

        if (extraEpisodeAt.HasValue)
        {
            items.Add(new FeedItem
            {
                Id = Guid.NewGuid().ToString(),
                Title = "Extra",
                PublishingDate = extraEpisodeAt.Value
            });
        }

        return new ParsedFeed(feed.Title, feed.Description, feed.ImageUrl, null, items);
    }

    private sealed class StubFeedReader : IFeedReader
    {
        public ParsedFeed? Result { get; set; }
        public Exception? Failure { get; set; }

        public Task<ParsedFeed> ReadAsync(string url, CancellationToken cancellationToken = default)
        {
            if (Failure != null) return Task.FromException<ParsedFeed>(Failure);
            return Task.FromResult(Result ?? throw new InvalidOperationException("No result configured."));
        }
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTime UtcNow { get; set; }
        public override DateTimeOffset GetUtcNow() => new(UtcNow);
    }
}
