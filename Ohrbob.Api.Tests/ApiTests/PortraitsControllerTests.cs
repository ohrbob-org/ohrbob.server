using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Ohrbob.Api.Controllers;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Tests.ApiTests;

/// <summary>
/// The web publishes the portraits it actually hosts; the API normalizes the
/// list before the player reads it.
/// </summary>
public class PortraitsControllerTests
{
    private ApiTestApp<Program> _app = null!;


    [SetUp]
    public void Setup()
    {
        Environment.SetEnvironmentVariable("ApiKey", "123456");
        _app = new ApiTestApp<Program>(
            databaseName: "TestDb_" + Guid.NewGuid(),
            setupMongoDbContext: true,
            configurationOverride: builder =>
            {
                builder.AddInMemoryCollection(new[]
                {
                    new KeyValuePair<string, string?>("MongoDbLogs:ConnectionString", "mongodb://localhost:27017/TestLogs"),
                    new KeyValuePair<string, string?>("MongoDbLogs:DatabaseName", "TestLogs"),
                    new KeyValuePair<string, string?>("ApiKey", "123456")
                });
            });
    }

    [TearDown]
    public void TearDown() => _app.Dispose();

    private PortraitsController CreateController() =>
        new(_app.Services.GetRequiredService<PortraitCatalogueService>());

    [Test]
    public async Task Put_NormalizesThePublishedList_AndGetReturnsIt()
    {
        var controller = CreateController();

        var result = await controller.Put(new PortraitCatalogueRequest
        {
            Portraits = new[]
            {
                "badger_00001_.webp",
                "arctic_fox_00001_.webp",
                "arctic_fox_00001_.webp",
                "notes.txt",
                "../escape.webp",
                "legacy.jpg"
            }
        });

        var published = (result as OkObjectResult)?.Value as PortraitCatalogueResponse;
        Assert.That(published, Is.Not.Null);
        Assert.That(published!.Portraits, Is.EqualTo(new[]
        {
            "arctic_fox_00001_.webp",
            "badger_00001_.webp",
            "legacy.jpg"
        }));

        var get = await controller.Get();
        var stored = (get as OkObjectResult)?.Value as PortraitCatalogueResponse;
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.Portraits, Is.EqualTo(published.Portraits));
    }

    [Test]
    public async Task Get_WithoutAPublishedCatalogue_ReturnsAnEmptyList()
    {
        var get = await CreateController().Get();
        var stored = (get as OkObjectResult)?.Value as PortraitCatalogueResponse;

        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.Portraits, Is.Empty);
    }
}
