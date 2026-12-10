using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Controllers;

[Authorize]
public class RewindController : Controller
{
    private readonly AccountApiService _accounts;
    private readonly ProfilesApiService _profiles;
    private readonly StationsApiService _stations;
    private readonly RewindApiService _rewind;

    public RewindController(
        AccountApiService accounts,
        ProfilesApiService profiles,
        StationsApiService stations,
        RewindApiService rewind)
    {
        _accounts = accounts;
        _profiles = profiles;
        _stations = stations;
        _rewind = rewind;
    }

    private string? GetAccountId() => User.FindFirst(Consts.OhrbobAccountIdClaim)?.Value;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var account = await _accounts.GetAccountAsync(accountId);
        if (account == null) return NotFound();

        var stats = await _rewind.GetRewindAsync(accountId);
        if (stats == null) return NotFound();

        var profiles = await _profiles.GetProfilesByAccountIdAsync(accountId) ?? new List<Profile>();
        var activeProfile = ResolveActiveProfile(account, profiles);

        var topProfile = stats.Profiles.FirstOrDefault();

        StationCardViewModel? favoriteStationCard = null;
        if (stats.FavoriteStation is { } favoriteStation)
        {
            var details = await _stations.GetStationDetailsByIdAsync(
                favoriteStation.StationId, activeProfile?.Id);
            if (details != null)
            {
                favoriteStationCard = new StationCardViewModel
                {
                    Station = details,
                    IsSubscribed = !favoriteStation.IsOwned
                };
            }
        }

        var model = new RewindViewModel
        {
            AccountName = account.Name,
            ActiveProfileName = activeProfile?.Name ?? account.Name,
            Stats = stats,
            TopProfile = topProfile,
            // The Rewind wears the active profile's colour: the stored portrait
            // top-left pixel with that profile's hue shift applied.
            AccentColor = ProfileColors.Resolve(activeProfile),
            ActiveProfileHue = activeProfile?.HueOffset ?? 0,
            FavoriteStationCard = favoriteStationCard
        };

        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> StoreAccent([FromBody] StoreRewindAccentRequest request)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Color) || !ProfileColors.IsValid(request.Color))
            return BadRequest();

        var account = await _accounts.GetAccountAsync(accountId);
        if (account == null) return NotFound();

        var profiles = await _profiles.GetProfilesByAccountIdAsync(accountId) ?? new List<Profile>();
        var activeProfile = ResolveActiveProfile(account, profiles);
        if (activeProfile == null) return Forbid();

        // The portrait pixel is the source of truth; the Rewind heals profiles
        // whose stored colour predates the current portrait.
        activeProfile.Color = request.Color;
        await _profiles.UpdateProfileAsync(activeProfile);
        return NoContent();
    }

    /// <summary>
    /// Mirrors the profile switcher: the active-profile cookie wins, then the
    /// account's last used profile, then the first profile.
    /// </summary>
    private Profile? ResolveActiveProfile(Account account, IReadOnlyList<Profile> profiles)
    {
        if (profiles.Count == 0) return null;

        var activeId = Request.Cookies["Ohrbob_ActiveProfileId"];
        if (!string.IsNullOrEmpty(activeId))
        {
            var fromCookie = profiles.FirstOrDefault(p => p.Id == activeId);
            if (fromCookie != null) return fromCookie;
        }

        if (!string.IsNullOrEmpty(account.LastUsedProfileId))
        {
            var lastUsed = profiles.FirstOrDefault(p => p.Id == account.LastUsedProfileId);
            if (lastUsed != null) return lastUsed;
        }

        return profiles[0];
    }
}

public class StoreRewindAccentRequest
{
    public string Color { get; set; } = string.Empty;
}
