using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;
using MongoDB.Driver;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.E2ETests;

[NonParallelizable]
public class CompilingStationTests : E2EPageTest
{
    private string _testAccountId = string.Empty;

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();
        
        var accountService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.AccountApiService>();
        var uniqueEmail = $"compiling-test-{Guid.NewGuid()}@test.com";
        var account = await accountService.CreateOrUpdateAccountAsync("E2E Compiling Test", uniqueEmail, "", "Test", Guid.NewGuid().ToString());
        
        if (account != null) {
            await accountService.CompleteOnboardingAsync(account.Id);
            var profileService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.ProfilesApiService>();
            var profiles = await profileService.GetProfilesByAccountIdAsync(account.Id);
            if (profiles == null || !profiles.Any())
            {
                await profileService.CreateProfileAsync(account.Id, new Ohrbob.Server.Shared.Data.Profile { Name = "Compiling Profile" });
            }
        }
        
        _testAccountId = account!.Id;
        SetAccount(_testAccountId);
        
        // Seed a dummy compiling feed in MongoDB so ValidateAndEnsureFeedsExistAsync succeeds immediately but shows as compiling
        var client = new MongoClient("mongodb://localhost:27019");
        var database = client.GetDatabase("OhrbobData");
        var feedsCollection = database.GetCollection<Feed>("FeedCollection");
        var episodesCollection = database.GetCollection<Episode>("EpisodeCollection");
        
        // Delete any leftover compiling feed and episodes if exist
        await feedsCollection.DeleteManyAsync(f => f.Url == "https://example.com/compiling-test-feed.xml");
        await episodesCollection.DeleteManyAsync(e => e.FeedUrl == "https://example.com/compiling-test-feed.xml");
        
        var dummyFeed = new Feed
        {
            Id = "compiling-test-feed-id",
            Url = "https://example.com/compiling-test-feed.xml",
            Title = "Compiling Test Feed",
            Description = "A mock feed that is in compiling state",
            CreatedAt = DateTime.UtcNow,
            LastUpdated = null // Crucial: LastUpdated = null triggers isCompiling = true
        };
        await feedsCollection.InsertOneAsync(dummyFeed);

        // Mock HTMLMediaElement audio playback for complete determinism and speed
        await Page.AddInitScriptAsync(@"
            (() => {
                class MockAudio {
                    constructor() {
                        this._listeners = {};
                        this._src = '';
                        this._currentTime = 0;
                        this._duration = 300;
                        this._volume = 1;
                        this._muted = false;
                        this._paused = true;
                        this.readyState = 4;
                    }
                    addEventListener(event, callback) {
                        if (!this._listeners[event]) this._listeners[event] = [];
                        this._listeners[event].push(callback);
                    }
                    removeEventListener(event, callback) {
                        if (!this._listeners[event]) return;
                        this._listeners[event] = this._listeners[event].filter(cb => cb !== callback);
                    }
                    dispatchEvent(event) {
                        const eventType = event.type;
                        if (this._listeners[eventType]) {
                            this._listeners[eventType].forEach(cb => cb(event));
                        }
                    }
                    get src() { return this._src; }
                    set src(val) { this._src = val; }
                    get currentTime() { return this._currentTime; }
                    set currentTime(val) { this._currentTime = val; }
                    get duration() { return this._duration; }
                    set duration(val) { this._duration = val; }
                    get volume() { return this._volume; }
                    set volume(val) { this._volume = val; }
                    get muted() { return this._muted; }
                    set muted(val) { this._muted = val; }
                    get paused() { return this._paused; }
                    
                    play() {
                        console.log('MOCK AUDIO play() called! Stacktrace:', new Error().stack);
                        this._paused = false;
                        setTimeout(() => {
                            this.dispatchEvent(new Event('play'));
                            this.dispatchEvent(new Event('playing'));
                        }, 10);
                        return Promise.resolve();
                    }
                    pause() {
                        console.log('MOCK AUDIO pause() called! Stacktrace:', new Error().stack);
                        this._paused = true;
                        setTimeout(() => {
                            this.dispatchEvent(new Event('pause'));
                        }, 10);
                    }
                    load() {}
                }
                window.Audio = MockAudio;
            })();
        ");
        
        _factory.CreateClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        await Context.CloseAsync();
        SetAccount(string.Empty);
        
        var client = new MongoClient("mongodb://localhost:27019");
        var database = client.GetDatabase("OhrbobData");
        var feedsCollection = database.GetCollection<Feed>("FeedCollection");
        var episodesCollection = database.GetCollection<Episode>("EpisodeCollection");
        await feedsCollection.DeleteManyAsync(f => f.Url == "https://example.com/compiling-test-feed.xml");
        await episodesCollection.DeleteManyAsync(e => e.FeedUrl == "https://example.com/compiling-test-feed.xml");
    }

