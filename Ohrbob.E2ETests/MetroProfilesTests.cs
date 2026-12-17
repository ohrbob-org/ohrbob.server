using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using Ohrbob.E2ETests.Infrastructure;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Services;

namespace Ohrbob.E2ETests;

/// <summary>
/// Task 8 of the Metro restyle: profiles are square hairline tiles, the colour
/// picker is a row of 32 px square swatches with a 96 px preview, and the edit
/// page puts details and allowed stations in two columns.
/// Every assertion reads computed styles, not class names.
/// </summary>
public class MetroProfilesTests : E2EPageTest
{
    private string _accountId = string.Empty;
    private string _profileId = string.Empty;
    private string _stationId = string.Empty;

    public override BrowserNewContextOptions ContextOptions() => new()
    {
        IgnoreHTTPSErrors = true,
        ViewportSize = new ViewportSize { Width = 1280, Height = 900 }
    };

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();

        var accountService = _factory.Services.GetRequiredService<AccountApiService>();
        var account = await accountService.CreateOrUpdateAccountAsync(
            "Metro Profiles", $"metro-profiles-{Guid.NewGuid()}@test.com", "", "Test", Guid.NewGuid().ToString());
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

        // The edit page lists every account station. A feedless station still renders
        // the mosaic fallback, so the tile test does not depend on podcast-testcasts.
        var stations = _factory.Services.GetRequiredService<StationsApiService>();
        var station = await stations.CreateStationAsync(_accountId, new Station
        {
            AccountId = _accountId,
            Name = "Metro Profile Station",
            Feeds = Array.Empty<string>()
        });
        _stationId = station!.Id;
        await profileService.AddStationToProfileAsync(_profileId, _stationId);

