using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Ohrbob.E2ETests.Infrastructure;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;

namespace Ohrbob.E2ETests;

/// <summary>
/// Covers the marker editor end to end: reachable from the feed popover, save
/// persists the account's pair, the feed average is shown as a suggestion, and
/// clearing the override falls back to that suggestion.
/// </summary>
[Category("TestCasts")]
[Category("TestCastsA")]
[NonParallelizable]
public class FeedMarkersTests : E2EPageTest
{
    private string _accountId = string.Empty;
    private string _profileId = string.Empty;

    public override BrowserNewContextOptions ContextOptions() => new() { IgnoreHTTPSErrors = true };

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();

        if (!await TestCasts.IsAvailableAsync())
        {
            Assert.Ignore($"podcast-testcasts is not reachable at {TestCasts.ConfigureBaseUrl}.");
        }

        Page.Console += (_, msg) => Console.WriteLine($"BROWSER CONSOLE: {msg.Text}");
        Page.PageError += (_, msg) => Console.WriteLine($"BROWSER ERROR: {msg}");

        var accountService = _factory.Services.GetRequiredService<AccountApiService>();
        var account = await accountService.CreateOrUpdateAccountAsync(
            "Marker Editor", $"markers-{Guid.NewGuid()}@test.com", "", "Test", Guid.NewGuid().ToString());
        await accountService.CompleteOnboardingAsync(account!.Id);
        _accountId = account.Id;

        var profileService = _factory.Services.GetRequiredService<ProfilesApiService>();
        var profiles = await profileService.GetProfilesByAccountIdAsync(_accountId);
        if (profiles == null || profiles.Count == 0)
        {
            await profileService.CreateProfileAsync(_accountId, new Profile { Name = "Main Profile" });
            profiles = await profileService.GetProfilesByAccountIdAsync(_accountId);
        }
        _profileId = profiles!.First().Id;

        SetAccount(_accountId);
        _factory.CreateClient();

