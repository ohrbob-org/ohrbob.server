using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using MongoDB.Driver;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.E2ETests;

public class RewindTests : E2EPageTest
{
    private string _accountId = string.Empty;
    private string _profileId = string.Empty;
    private string _profileName = string.Empty;

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();

        var accountService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.AccountApiService>();
        var account = await accountService.CreateOrUpdateAccountAsync(
            "E2E Rewind", $"rewind-{Guid.NewGuid()}@test.com", "", "Test", Guid.NewGuid().ToString());
        Assert.That(account, Is.Not.Null);

        await accountService.CompleteOnboardingAsync(account!.Id);

        var profileService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.ProfilesApiService>();
        var profiles = await profileService.GetProfilesByAccountIdAsync(account.Id);
        if (profiles == null || profiles.Count == 0)
        {
            await profileService.CreateProfileAsync(account.Id, new Profile
            {
                Name = "Main Profile",
                // Stale colour on purpose: the Rewind must recompute the portrait
                // top-left pixel with the hue shift and heal the stored value.
                Portrait = "arctic_fox_00001_.webp",
                Color = "#123456",
                HueOffset = 0
            });
            profiles = await profileService.GetProfilesByAccountIdAsync(account.Id);
        }

        _accountId = account.Id;
        _profileId = profiles!.First().Id;
        _profileName = profiles.First().Name;
        SetAccount(_accountId);

        var mongo = new MongoClient("mongodb://localhost:27019");
        var days = mongo.GetDatabase("OhrbobData").GetCollection<ListeningDay>("ListeningDayCollection");
        await days.DeleteManyAsync(d => d.AccountId == _accountId);
        await days.InsertOneAsync(new ListeningDay
        {
            Id = Guid.NewGuid().ToString(),
            AccountId = _accountId,
            ProfileId = _profileId,
            Day = DateTime.UtcNow.Date,
            ListenSeconds = 3540,
            EpisodeSeconds = new() { ["rewind-ep-1"] = 1800, ["rewind-ep-2"] = 1740 },
            EpisodeFeeds = new() { ["rewind-ep-1"] = "rewind-feed-1", ["rewind-ep-2"] = "rewind-feed-2" },
            EpisodeStations = new() { ["rewind-ep-1"] = "rewind-station-1", ["rewind-ep-2"] = "rewind-station-2" },
            CreatedAt = DateTime.UtcNow
        });

        const string favouriteFeedUrl = "https://example.test/rewind-favourite.xml";
        const string runnerUpFeedUrl = "https://example.test/rewind-runner-up.xml";

        var feeds = mongo.GetDatabase("OhrbobData").GetCollection<Feed>("FeedCollection");
        await feeds.ReplaceOneAsync(f => f.Id == "rewind-feed-1", new Feed
        {
            Id = "rewind-feed-1",
            Url = favouriteFeedUrl,
            Title = "Rewind Favourite",
            ImageUrl = "/images/portraits/arctic_fox_00001_.webp",
            LastUpdated = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        }, new ReplaceOptions { IsUpsert = true });
        await feeds.ReplaceOneAsync(f => f.Id == "rewind-feed-2", new Feed
        {
            Id = "rewind-feed-2",
            Url = runnerUpFeedUrl,
            Title = "Rewind Runner Up",
            ImageUrl = "/images/portraits/snow_leopard_00001_.webp",
            LastUpdated = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        }, new ReplaceOptions { IsUpsert = true });

