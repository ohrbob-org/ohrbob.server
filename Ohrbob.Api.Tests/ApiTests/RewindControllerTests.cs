using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Tests.ApiTests;

public class RewindControllerTests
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
                MongoDbLogs = new MongoDbSettings
                {
                    ConnectionString = "mongodb://localhost:27017/TestsOhrbobLogs",
                    DatabaseName = "TestsOhrbobLogs"
                },
                MongoDbData = new MongoDbSettings
                {
                    ConnectionString = "mongodb://localhost:27017/TestsOhrbobData",
                    DatabaseName = "TestsOhrbobData"
                },
                ApiKeys = new[] { new { Key = TestApiKey, Name = "test", Scopes = new[] { "all" } } }
            };
            configuration.AddJsonStream(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(configContainer)));
        }, setupMongoDbContext: true);
        _client = _app.CreateDefaultClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _app.Dispose();
    }

    [Test]
    public async Task Get_ReturnsAccountRewind()
    {
        var account = new Account
        {
            Id = "account-rewind",
            Name = "Listener",
            CreatedAt = DateTime.UtcNow.AddDays(-20)
        };
        await _app.MongoDbContext!.GetCollection<Account>("AccountCollection").InsertOneAsync(account);
        await _app.MongoDbContext.GetCollection<Profile>("ProfileCollection").InsertOneAsync(new Profile
        {
            Id = "profile-rewind",
            AccountId = account.Id,
            Name = "Alice"
        });
        await _app.MongoDbContext.GetCollection<ListeningDay>("ListeningDayCollection").InsertOneAsync(new ListeningDay
        {
            Id = "day-1",
            AccountId = account.Id,
            ProfileId = "profile-rewind",
            Day = DateTime.UtcNow.Date,
            ListenSeconds = 1800,
            EpisodeSeconds = new() { ["episode-1"] = 1800 },
            EpisodeFeeds = new() { ["episode-1"] = "feed-1" },
            EpisodeStations = new() { ["episode-1"] = "station-1" },
            CreatedAt = DateTime.UtcNow
        });

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rewind/account/{account.Id}");
        request.Headers.Add("X-API-KEY", TestApiKey);
        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<RewindDto>();
        Assert.That(dto, Is.Not.Null);
        Assert.That(dto!.Current.ListenMinutes, Is.EqualTo(30));
        Assert.That(dto.Current.EpisodeCount, Is.EqualTo(1));
        Assert.That(dto.Current.FeedCount, Is.EqualTo(1));
        Assert.That(dto.Current.StationCount, Is.EqualTo(1));
        Assert.That(dto.Profiles.Single().Name, Is.EqualTo("Alice"));
    }

    [Test]
    public async Task Get_UnknownAccount_ReturnsNotFound()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/rewind/account/does-not-exist");
        request.Headers.Add("X-API-KEY", TestApiKey);

        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Get_WithoutApiKey_IsUnauthorized()
    {
        var response = await _client.GetAsync("/api/rewind/account/whatever");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