    [Test]
    public async Task NewStation_ShowsCompiling_AndDisablesPlayback()
    {
        Page.Console += (_, msg) => Console.WriteLine($"BROWSER CONSOLE: {msg.Text}");
        Page.PageError += (_, err) => Console.WriteLine($"BROWSER PAGE ERROR: {err}");

        await Page.GotoAsync(_factory.ServerAddress);

        // Create a new station with a nonexistent fresh feed URL
        await Page.GotoAsync($"{_factory.ServerAddress}/Stations");
        await Page.ClickAsync("text=new station");
        await Page.FillAsync("input[name='Name']", "Fresh Station");
        await Page.FillAsync("input[name='Feeds']", "https://example.com/compiling-test-feed.xml");
        
        // Disable hx-boost for the submission
        var submitBtn = Page.Locator("input[type='submit']");
        await submitBtn.ClickAsync();

        await Page.WaitForURLAsync("**/Stations");
        await Page.GotoAsync(_factory.ServerAddress);

        var stationCard = Page.Locator(".card-station", new PageLocatorOptions { HasTextString = "Fresh Station" }).First;
        await stationCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 10000 });

        // Click the station card to switch to it
        await stationCard.Locator(".card-station-play").ClickAsync();

        // Wait for the player to update and show compiling metadata
        var trackTitle = Page.Locator("#ohrbob-player .expanded-title");
        await Expect(trackTitle).ToHaveTextAsync("Compiling Station...", new() { Timeout = 10000 });

        // Verify the play button is disabled
        var playBtn = Page.Locator("#ohrbob-player .js-play");
        await Expect(playBtn).ToBeDisabledAsync();

        // Verify the skip back button is disabled
        var skipBackBtn = Page.Locator("#ohrbob-player .js-skipback");
        await Expect(skipBackBtn).ToBeDisabledAsync();
    }

    [Test]
    public async Task StationCard_UpdatesWithoutReload_WhenCompilingFinishes()
    {
        var feedUrl = "https://example.com/compiling-test-feed.xml";

        await Page.GotoAsync($"{_factory.ServerAddress}/Stations");
        await Page.ClickAsync("text=new station");
        await Page.FillAsync("input[name='Name']", "Finishing Station");
        await Page.FillAsync("input[name='Feeds']", feedUrl);

        var submitBtn = Page.Locator("input[type='submit']");
        await submitBtn.ClickAsync();

        await Page.WaitForURLAsync("**/Stations");
        await Page.GotoAsync(_factory.ServerAddress);

        var stationCard = Page.Locator(".card-station", new PageLocatorOptions { HasTextString = "Finishing Station" }).First;
        await Expect(stationCard.Locator(".status-label.is-compiling"))
            .ToBeVisibleAsync(new() { Timeout = 10000 });

        // Simulate the background worker finishing the feed parse. The page must notice
        // on its own, without a reload or any user interaction.
        var client = new MongoClient("mongodb://localhost:27019");
        var feedsCollection = client.GetDatabase("OhrbobData").GetCollection<Feed>("FeedCollection");
        await feedsCollection.UpdateOneAsync(
            f => f.Url == feedUrl,
            Builders<Feed>.Update.Set(f => f.LastUpdated, DateTime.UtcNow));

        await Expect(stationCard.Locator(".status-label.is-compiling"))
            .ToHaveCountAsync(0, new() { Timeout = 15000 });
    }

    [Test]
    public async Task Discover_ShowsRecommendationLanes_AndHidesThemWhileSearching()
    {
        var feed = new Feed
        {
            Id = Guid.NewGuid().ToString(),
            Url = $"https://example.com/e2e-comedy-{Guid.NewGuid()}.xml",
            Title = "E2E Comedy Show",
            Category = "Comedy",
            CreatedAt = DateTime.UtcNow
        };

        var client = new MongoClient("mongodb://localhost:27019");
        var feedsCollection = client.GetDatabase("OhrbobData").GetCollection<Feed>("FeedCollection");
        await feedsCollection.InsertOneAsync(feed);

        try
        {
            await Page.GotoAsync($"{_factory.ServerAddress}/Discover");

            var lanes = Page.Locator("#recommendation-lanes");
            await Expect(lanes).ToBeVisibleAsync();

            var comedyLane = Page.Locator(".discover-lane", new PageLocatorOptions { HasTextString = "Comedy" }).First;
            await Expect(comedyLane).ToBeVisibleAsync();
            await Expect(comedyLane.Locator(".card-feed", new LocatorLocatorOptions { HasTextString = "E2E Comedy Show" })).ToBeVisibleAsync();

            await Page.FillAsync("#discover-search", "maus");
            await Expect(lanes).Not.ToBeVisibleAsync();

            await Page.FillAsync("#discover-search", "");
            await Expect(lanes).ToBeVisibleAsync();
        }
        finally
        {
            await feedsCollection.DeleteOneAsync(f => f.Id == feed.Id);
        }
    }

    [Test]
    public async Task Discover_ShowsPlaceholder_WhenPodcastHasNoCoverArt()
    {
        var feed = new Feed
        {
            Id = Guid.NewGuid().ToString(),
            Url = $"https://example.com/e2e-no-cover-{Guid.NewGuid()}.xml",
            Title = "E2E No Cover Show",
            Category = "Comedy",
            CreatedAt = DateTime.UtcNow
        };

        var client = new MongoClient("mongodb://localhost:27019");
        var feedsCollection = client.GetDatabase("OhrbobData").GetCollection<Feed>("FeedCollection");
        await feedsCollection.InsertOneAsync(feed);

        try
        {
            await Page.GotoAsync($"{_factory.ServerAddress}/Discover");

            var card = Page.Locator(".discover-lane .card-feed", new PageLocatorOptions { HasTextString = "E2E No Cover Show" }).First;
            await Expect(card).ToBeVisibleAsync();
            await Expect(card.Locator(".card-feed-cover-empty")).ToBeVisibleAsync();
            await Expect(card.Locator("img.card-feed-cover")).ToHaveCountAsync(0);
        }
        finally
        {
            await feedsCollection.DeleteOneAsync(f => f.Id == feed.Id);
        }
    }

    [Test]
    public async Task Discover_Card_DescriptionOpensDetailsPage()
    {
        var feed = new Feed
        {
            Id = Guid.NewGuid().ToString(),
            Url = $"https://example.com/e2e-details-{Guid.NewGuid()}.xml",
            Title = "E2E Details Show",
            Category = "Comedy",
            Description = "<p>An <b>insightful</b> show.</p>",
            CreatedAt = DateTime.UtcNow
        };

        var client = new MongoClient("mongodb://localhost:27019");
        var feedsCollection = client.GetDatabase("OhrbobData").GetCollection<Feed>("FeedCollection");
        await feedsCollection.InsertOneAsync(feed);

        try
        {
            await Page.GotoAsync($"{_factory.ServerAddress}/Discover");

            var card = Page.Locator(".discover-lane .podcast-card", new PageLocatorOptions { HasTextString = "E2E Details Show" }).First;
            var overlay = card.Locator(".podcast-details-overlay");

            await Expect(card).ToBeVisibleAsync();
            await Expect(overlay).ToHaveTextAsync("An insightful show.");
            await Expect(overlay).ToBeHiddenAsync();

            await card.HoverAsync();
            await Expect(overlay).ToBeVisibleAsync();
            await Page.Mouse.MoveAsync(0, 0);
            await Expect(overlay).ToBeHiddenAsync();

            // The whole card opens the details page; the description link is not underlined.
            var decoration = await card.Locator(".podcast-details-text")
                .EvaluateAsync<string>("el => getComputedStyle(el).textDecorationLine");
            Assert.That(decoration, Is.EqualTo("none"));
            await Expect(card.Locator(".podcast-details-close")).ToHaveCountAsync(0);

            await card.Locator(".podcast-details-toggle").ClickAsync();
            await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/Discover/Feed"), new() { Timeout = 20000 });
            await Expect(Page.Locator(".feed-details")).ToBeVisibleAsync(new() { Timeout = 20000 });
            await Expect(Page.Locator(".fd-feed-title")).ToContainTextAsync("E2E Details Show");
        }
        finally
        {
            await feedsCollection.DeleteOneAsync(f => f.Id == feed.Id);
        }
    }

    [Test]
    public async Task Discover_QueryParameter_PrefillsSearch_AndCategoryButtonsSearch()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Discover?q=maus");

        var searchInput = Page.Locator("#discover-search");
        await Expect(searchInput).ToHaveValueAsync("maus");
        await Expect(Page.Locator("#recommendation-lanes")).Not.ToBeVisibleAsync();
        await Expect(Page.Locator("#search-results .col").First).ToBeVisibleAsync(new() { Timeout = 15000 });

        var categoryButton = Page.Locator("#category-roster a").First;
        await Expect(categoryButton).ToBeVisibleAsync();
        await categoryButton.ClickAsync();
        await Page.WaitForURLAsync("**/Discover?q=*");
    }

    [Test]
    public async Task Discover_AddFeed_WhenLimitExceeded_ShowsToast_AndFormStaysVisible()
    {
        Page.Console += (_, msg) => Console.WriteLine($"BROWSER CONSOLE: {msg.Text}");
        Page.PageError += (_, err) => Console.WriteLine($"BROWSER PAGE ERROR: {err}");

        await Page.GotoAsync(_factory.ServerAddress);

        // Create 2 stations first (which is the Free tier limit)
        for (int i = 1; i <= 2; i++)
        {
            await Page.GotoAsync($"{_factory.ServerAddress}/Stations");
            await Page.ClickAsync("text=new station");
            await Page.FillAsync("input[name='Name']", $"Station {i}");
            await Page.FillAsync("input[name='Feeds']", "https://example.com/compiling-test-feed.xml");
            var submitBtn = Page.Locator("input[type='submit']");
            await submitBtn.ClickAsync();
            await Page.WaitForURLAsync("**/Stations");
        }

        // Go to Discover page
        await Page.GotoAsync($"{_factory.ServerAddress}/Discover");

        // Search for a podcast
        await Page.FillAsync("input[name='query']", "maus");
        await Page.PressAsync("input[name='query']", "Enter");

        // Wait for results
        var searchCard = Page.Locator("#search-results .col").First;
        await searchCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 });

        // The '+' opens the station selector modal directly.
        await searchCard.Locator(".card-feed-add").ClickAsync();
        var modal = Page.Locator("#discover-station-modal");
        await Expect(modal).ToBeVisibleAsync(new() { Timeout = 10000 });
        var picker = modal.Locator("[data-station-picker]");
        await Expect(picker).ToBeVisibleAsync();

        // Creating a new station fails because of the limit.
        await picker.Locator("[data-station-new-name]").FillAsync("Too Many");
        await picker.Locator("[data-station-create]").ClickAsync();

        // Verify that the red Toast notification appears with the limit exceeded message!
        var toastBody = Page.Locator("#toast-body-text");
        await Expect(toastBody).ToHaveTextAsync("Station limit reached for Free tier.", new() { Timeout = 10000 });

        // Verify that the Toast container has the danger status class
        var toast = Page.Locator("#liveToast");
        await Expect(toast).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-danger"));

        // The modal stays open and intact.
        await Expect(modal).ToBeVisibleAsync();
        await Expect(picker).ToBeVisibleAsync();

        // Clicking an existing station row adds directly without closing the modal.
        await picker.Locator("[data-station-row]", new() { HasTextString = "Station 1" }).Locator("[data-station-add]").ClickAsync();

        // Verify that the green success Toast notification appears!
        await Expect(toastBody).ToHaveTextAsync("Added podcast to: Station 1", new() { Timeout = 10000 });
        await Expect(toast).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-success"));
        await Expect(modal).ToBeVisibleAsync();
    }

    [Test]
    public async Task Discover_AddFeed_WhenAlreadyExists_AsksConfirmation()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Discover");

        // Search for a podcast (we use compiles feed)
        await Page.FillAsync("input[name='query']", "maus");
        await Page.PressAsync("input[name='query']", "Enter");

        // Wait for results
        var searchCard = Page.Locator("#search-results .col").First;
        await searchCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 });

        // Open the station selector modal and read the feed URL from its picker.
        await searchCard.Locator(".card-feed-add").ClickAsync();
        var modal = Page.Locator("#discover-station-modal");
        await Expect(modal).ToBeVisibleAsync(new() { Timeout = 10000 });
        var picker = modal.Locator("[data-station-picker]");
        var feedUrl = await picker.GetAttributeAsync("data-feed-url");
        Assert.That(feedUrl, Is.Not.Null.And.Not.Empty);
        await modal.Locator(".btn-close").ClickAsync();
        await Expect(modal).Not.ToBeVisibleAsync();

        // Go to Stations and create 1 station "Duplicate Station" with that dynamic feed URL
        await Page.GotoAsync($"{_factory.ServerAddress}/Stations");
        await Page.ClickAsync("text=new station");
        await Page.FillAsync("input[name='Name']", "Duplicate Station");
        await Page.FillAsync("input[name='Feeds']", feedUrl);
        var submitBtn = Page.Locator("input[type='submit']");
        await submitBtn.ClickAsync();
        await Page.WaitForURLAsync("**/Stations");

        // Return to Discover, search again and open the station selector modal.
        await Page.GotoAsync($"{_factory.ServerAddress}/Discover");
        await Page.FillAsync("input[name='query']", "maus");
        await Page.PressAsync("input[name='query']", "Enter");
        var searchCardAgain = Page.Locator("#search-results .col").First;
        await searchCardAgain.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 });
        await searchCardAgain.Locator(".card-feed-add").ClickAsync();
        await Expect(modal).ToBeVisibleAsync(new() { Timeout = 10000 });

        var duplicateRow = picker.Locator("[data-station-row]", new() { HasTextString = "Duplicate Station" });
        await Expect(duplicateRow).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\bis-added\\b"));
        await Expect(duplicateRow.Locator("[data-station-add]")).ToHaveAttributeAsync("aria-checked", "true");

        var toastBody = Page.Locator("#toast-body-text");
        var client = new MongoClient("mongodb://localhost:27019");
        var stationsCollection = client.GetDatabase("OhrbobData").GetCollection<Station>("StationCollection");

        // Clicking a checked station row deselects it and removes the podcast from the station.
        await duplicateRow.Locator("[data-station-add]").ClickAsync();
        await Expect(toastBody).ToHaveTextAsync("Removed podcast from: Duplicate Station", new() { Timeout = 10000 });
        await Expect(duplicateRow).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\bis-added\\b"));
        await Expect(duplicateRow.Locator("[data-station-add]")).ToHaveAttributeAsync("aria-checked", "false");
        await Expect(modal).ToBeVisibleAsync();
        await Expect(picker).ToBeVisibleAsync();

        var removedStation = await stationsCollection.Find(s => s.AccountId == _testAccountId && s.Name == "Duplicate Station").FirstOrDefaultAsync();
        Assert.That(removedStation, Is.Not.Null);
        Assert.That(removedStation.Feeds.Count(f => f == feedUrl), Is.EqualTo(0));
        Assert.That(removedStation.Schedule.Feeds.Count(f => f.Url == feedUrl), Is.EqualTo(0));

        // Selecting it again adds the podcast once; it can never be added twice to the same station.
        await duplicateRow.Locator("[data-station-add]").ClickAsync();
        await Expect(toastBody).ToHaveTextAsync("Added podcast to: Duplicate Station", new() { Timeout = 10000 });
        await Expect(duplicateRow).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\bis-added\\b"));

        var updatedStation = await stationsCollection.Find(s => s.AccountId == _testAccountId && s.Name == "Duplicate Station").FirstOrDefaultAsync();
        Assert.That(updatedStation, Is.Not.Null);
        Assert.That(updatedStation.Feeds.Count(f => f == feedUrl), Is.EqualTo(1));
        Assert.That(updatedStation.Schedule.Feeds.Count(f => f.Url == feedUrl), Is.EqualTo(1));
    }
}