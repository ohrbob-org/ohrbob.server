using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;
using Ohrbob.Web;
using Ohrbob.Web.Configuration;
using Ohrbob.Web.Controllers;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Tests;

public class FeedsControllerTests
{
    private const string AccountId = "account-1";
    private const string FeedId = "feed-1";
    private const string FeedUrl = "https://feed.test/rss.xml";

    private Mock<FeedsApiService> _feeds = null!;
    private Mock<EpisodesApiService> _episodes = null!;
    private Mock<StationsApiService> _stations = null!;
    private Mock<IHttpClientFactory> _factory = null!;
    private FeedsController _controller = null!;

    [SetUp]
    public void Setup()
    {
        _controller = CreateController(AccountId);
    }

    [TearDown]
    public void TearDown()
    {
        _controller?.Dispose();
    }

    private FeedsController CreateController(string? accountId, HttpMessageHandler? handler = null)
    {
        var logger = new Mock<ILogger<OhrbobApiService>>();
        var options = Options.Create(new OhrbobApiOptions
        {
            BaseUrl = "https://test.api/",
            ApiKey = "test-api-key"
        });

        _factory = new Mock<IHttpClientFactory>();
        _factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => handler == null ? new HttpClient() : new HttpClient(handler));

        _feeds = new Mock<FeedsApiService>(logger.Object, options, _factory.Object);
        _episodes = new Mock<EpisodesApiService>(logger.Object, options, _factory.Object);
        _stations = new Mock<StationsApiService>(logger.Object, options, _factory.Object);

        var controller = new FeedsController(_feeds.Object, _episodes.Object, _stations.Object, _factory.Object);

