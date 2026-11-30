using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Ohrbob.Server.Shared.Requests;
using Ohrbob.Web;
using Ohrbob.Web.Controllers;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Tests;

public class FeedDetailsTests
{
    private const string FeedUrl = "https://example.com/signal-path.xml";

    private static PodcastEpisode Episode(int day, int duration, int? year = null) => new()
    {
        Title = $"Episode {day}",
        Description = $"Description {day}",
        Duration = duration,
        DatePublished = new DateTimeOffset(year ?? DateTimeOffset.UtcNow.Year, 11, day, 6, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
        EnclosureUrl = $"https://example.com/{day}.mp3"
    };

    [Test]
    public void Create_PrefersPodcastIndexMetadataAndBuildsStats()
    {
        var feed = new PodcastFeedDetails
        {
            Title = "The Signal Path",
            Author = "Mara Voss",
            OwnerName = "Mara Voss",
            Description = "<p>A weekly conversation.</p>",
            Language = "en",
            Category = "Technology",
            Categories = new Dictionary<string, string> { ["1"] = "Technology", ["2"] = "Design" },
            Explicit = 1,
            EpisodeCount = 128,
            UpdateFrequency = "FREQ=WEEKLY;BYDAY=TU",
            LastUpdateTime = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            Keywords = "interview, systems"
        };

        var episodes = new[] { Episode(26, 2880), Episode(19, 2400), Episode(12, 3120) };

        var model = FeedDetailsViewModel.Create(FeedUrl, feed, episodes, "fallback");

        Assert.Multiple(() =>
        {
            Assert.That(model.Title, Is.EqualTo("The Signal Path"));
            Assert.That(model.Description, Is.EqualTo("A weekly conversation."));
            Assert.That(model.ReleaseFrequency, Is.EqualTo("Weekly"));
            Assert.That(model.EpisodeCount, Is.EqualTo(128));
            Assert.That(model.AverageDurationMinutes, Is.EqualTo(47));
            Assert.That(model.ReleasedThisYear, Is.EqualTo(3));
            Assert.That(model.Explicit, Is.True);
            Assert.That(model.Topics, Is.EquivalentTo(new[] { "Technology", "Design" }));
            Assert.That(model.Tags, Does.Contain("#interview"));
            Assert.That(model.Tags, Does.Contain("#systems"));
            Assert.That(model.Tags, Does.Contain("#technology"));
            Assert.That(model.LanguageCode, Is.EqualTo("EN"));
            Assert.That(model.LatestEpisode, Is.Not.Null);
            Assert.That(model.LatestEpisode!.Title, Is.EqualTo("Episode 26"));
        });
    }

    [Test]
    public void Create_FallsBackToDiscoverSummaryWhenPodcastIndexHasNothing()
    {
        var model = FeedDetailsViewModel.Create(
            FeedUrl,
            null,
            Array.Empty<PodcastEpisode>(),
            "Summary Title",
            "https://example.com/cover.jpg",
            "Summary Author",
            "<p>Summary description</p>");

        Assert.Multiple(() =>
        {
            Assert.That(model.Title, Is.EqualTo("Summary Title"));
            Assert.That(model.Author, Is.EqualTo("Summary Author"));
            Assert.That(model.ImageUrl, Is.EqualTo("https://example.com/cover.jpg"));
            Assert.That(model.Description, Is.EqualTo("Summary description"));
            Assert.That(model.HasFeedData, Is.False);
            Assert.That(model.ReleaseFrequency, Is.EqualTo("Unknown"));
            Assert.That(model.AverageDurationMinutes, Is.Null);
        });
    }

    [Test]
    public void NormaliseFrequency_UsesMedianEpisodeGapWhenRuleIsMissing()
    {
        var episodes = new[]
        {
            Episode(26, 1000), Episode(19, 1000), Episode(12, 1000), Episode(5, 1000)
        };

        Assert.That(FeedDetailsViewModel.NormaliseFrequency(null, episodes), Is.EqualTo("Weekly"));
    }

    [Test]
    public void PodcastFeedDetails_AcceptsBooleanAndNumericExplicitFlags()
    {
        var booleanPayload = JsonSerializer.Deserialize<PodcastFeedDetails>(
            """{"title":"Feed","explicit":true,"categories":{"86":"Sports"}}""");
        var numericPayload = JsonSerializer.Deserialize<PodcastFeedDetails>(
            """{"title":"Feed","explicit":0}""");

        Assert.That(booleanPayload, Is.Not.Null);
        Assert.That(booleanPayload!.IsExplicit, Is.True);
        Assert.That(booleanPayload.Categories, Does.ContainKey("86"));
        Assert.That(numericPayload!.IsExplicit, Is.False);
    }

    [Test]
    public void FeedColours_AreStableForTheSameUrl()
    {
        var first = FeedDetailColours.For(FeedUrl);
        var second = FeedDetailColours.For(FeedUrl.ToUpperInvariant());

        Assert.That(first, Is.EqualTo(second));
        Assert.That(first, Does.Match("^#[0-9A-F]{6}$"));
    }

    [Test]
    public async Task Feed_ReturnsViewWithResolvedModelAndStations()
    {
        var (controller, podcast, stations) = BuildController();

        var feed = new PodcastFeedDetails
        {
            Title = "The Signal Path",
            Url = FeedUrl,
            Author = "Mara Voss",
            Category = "Technology",
            Categories = new Dictionary<string, string> { ["1"] = "Technology" }
        };
        var episodes = new List<PodcastEpisode> { Episode(26, 2880) };

        podcast
            .Setup(p => p.GetFeedByUrlAsync(FeedUrl, It.IsAny<CancellationToken>()))
            .ReturnsAsync(feed);
        podcast
            .Setup(p => p.GetEpisodesByFeedUrlAsync(FeedUrl, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(episodes);
        stations
            .Setup(s => s.GetStationsByAccountIdAsync("account-1"))
            .ReturnsAsync(new List<StationWithFeedsDto>());

        var result = await controller.Feed(FeedUrl, "Fallback", null, null, null);

        Assert.That(result, Is.InstanceOf<ViewResult>());
        var view = (ViewResult)result;
        Assert.That(view.Model, Is.InstanceOf<FeedDetailsViewModel>());
        var model = (FeedDetailsViewModel)view.Model!;
        Assert.That(model.Title, Is.EqualTo("The Signal Path"));
        Assert.That(model.Episodes, Has.Count.EqualTo(1));
        Assert.That(controller.ViewBag.Stations, Is.Not.Null);
    }

    [Test]
    public async Task Feed_InvalidUrlRedirectsToDiscover()
    {
        var (controller, _, _) = BuildController();

        var result = await controller.Feed("not-a-url", null, null, null, null);

        Assert.That(result, Is.InstanceOf<RedirectToActionResult>());
        Assert.That(((RedirectToActionResult)result).ActionName, Is.EqualTo("Index"));
    }

    private static (DiscoverController Controller, Mock<PodcastIndexApiService> Podcast, Mock<StationsApiService> Stations) BuildController()
    {
        var logger = new Mock<ILogger<OhrbobApiService>>();
        var options = Options.Create(new Ohrbob.Web.Configuration.OhrbobApiOptions
        {
            BaseUrl = "https://test.api/",
            ApiKey = "test-api-key"
        });
        var factory = new Mock<IHttpClientFactory>();

        var stations = new Mock<StationsApiService>(logger.Object, options, factory.Object);
        var profiles = new Mock<ProfilesApiService>(logger.Object, options, factory.Object);
        var feeds = new Mock<FeedsApiService>(logger.Object, options, factory.Object);

        var configuration = new Mock<IConfiguration>();
        var podcastLogger = new Mock<ILogger<PodcastIndexApiService>>();
        var podcast = new Mock<PodcastIndexApiService>(new HttpClient(), configuration.Object, podcastLogger.Object);

        var recommendation = new RecommendationService(
            feeds.Object,
            podcast.Object,
            configuration.Object,
            new Mock<ILogger<RecommendationService>>().Object);

        var controller = new DiscoverController(podcast.Object, stations.Object, profiles.Object, recommendation);

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(Consts.OhrbobAccountIdClaim, "account-1")
        }, "TestAuth");

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity)
            }
        };

        return (controller, podcast, stations);
    }
}
