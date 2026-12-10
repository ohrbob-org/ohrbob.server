using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Api.Configuration;
using Ohrbob.Api.Extensions.Logger;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AccountController : ControllerBase
{
    private readonly ILogger<AccountController> _logger;
    private readonly AccountService _accountService;
    private readonly ProfilesService _profilesService;
    private readonly StationsService _stationsService;
    private readonly ListenStateService _listenStateService;
    private readonly ListeningStatsService _listeningStatsService;
    private readonly ApiKeysService _apiKeysService;
    private readonly FeedMarkersService _feedMarkersService;
    private readonly LinkGenerator _linkGenerator;

    public AccountController(
        ILogger<AccountController> logger,
        AccountService accountService,
        ProfilesService profilesService,
        StationsService stationsService,
        ListenStateService listenStateService,
        ListeningStatsService listeningStatsService,
        ApiKeysService apiKeysService,
        FeedMarkersService feedMarkersService,
        LinkGenerator linkGenerator)
    {
        _logger = logger;
        _accountService = accountService;
        _profilesService = profilesService;
        _stationsService = stationsService;
        _listenStateService = listenStateService;
        _listeningStatsService = listeningStatsService;
        _apiKeysService = apiKeysService;
        _feedMarkersService = feedMarkersService;
        _linkGenerator = linkGenerator;
    }
    
    
    [EndpointSummary("Create an account")]
    [EndpointDescription(@"Add a new account to the database and return it.

200 - Returned existing account.
201 - Created new Account.
400 - Account could not be created.
")]
    [Authorize(Policy = Consts.CreateAccountPolicy)]
    [HttpPost("create")]
    public async Task<ActionResult<Account>> CreateAccount(CreateAccountRequest request)
    {
        var existingAccount = await _accountService.FindByIdpAsync(request.IdentityProvider);
        if (existingAccount != null)
            return Ok(existingAccount);

        // Same email under a different identity provider would create a second account.
        var email = AccountService.NormalizeEmail(request.Email);
        if (!string.IsNullOrEmpty(email) && await _accountService.FindByEmailAddress(email) != null)
            return Conflict("You are already registered with another identity provider.");

        // create
        var account = new Account()
        {
            Email = email,
            Name = request.Name,
            ProfilePicture = request.ProfilePicture,
            IdentityProviders = [request.IdentityProvider],
            NeedsOnboarding = true
        };
        var result = await _accountService.CreateAsync(account);
        if(result != null)
        {
            return Created(_linkGenerator.GetUriByAction(
                HttpContext,
                action: nameof(GetAccountById),
                values: new { id = result.Id }
                ), result);
        }
        
        return BadRequest();
    }

    [EndpointSummary("Mark onboarding as complete")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpPost("id/{id}/complete-onboarding")]
    public async Task<ActionResult> CompleteOnboarding(string id)
    {
        var account = await _accountService.FindByIdAsync(id);
        if (account == null) return NotFound();

        account.NeedsOnboarding = false;
        await _accountService.UpdateAsync(account);
        return Ok();
    }
    
    [EndpointSummary("Find Account Details based on Id. ")]
    [EndpointDescription(@"200 - Found and returns the account.

404 - Account not found")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpGet("id/{id}")]
    public async Task<ActionResult<Account>> GetAccountById(string id)
    {
        var existingAccount = await _accountService.GetAsync(id);
        if (existingAccount != null)
            return Ok(existingAccount);
        return NotFound();
    }
    [EndpointSummary("Delete an account and all of its data")]
    [EndpointDescription(@"Removes the account, its profiles, stations, API keys and listening history.
References to the deleted stations are removed from other profiles. Shared feed and episode data is kept.
200 - Deleted.
404 - Account not found.")]
    [Authorize(Policy = Consts.DeleteAccountPolicy)]
    [HttpDelete("id/{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var account = await _accountService.GetAsync(id);
        if (account == null) return NotFound();

        var profiles = await _profilesService.GetByAccountIdAsync(id);
        var stations = await _stationsService.GetByAccountIdAsync(id);

        // Remove the deleted stations from other accounts' profiles.
        foreach (var station in stations)
        {
            var subscribers = await _profilesService.GetBySubscribedStationIdAsync(station.Id);
            foreach (var profile in subscribers.Where(p => p.AccountId != id))
            {
                var changed = false;
                if (profile.AllowedStationIds?.Contains(station.Id) == true)
                {
                    profile.AllowedStationIds = profile.AllowedStationIds.Where(s => s != station.Id).ToArray();
                    changed = true;
                }
                if (profile.SubscribedStationIds?.Contains(station.Id) == true)
                {
                    profile.SubscribedStationIds = profile.SubscribedStationIds.Where(s => s != station.Id).ToArray();
                    changed = true;
                }
                if (profile.LastActiveStationId == station.Id)
                {
                    profile.LastActiveStationId = null;
                    profile.LastActiveEpisodeId = null;
                    changed = true;
                }
                if (changed) await _profilesService.UpdateAsync(profile);
            }
        }

        await _listenStateService.DeleteForProfilesAndStationsAsync(
            profiles.Select(p => p.Id), stations.Select(s => s.Id));
        await _listeningStatsService.DeleteByAccountIdAsync(id);
        await _feedMarkersService.DeleteByAccountIdAsync(id);
        await _apiKeysService.DeleteByAccountIdAsync(id);
        await _stationsService.DeleteByAccountIdAsync(id);
        await _profilesService.DeleteByAccountIdAsync(id);
        await _accountService.DeleteAsync(id, hardDelete: true);

        return Ok();
    }

    [EndpointSummary("Find Account based on E-Mail. Useful to get Account Id.")]
    [EndpointDescription(@"200 - Found and returns the account.

404 - Account not found")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpGet("email/{email}")]
    public async Task<ActionResult<Account>> GetAccountByEmail(string email)
    {
        var existingAccount = await _accountService.FindByEmailAddress(email);
        if (existingAccount != null)
            return Ok(existingAccount);
        return NotFound();
    }
    
    [EndpointSummary("Add Identity Provider to Account based on Account Id")]
    [EndpointDescription(@"200 - Found Account, added Identity Provider and returns the account.

404 - Account not found

409 - Identity Provider already linked
")]
    [Authorize(Policy = Consts.AddIdpPolicy)]
    [HttpPost("idp")]
    public async Task<ActionResult<Account>> AddIdp(IdentityProviderRequest request)
    {
        var existingAccount = await _accountService.GetAsync(request.AccountId);
        if (existingAccount == null)
            return NotFound();

        var existingIdp = existingAccount.IdentityProviders.FirstOrDefault(x => x.Issuer == request.Issuer);
        if (existingIdp != null)
            return Conflict("Identity Provider already linked");
        
        existingAccount.IdentityProviders.Add(new IdpUser{Issuer = request.Issuer, UserId = request.UserId});
        var result = await _accountService.UpdateAsync(existingAccount);
        return Ok(result!);
    }
    
    [EndpointSummary("Remove Identity Provider From Account based on Account Id")]
    [EndpointDescription(@"200 - Found Account, removed Identity Provider and returns the account.

404 - Account not found

409 - Identity Provider not found
")]
    [Authorize(Policy = Consts.RemoveIdpPolicy)]
    [HttpDelete("idp")]
    public async Task<ActionResult<Account>> RemoveIdp(IdentityProviderRequest request)
    {
        var existingAccount = await _accountService.GetAsync(request.AccountId);
        if (existingAccount == null)
            return NotFound();

        var existingIdp = existingAccount.IdentityProviders.FirstOrDefault(x => x.Issuer == request.Issuer);
        if (existingIdp == null)
            return Conflict("Identity Provider not found");
        
        existingAccount.IdentityProviders.Remove(existingIdp);
        var result = await _accountService.UpdateAsync(existingAccount);
        return Ok(result!);
    }
    [EndpointSummary("Set active profile for account")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpPost("{accountId}/active-profile/{profileId}")]
    public async Task<ActionResult<Account>> SetActiveProfile(string accountId, string profileId)
    {
        // Actually, the AccountId is normally required or inferred.
        // GetAccountPolicy checks API Key or Claims. Let's just use the claim.
        
        
        // Fallback for API Key users in tests if claim isn't present
        if (string.IsNullOrEmpty(accountId) && User.Identity?.IsAuthenticated == true)
        {
            // Try to find account by IDP or whatever logic the auth uses, or just pass accountId in request.
            // Wait, we can't easily get it without passing it. Let's change the route to be explicit if needed.
        }

        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var account = await _accountService.GetAsync(accountId);
        if (account == null) return NotFound("Account not found");

        var profile = await _profilesService.GetAsync(profileId);
        if (profile == null || profile.AccountId != accountId) return NotFound("Profile not found or access denied");

        account.LastUsedProfileId = profileId;
        var updated = await _accountService.UpdateAsync(account);
        return Ok(updated);
    }

    public record SetTierRequest(string Tier);

    [EndpointSummary("Set subscription tier for account (stub, admin/API-key only)")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpPost("id/{id}/tier")]
    public async Task<ActionResult<Account>> SetTier(string id, [FromBody] SetTierRequest? request)
    {
        var account = await _accountService.GetAsync(id);
        if (account == null) return NotFound();
        // for now we do not support tier upgrades as we do not have the whole infrastructure in place.
        if(Environment.GetEnvironmentVariable("TIER_UPGRADE_ENABLED") != "true")
            return BadRequest("Tier upgrade not supported yet.");
        if (string.IsNullOrWhiteSpace(request?.Tier)) return BadRequest("Unknown tier. Use Free or Morebob.");
        if (!Enum.TryParse<SubscriptionTier>(request.Tier, true, out var tier))
            return BadRequest("Unknown tier. Use Free or Morebob.");
        account.Tier = tier;
        var updated = await _accountService.UpdateAsync(account);
        return Ok(updated);
    }

    [EndpointSummary("Get effective tier limits for account")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpGet("id/{id}/limits")]
    public async Task<ActionResult<TierLimits>> GetLimits(string id, [FromServices] SubscriptionPolicy policy)
    {
        var account = await _accountService.GetAsync(id);
        if (account == null) return NotFound();
        return Ok(policy.For(account));
    }
}
