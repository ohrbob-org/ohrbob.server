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
    private readonly RewindApiService _rewind;

    public RewindController(AccountApiService accounts, RewindApiService rewind)
    {
        _accounts = accounts;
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

        var topProfile = stats.Profiles.FirstOrDefault();
        var accent = !string.IsNullOrEmpty(topProfile?.Color) && ProfileColors.IsValid(topProfile.Color)
            ? topProfile.Color
            : ProfileColors.Palette[(accountId.GetHashCode() & int.MaxValue) % ProfileColors.Palette.Length];

        var model = new RewindViewModel
        {
            AccountName = account.Name,
            Stats = stats,
            TopProfile = topProfile,
            AccentColor = accent
        };

        return View(model);
    }
}
