using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web;
using Ohrbob.Web.Configuration;
using Ohrbob.Web.Controllers;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Tests;

public class ProfilesControllerTests
{
    private const string TestAccountId = "test-account-id";
    private Mock<ProfilesApiService> _profiles = null!;
    private Mock<StationsApiService> _stations = null!;
    private Mock<AccountApiService> _accounts = null!;

    [SetUp]
    public void Setup()
    {
        var logger = new Mock<ILogger<OhrbobApiService>>();
        var opts = Options.Create(new OhrbobApiOptions { BaseUrl = "https://test.api/", ApiKey = "k" });
        var factory = new Mock<IHttpClientFactory>();
        _profiles = new Mock<ProfilesApiService>(logger.Object, opts, factory.Object);
        _stations = new Mock<StationsApiService>(logger.Object, opts, factory.Object);
        _accounts = new Mock<AccountApiService>(logger.Object, opts, factory.Object);
    }

    private ProfilesController CreateController()
    {
        var controller = new ProfilesController(_profiles.Object, _stations.Object, _accounts.Object,
            PortraitCatalog.ForTests(new[] { "arctic_fox_00001_.webp" }));
        var claims = new List<Claim> { new(Consts.OhrbobAccountIdClaim, TestAccountId) };
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };
        return controller;
    }

    [Test]
    public async Task EditProfile_Post_PreservesSubscribedStationIds()
    {
        var existing = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Old",
            StreamToken = "token",
            SubscribedStationIds = new[] { "st-1", "st-2" }
        };
        _profiles.Setup(p => p.GetProfileByIdAsync("p1")).ReturnsAsync(existing);

        var posted = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Renamed",
            SubscribedStationIds = Array.Empty<string>()
        };

        var result = await CreateController().Edit("p1", posted, new List<string>());

        Assert.That(result, Is.InstanceOf<RedirectToActionResult>());
        _profiles.Verify(p => p.UpdateProfileAsync(It.Is<Profile>(profile =>
            profile.Name == "Renamed" &&
            profile.StreamToken == "token" &&
            profile.SubscribedStationIds.SequenceEqual(new[] { "st-1", "st-2" }))), Times.Once);
    }

    [Test]
    public async Task EditProfile_Post_SavingPortraitPreservesAllowedStationIds()
    {
        var existing = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Main",
            StreamToken = "token",
            AllowedStationIds = new[] { "st-1", "st-2" },
            LastActiveStationId = "st-2",
            LastActiveEpisodeId = "ep-1"
        };
        _profiles.Setup(p => p.GetProfileByIdAsync("p1")).ReturnsAsync(existing);

        // The edit form does not round-trip AllowedStationIds; stations are posted
        // as selectedStations instead. Saving a portrait must not clear them.
        var posted = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Main",
            Portrait = "arctic_fox_00001_.webp",
            HueOffset = 45,
            AllowedStationIds = Array.Empty<string>()
        };

        var result = await CreateController().Edit("p1", posted, new List<string> { "st-1", "st-2" });

        Assert.That(result, Is.InstanceOf<RedirectToActionResult>());
        _profiles.Verify(p => p.UpdateProfileAsync(It.Is<Profile>(profile =>
            profile.Portrait == "arctic_fox_00001_.webp" &&
            profile.HueOffset == 45 &&
            profile.AllowedStationIds.SequenceEqual(new[] { "st-1", "st-2" }) &&
            profile.LastActiveStationId == "st-2" &&
            profile.LastActiveEpisodeId == "ep-1")), Times.Once);
        _profiles.Verify(p => p.AddStationToProfileAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _profiles.Verify(p => p.RemoveStationFromProfileAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async Task EditProfile_Post_RedirectsToLocalReturnUrl()
    {
        var existing = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Main",
            StreamToken = "token"
        };
        _profiles.Setup(p => p.GetProfileByIdAsync("p1")).ReturnsAsync(existing);

        var posted = new Profile
        {
            Id = "p1",
            AccountId = TestAccountId,
            Name = "Main",
            Color = "#ffffff"
        };

        var controller = CreateController();
        controller.Url = Mock.Of<IUrlHelper>(u => u.IsLocalUrl(It.IsAny<string>()) == true);

        var result = await controller.Edit("p1", posted, new List<string>(), "/Discover");

        Assert.That(result, Is.InstanceOf<LocalRedirectResult>());
        Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo("/Discover"));
    }
}
