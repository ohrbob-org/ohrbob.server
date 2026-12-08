using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ohrbob.Web.Controllers;

/// <summary>
/// Reference pages for shared UI components. They are only reachable when
/// <c>ComponentsControllerEnabled=true</c>; otherwise every action returns 404,
/// so production deployments do not expose them.
/// </summary>
[AllowAnonymous]
[Route("Components")]
public class ComponentsController : Controller
{
    private readonly IConfiguration _configuration;

    public ComponentsController(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    private bool Enabled => _configuration.GetValue<bool>("ComponentsControllerEnabled");

    [HttpGet("")]
    public IActionResult Index() => Enabled ? View() : NotFound();

    [HttpGet("Panorama")]
    public IActionResult Panorama() => Enabled ? View() : NotFound();

    [HttpGet("StationCard")]
    public IActionResult StationCard() => Enabled ? View() : NotFound();

    [HttpGet("PlaylistEntry")]
    public IActionResult PlaylistEntry() => Enabled ? View() : NotFound();

    [HttpGet("StationFeed")]
    public IActionResult StationFeed() => Enabled ? View() : NotFound();

    [HttpGet("DiscoverFeed")]
    public IActionResult DiscoverFeed() => Enabled ? View() : NotFound();
}
