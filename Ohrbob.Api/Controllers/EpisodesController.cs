using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class EpisodesController : ControllerBase
{
    private readonly EpisodesService _episodesService;

    public EpisodesController(EpisodesService episodesService)
    {
        _episodesService = episodesService;
    }

    [EndpointSummary("Get episode by id")]
    [Authorize(policy: Consts.GetStationsPolicy)]
    [HttpGet("{id}")]
    public async Task<ActionResult<Episode>> GetById(string id)
    {
        var episode = await _episodesService.GetAsync(id);
        if (episode == null) return NotFound();
        return Ok(episode);
    }
}