        var stations = mongo.GetDatabase("OhrbobData").GetCollection<Station>("StationCollection");
        await stations.DeleteManyAsync(s => s.Id == "rewind-station-1" || s.Id == "rewind-station-2");
        await stations.InsertManyAsync(new[]
        {
            new Station
            {
                Id = "rewind-station-1",
                AccountId = _accountId,
                Name = "Rewind Station",
                Feeds = new[] { favouriteFeedUrl, runnerUpFeedUrl },
                CreatedAt = DateTime.UtcNow
            },
            new Station
            {
                Id = "rewind-station-2",
                AccountId = "someone-else",
                Name = "Community Station",
                Feeds = new[] { runnerUpFeedUrl },
                CreatedAt = DateTime.UtcNow
            }
        });
    }

    [TearDown]
    public async Task TearDown()
    {
        var mongo = new MongoClient("mongodb://localhost:27019");
        var database = mongo.GetDatabase("OhrbobData");
        await database.GetCollection<ListeningDay>("ListeningDayCollection")
            .DeleteManyAsync(d => d.AccountId == _accountId);
        await database.GetCollection<Station>("StationCollection")
            .DeleteManyAsync(s => s.Id == "rewind-station-1" || s.Id == "rewind-station-2");
        await Context.CloseAsync();
        SetAccount(string.Empty);
    }

    [Test]
    public async Task Rewind_IsInProfileMenu_AndSlidesThroughStatsWithoutReloading()
    {
        await Page.GotoAsync(_factory.ServerAddress);
        await Page.EvaluateAsync("() => { window.__rewindMarker = 'still-here'; }");

        await Page.Locator("#profileDropdown").ClickAsync();
        var rewindLink = Page.Locator(".profile-menu a", new() { HasTextString = "Rewind" });
        await Expect(rewindLink).ToBeVisibleAsync();
        await rewindLink.ClickAsync();

        await Page.WaitForURLAsync("**/Rewind");
        var root = Page.Locator("[data-rewind]");
        await Expect(root).ToBeVisibleAsync(new() { Timeout = 15000 });

        // HTMX swapped the view: the window marker survives, so there was no full reload.
        Assert.That(await Page.EvaluateAsync<string?>("() => window.__rewindMarker"), Is.EqualTo("still-here"));
        await Expect(Page.Locator(".rewind-controls")).ToBeVisibleAsync();

        // The active dot pauses autoplay and turns into a progress bar.
        await Page.Locator(".rewind-dot.is-active").ClickAsync();
        await Expect(Page.Locator(".rewind-dot.is-active")).ToHaveAttributeAsync("aria-label", "Resume slideshow");

        // The greeting uses the active profile, not the account name.
        await Expect(Page.Locator(".rewind-slide.is-active .rewind-lede")).ToContainTextAsync(_profileName);

        // The stale stored colour is replaced by the portrait's top-left pixel
        // (arctic fox background) and written back to the profile.
        await Expect(Page.Locator("[data-rewind]"))
            .ToHaveAttributeAsync("data-rewind-accent", "#3e57b8", new() { Timeout = 10000 });
        var accent = await Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.querySelector('[data-rewind]')).getPropertyValue('--rw-accent').trim()");
        Assert.That(accent, Is.EqualTo("#3e57b8"));

        var mongo = new MongoClient("mongodb://localhost:27019");
        var profiles = mongo.GetDatabase("OhrbobData").GetCollection<Profile>("ProfileCollection");
        var storedColor = string.Empty;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var profile = await profiles.Find(p => p.Id == _profileId).FirstAsync();
            storedColor = profile.Color ?? string.Empty;
            if (storedColor == "#3e57b8") break;
            await Task.Delay(100);
        }
        Assert.That(storedColor, Is.EqualTo("#3e57b8"),
            "the healed profile colour is persisted for easy lookup");

        // Intro -> minutes.
        await Page.Locator(".rewind-slide.is-active [data-rewind-next]").ClickAsync();
        await Expect(Page.Locator(".rewind-slide.is-active")).ToHaveAttributeAsync("data-title", "minutes listened");
        await Expect(Page.Locator(".rewind-slide.is-active .rewind-number")).ToContainTextAsync("59");

        // Minutes -> top profile.
        await Page.Locator(".rewind-controls [data-rewind-next]").ClickAsync();
        await Expect(Page.Locator(".rewind-slide.is-active")).ToHaveAttributeAsync("data-title", "top profile");
        await Expect(Page.Locator(".rewind-profile-name")).ToHaveTextAsync(_profileName);

        // Keyboard navigation works and keeps the URL.
        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(Page.Locator("[data-rewind-announcer]")).ToContainTextAsync("Slide 4 of 9: podcasts");
        Assert.That(Page.Url, Does.EndWith("/Rewind"));

        // The favorite podcast is the feed with the most listening time, with cover art.
        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(Page.Locator("[data-rewind-announcer]")).ToContainTextAsync("Slide 5 of 9: favorite podcast");
        await Expect(Page.Locator(".rewind-slide.is-active .rewind-favorite__title")).ToHaveTextAsync("Rewind Favourite");
        await Expect(Page.Locator(".rewind-slide.is-active .rewind-favorite__art img")).ToBeVisibleAsync();

        // The favorite station is the one with the most listening time.
        await Page.Keyboard.PressAsync("ArrowRight"); // episodes
        await Page.Keyboard.PressAsync("ArrowRight"); // stations
        await Page.Keyboard.PressAsync("ArrowRight"); // favorite station
        await Expect(Page.Locator("[data-rewind-announcer]")).ToContainTextAsync("Slide 8 of 9: favorite station");
        await Expect(Page.Locator(".rewind-slide.is-active .card-station-title")).ToHaveTextAsync("Rewind Station");

        // Resuming autoplay carries the slideshow to the summary after 5 seconds.
        await Page.Locator(".rewind-dot.is-active").ClickAsync();
        await Expect(Page.Locator("[data-rewind-announcer]"))
            .ToContainTextAsync("Slide 9 of 9", new() { Timeout = 8000 });

        // Browser back restores the previous view without reloading the player.
        await Page.GoBackAsync();
        await Expect(Page.Locator(".page-head .metro-title")).ToContainTextAsync("listen", new() { Timeout = 15000 });

        // Forward restores the Rewind, and its controls still work after the history swap.
        await Page.GoForwardAsync();
        await Expect(Page.Locator("[data-rewind]")).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(Page.Locator(".rewind-slide.is-active")).ToHaveAttributeAsync("data-title", "minutes listened");
    }
}
