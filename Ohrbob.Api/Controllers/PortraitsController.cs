using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Controllers;

/// <summary>
/// The portrait catalogue published by Ohrbob.Web. The web discovers the actual
/// files in its portraits folder at startup and pushes the list here; the player
/// reads it to build absolute URLs for devices.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class PortraitsController : ControllerBase
{
    private readonly PortraitCatalogueService _catalogue;

    public PortraitsController(PortraitCatalogueService catalogue)
    {
        _catalogue = catalogue;
    }

    [EndpointSummary("Get the published portrait catalogue")]
    [Authorize(Policy = Consts.GetScalarPolicy)]
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        return Ok(new PortraitCatalogueResponse(await _catalogue.GetAsync()));
    }

    [EndpointSummary("Replace the portrait catalogue")]
    [Authorize(Policy = Consts.CreateAccountPolicy)]
    [HttpPut]
    public async Task<IActionResult> Put([FromBody] PortraitCatalogueRequest request)
    {
        return Ok(new PortraitCatalogueResponse(await _catalogue.ReplaceAsync(request.Portraits)));
    }
}
