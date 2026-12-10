using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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

public class RewindControllerTests
{
    private const string TestAccountId = "test-account-id";

    private Mock<AccountApiService> _accounts = null!;
    private Mock<ProfilesApiService> _profiles = null!;
    private Mock<StationsApiService> _stations = null!;
    private Mock<RewindApiService> _rewind = null!;
    private RewindController _controller = null!;

    [SetUp]
    public void Setup()
    {
        var logger = new Mock<Microsoft.Extensions.Logging.ILogger<OhrbobApiService>>();
        var options = Microsoft.Extensions.Options.Options.Create(new OhrbobApiOptions
        {
            BaseUrl = "https://test.api/",
            ApiKey = "test-api-key"
        });
        var clientFactory = new Mock<IHttpClientFactory>();

        _accounts = new Mock<AccountApiService>(logger.Object, options, clientFactory.Object);
        _profiles = new Mock<ProfilesApiService>(logger.Object, options, clientFactory.Object);
        _stations = new Mock<StationsApiService>(logger.Object, options, clientFactory.Object);
        _rewind = new Mock<RewindApiService>(logger.Object, options, clientFactory.Object);

        _controller = new RewindController(
            _accounts.Object, _profiles.Object, _stations.Object, _rewind.Object);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(Consts.OhrbobAccountIdClaim, TestAccountId)
                }, "TestAuth"))
            }
        };
    }

    [Test]
    public async Task Index_WithoutAccountClaim_ReturnsForbid()
    {
        _controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

        var result = await _controller.Index();

        Assert.That(result, Is.InstanceOf<ForbidResult>());
    }

    [Test]
    public async Task Index_WhenAccountIsMissing_ReturnsNotFound()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId)).ReturnsAsync((Account?)null);

        var result = await _controller.Index();

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
    }

    [Test]
    public async Task Index_WhenStatsAreMissing_ReturnsNotFound()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId)).ReturnsAsync(new Account { Id = TestAccountId });
        _rewind.Setup(r => r.GetRewindAsync(TestAccountId)).ReturnsAsync((RewindDto?)null);

        var result = await _controller.Index();

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
    }

    [Test]
    public async Task Index_UsesActiveProfileStoredColorForAccent()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId))
            .ReturnsAsync(new Account
            {
                Id = TestAccountId,
                Name = "Listener",
                LastUsedProfileId = "p2"
            });
        _profiles.Setup(p => p.GetProfilesByAccountIdAsync(TestAccountId)).ReturnsAsync(new List<Profile>
        {
            new() { Id = "p1", AccountId = TestAccountId, Name = "Alice", Color = "#3b82f6" },
            new() { Id = "p2", AccountId = TestAccountId, Name = "Bob", Color = "#ec4899" }
        });
        _rewind.Setup(r => r.GetRewindAsync(TestAccountId)).ReturnsAsync(new RewindDto
        {
            Current = new RewindStatsDto { ListenMinutes = 42, EpisodeCount = 3 },
            Profiles = new List<RewindProfileStatDto>
            {
                new()
                {
                    ProfileId = "p1",
                    Name = "Alice",
                    ListenMinutes = 40,
                    Color = "#3b82f6",
                    Portrait = "arctic_fox_00001_.webp",
                    HueOffset = 12
                },
                new() { ProfileId = "p2", Name = "Bob", ListenMinutes = 2 }
            }
        });

        var result = await _controller.Index();

        var model = (result as ViewResult)?.Model as RewindViewModel;
        Assert.That(model, Is.Not.Null);
        Assert.That(model!.AccountName, Is.EqualTo("Listener"));
        Assert.That(model.ActiveProfileName, Is.EqualTo("Bob"));
        Assert.That(model.Stats.Current.ListenMinutes, Is.EqualTo(42));
        Assert.That(model.TopProfile!.Name, Is.EqualTo("Alice"));
        Assert.That(model.AccentColor, Is.EqualTo("#ec4899"),
            "the accent follows the active profile, not the top listener");
        Assert.That(model.IsEmpty, Is.False);
    }

    [Test]
    public async Task Index_ActiveProfileCookieWinsOverLastUsedProfile()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId))
            .ReturnsAsync(new Account
            {
                Id = TestAccountId,
                Name = "Listener",
                LastUsedProfileId = "p2"
            });
        _profiles.Setup(p => p.GetProfilesByAccountIdAsync(TestAccountId)).ReturnsAsync(new List<Profile>
        {
            new() { Id = "p1", AccountId = TestAccountId, Name = "Alice", Color = "#3b82f6" },
            new() { Id = "p2", AccountId = TestAccountId, Name = "Bob", Color = "#ec4899" }
        });
        _rewind.Setup(r => r.GetRewindAsync(TestAccountId)).ReturnsAsync(new RewindDto());
        _controller.ControllerContext.HttpContext.Request.Headers.Cookie = "Ohrbob_ActiveProfileId=p1";

        var result = await _controller.Index();

        var model = (result as ViewResult)?.Model as RewindViewModel;
        Assert.That(model!.AccentColor, Is.EqualTo("#3b82f6"));
    }

    [Test]
    public async Task Index_UsesStandardStationCardForFavoriteStation()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId))
            .ReturnsAsync(new Account { Id = TestAccountId, Name = "Listener", LastUsedProfileId = "p1" });
        _profiles.Setup(p => p.GetProfilesByAccountIdAsync(TestAccountId)).ReturnsAsync(new List<Profile>
        {
            new() { Id = "p1", AccountId = TestAccountId, Name = "Alice" }
        });
        _rewind.Setup(r => r.GetRewindAsync(TestAccountId)).ReturnsAsync(new RewindDto
        {
            Current = new RewindStatsDto { ListenMinutes = 30, StationCount = 1 },
            FavoriteStation = new RewindStationStatDto
            {
                StationId = "station-1",
                Name = "Rewind Station",
                ListenMinutes = 30,
                FeedCount = 2,
                IsOwned = true
            }
        });
        _stations.Setup(s => s.GetStationDetailsByIdAsync("station-1", "p1")).ReturnsAsync(new StationWithFeedsDto
        {
            Station = new Station { Id = "station-1", Name = "Rewind Station" },
            Feeds = new List<FeedStatsDto>
            {
                new() { Id = "f1", Title = "One", ImageUrl = "https://example.test/1.jpg" }
            }
        });

        var result = await _controller.Index();

        var model = (result as ViewResult)?.Model as RewindViewModel;
        Assert.That(model, Is.Not.Null);
        Assert.That(model!.FavoriteStationCard, Is.Not.Null);
        Assert.That(model.FavoriteStationCard!.Station.Station.Name, Is.EqualTo("Rewind Station"));
        Assert.That(model.FavoriteStationCard.IsSubscribed, Is.False);
    }

    [Test]
    public async Task StoreAccent_UpdatesTheActiveProfileColour()
    {
        _accounts.Setup(a => a.GetAccountAsync(TestAccountId))
            .ReturnsAsync(new Account { Id = TestAccountId, LastUsedProfileId = "p2" });
        _profiles.Setup(p => p.GetProfilesByAccountIdAsync(TestAccountId)).ReturnsAsync(new List<Profile>
        {
            new() { Id = "p1", AccountId = TestAccountId, Name = "Alice" },
            new() { Id = "p2", AccountId = TestAccountId, Name = "Bob", Color = "#123456" }
        });

        var result = await _controller.StoreAccent(new StoreRewindAccentRequest { Color = "#3e57b8" });

        Assert.That(result, Is.InstanceOf<NoContentResult>());
        _profiles.Verify(p => p.UpdateProfileAsync(It.Is<Profile>(profile =>
            profile.Id == "p2" && profile.Color == "#3e57b8")), Times.Once);
    }

    [Test]
    public async Task StoreAccent_RejectsAnInvalidColour()
    {
        var result = await _controller.StoreAccent(new StoreRewindAccentRequest { Color = "red" });

        Assert.That(result, Is.InstanceOf<BadRequestResult>());
        _profiles.Verify(p => p.UpdateProfileAsync(It.IsAny<Profile>()), Times.Never);
    }

    [TearDown]
    public void TearDown() => _controller?.Dispose();
}
