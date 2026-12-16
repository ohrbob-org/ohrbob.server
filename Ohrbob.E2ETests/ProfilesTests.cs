using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using MongoDB.Driver;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;
using Ohrbob.Server.Shared.Data;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Ohrbob.E2ETests;

public class ProfilesTests : E2EPageTest
{
    private string _testAccountId = string.Empty;

    [SetUp]
    public async Task Setup()
    {
        await Context.ClearCookiesAsync();
        
        var accountService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.AccountApiService>();
        var uniqueEmail = $"profile-test-{Guid.NewGuid()}@test.com";
        var account = await accountService.CreateOrUpdateAccountAsync("E2E Profile Test", uniqueEmail, "", "Test", Guid.NewGuid().ToString());
        
        if (account != null) {
            // A Free account is limited to a single profile, which makes the multi-profile delete
            // flow unreachable. Grant Morebob so this test exercises the real delete path.
            await SetAccountTierAsync(account.Id, SubscriptionTier.Morebob);

            await accountService.CompleteOnboardingAsync(account.Id);
            var profileService = _factory.Services.GetRequiredService<Ohrbob.Web.Services.ProfilesApiService>();
            var profiles = await profileService.GetProfilesByAccountIdAsync(account.Id);
            if (profiles == null || !profiles.Any())
            {
                await profileService.CreateProfileAsync(account.Id, new Ohrbob.Server.Shared.Data.Profile { Name = "Main Profile" });
            }
        }
        
        _testAccountId = account!.Id;
        SetAccount(_testAccountId);
        
        _factory.CreateClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        await Context.CloseAsync();
        SetAccount(string.Empty);
    }

    [Test]
    public async Task Cannot_Delete_Last_Profile()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");

        var profileCards = Page.Locator(".profile-card");
        await Expect(profileCards).ToHaveCountAsync(1);

        // The editor of the last profile has no delete action.
        await Page.Locator(".profile-card__cog").First.ClickAsync();
        await Expect(Page.Locator("#profile-delete-form")).ToHaveCountAsync(0);

        // Create a second profile.
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");
        await Page.ClickAsync(".page-head__action");
        await Page.FillAsync("input[name='Name']", "Secondary Profile");
        await Page.ClickAsync("input[type='submit']");
        await Page.WaitForURLAsync("**/Profiles");
        await Expect(profileCards).ToHaveCountAsync(2);

        // Delete the second profile from its editor through the confirmation modal.
        await Page.Locator(".profile-card__cog").Last.ClickAsync();
        await Page.Locator("#profile-advanced-tab").ClickAsync();
        await Page.Locator(".profile-delete-trigger").ClickAsync();
        var confirmModal = Page.Locator("#confirmationModal");
        await Expect(confirmModal).ToBeVisibleAsync();
        await Page.ClickAsync("#confirmationModalConfirmBtn");
        await Page.WaitForURLAsync("**/Profiles");

        await Expect(profileCards).ToHaveCountAsync(1);

        // The remaining profile is the last one again and cannot be deleted.
        await Page.Locator(".profile-card__cog").First.ClickAsync();
        await Expect(Page.Locator("#profile-delete-form")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Profile_HueOffset_IsSavedAndShownInCardAndNav()
    {
        await Page.GotoAsync($"{_factory.ServerAddress}/Profiles");

        await Page.Locator(".profile-card__cog").First.ClickAsync();
        await Page.WaitForFunctionAsync("() => typeof window.__ohrbobProfileEditCleanup === 'function'");
        await Page.Locator("[data-hue-slider]").EvaluateAsync(
            "(el) => { el.value = '60'; el.dispatchEvent(new Event('input', { bubbles: true })); }");
        await Expect(Page.Locator("#profileDirtyStar")).ToBeVisibleAsync();
        await Page.Locator("a.fd-back").ClickAsync();
        await Expect(Page.Locator("#profileUnsavedModal")).ToBeVisibleAsync();
        await Page.Locator("#profileSaveChangesBtn").ClickAsync();

        await Page.WaitForURLAsync("**/Profiles");

        await HueFilter.AssertRotationAsync(Page, "#main-content .profile-avatar[data-profile-id] img", 60);
        await HueFilter.AssertRotationAsync(Page, "#profileDropdown .profile-avatar[data-profile-id] img", 60);
    }

    private static async Task SetAccountTierAsync(string accountId, SubscriptionTier tier)
    {
        // Mirrors the direct-Mongo seeding used by CompilingStationTests: the Api is a separate
        // process (Docker) whose tier config the in-process test host cannot influence, and the
        // SetTier endpoint is gated behind TIER_UPGRADE_ENABLED, so seed the account document.
        var client = new MongoClient("mongodb://localhost:27019");
        var accounts = client.GetDatabase("OhrbobData").GetCollection<Account>("AccountCollection");
        await accounts.UpdateOneAsync(a => a.Id == accountId, Builders<Account>.Update.Set(a => a.Tier, tier));
    }
}
