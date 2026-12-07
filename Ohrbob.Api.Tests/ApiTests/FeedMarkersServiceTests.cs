using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ApiTests;

/// <summary>
/// Exercises the marker aggregation directly against a throwaway database. It
/// deliberately avoids WebApplicationFactory: this service has no HTTP surface.
/// </summary>
public class FeedMarkersServiceTests
{
    private const string FeedId = "feed-1";
    private const string FeedUrl = "https://example.test/feed.xml";

    private string _databaseName = string.Empty;
    private MongoDbContext _db = null!;
    private FeedMarkersService _service = null!;

    [SetUp]
    public void Setup()
    {
        var connectionString = Environment.GetEnvironmentVariable(ApiTestApp<Program>.MongodbConnectionStringEnvVariable)
            ?? "mongodb://localhost:27017";
        _databaseName = "FeedMarkersTests_" + Guid.NewGuid().ToString("N");
        _db = ApiTestApp<Program>.CreateMongoContext(connectionString, _databaseName);
        _service = new FeedMarkersService(_db, NullLogger<MongoDbService<FeedMarker>>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        ApiTestApp<Program>.CleanUpMongoDb(_db);
    }

    [Test]
    public async Task GetAsync_NoMarkers_ReturnsNullEffectiveValues()
    {
        var dto = await _service.GetAsync(FeedId, FeedUrl, "account-a");

        Assert.Multiple(() =>
        {
            Assert.That(dto.HasOverride, Is.False);
            Assert.That(dto.StartSeconds, Is.Null);
            Assert.That(dto.EndOffsetSeconds, Is.Null);
            Assert.That(dto.SuggestedStartSeconds, Is.Null);
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.Null);
            Assert.That(dto.SuggestionSampleCount, Is.Zero);
        });
    }

    [Test]
    public async Task SaveAsync_FirstOverride_CreatesSuggestionWithSameValues()
    {
        var dto = await _service.SaveAsync(FeedId, FeedUrl, "account-a", 32, 65);

        Assert.Multiple(() =>
        {
            Assert.That(dto.HasOverride, Is.True);
            Assert.That(dto.StartSeconds, Is.EqualTo(32));
            Assert.That(dto.EndOffsetSeconds, Is.EqualTo(65));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(32));
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.EqualTo(65));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SaveAsync_TwoAccounts_AveragesSuggestionAndKeepsOwnOverride()
    {
        await _service.SaveAsync(FeedId, FeedUrl, "account-a", 10, 20);
        var dto = await _service.SaveAsync(FeedId, FeedUrl, "account-b", 30, 60);

        Assert.Multiple(() =>
        {
            Assert.That(dto.HasOverride, Is.True);
            Assert.That(dto.StartSeconds, Is.EqualTo(30));
            Assert.That(dto.EndOffsetSeconds, Is.EqualTo(60));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(20));
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.EqualTo(40));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ClearOverrideAsync_FallsBackToSuggestion()
    {
        await _service.SaveAsync(FeedId, FeedUrl, "account-a", 10, 20);
        await _service.SaveAsync(FeedId, FeedUrl, "account-b", 30, 60);

        var dto = await _service.ClearOverrideAsync(FeedId, FeedUrl, "account-b");

        Assert.Multiple(() =>
        {
            Assert.That(dto.HasOverride, Is.False);
            Assert.That(dto.StartSeconds, Is.EqualTo(10));
            Assert.That(dto.EndOffsetSeconds, Is.EqualTo(20));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(10));
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.EqualTo(20));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SaveAsync_SoftDeletedOverride_IsNotAveraged()
    {
        await _service.SaveAsync(FeedId, FeedUrl, "account-a", 10, 20);
        await _service.SaveAsync(FeedId, FeedUrl, "account-b", 30, 60);
        await _service.ClearOverrideAsync(FeedId, FeedUrl, "account-a");

        // Saving account-a again must restore the soft-deleted row instead of
        // creating a second one, and only the active pair participates.
        var dto = await _service.SaveAsync(FeedId, FeedUrl, "account-a", 50, 70);

        Assert.Multiple(() =>
        {
            Assert.That(dto.HasOverride, Is.True);
            Assert.That(dto.StartSeconds, Is.EqualTo(50));
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(40));
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.EqualTo(65));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void SaveAsync_RejectsNegativeValues()
    {
        Assert.That(
            async () => await _service.SaveAsync(FeedId, FeedUrl, "account-a", -1, 20),
            Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public async Task DeleteByAccountIdAsync_RemovesContributionAndRecomputesSuggestion()
    {
        await _service.SaveAsync(FeedId, FeedUrl, "account-a", 10, 20);
        await _service.SaveAsync(FeedId, FeedUrl, "account-b", 30, 60);

        await _service.DeleteByAccountIdAsync("account-b");

        var dto = await _service.GetAsync(FeedId, FeedUrl, "account-a");
        Assert.Multiple(() =>
        {
            Assert.That(dto.SuggestedStartSeconds, Is.EqualTo(10));
            Assert.That(dto.SuggestedEndOffsetSeconds, Is.EqualTo(20));
            Assert.That(dto.SuggestionSampleCount, Is.EqualTo(1));
        });
        var markers = _db.GetCollection<FeedMarker>("FeedMarkerCollection");
        Assert.That(await markers.CountDocumentsAsync(
            Builders<FeedMarker>.Filter.Eq(m => m.AccountId, "account-b")), Is.Zero);
    }
}
