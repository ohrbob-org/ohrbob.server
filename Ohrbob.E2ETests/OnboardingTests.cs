using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Ohrbob.E2ETests;

public class OnboardingTests : E2EPageTest
{
    private string _testAccountId = string.Empty;

    public override BrowserNewContextOptions ContextOptions()
    {
        return new BrowserNewContextOptions
        {
            IgnoreHTTPSErrors = true
        };
    }

    [SetUp]
    public async Task Setup()
    {
        
        // Use the injected AccountApiService to create a fresh user in the running backend
        var accountService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.AccountApiService>();
        var uniqueEmail = $"onboard-{Guid.NewGuid()}@test.com";
        var account = await accountService.CreateOrUpdateAccountAsync("E2E Onboarding Test", uniqueEmail, "", "Test", Guid.NewGuid().ToString());
        
        _testAccountId = account!.Id;
        SetAccount(_testAccountId);
    }

    [TearDown]
    public void TearDown()
    {
    }

    [Test]
    public async Task LoginPageHeaderAlignsWithTheLandingPage()
    {
        SignOut();
        try
        {
            await Page.SetViewportSizeAsync(1440, 900);
            await Page.GotoAsync(_factory.ServerAddress);

            var landingLogin = Page.Locator(".app-header a", new() { HasTextString = "Login" });
            await Expect(landingLogin).ToBeVisibleAsync(new() { Timeout = 15000 });
            var landingBox = await landingLogin.BoundingBoxAsync();
            Assert.That(landingBox, Is.Not.Null);

            await Page.GotoAsync($"{_factory.ServerAddress}/Home/Login");
            var loginHeader = Page.Locator(".app-header a", new() { HasTextString = "Login" });
            await Expect(loginHeader).ToBeVisibleAsync(new() { Timeout = 15000 });
            var loginBox = await loginHeader.BoundingBoxAsync();
            Assert.That(loginBox, Is.Not.Null);

            Assert.That(
                loginBox!.X + loginBox.Width,
                Is.EqualTo(landingBox!.X + landingBox.Width).Within(1.0),
                "the login page header must line up with the landing page header");
        }
        finally
        {
            SignIn();
        }
    }

    private async Task<double[]> MeasureOnboardingColumnsAsync()
    {
        return await Page.EvaluateAsync<double[]>(@"() => {
            const page = document.querySelector('.onboarding-page');
            const style = getComputedStyle(page);
            const content = page.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
            const brand = document.querySelector('.minimal-brandline__inner');
            return [content, brand ? brand.clientWidth : 0];
        }");
    }

