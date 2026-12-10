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
    private readonly RewindApiService _rewind;

    public RewindController(AccountApiService accounts, ProfilesApiService profiles, RewindApiService rewind)
    {
        _accounts = accounts;
        _profiles = profiles;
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
        var model = new RewindViewModel
        {
            AccountName = account.Name,
            Stats = stats,
            TopProfile = topProfile,
            // The Rewind wears the active profile's colour: the stored portrait
            // top-left pixel with that profile's hue shift applied.
            AccentColor = ProfileColors.Resolve(activeProfile)
        };

        return View(model);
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
