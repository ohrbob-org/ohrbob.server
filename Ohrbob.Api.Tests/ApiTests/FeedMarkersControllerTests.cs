using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Tests.ApiTests;

public class FeedMarkersControllerTests
{
    private const string TestApiKey = "123456";
    private ApiTestApp<Program> _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void Setup()
    {
        _app = new ApiTestApp<Program>(serviceCollection => { }, configuration =>
        {
            var configContainer = new
            {
                MongoDbLogs = new MongoDbSettings { ConnectionString = "mongodb://localhost:27017/TestsOhrbobLogs", DatabaseName = "TestsOhrbobLogs" },
                MongoDbData = new MongoDbSettings { ConnectionString = "mongodb://localhost:27017/TestFeedMarkers", DatabaseName = "TestFeedMarkers" },
                ApiKeys = new[] { new { Key = TestApiKey, Name = "test", Scopes = new[] { "all" } } }
            };
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(configContainer);
            configuration.AddJsonStream(new MemoryStream(jsonBytes));
        }, setupMongoDbContext: true, databaseName: "TestFeedMarkers");
        _client = _app.CreateDefaultClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _app?.Dispose();
    }

    [Test]
    public async Task PutMarkers_ReturnsEffectiveOverrideAndSuggestion()
    {
        var feed = await CreateFeedAsync();

        var response = await PutAsync(feed.Id, "account-a", 30, 60);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<FeedMarkersDto>();
        Assert.Multiple(() =>
        {
            Assert.That(dto!.HasOverride, Is.True);
            Assert.That(dto.StartSeconds, Is.EqualTo(30));
            Assert.That(dto.EndOffsetSeconds, Is.EqualTo(60));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(30));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task PutMarkers_RejectsNegativeValues()
    {
        var feed = await CreateFeedAsync();

        var response = await PutAsync(feed.Id, "account-a", -5, 60);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task DeleteMarkers_ClearsOverrideKeepsSuggestion()
    {
        var feed = await CreateFeedAsync();
        await PutAsync(feed.Id, "account-a", 30, 60);
        await PutAsync(feed.Id, "account-b", 10, 20);

        var response = await SendAsync(HttpMethod.Delete, $"/api/feeds/{feed.Id}/markers?accountId=account-a");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<FeedMarkersDto>();
        Assert.Multiple(() =>
        {
            Assert.That(dto!.HasOverride, Is.False);
            Assert.That(dto.StartSeconds, Is.EqualTo(10));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(10));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetFeedEpisodes_ReturnsNewestFirst()
    {
        var feed = await CreateFeedAsync();
        var episodes = _app.Services.GetRequiredService<EpisodesService>();
        await episodes.CreateAsync(NewEpisode(feed, "Older", DateTime.UtcNow.AddDays(-2)));
        await episodes.CreateAsync(NewEpisode(feed, "Newest", DateTime.UtcNow));
        await episodes.CreateAsync(NewEpisode(feed, "Middle", DateTime.UtcNow.AddDays(-1)));

        var response = await SendAsync(HttpMethod.Get, $"/api/feeds/{feed.Id}/episodes");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = await response.Content.ReadFromJsonAsync<List<Episode>>();
        Assert.That(list!.Select(e => e.Title), Is.EqualTo(new[] { "Newest", "Middle", "Older" }));
    }

    [Test]
    public async Task GetEpisodeById_ReturnsEpisode()
    {
        var feed = await CreateFeedAsync();
        var episodes = _app.Services.GetRequiredService<EpisodesService>();
        var episode = await episodes.CreateAsync(NewEpisode(feed, "Solo", DateTime.UtcNow));

        var response = await SendAsync(HttpMethod.Get, $"/api/episodes/{episode!.Id}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadFromJsonAsync<Episode>();
        Assert.That(body!.Title, Is.EqualTo("Solo"));
    }

    private async Task<Feed> CreateFeedAsync()
    {
        var feeds = _app.Services.GetRequiredService<FeedsService>();
        return (await feeds.CreateAsync(new Feed
        {
            Title = "Marker Feed",
            Url = $"https://example.test/{Guid.NewGuid():N}.xml"
        }))!;
    }

    private static Episode NewEpisode(Feed feed, string title, DateTime publishedAt) => new()
    {
        Guid = Guid.NewGuid().ToString(),
        FeedId = feed.Id,
        FeedUrl = feed.Url,
        Title = title,
        AudioUrl = "https://example.test/audio.mp3",
        PublishedAt = publishedAt
    };

    private async Task<HttpResponseMessage> PutAsync(string feedId, string accountId, double start, double endOffset)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/feeds/{feedId}/markers?accountId={accountId}")
        {
            Content = JsonContent.Create(new SaveFeedMarkersRequest
            {
                StartSeconds = start,
                EndOffsetSeconds = endOffset
            })
        };
        return await SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path) =>
        await SendAsync(new HttpRequestMessage(method, path));

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        request.Headers.Add("X-API-KEY", TestApiKey);
        return await _client.SendAsync(request);
    }
}