    [Test]
    public async Task CompleteOnboarding_CreatesProfileAndStation()
    {
        Page.Request += (_, request) => Console.WriteLine($"[Playwright Request] {request.Method} {request.Url}");
        Page.Response += (_, response) => Console.WriteLine($"[Playwright Response] {response.Status} {response.Url}");
        Page.Console += (_, msg) => Console.WriteLine($"BROWSER CONSOLE: {msg.Text}");
        Page.PageError += (_, msg) => Console.WriteLine($"BROWSER ERROR: {msg}");

        // Go to root, should redirect to /Onboarding
        await Page.GotoAsync(_factory.ServerAddress);

        // We should be on the Onboarding Welcome page
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to Ohrbob!");

        // Auth/onboarding content uses the landing page's 1320 px column.
        await Page.SetViewportSizeAsync(1440, 900);
        var welcomeColumns = await MeasureOnboardingColumnsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(welcomeColumns[0], Is.EqualTo(1320).Within(2), "onboarding page column");
            Assert.That(welcomeColumns[1], Is.EqualTo(1320).Within(2), "minimal brandline column");
        });

        var onboarding = await Page.EvaluateAsync<double[]>(@"() => {
            const c = document.querySelector('.onboarding-card');
            return [parseFloat(getComputedStyle(c).borderRadius), parseFloat(getComputedStyle(c).borderTopWidth)];
        }");
        Assert.That(onboarding[0], Is.EqualTo(0), "onboarding card must be square");
        Assert.That(onboarding[1], Is.EqualTo(7), "onboarding card keeps the orange accent bar");
        await Expect(Page.Locator(".onboarding-page.metro-night")).ToHaveCountAsync(1);

        // Step 1: Create Profile
        await Page.FillAsync("input[name='profileName']", "My E2E Profile");
        await Page.CheckAsync("input[name='acceptTerms']");
        await Page.ClickAsync("button[type='submit']");

        // Step 2: Create Station
        await Expect(Page.Locator("h2")).ToContainTextAsync("Create Your First Station");
        var stationColumns = await MeasureOnboardingColumnsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(stationColumns[0], Is.EqualTo(1320).Within(2), "station step column");
            Assert.That(stationColumns[1], Is.EqualTo(1320).Within(2), "station brandline column");
        });
        // The onboarding flow navigates full-page: the minimal chrome must not be
        // swapped into itself by a boosted form post.
        await Expect(Page.Locator(".minimal-brandline")).ToHaveCountAsync(1);
        await Expect(Page.Locator("body.metro-night")).ToHaveCountAsync(1);
        await Page.FillAsync("input[name='stationName']", "History");
        await Page.ClickAsync("button[type='submit']");

        // Step 3: Add Feeds
        await Expect(Page.Locator("h2")).ToContainTextAsync("Fill \"History\"");
        var feedsColumns = await MeasureOnboardingColumnsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(feedsColumns[0], Is.EqualTo(1320).Within(2), "feeds step column");
            Assert.That(feedsColumns[1], Is.EqualTo(1320).Within(2), "feeds brandline column");
        });

        // The minimal night chrome (brandline, footer, finish bar) must stay dark
        // so the white logo remains visible, even when the browser theme is light.
        var chrome = await Page.EvaluateAsync<double[]>(@"() => {
            const rgb = selector => {
                const parts = getComputedStyle(document.querySelector(selector)).backgroundColor.match(/\d+/g).map(Number);
                return parts[0] + parts[1] + parts[2];
            };
            const logo = document.querySelector('.minimal-brandline img');
            return [rgb('.minimal-brandline'), rgb('.minimal-footer'), rgb('.onboarding-finishbar'), logo ? logo.naturalWidth : 0];
        }");
        Assert.Multiple(() =>
        {
            Assert.That(chrome[0], Is.LessThan(150), "brandline must be dark");
            Assert.That(chrome[1], Is.LessThan(150), "minimal footer must be dark");
            Assert.That(chrome[2], Is.LessThan(150), "onboarding finish bar must be dark");
            Assert.That(chrome[3], Is.GreaterThan(0), "brandline logo must load");
        });

        // The minimal brandline uses the full colour logo and split-colour wordmark.
        await Expect(Page.Locator(".minimal-brandline .ohrbob-logo-icon img"))
            .ToHaveAttributeAsync("src", "/images/ohrbob-logo.svg");
        var wordmarkColors = await Page.EvaluateAsync<string[]>(@"() => [
            getComputedStyle(document.querySelector('.minimal-brandline .char-1')).color,
            getComputedStyle(document.querySelector('.minimal-brandline .char-3')).color
        ]");
        Assert.Multiple(() =>
        {
            Assert.That(wordmarkColors[0], Is.EqualTo("rgb(255, 255, 255)"), "wordmark default letters are white");
            Assert.That(wordmarkColors[1], Is.EqualTo("rgb(255, 154, 0)"), "wordmark accent letters are orange");
        });

        // Podcasts must be picked manually: no automatic preselection based on station name.
        var finishBtn = Page.Locator("#finish-form button[type='submit']");
        await Expect(finishBtn).ToBeVisibleAsync();
        await Expect(finishBtn).ToBeDisabledAsync();
        await Expect(Page.Locator(".add-feed-btn")).ToHaveCountAsync(0);

        // Search for podcasts manually. Wait for results to appear.
        await Page.Locator("input[name='query']").PressSequentiallyAsync("History");
        var addFeedBtn = Page.Locator(".add-feed-btn").First;
        await addFeedBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 });

        // The search results htmx swap must not drop the night body class / chrome.
        await Expect(Page.Locator("body.metro-night")).ToHaveCountAsync(1);
        var chromeAfterSearch = await Page.EvaluateAsync<double[]>(@"() => {
            const rgb = selector => {
                const parts = getComputedStyle(document.querySelector(selector)).backgroundColor.match(/\d+/g).map(Number);
                return parts[0] + parts[1] + parts[2];
            };
            return [rgb('.minimal-brandline'), rgb('.minimal-footer'), rgb('.onboarding-finishbar')];
        }");
        Assert.That(chromeAfterSearch, Is.All.LessThan(150),
            "minimal night chrome must stay dark after the search swap");
        
        // Click the first feed to add it
        await addFeedBtn.ClickAsync();

        // The finish button becomes enabled once at least one podcast is selected.
        await Expect(finishBtn).ToBeEnabledAsync();

        var finishColumn = await Page.EvaluateAsync<double>(@"() => {
            const inner = document.querySelector('.onboarding-finishbar__inner');
            const style = getComputedStyle(inner);
            return inner.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
        }");
        Assert.That(finishColumn, Is.EqualTo(1320).Within(2), "finish bar column");

        // At phone width the fixed finish bar must not cover the minimal footer.
        await Page.SetViewportSizeAsync(390, 844);
        var phoneLayout = await Page.EvaluateAsync<double[]>(@"() => {
            document.documentElement.style.scrollBehavior = 'auto';
            window.scrollTo(0, document.body.scrollHeight);
            const bar = document.getElementById('finish-bar').getBoundingClientRect();
            const footer = document.querySelector('.minimal-footer__inner').getBoundingClientRect();
            const overflow = document.documentElement.scrollWidth > document.documentElement.clientWidth + 1;
            return [footer.bottom - bar.top, overflow ? 1 : 0];
        }");
        Assert.That(phoneLayout[0], Is.LessThanOrEqualTo(0),
            "the finish bar must leave the minimal footer visible");
        Assert.That(phoneLayout[1], Is.EqualTo(0), "onboarding must not scroll sideways at 390 px");

        await finishBtn.ClickAsync();

        // After finish, we should end up on Home/Index, which renders the station grid.
        await Expect(Page.Locator(".page-head .metro-title")).ToContainTextAsync("listen", new() { Timeout = 15000 });

        // Assert Profile is selected
        var profileDropdown = Page.Locator("#profileDropdown");
        await Expect(profileDropdown).ToHaveAttributeAsync("title", "My E2E Profile");

        // Assert Station is displayed
        var stationCard = Page.Locator(".card-station-title");
        await Expect(stationCard).ToContainTextAsync("History");
    }

    [Test]
    public async Task AbortAndRetryOnboarding_DoesNotCreateDuplicateProfile()
    {
        // Fresh account -> root redirects to the onboarding welcome page.
        await Page.GotoAsync(_factory.ServerAddress);
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to Ohrbob!");

        // Step 1, first attempt: create the profile, then abandon the flow.
        await Page.FillAsync("input[name='profileName']", "Retry Profile");
        await Page.CheckAsync("input[name='acceptTerms']");
        await Page.ClickAsync("button[type='submit']");
        await Expect(Page.Locator("h2")).ToContainTextAsync("Create Your First Station");

        // Abort: go back to the onboarding start (account still needs onboarding).
        await Page.GotoAsync($"{_factory.ServerAddress}/Onboarding");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to Ohrbob!");

        // Retry step 1 with a different name; the existing profile must be reused.
        await Page.FillAsync("input[name='profileName']", "Retry Profile Again");
        await Page.CheckAsync("input[name='acceptTerms']");
        await Page.ClickAsync("button[type='submit']");
        await Expect(Page.Locator("h2")).ToContainTextAsync("Create Your First Station");

        var profilesService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.ProfilesApiService>();
        var profiles = await profilesService.GetProfilesByAccountIdAsync(_testAccountId);
        Assert.That(profiles, Has.Count.EqualTo(1), "Retrying onboarding must not create duplicate profiles.");
    }
}