        var claims = new List<Claim>();
        if (accountId != null) claims.Add(new Claim(Consts.OhrbobAccountIdClaim, accountId));
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        context.Response.Body = new MemoryStream();
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return controller;
    }

    private void SetupOwnedFeed()
    {
        _stations.Setup(s => s.GetStationsByAccountIdAsync(AccountId, null))
            .ReturnsAsync(new List<StationWithFeedsDto>
            {
                new()
                {
                    Station = new Station
                    {
                        Id = "station-1",
                        AccountId = AccountId,
                        Name = "My Station",
                        Feeds = new[] { FeedUrl },
                        Schedule = new StationSchedule
                        {
                            Feeds = new List<StationFeedSchedule>
                            {
                                new() { Url = FeedUrl, Color = "#FC5D00" }
                            }
                        }
                    }
                }
            });

        _feeds.Setup(f => f.GetFeedAsync(FeedId))
            .ReturnsAsync(new Feed { Id = FeedId, Url = FeedUrl, Title = "Marker Feed" });
        _feeds.Setup(f => f.GetEpisodesAsync(FeedId))
            .ReturnsAsync(new List<Episode>
            {
                new() { Id = "ep-1", FeedId = FeedId, FeedUrl = FeedUrl, Title = "Episode One" }
            });
        _feeds.Setup(f => f.GetMarkersAsync(FeedId, AccountId))
            .ReturnsAsync(new FeedMarkersDto
            {
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                StartSeconds = 12,
                EndOffsetSeconds = 34,
                SuggestedStartSeconds = 10,
                SuggestedEndOffsetSeconds = 30,
                SuggestionSampleCount = 2
            });
    }

    [Test]
    public async Task Markers_WhenFeedNotInUsersStations_ReturnsNotFound()
    {
        _stations.Setup(s => s.GetStationsByAccountIdAsync(AccountId, null))
            .ReturnsAsync(new List<StationWithFeedsDto>());
        _feeds.Setup(f => f.GetFeedAsync(FeedId))
            .ReturnsAsync(new Feed { Id = FeedId, Url = FeedUrl, Title = "Foreign Feed" });

        var result = await _controller.Markers(FeedId);

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
    }

    [Test]
    public async Task Markers_WhenOwned_ReturnsViewWithModel()
    {
        SetupOwnedFeed();

        var result = await _controller.Markers(FeedId) as ViewResult;

        Assert.That(result, Is.Not.Null);
        var model = result!.Model as FeedMarkersViewModel;
        Assert.That(model, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(model!.Feed.Title, Is.EqualTo("Marker Feed"));
            Assert.That(model.Episodes, Has.Count.EqualTo(1));
            Assert.That(model.SelectedEpisodeId, Is.EqualTo("ep-1"));
            Assert.That(model.StationId, Is.EqualTo("station-1"));
            Assert.That(model.FeedColor, Is.EqualTo("#FC5D00"));
            Assert.That(model.Markers.StartSeconds, Is.EqualTo(12));
            Assert.That(model.Markers.SuggestedStartSeconds, Is.EqualTo(10));
        });
    }

    [Test]
    public async Task SaveMarkers_DelegatesToApiAndReturnsDto()
    {
        SetupOwnedFeed();
        var dto = new FeedMarkersDto { FeedId = FeedId, StartSeconds = 10, EndOffsetSeconds = 20, HasOverride = true };
        _feeds.Setup(f => f.SaveMarkersAsync(FeedId, AccountId, 10, 20)).ReturnsAsync(dto);

        var result = await _controller.SaveMarkers(FeedId, 10, 20) as JsonResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Value, Is.SameAs(dto));
        _feeds.Verify(f => f.SaveMarkersAsync(FeedId, AccountId, 10, 20), Times.Once);
    }

    [Test]
    public async Task ClearMarkers_DelegatesToApiAndReturnsDto()
    {
        SetupOwnedFeed();
        var dto = new FeedMarkersDto { FeedId = FeedId, HasOverride = false, StartSeconds = 5 };
        _feeds.Setup(f => f.ClearMarkersAsync(FeedId, AccountId)).ReturnsAsync(dto);

        var result = await _controller.ClearMarkers(FeedId) as JsonResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Value, Is.SameAs(dto));
    }

    [Test]
    public async Task SaveMarkers_WhenFeedNotInUsersStations_ReturnsNotFound()
    {
        _stations.Setup(s => s.GetStationsByAccountIdAsync(AccountId, null))
            .ReturnsAsync(new List<StationWithFeedsDto>());
        _feeds.Setup(f => f.GetFeedAsync(FeedId))
            .ReturnsAsync(new Feed { Id = FeedId, Url = FeedUrl, Title = "Foreign Feed" });

        var result = await _controller.SaveMarkers(FeedId, 10, 20);

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
        _feeds.Verify(f => f.SaveMarkersAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<double>(), It.IsAny<double>()), Times.Never);
    }

    [Test]
    public async Task EpisodesPage_ReturnsPageAndHasMoreHeader()
    {
        SetupOwnedFeed();
        var episodes = Enumerable.Range(0, 55)
            .Select(i => new Episode
            {
                Id = $"ep-{i}",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                Title = $"Episode {i}"
            })
            .ToList();
        _feeds.Setup(f => f.GetEpisodesAsync(FeedId)).ReturnsAsync(episodes);

        var first = await _controller.EpisodesPage(FeedId) as PartialViewResult;

        Assert.That(first, Is.Not.Null);
        var firstModel = first!.Model as FeedMarkersViewModel;
        Assert.Multiple(() =>
        {
            Assert.That(firstModel!.Episodes, Has.Count.EqualTo(FeedMarkersViewModel.PageSize));
            Assert.That(_controller.Response.Headers["X-Has-More"].ToString(), Is.EqualTo("true"));
        });

        var second = await _controller.EpisodesPage(FeedId, skip: 50) as PartialViewResult;

        Assert.That(second, Is.Not.Null);
        var secondModel = second!.Model as FeedMarkersViewModel;
        Assert.Multiple(() =>
        {
            Assert.That(secondModel!.Episodes, Has.Count.EqualTo(5));
            Assert.That(_controller.Response.Headers["X-Has-More"].ToString(), Is.EqualTo("false"));
        });
    }

    [Test]
    public async Task EpisodesPage_WhenFeedNotOwned_ReturnsNotFound()
    {
        _stations.Setup(s => s.GetStationsByAccountIdAsync(AccountId, null))
            .ReturnsAsync(new List<StationWithFeedsDto>());
        _feeds.Setup(f => f.GetFeedAsync(FeedId))
            .ReturnsAsync(new Feed { Id = FeedId, Url = FeedUrl });

        var result = await _controller.EpisodesPage(FeedId);

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
    }

    [Test]
    public async Task Audio_WhenEpisodeNotOwned_ReturnsNotFound()
    {
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode { Id = "ep-1", FeedUrl = "https://other.test/rss", AudioUrl = "https://cdn.test/a.mp3" });
        _stations.Setup(s => s.GetStationsByAccountIdAsync(AccountId, null))
            .ReturnsAsync(new List<StationWithFeedsDto>());

        var result = await _controller.Audio("ep-1");

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
    }

    [Test]
    public async Task Audio_ForwardsBytesAndContentType()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var handler = new StubHandler(bytes);
        _controller = CreateController(AccountId, handler);
        SetupOwnedFeed();
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode
            {
                Id = "ep-1",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                AudioUrl = "https://8.8.8.8/episode.mp3"
            });
        _controller.Request.Headers.Range = "bytes=0-4";

        var result = await _controller.Audio("ep-1");

        Assert.That(result, Is.InstanceOf<EmptyResult>());
        Assert.That(handler.LastRequest!.Headers.Range, Is.Not.Null);
        Assert.That(_controller.Response.ContentType, Is.EqualTo("audio/mpeg"));
        Assert.That(_controller.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
        Assert.That(((MemoryStream)_controller.Response.Body).ToArray(), Is.EqualTo(bytes));
    }

    [Test]
    public async Task Audio_WhenUpstreamIsNotAudio_ReturnsBadGateway()
    {
        var handler = new StubHandler(new byte[] { 1, 2, 3 }, "text/html");
        _controller = CreateController(AccountId, handler);
        SetupOwnedFeed();
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode
            {
                Id = "ep-1",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                AudioUrl = "https://8.8.8.8/evil"
            });

        var result = await _controller.Audio("ep-1") as StatusCodeResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status502BadGateway));
    }

    [Test]
    public async Task Audio_WhenUpstreamHostIsPrivate_ReturnsBadGateway()
    {
        var handler = new StubHandler(new byte[] { 1, 2, 3 });
        _controller = CreateController(AccountId, handler);
        SetupOwnedFeed();
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode
            {
                Id = "ep-1",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                AudioUrl = "http://127.0.0.1/internal.mp3"
            });

        var result = await _controller.Audio("ep-1") as StatusCodeResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status502BadGateway));
        Assert.That(handler.LastRequest, Is.Null, "The proxy must not contact a private address");
    }

    [Test]
    public async Task Audio_FollowsPublicRedirectsAndStreamsAudio()
    {
        var bytes = new byte[] { 9, 8, 7 };
        var handler = new StubHandler(bytes) { RedirectTo = new Uri("https://8.8.4.4/final.mp3") };
        _controller = CreateController(AccountId, handler);
        SetupOwnedFeed();
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode
            {
                Id = "ep-1",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                AudioUrl = "https://8.8.8.8/start.mp3"
            });

        var result = await _controller.Audio("ep-1");

        Assert.That(result, Is.InstanceOf<EmptyResult>());
        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestedUris, Has.Count.EqualTo(2));
            Assert.That(handler.RequestedUris[1].Host, Is.EqualTo("8.8.4.4"));
            Assert.That(((MemoryStream)_controller.Response.Body).ToArray(), Is.EqualTo(bytes));
        });
    }

    [Test]
    public async Task Audio_RejectsRedirectToPrivateHost()
    {
        var handler = new StubHandler(new byte[] { 1 }) { RedirectTo = new Uri("http://127.0.0.1/internal.mp3") };
        _controller = CreateController(AccountId, handler);
        SetupOwnedFeed();
        _episodes.Setup(e => e.GetEpisodeAsync("ep-1"))
            .ReturnsAsync(new Episode
            {
                Id = "ep-1",
                FeedId = FeedId,
                FeedUrl = FeedUrl,
                AudioUrl = "https://8.8.8.8/start.mp3"
            });

        var result = await _controller.Audio("ep-1") as StatusCodeResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status502BadGateway));
        Assert.That(handler.RequestedUris, Has.Count.EqualTo(1),
            "The proxy must not follow a redirect into a private address");
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly byte[] _bytes;
        private readonly string _mediaType;
        public HttpRequestMessage? LastRequest { get; private set; }
        public List<Uri> RequestedUris { get; } = new();
        public Uri? RedirectTo { get; set; }

        public StubHandler(byte[] bytes, string mediaType = "audio/mpeg")
        {
            _bytes = bytes;
            _mediaType = mediaType;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            RequestedUris.Add(request.RequestUri!);

            if (RedirectTo != null && RequestedUris.Count == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = RedirectTo;
                return Task.FromResult(redirect);
            }

            var content = new ByteArrayContent(_bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(_mediaType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
