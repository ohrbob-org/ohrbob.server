using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Services;

namespace Ohrbob.E2ETests;

/// <summary>
/// Issue #4: the Edit view's playlist shows the whole station. It renders 50 episodes at a
/// time, and a feed with more episodes must page through them with the load-more control.
/// </summary>
[Category("TestCasts")]
[Category("TestCastsB")]
[NonParallelizable]
public class StationPlaylistTests : E2EPageTest
{
    private string _accountId = string.Empty;

    public override BrowserNewContextOptions ContextOptions() => new()
    {
        IgnoreHTTPSErrors = true,
        // The Edit view is a panorama at every width; use a narrow viewport to
        // exercise the tabbed playlist.
        ViewportSize = new ViewportSize { Width = 375, Height = 812 }
    };

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();

        if (!await TestCasts.IsAvailableAsync())
        {
            Assert.Ignore(
                $"podcast-testcasts is not reachable at {TestCasts.ConfigureBaseUrl}. Start it via " +
                "\"docker compose up -d testcasts\" (see docker-compose.yml and testdata/ohrbob-testcasts), " +
                "or point OHRBOB_TESTCASTS_URL at a running instance. When the Api runs in Docker, also set " +
                "OHRBOB_TESTCASTS_FEED_URL=http://testcasts:5004 so stored feed URLs use the service name.");
        }

        Page.Console += (_, msg) => Console.WriteLine($"BROWSER CONSOLE: {msg.Text}");
        Page.PageError += (_, err) => Console.WriteLine($"BROWSER ERROR: {err}");

        var accountService = _factory.Services.GetRequiredService<AccountApiService>();
        var account = await accountService.CreateOrUpdateAccountAsync(
            "Station Playlist", $"station-playlist-{Guid.NewGuid()}@test.com", "", "Test", Guid.NewGuid().ToString());
        await accountService.CompleteOnboardingAsync(account!.Id);
        _accountId = account.Id;

        var profileService = _factory.Services.GetRequiredService<ProfilesApiService>();
        var profiles = await profileService.GetProfilesByAccountIdAsync(_accountId);
        if (profiles == null || profiles.Count == 0)
        {
            await profileService.CreateProfileAsync(_accountId, new Profile { Name = "Main Profile" });
        }

        SetAccount(_accountId);
        _factory.CreateClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        await Context.CloseAsync();
        SetAccount(string.Empty);
    }

    [Test]
    public async Task Edit_PagesThrough_All_Episodes_For_A_Large_Feed()
    {
        // More than one page of 50.
        const int episodeCount = 75;
        var slug = $"large-{Guid.NewGuid():N}";
        var episodes = Enumerable.Range(0, episodeCount)
            .Select(i => new TestCastEpisode($"Episode {i:D2}", $"{slug}-{i:D2}.mp3"))
            .ToArray();
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Large Feed", episodes));

        var stations = _factory.Services.GetRequiredService<StationsApiService>();
        var station = await stations.CreateStationAsync(_accountId, new Station
        {
            AccountId = _accountId,
            Name = "Large Playlist Station",
            Feeds = new[] { TestCasts.FeedUrl(slug) }
        });

        await WaitForEpisodesAsync(station!.Id, episodeCount);

        await Page.GotoAsync($"{_factory.ServerAddress}/Stations/Edit/{station.Id}");
        await Expect(Page.Locator("h1 #stationNameDisplay")).ToBeVisibleAsync(new() { Timeout = 15000 });

        await Page.ClickAsync("#resolved-tab");
        await Expect(Page.Locator("#resolvedList .resolved-item")).ToHaveCountAsync(
            50, new() { Timeout = 15000 });

        var loadMore = Page.Locator("#loadMorePlaylist");
        await Expect(loadMore).ToBeVisibleAsync();

        await loadMore.ClickAsync();
        await Expect(Page.Locator("#resolvedList .resolved-item")).ToHaveCountAsync(
            episodeCount, new() { Timeout = 15000 });
        await Expect(loadMore).ToHaveCountAsync(0, new() { Timeout = 5000 });
    }

    [Test]
    public async Task Edit_HidesPaneHeadingsWhenTheTabsAreVisible()
    {
        var slug = $"tabs-{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Tabs Feed", new[]
        {
            new TestCastEpisode("Episode One", $"{slug}-1.mp3"),
        }));

        var stations = _factory.Services.GetRequiredService<StationsApiService>();
        var station = await stations.CreateStationAsync(_accountId, new Station
        {
            AccountId = _accountId,
            Name = "Tabs Station",
            Feeds = new[] { TestCasts.FeedUrl(slug) }
        });
        var profiles = _factory.Services.GetRequiredService<ProfilesApiService>();
        var profileId = (await profiles.GetProfilesByAccountIdAsync(_accountId))![0].Id;
        await profiles.AddStationToProfileAsync(profileId, station!.Id);
        await WaitForEpisodesAsync(station.Id, 1);

        await Page.GotoAsync($"{_factory.ServerAddress}/Stations/Edit/{station.Id}");
        await Expect(Page.Locator("h1 #stationNameDisplay")).ToBeVisibleAsync(new() { Timeout = 15000 });

        // The panorama tabs name the panes at every width, so their headings are hidden.
        await Expect(Page.Locator("#editorPivotNav")).ToBeVisibleAsync();
        await Expect(Page.Locator("#rotation-tab")).ToBeVisibleAsync();
        await Expect(Page.Locator("#resolved-tab")).ToBeVisibleAsync();
        await Expect(Page.Locator("#markers-tab")).ToBeVisibleAsync();
        await Expect(Page.Locator("#rotation h3")).ToBeHiddenAsync();
        await Expect(Page.Locator("#resolved h4")).ToBeHiddenAsync();

        // The same panorama (and the same hidden headings) applies on desktop.
        await Page.SetViewportSizeAsync(1280, 900);
        await Expect(Page.Locator("#editorPivotNav")).ToBeVisibleAsync();
        await Expect(Page.Locator("#rotation h3")).ToBeHiddenAsync();
        await Expect(Page.Locator("#resolved h4")).ToBeHiddenAsync();
    }

    private async Task WaitForEpisodesAsync(string stationId, int minimum)
    {
        var stations = _factory.Services.GetRequiredService<StationsApiService>();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            var details = await stations.GetStationDetailsByIdAsync(stationId);
            var count = details?.Feeds?.Sum(f => f.EpisodeCount) ?? 0;
            if (count >= minimum) return;
            await Task.Delay(500);
        }
        Assert.Fail($"Feed episodes were not parsed within the timeout (station {stationId}).");
    }
}
