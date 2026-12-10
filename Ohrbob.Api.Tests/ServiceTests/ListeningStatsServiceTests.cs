using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ServiceTests;

public class ListeningStatsServiceTests
{
    private const string DatabaseName = "TestsOhrbobListeningStatsService";
    private MongoDbContext _dbContext = null!;
    private ListeningStatsService _service = null!;
    private IMongoCollection<ListeningDay> _days = null!;

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable(ApiTestApp<Program>.MongodbConnectionStringEnvVariable)
        ?? "mongodb://localhost:27017";

    [SetUp]
    public void Setup()
    {
        _dbContext = new MongoDbContext(ConnectionString, DatabaseName);
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
        _service = new ListeningStatsService(_dbContext, NullLogger<ListeningStatsService>.Instance);
        _days = _dbContext.GetCollection<ListeningDay>("ListeningDayCollection");
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.GetDatabase()!.RunCommand(new JsonCommand<BsonDocument>("{ dropDatabase: 1 }"));
    }

    [Test]
    public async Task GetForAccount_ReturnsOnlyInRangeAndNotDeleted()
    {
        await _days.InsertManyAsync(new[]
        {
            Day("account-1", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-1", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-1", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-2", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc))
        });
        var deleted = Day("account-1", new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        deleted.DeletedAt = DateTime.UtcNow;
        await _days.InsertOneAsync(deleted);

        var result = await _service.GetForAccountAsync(
            "account-1",
            new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.That(result.Select(d => d.Day.Month), Is.EqualTo(new[] { 6 }));
    }

    [Test]
    public async Task GetEarliestDay_IgnoresOtherAccountsAndDeleted()
    {
        await _days.InsertManyAsync(new[]
        {
            Day("account-1", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-1", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-2", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))
        });

        var earliest = await _service.GetEarliestDayAsync("account-1");

        Assert.That(earliest, Is.EqualTo(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public async Task GetEarliestDay_ReturnsNull_WhenNoStats()
    {
        Assert.That(await _service.GetEarliestDayAsync("missing"), Is.Null);
    }

    [Test]
    public async Task DeleteByAccountId_RemovesOnlyThatAccount()
    {
        await _days.InsertManyAsync(new[]
        {
            Day("account-1", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)),
            Day("account-2", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc))
        });

        await _service.DeleteByAccountIdAsync("account-1");

        Assert.That(await _days.CountDocumentsAsync(d => d.AccountId == "account-1"), Is.Zero);
        Assert.That(await _days.CountDocumentsAsync(d => d.AccountId == "account-2"), Is.EqualTo(1));
    }

    private static ListeningDay Day(string accountId, DateTime day) => new()
    {
        Id = Guid.NewGuid().ToString(),
        AccountId = accountId,
        ProfileId = "profile-1",
        Day = day,
        CreatedAt = day
    };
}