        SetAccount(_accountId);
        _factory.CreateClient();
    }

    private async Task SetHueAsync(int hue) =>
        await Page.Locator("[data-hue-slider]").EvaluateAsync(
            "(el, value) => { el.value = String(value); el.dispatchEvent(new Event('input', { bubbles: true })); }",
            hue);

    [TearDown]
    public async Task TearDown()
    {
        await Context.CloseAsync();
        SetAccount(string.Empty);
    }

    [Test]
    public async Task ProfileCardsAndPickerAreMetro()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");
        var card = Page.Locator(".profile-card").First;
        await Expect(card).ToBeVisibleAsync();

        var m = await Page.EvaluateAsync<double[]>(@"() => {
            const card = document.querySelector('.profile-card');
            const avatar = card.querySelector('.profile-avatar');
            return [parseFloat(getComputedStyle(card).borderRadius),
                    parseFloat(getComputedStyle(avatar).width),
                    parseFloat(getComputedStyle(avatar).borderTopLeftRadius)];
        }");
        Assert.That(m, Is.EqualTo(new[] { 0d, 64d, 0d }));
        await Expect(card.Locator(".profile-avatar img")).ToHaveCountAsync(1);

        // The header avatar has its own 56 px square, independent of the card tile.
        var header = await Page.EvaluateAsync<double[]>(@"() => {
            const avatar = document.querySelector('#profileDropdown .profile-avatar');
            return [parseFloat(getComputedStyle(avatar).width),
                    parseFloat(getComputedStyle(avatar).height),
                    parseFloat(getComputedStyle(avatar).borderTopLeftRadius)];
        }");
        Assert.That(header, Is.EqualTo(new[] { 56d, 56d, 0d }));
        await Expect(Page.Locator("#profileDropdown .profile-avatar img")).ToHaveCountAsync(1);

        await Expect(Page.Locator(".profile-grid .profile-add")).ToBeVisibleAsync();
        await Expect(Page.Locator(".page-head__action")).ToHaveCountAsync(0);

        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Create");
        var slider = Page.Locator("[data-hue-slider]");
        await Expect(slider).ToHaveAttributeAsync("min", "-180");
        await Expect(slider).ToHaveAttributeAsync("max", "180");
        await Expect(Page.Locator("[data-hue-value]")).ToBeVisibleAsync();
    }

    [Test]
    public async Task ProfileCard_ShowsActiveStateAndActions()
    {
        await Context.AddCookiesAsync(new[]
        {
            new Cookie { Name = "Ohrbob_ActiveProfileId", Value = _profileId, Url = _factory.ServerAddress }
        });
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");

        var card = Page.Locator(".profile-card.is-active").First;
        await Expect(card).ToBeVisibleAsync();
        await Expect(card.Locator(".profile-card__token")).ToHaveCountAsync(0);
        await Expect(card.Locator(".profile-card__actions")).ToHaveCountAsync(0);
        await Expect(card.Locator(".profile-card__cog")).ToHaveCountAsync(1);

        var m = await Page.EvaluateAsync<string[]>(@"() => {
            const card = document.querySelector('.profile-card.is-active');
            const name = card.querySelector('.profile-card__name');
            const cog = card.querySelector('.profile-card__cog');
            const ghost = getComputedStyle(card, '::before');
            return [getComputedStyle(name).fontFamily, getComputedStyle(name).fontSize,
                    getComputedStyle(card).backgroundColor,
                    getComputedStyle(card).boxShadow,
                    ghost.content, ghost.fontSize, ghost.textTransform,
                    cog.getAttribute('href') ?? '',
                    String(card.querySelectorAll('.profile-card__token').length)];
        }");
        Assert.That(m[0], Does.Contain("Sulphur"), "the profile name uses the display face");
        Assert.That(m[1], Is.EqualTo("24px"), "the profile name is 24 px");
        Assert.That(m[2], Is.EqualTo("rgb(255, 255, 255)"), "the card sits on a tile surface");
        Assert.That(m[3], Does.Contain("inset"), "the active tile gets an inset ring");
        Assert.That(m[3], Does.Contain("rgb(252, 93, 0)"), "the active ring is orange");
        Assert.That(m[4], Is.EqualTo("\"active\""), "the active card carries the ghost wordmark");
        Assert.That(double.Parse(m[5].Replace("px", string.Empty), System.Globalization.CultureInfo.InvariantCulture),
            Is.GreaterThanOrEqualTo(48), "the ghost wordmark is large");
        Assert.That(m[6], Is.EqualTo("none"), "the ghost wordmark is literal lowercase");
        Assert.That(m[7], Does.Contain("/Profiles/Edit/"), "the cog opens the profile editor");
        Assert.That(m[8], Is.EqualTo("0"), "the stream token is no longer shown");
    }

    [Test]
    public async Task HueSlider_UpdatesThePortraitTint()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Edit/{_profileId}");

        var slider = Page.Locator("[data-hue-slider]");
        await Expect(slider).ToHaveAttributeAsync("min", "-180");
        await Expect(slider).ToHaveAttributeAsync("max", "180");

        await SetHueAsync(-60);
        await Expect(slider).ToHaveValueAsync("-60");
        await Expect(Page.Locator("[data-hue-value]")).ToHaveTextAsync("-60\u00b0");
        await Expect(Page.Locator("[data-color-value]")).ToHaveValueAsync(
            new System.Text.RegularExpressions.Regex("^#[0-9a-f]{6}$"));
        await HueFilter.AssertRotationAsync(Page, "[data-portrait-preview] img", -60);

        // 0 is the neutral position: the portrait keeps its own colours.
        await SetHueAsync(0);
        await Expect(Page.Locator("[data-hue-value]")).ToHaveTextAsync("0\u00b0");
        await HueFilter.AssertRotationAsync(Page, "[data-portrait-preview] img", 0);
    }

    [Test]
    public async Task ProfileForm_UsesMetroUnderlineInputs()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Create");

        await Expect(Page.Locator(".page-head .metro-title")).ToHaveTextAsync("new profile");

        var m = await Page.EvaluateAsync<string[]>(@"() => {
            const input = document.querySelector('.profile-form input[name=Name]');
            const label = document.querySelector('.profile-form label[for=Name]');
            const inputStyle = getComputedStyle(input);
            const labelStyle = getComputedStyle(label);
            return [inputStyle.borderBottomWidth, inputStyle.borderTopWidth,
                    inputStyle.borderBottomLeftRadius, inputStyle.backgroundColor,
                    labelStyle.textTransform, labelStyle.fontSize, labelStyle.fontWeight];
        }");
        Assert.That(m[0], Is.EqualTo("2px"), "fields sit on a 2 px rule");
        Assert.That(m[1], Is.EqualTo("0px"), "fields have no box border");
        Assert.That(m[2], Is.EqualTo("0px"), "fields are square");
        Assert.That(m[3], Is.EqualTo("rgb(255, 255, 255)"), "fields sit on the field surface");
        Assert.That(m[4], Is.EqualTo("lowercase"), "labels are lowercase");
        Assert.That(m[5], Is.EqualTo("13px"), "labels are 13 px");
        Assert.That(m[6], Is.EqualTo("300"), "labels are light");
    }

    [Test]
    public async Task ProfileValidationErrorIsReadableInDarkMode()
    {
        await Context.AddCookiesAsync(new[]
        {
            new Cookie { Name = "ohrbob_theme", Value = "dark", Url = _factory.ServerAddress }
        });
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Create");
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", "dark",
            new() { Timeout = 5000 });

        // Bypass the browser's required-field bubble so the server-side validation
        // message renders, then verify its dark-mode contrast.
        await Page.EvaluateAsync(@"() => {
            const form = document.querySelector('.profile-form');
            form.noValidate = true;
            form.requestSubmit();
        }");

        var error = Page.Locator("span[data-valmsg-for='Name']");
        await Expect(error).Not.ToBeEmptyAsync(new() { Timeout = 15000 });
        var m = await error.EvaluateAsync<string[]>(@"el => {
            const style = getComputedStyle(el);
            const bg = getComputedStyle(document.body).backgroundColor;
            const channels = (value) => value.match(/[\d.]+/g).slice(0, 3).map(Number);
            const luminance = ([r, g, b]) => {
                const lin = (c) => { c /= 255; return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4); };
                return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
            };
            const a = luminance(channels(style.color));
            const b = luminance(channels(bg));
            const contrast = (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
            return [style.color, contrast.toFixed(2)];
        }");
        Assert.That(m[0], Is.EqualTo("rgb(234, 134, 143)"), "validation text uses the dark danger emphasis token");
        Assert.That(double.Parse(m[1], System.Globalization.CultureInfo.InvariantCulture),
            Is.GreaterThanOrEqualTo(4.5), "the validation error meets AA contrast in dark mode");
    }

    [Test]
    public async Task Edit_UsesPanoramaTabsAndStationTiles()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Edit/{_profileId}");

        var form = Page.Locator(".profile-panorama");
        await Expect(form).ToBeVisibleAsync();

        // The editor is split into the shared panorama tabs: picture, stations, advanced.
        await Expect(Page.Locator(".panorama__tab")).ToHaveCountAsync(3);
        await Expect(Page.Locator("#profile-picture-tab")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("\\bis-active\\b"));
        await Expect(Page.Locator("#profile-advanced-pane input[name='Name']")).ToHaveCountAsync(1);

        // The picture pane uses the extra panorama width instead of tiny thumbnails.
        var portrait = await Page.EvaluateAsync<double[]>(@"() => {
            const option = document.querySelector('.profile-portrait-option');
            const preview = document.querySelector('.profile-portrait-preview');
            return [option.getBoundingClientRect().width, preview.getBoundingClientRect().width];
        }");
        Assert.That(portrait[0], Is.GreaterThanOrEqualTo(64d),
            "portrait choices are at least 64 px on desktop");
        Assert.That(portrait[1], Is.GreaterThanOrEqualTo(140d),
            "the selected portrait preview is at least 140 px on desktop");

        // Stations live in their own tab; open it before inspecting the tiles.
        await Page.Locator("#profile-stations-tab").ClickAsync();
        await Expect(Page.Locator("#profile-stations-tab")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex("\\bis-active\\b"));

        var tile = Page.Locator($".card-station--select:has(#station_{_stationId})");
        await Expect(tile).ToBeVisibleAsync();
        await Expect(tile).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\bcard-station\\b"));
        var checkbox = tile.Locator("input.btn-check");
        await Expect(checkbox).ToBeCheckedAsync();
        var label = tile.Locator("label.card-station-select__label");
        await Expect(label).ToHaveCountAsync(1);

        var stationColumns = await Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.querySelector('.profile-station-grid')).gridTemplateColumns");
        Assert.That(stationColumns.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, Is.EqualTo(2),
            "allowed station cards are two per row on desktop so they are wide enough to read");

        // btn-check + label hook: the checkbox id must match the label's for attribute.
        var hooks = await Page.EvaluateAsync<string[]>(@"() => {
            const tile = document.querySelector('.card-station--select');
            const input = tile.querySelector('input.btn-check');
            const label = tile.querySelector('label');
            return [input.id, label.getAttribute('for')];
        }");
        Assert.That(hooks[0], Is.Not.Empty);
        Assert.That(hooks[1], Is.EqualTo(hooks[0]));

        var m = await Page.EvaluateAsync<string[]>(@"() => {
            const tile = document.querySelector('.card-station--select');
            const label = tile.querySelector('label');
            const mosaic = tile.querySelector('.card-station-art');
            const check = tile.querySelector('.station-check-overlay');
            const name = tile.querySelector('.card-station-title');
            return [getComputedStyle(mosaic).display,
                    getComputedStyle(label, '::after').boxShadow,
                    getComputedStyle(check).width, getComputedStyle(check).height,
                    getComputedStyle(check).borderTopLeftRadius,
                    getComputedStyle(check).backgroundColor,
                    getComputedStyle(check).opacity,
                    getComputedStyle(name).fontFamily, getComputedStyle(name).fontSize];
        }");
        Assert.That(m[0], Is.EqualTo("grid"), "the station tile reuses the mosaic");
        Assert.That(m[1], Does.Contain("inset"), "a checked station gets an overlay ring");
        Assert.That(m[1], Does.Contain("rgb(252, 93, 0)"), "the station ring is orange");
        Assert.That(m[2], Is.EqualTo("24px"), "the check square is 24 px wide");
        Assert.That(m[3], Is.EqualTo("24px"), "the check square is 24 px tall");
        Assert.That(m[4], Is.EqualTo("0px"), "the check square is square");
        Assert.That(m[5], Is.EqualTo("rgb(252, 93, 0)"), "the check square is orange");
        Assert.That(m[6], Is.EqualTo("1"), "the check is visible for a checked station");
        Assert.That(m[7], Does.Contain("Sulphur"), "the tile title uses the display face");
        Assert.That(double.Parse(m[8].Replace("px", string.Empty)), Is.GreaterThanOrEqualTo(18),
            "the tile title is at least 18 px");
    }

    [Test]
    public async Task Edit_ShowsDirtyAsterisk_AndSaveOnLeaveContinuesToDestination()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Edit/{_profileId}");

        await Expect(Page.Locator("#profileEditTitle")).ToHaveTextAsync("edit profile");
        await Expect(Page.Locator("#profileDirtyStar")).ToBeHiddenAsync();
        await Expect(Page.Locator("a.fd-back")).ToContainTextAsync("profiles");

        var portrait = Page.Locator(".profile-portrait-option:not(.is-selected)").First;
        await Expect(portrait).ToBeVisibleAsync();
        var portraitKey = await portrait.GetAttributeAsync("data-portrait");
        Assert.That(portraitKey, Is.Not.Null.And.Not.Empty);
        await portrait.ClickAsync();
        await Expect(Page.Locator("[data-portrait-value]")).ToHaveValueAsync(portraitKey!);

        await Expect(Page.Locator("#profileDirtyStar")).ToBeVisibleAsync();
        await Expect(Page.Locator("#profileEditTitle")).ToHaveTextAsync("edit profile*");

        // Leaving while dirty asks first and keeps the editor on screen.
        await Page.Locator(".app-nav-link", new() { HasTextString = "Discover" }).ClickAsync();
        var modal = Page.Locator("#profileUnsavedModal");
        await Expect(modal).ToBeVisibleAsync();
        Assert.That(Page.Url, Does.Contain($"/Profiles/Edit/{_profileId}"));

        // Cancel keeps the edit page and its dirty state.
        await modal.Locator(".btn-secondary").ClickAsync();
        await Expect(modal).Not.ToBeVisibleAsync();
        await Expect(Page.Locator("#profileEditTitle")).ToHaveTextAsync("edit profile*");

        // Saving continues to the destination the user clicked.
        await Page.Locator(".app-nav-link", new() { HasTextString = "Discover" }).ClickAsync();
        await Expect(modal).ToBeVisibleAsync();
        await Page.Locator("#profileSaveChangesBtn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/Discover"),
            new() { Timeout = 10000 });

        var saved = await _factory.Services.GetRequiredService<ProfilesApiService>().GetProfileByIdAsync(_profileId);
        Assert.That(saved, Is.Not.Null);
        Assert.That(saved!.Portrait, Is.EqualTo(portraitKey));
        Assert.That(saved.AllowedStationIds, Does.Contain(_stationId),
            "saving a portrait must not clear allowed stations");
    }

    [Test]
    public async Task Edit_BrowserBackWhileDirtyShowsSaveDiscardModal()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");
        await Page.Locator(".profile-card__cog").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(
            new System.Text.RegularExpressions.Regex($"/Profiles/Edit/{_profileId}"));
        await Page.WaitForFunctionAsync("() => typeof window.__ohrbobProfileEditCleanup === 'function'");

        var portrait = Page.Locator(".profile-portrait-option:not(.is-selected)").First;
        await Expect(portrait).ToBeVisibleAsync();
        await portrait.ClickAsync();
        await Expect(Page.Locator("#profileDirtyStar")).ToBeVisibleAsync();

        await Page.EvaluateAsync("() => history.back()");
        var modal = Page.Locator("#profileUnsavedModal");
        await Expect(modal).ToBeVisibleAsync(new() { Timeout = 5000 });
        Assert.That(Page.Url, Does.Contain($"/Profiles/Edit/{_profileId}"));

        await Page.Locator("#profileDiscardChangesBtn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/Profiles$"),
            new() { Timeout = 10000 });
    }

    [Test]
    public async Task Edit_DiscardOnLeaveKeepsOriginalProfile()
    {
        var profileService = _factory.Services.GetRequiredService<ProfilesApiService>();
        var original = await profileService.GetProfileByIdAsync(_profileId);
        Assert.That(original, Is.Not.Null);

        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Edit/{_profileId}");
        var portrait = Page.Locator(".profile-portrait-option:not(.is-selected)").First;
        await Expect(portrait).ToBeVisibleAsync();
        await portrait.ClickAsync();
        await Expect(Page.Locator("#profileDirtyStar")).ToBeVisibleAsync();

        await Page.Locator("a.fd-back").ClickAsync();
        var modal = Page.Locator("#profileUnsavedModal");
        await Expect(modal).ToBeVisibleAsync();
        await Page.Locator("#profileDiscardChangesBtn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/Profiles$"),
            new() { Timeout = 10000 });

        var after = await profileService.GetProfileByIdAsync(_profileId);
        Assert.That(after, Is.Not.Null);
        Assert.That(after!.Portrait, Is.EqualTo(original!.Portrait));
        Assert.That(after.AllowedStationIds, Does.Contain(_stationId));
    }

    [Test]
    public async Task Profiles_Fit390WithoutPageOverflow()
    {
        await Page.SetViewportSizeAsync(390, 844);
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");

        await Expect(Page.Locator(".profile-card").First).ToBeVisibleAsync(new() { Timeout = 15000 });

        var profilePage = await Page.EvaluateAsync<string[]>(@"() => {
            const card = document.querySelector('.profile-card');
            const grid = document.querySelector('.profile-grid');
            return [document.documentElement.scrollWidth.toString(),
                    window.innerWidth.toString(),
                    getComputedStyle(grid).gridTemplateColumns,
                    card.getBoundingClientRect().right.toString()];
        }");
        Assert.That(int.Parse(profilePage[0]), Is.LessThanOrEqualTo(int.Parse(profilePage[1]) + 1),
            "the profile page does not scroll sideways at 390 px");
        Assert.That(profilePage[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, Is.EqualTo(1),
            "profile cards stack in one column at 390 px");
        Assert.That(double.Parse(profilePage[3]), Is.LessThanOrEqualTo(double.Parse(profilePage[1])),
            "the profile card stays inside the viewport");

        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles/Edit/{_profileId}");
        await Expect(Page.Locator(".profile-panorama")).ToBeVisibleAsync();

        var editPage = await Page.EvaluateAsync<string[]>(@"() => {
            return [document.documentElement.scrollWidth.toString(),
                    window.innerWidth.toString(),
                    document.querySelectorAll('.panorama__tab').length.toString()];
        }");
        Assert.That(int.Parse(editPage[0]), Is.LessThanOrEqualTo(int.Parse(editPage[1]) + 1),
            "the edit page does not scroll sideways at 390 px");
        Assert.That(int.Parse(editPage[2]), Is.EqualTo(3),
            "the edit page exposes the three panorama sections at 390 px");
    }
}