        // Keep the global audio widget dormant so its auto-start overlay cannot
        // cover the editor controls while the test drives them.
        await Context.AddCookiesAsync(new[]
        {
            new Cookie
            {
                Name = "ohrbob_user_paused",
                Value = "1",
                Url = _factory.ServerAddress
            }
        });
    }

    [TearDown]
    public async Task TearDown()
    {
        await Context.CloseAsync();
        SetAccount(string.Empty);
    }

    [Test]
    public async Task SaveMarkerPair_ShowsSuggestion_AndFallsBackWhenCleared()
    {
        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Marker Feed", new[]
        {
            new TestCastEpisode("Marker Episode B", $"{slug}-b.mp3"),
            new TestCastEpisode("Marker Episode A", $"{slug}-a.mp3")
        }));

        var station = await CreateStationAsync("Marker Station", TestCasts.FeedUrl(slug), minimumEpisodes: 2);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;
        Assert.That(feedId, Is.Not.Empty);

        await Page.GotoAsync($"{_factory.ServerAddress}/Stations/Edit/{station.Id}");
        var feedCard = Page.Locator(".card-station-feed", new PageLocatorOptions
        {
            HasTextString = "Marker Feed"
        }).First;
        await feedCard.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
            Timeout = 20000
        });

        await feedCard.Locator(".card-station-feed-menu").ClickAsync();
        await Page.Locator(".dropdown-menu .dropdown-item", new PageLocatorOptions
        {
            HasTextString = "Markers"
        }).ClickAsync();

        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/Feeds/Markers/.*"), new() { Timeout = 20000 });
        await Expect(Page.Locator("#resolvedList")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Expect(Page.Locator("#resolvedList .fm-episode-item")).ToHaveCountAsync(2, new() { Timeout = 20000 });
        await Expect(Page.Locator(".editor-title")).ToContainTextAsync("Marker Station");
        await Expect(Page.Locator("#fmMarkersTitle")).ToHaveTextAsync("Markers");
        await Expect(Page.Locator("#fmWaveform")).ToBeVisibleAsync();
        await Expect(Page.Locator("#fmStartInput")).ToBeEditableAsync();
        await Expect(Page.Locator("#fmEndInput")).ToBeEditableAsync();

        // The vertical episode list is selectable without leaving the editor.
        var episodeItems = Page.Locator("#resolvedList .fm-episode-item");
        await episodeItems.Nth(1).ClickAsync();
        await Expect(episodeItems.Nth(1)).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("is-active"), new() { Timeout = 10000 });
        await episodeItems.First.ClickAsync();
        await Expect(episodeItems.First).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("is-active"), new() { Timeout = 10000 });

        // The two bars are explicitly labelled so they cannot be confused.
        var startLabel = await Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.getElementById('fmStartMarker'), '::after').content");
        var endLabel = await Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.getElementById('fmEndMarker'), '::after').content");
        Assert.Multiple(() =>
        {
            Assert.That(startLabel, Does.Contain("IN"));
            Assert.That(endLabel, Does.Contain("OUT"));
        });

        // Save this account's pair.
        await Page.Locator("#fmStartInput").FillAsync("0:01");
        await Page.Locator("#fmEndInput").FillAsync("0:01");
        await Page.Locator("#fmSave").ClickAsync();
        await Expect(Page.Locator("#toast-body-text")).ToContainTextAsync("Markers saved", new() { Timeout = 15000 });

        // A second account contributes a different pair, moving the average to 2/2.
        var feedsApi = _factory.Services.GetRequiredService<FeedsApiService>();
        var others = await feedsApi.SaveMarkersAsync(feedId, $"other-{Guid.NewGuid():N}", 3, 3);
        Assert.That(others, Is.Not.Null);
        Assert.That(others!.SuggestedStartSeconds, Is.EqualTo(2));
        Assert.That(others.SuggestedEndOffsetSeconds, Is.EqualTo(2));

        // Reload: our override is still 1/1 while the suggestion is 2/2.
        await Page.GotoAsync(Page.Url);
        await Expect(Page.Locator("#fmStartInput")).ToHaveValueAsync("0:01", new() { Timeout = 20000 });
        await Expect(Page.Locator("#fmSuggestion")).ToContainTextAsync("Suggestion");
        await Expect(Page.Locator("#fmSuggestion")).ToContainTextAsync("start 0:02");
        await Expect(Page.Locator("#fmUseSuggestion")).ToBeEnabledAsync();

        // Dropping the override makes the remaining average effective again.
        await Page.Locator("#fmUseSuggestion").ClickAsync();
        await Expect(Page.Locator("#toast-body-text")).ToContainTextAsync("Using the suggested markers", new() { Timeout = 15000 });
        await Expect(Page.Locator("#fmStartInput")).ToHaveValueAsync("0:03", new() { Timeout = 10000 });
        await Expect(Page.Locator("#fmEndInput")).ToHaveValueAsync("0:03", new() { Timeout = 10000 });
        await Expect(Page.Locator("#fmSuggestion")).ToContainTextAsync("Using the suggestion");
        await Expect(Page.Locator("#fmSuggestion")).ToContainTextAsync("start 0:03");

        // Persisted: a reload still starts from the suggestion and has no override.
        await Page.GotoAsync(Page.Url);
        await Expect(Page.Locator("#fmStartInput")).ToHaveValueAsync("0:03", new() { Timeout = 20000 });
        var hasOverride = await Page.EvaluateAsync<string>(
            "() => document.getElementById('feedMarkers').dataset.hasOverride");
        Assert.That(hasOverride, Is.EqualTo("false"));
    }

    [Test]
    public async Task PlaybackSkipsIntroAndAdvancesAtEndMarker()
    {
        await Context.ClearCookiesAsync(); // this test needs actual playback
        await InstallMockAudioAsync();

        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Skip Feed", new[]
        {
            new TestCastEpisode("Skip Episode B", $"{slug}-b.mp3"),
            new TestCastEpisode("Skip Episode A", $"{slug}-a.mp3")
        }));

        var station = await CreateStationAsync("Skip Station", TestCasts.FeedUrl(slug), minimumEpisodes: 2);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        var markers = await _factory.Services.GetRequiredService<FeedsApiService>()
            .SaveMarkersAsync(feedId, _accountId, startSeconds: 30, endOffsetSeconds: 60);
        Assert.That(markers, Is.Not.Null);

        await Page.GotoAsync(_factory.ServerAddress);
        var card = Page.Locator(".card-station", new PageLocatorOptions { HasTextString = "Skip Station" }).First;
        await card.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 20000 });
        await card.Locator(".card-station-play").ClickAsync();

        await ExpectWidgetTrackAsync("Skip Episode A");
        await ExpectWidgetNextAsync("Skip Episode B");
        await WaitForAudioPlayingAsync();

        // The mock media is 300 s long; the start marker is 30 s in.
        var startTime = await Page.EvaluateAsync<double>("() => window._ohrbobAudio.currentTime");
        Assert.That(startTime, Is.EqualTo(30), "Playback must start at the start marker");

        // Cross the end marker (300 - 60 = 240 s). The player must advance.
        await Page.EvaluateAsync(@"() => {
            const audio = window._ohrbobAudio;
            audio.currentTime = 240;
            audio.dispatchEvent(new Event('timeupdate'));
        }");

        await ExpectWidgetTrackAsync("Skip Episode B", timeoutMs: 20000);
        var nextStart = await Page.EvaluateAsync<double>("() => window._ohrbobAudio.currentTime");
        Assert.That(nextStart, Is.EqualTo(30), "The next episode must also start at the start marker");
    }

    [Test]
    public async Task MarkersThatDoNotFitShortEpisode_AreIgnored()
    {
        await Context.ClearCookiesAsync();
        await InstallMockAudioAsync(20);

        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Short Feed", new[]
        {
            new TestCastEpisode("Short Episode B", $"{slug}-b.mp3"),
            new TestCastEpisode("Short Episode A", $"{slug}-a.mp3")
        }));

        var station = await CreateStationAsync("Short Station", TestCasts.FeedUrl(slug), minimumEpisodes: 2);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        // The 20 s mock episode is shorter than start + endOffset, so the pair
        // must be ignored and playback starts at the beginning.
        await _factory.Services.GetRequiredService<FeedsApiService>()
            .SaveMarkersAsync(feedId, _accountId, startSeconds: 30, endOffsetSeconds: 60);

        await Page.GotoAsync(_factory.ServerAddress);
        var card = Page.Locator(".card-station", new PageLocatorOptions { HasTextString = "Short Station" }).First;
        await card.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 20000 });
        var mockDuration = await Page.EvaluateAsync<double>(
            "() => window._ohrbobAudio ? window._ohrbobAudio.duration : -1");
        Assert.That(mockDuration, Is.EqualTo(20), "The short-episode mock must report 20 seconds");
        await card.Locator(".card-station-play").ClickAsync();

        await ExpectWidgetTrackAsync("Short Episode A");
        await WaitForAudioPlayingAsync();
        await Task.Delay(500);

        var startTime = await Page.EvaluateAsync<double>("() => window._ohrbobAudio.currentTime");
        Assert.That(startTime, Is.LessThan(1), "Markers that do not fit must be ignored");
        await ExpectWidgetTrackAsync("Short Episode A");
    }

    [Test]
    public async Task LastEpisodeEndMarker_DoesNotReportPausedWhileAudioKeepsPlaying()
    {
        await Context.ClearCookiesAsync();
        await InstallMockAudioAsync();

        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Last Feed", new[]
        {
            new TestCastEpisode("Only Episode", $"{slug}-only.mp3")
        }));

        var station = await CreateStationAsync("Last Station", TestCasts.FeedUrl(slug), minimumEpisodes: 1);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        await _factory.Services.GetRequiredService<FeedsApiService>()
            .SaveMarkersAsync(feedId, _accountId, startSeconds: 30, endOffsetSeconds: 60);

        await Page.GotoAsync(_factory.ServerAddress);
        var card = Page.Locator(".card-station", new PageLocatorOptions { HasTextString = "Last Station" }).First;
        await card.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 20000 });
        await card.Locator(".card-station-play").ClickAsync();

        await ExpectWidgetTrackAsync("Only Episode");
        await WaitForAudioPlayingAsync();

        // Cross the end marker. There is no next episode, so playback must keep
        // going and the widget must not pretend it was paused.
        await Page.EvaluateAsync(@"() => {
            const audio = window._ohrbobAudio;
            audio.currentTime = 240;
            audio.dispatchEvent(new Event('timeupdate'));
        }");
        await Task.Delay(500);

        var widgetPlaying = await Page.EvaluateAsync<bool>(
            "() => document.querySelector('#ohrbob-player').isPlaying");
        var audioPaused = await Page.EvaluateAsync<bool>("() => window._ohrbobAudio.paused");
        Assert.Multiple(() =>
        {
            Assert.That(widgetPlaying, Is.True);
            Assert.That(audioPaused, Is.False);
        });
        await ExpectWidgetTrackAsync("Only Episode");
    }

    [Test]
    public async Task WaveformCache_ExpiresAfter24Hours()
    {
        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Cache Feed", new[]
        {
            new TestCastEpisode("Cache Episode", $"{slug}-cache.mp3")
        }));

        var station = await CreateStationAsync("Cache Station", TestCasts.FeedUrl(slug), minimumEpisodes: 1);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        await Page.GotoAsync($"{_factory.ServerAddress}/Feeds/Markers/{feedId}?stationId={station.Id}");
        await Expect(Page.Locator("#resolvedList")).ToBeVisibleAsync(new() { Timeout = 20000 });
        var episodeId = await Page.Locator("#resolvedList .fm-episode-item")
            .First.GetAttributeAsync("data-episode-id");
        Assert.That(episodeId, Is.Not.Null);
        var cacheKey = $"ohrbob_waveform_v1:{episodeId}";

        // A fresh entry is used: 987 s renders as 16:27 and no decode is needed.
        await Page.EvaluateAsync(
            @"(args) => localStorage.setItem(args.key, JSON.stringify({
                duration: 987,
                peaks: [0.1, 0.2],
                cachedAt: Date.now()
            }))",
            new { key = cacheKey });
        await Page.ReloadAsync();
        await Expect(Page.Locator("#fmTimeDuration")).ToHaveTextAsync("16:27", new() { Timeout = 20000 });

        // An entry older than 24 h is discarded and removed from storage, even
        // when it belongs to an episode the page never opens.
        await Page.EvaluateAsync(
            @"(args) => {
                const stale = Date.now() - 25 * 60 * 60 * 1000;
                localStorage.setItem(args.key, JSON.stringify({
                    duration: 987,
                    peaks: [0.1, 0.2],
                    cachedAt: stale
                }));
                localStorage.setItem(args.key + ':unvisited', JSON.stringify({
                    duration: 987,
                    peaks: [0.1, 0.2],
                    cachedAt: stale
                }));
            }",
            new { key = cacheKey });
        await Page.ReloadAsync();
        await Expect(Page.Locator("#fmTimeDuration")).Not.ToHaveTextAsync("16:27", new() { Timeout = 20000 });
        var stored = await Page.EvaluateAsync<string?>("(key) => localStorage.getItem(key)", cacheKey);
        var unvisited = await Page.EvaluateAsync<string?>(
            "(key) => localStorage.getItem(key + ':unvisited')", cacheKey);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Null, "An expired cache entry must be removed");
            Assert.That(unvisited, Is.Null, "Expired entries for unvisited episodes must be pruned");
        });
    }

    private async Task ExpectWidgetTrackAsync(string title, int timeoutMs = 30000)
    {
        await Expect(Page.Locator("#ohrbob-player")).ToHaveAttributeAsync(
            "track", title, new() { Timeout = timeoutMs });
    }

    private async Task ExpectWidgetNextAsync(string title, int timeoutMs = 30000)
    {
        await Expect(Page.Locator("#ohrbob-player")).ToHaveAttributeAsync(
            "next-episode", new System.Text.RegularExpressions.Regex(
                $"\"track\":\"{System.Text.RegularExpressions.Regex.Escape(title)}\""),
            new() { Timeout = timeoutMs });
    }

    private async Task WaitForAudioPlayingAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var paused = await Page.EvaluateAsync<bool>("() => window._ohrbobAudio ? window._ohrbobAudio.paused : true");
            if (!paused) return;
            await Task.Delay(100);
        }
        Assert.Fail("The mock audio element never started playing.");
    }

    private async Task InstallMockAudioAsync(int durationSeconds = 300)
    {
        var script = @"
            (() => {
                window.__mockDuration = __DURATION__;
                class MockAudio {
                    constructor() {
                        this._listeners = {};
                        this._src = '';
                        this._currentTime = 0;
                        this._duration = window.__mockDuration || 300;
                        this._volume = 1;
                        this._muted = false;
                        this._paused = true;
                        this._ended = false;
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
                        const type = event.type;
                        if (type === 'ended') { this._paused = true; this._ended = true; }
                        if (type === 'play' || type === 'playing') { this._ended = false; }
                        if (this._listeners[type]) this._listeners[type].forEach(cb => cb(event));
                        if (this['on' + type]) this['on' + type](event);
                    }
                    get src() { return this._src; }
                    set src(val) { this._src = val; this._ended = false; }
                    get currentTime() { return this._currentTime; }
                    set currentTime(val) { this._currentTime = val; }
                    get duration() { return this._duration; }
                    set duration(val) { this._duration = val; }
                    get volume() { return this._volume; }
                    set volume(val) { this._volume = val; }
                    get muted() { return this._muted; }
                    set muted(val) { this._muted = val; }
                    get paused() { return this._paused; }
                    get ended() { return this._ended; }
                    play() {
                        this._paused = false;
                        setTimeout(() => {
                            this.dispatchEvent(new Event('play'));
                            this.dispatchEvent(new Event('playing'));
                        }, 10);
                        return Promise.resolve();
                    }
                    pause() {
                        this._paused = true;
                        setTimeout(() => this.dispatchEvent(new Event('pause')), 10);
                    }
                    load() {}
                }
                window.Audio = MockAudio;
                if (!('mediaSession' in navigator)) {
                    navigator.mediaSession = {
                        metadata: null,
                        playbackState: 'none',
                        setActionHandler: function (action, callback) { if (!this._handlers) this._handlers = {}; this._handlers[action] = callback; },
                        setPositionState: function (state) { this._positionState = state; }
                    };
                }
            })();
        ";
        script = script.Replace(
            "__DURATION__",
            durationSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Page.AddInitScriptAsync(script);
    }

    [Test]
    public async Task EpisodesList_LoadsMoreInPagesOfFifty()
    {
        var slug = $"{Guid.NewGuid():N}";
        var episodes = Enumerable.Range(1, 52)
            .Select(i => new TestCastEpisode($"Paged Episode {i}", $"{slug}-{i}.mp3"))
            .ToArray();
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Paged Feed", episodes));

        var station = await CreateStationAsync("Paged Station", TestCasts.FeedUrl(slug), minimumEpisodes: 52);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        await Page.GotoAsync($"{_factory.ServerAddress}/Feeds/Markers/{feedId}?stationId={station.Id}");

        var items = Page.Locator("#resolvedList .fm-episode-item");
        await Expect(items).ToHaveCountAsync(FeedMarkersViewModel.PageSize, new() { Timeout = 30000 });

        var loadMore = Page.Locator("#fmLoadMoreEpisodes");
        await Expect(loadMore).ToBeVisibleAsync(new() { Timeout = 20000 });
        await loadMore.ScrollIntoViewIfNeededAsync();
        await loadMore.ClickAsync();

        await Expect(items).ToHaveCountAsync(52, new() { Timeout = 30000 });
        await Expect(loadMore).ToHaveCountAsync(0, new() { Timeout = 10000 });
    }

    [Test]
    public async Task MobileTabs_SwitchBetweenEpisodesAndMarkers()
    {
        await Page.SetViewportSizeAsync(900, 1000);

        var slug = $"{Guid.NewGuid():N}";
        await TestCasts.ConfigureAsync(new TestCastPodcast(slug, "Tabs Feed", new[]
        {
            new TestCastEpisode("Tabs Episode", $"{slug}-tabs.mp3")
        }));

        var station = await CreateStationAsync("Tabs Station", TestCasts.FeedUrl(slug), minimumEpisodes: 1);
        var details = await _factory.Services.GetRequiredService<StationsApiService>()
            .GetStationDetailsByIdAsync(station.Id);
        var feedId = details!.Feeds.Single(f => f.Url == TestCasts.FeedUrl(slug)).Id!;

        await Page.GotoAsync($"{_factory.ServerAddress}/Feeds/Markers/{feedId}?stationId={station.Id}");
        await Expect(Page.Locator("#fmEpisodesTab")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Expect(Page.Locator("#fmMarkersTab")).ToBeVisibleAsync();
        await Expect(Page.Locator("#fmEpisodesTab")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("is-active"));
        await Expect(Page.Locator("#fmMarkersPane")).ToHaveAttributeAsync("aria-hidden", "true");

        await Page.Locator("#fmMarkersTab").ClickAsync();
        await Expect(Page.Locator("#fmMarkersTab")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("is-active"));
        await Expect(Page.Locator("#fmMarkersPane")).ToHaveAttributeAsync("aria-hidden", "false");
        await Expect(Page.Locator("#fmEpisodesPane")).ToHaveAttributeAsync("aria-hidden", "true");

        await Page.Locator("#fmMarkersTab").PressAsync("ArrowLeft");
        await Expect(Page.Locator("#fmEpisodesTab")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("is-active"));
        await Expect(Page.Locator("#fmEpisodesPane")).ToHaveAttributeAsync("aria-hidden", "false");
        await Expect(Page.Locator("#fmMarkersPane")).ToHaveAttributeAsync("aria-hidden", "true");
    }

    private async Task<Station> CreateStationAsync(string name, string feedUrl, int minimumEpisodes)
    {
        var stations = _factory.Services.GetRequiredService<StationsApiService>();
        var station = await stations.CreateStationAsync(_accountId, new Station
        {
            AccountId = _accountId,
            Name = name,
            Feeds = new[] { feedUrl }
        });

        var profileService = _factory.Services.GetRequiredService<ProfilesApiService>();
        await profileService.AddStationToProfileAsync(_profileId, station!.Id);

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            var details = await stations.GetStationDetailsByIdAsync(station.Id);
            var count = details?.Feeds?.Sum(f => f.EpisodeCount) ?? 0;
            if (count >= minimumEpisodes) return station;
            await Task.Delay(500);
        }

        Assert.Fail($"Feed episodes were not parsed within the timeout (station {station.Id}).");
        return station;
    }
}
