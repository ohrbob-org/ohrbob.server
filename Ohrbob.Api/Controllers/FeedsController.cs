using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FeedsController : ControllerBase
{
    private readonly FeedsService _feedsService;
    private readonly FeedUpdateService _feedUpdateService;
    private readonly EpisodesService _episodesService;
    private readonly FeedMarkersService _markersService;

    public FeedsController(
        FeedsService feedsService,
        FeedUpdateService feedUpdateService,
        EpisodesService episodesService,
        FeedMarkersService markersService)
    {
        _feedsService = feedsService;
        _feedUpdateService = feedUpdateService;
        _episodesService = episodesService;
        _markersService = markersService;
    }

    [EndpointSummary("Get all feeds")]
    [EndpointDescription("Returns every feed that has been added to a station. Used by Discover recommendations.")]
    [Authorize(policy: Consts.GetStationsPolicy)]
    [HttpGet]
    public async Task<ActionResult<List<Feed>>> GetAll()
    {
        return Ok(await _feedsService.GetAllAsync());
    }

    [EndpointSummary("Get feed by id")]
    [Authorize(policy: Consts.GetStationsPolicy)]
    [HttpGet("{id}")]
    public async Task<ActionResult<Feed>> GetById(string id)
    {
        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();
        return Ok(feed);
    }

    [EndpointSummary("Get episodes of a feed")]
    [EndpointDescription("Returns the feed's episodes, newest published first.")]
    [Authorize(policy: Consts.GetStationsPolicy)]
    [HttpGet("{id}/episodes")]
    public async Task<ActionResult<List<Episode>>> GetEpisodes(string id)
    {
        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();

        var episodes = await _episodesService.FindByFeedIdAsync(id);
        return Ok(episodes
            .Where(e => e.DeletedAt == null)
            .OrderByDescending(e => e.PublishedAt ?? DateTime.MinValue)
            .ToList());
    }

    [EndpointSummary("Get the caller's effective feed markers")]
    [EndpointDescription("Returns the account's own marker pair when it has one, otherwise the feed's averaged suggestion.")]
    [Authorize(policy: Consts.GetStationsPolicy)]
    [HttpGet("{id}/markers")]
    public async Task<ActionResult<FeedMarkersDto>> GetMarkers(string id, [FromQuery] string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return BadRequest("accountId is required.");
        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();

        return Ok(await _markersService.GetAsync(feed.Id, feed.Url, accountId));
    }

    [EndpointSummary("Save a feed marker pair for an account")]
    [Authorize(policy: Consts.UpdateStationPolicy)]
    [HttpPut("{id}/markers")]
    public async Task<ActionResult<FeedMarkersDto>> SaveMarkers(
        string id,
        [FromQuery] string? accountId,
        [FromBody] SaveFeedMarkersRequest request)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return BadRequest("accountId is required.");
        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();

        try
        {
            return Ok(await _markersService.SaveAsync(
                feed.Id, feed.Url, accountId, request.StartSeconds, request.EndOffsetSeconds));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [EndpointSummary("Clear an account's feed marker override")]
    [EndpointDescription("The feed's averaged suggestion becomes effective again.")]
    [Authorize(policy: Consts.UpdateStationPolicy)]
    [HttpDelete("{id}/markers")]
    public async Task<ActionResult<FeedMarkersDto>> ClearMarkers(string id, [FromQuery] string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return BadRequest("accountId is required.");
        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();

        return Ok(await _markersService.ClearOverrideAsync(feed.Id, feed.Url, accountId));
    }

    [EndpointSummary("Refresh a feed now")]
    [EndpointDescription("Fetches the feed immediately, updates its metadata and episodes, and reschedules its next automatic refresh. Returns the refreshed feed's stats.")]
    [Authorize(policy: Consts.UpdateStationPolicy)]
    [HttpPost("{id}/refresh")]
    public async Task<ActionResult<FeedRefreshResultDto>> Refresh(string id)
    {
        var outcome = await _feedUpdateService.RefreshAsync(id, trigger: RefreshTrigger.Manual);
        if (outcome == null) return NotFound();

        if (!outcome.Success)
        {
            return Problem(
                title: "Feed could not be refreshed",
                detail: outcome.Error,
                statusCode: StatusCodes.Status502BadGateway);
        }

        var feed = await _feedsService.GetAsync(id);
        if (feed == null) return NotFound();

        return Ok(new FeedRefreshResultDto
        {
            Id = feed.Id,
            Url = feed.Url,
            Title = feed.Title,
            EpisodeCount = outcome.EpisodeCount,
            LastUpdated = feed.LastUpdated,
            NextUpdateAt = feed.NextUpdateAt
        });
    }
}
