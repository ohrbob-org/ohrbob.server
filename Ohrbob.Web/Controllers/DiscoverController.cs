using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Web.Controllers;

public class AddFeedRequest
{
    public string FeedUrl { get; set; } = string.Empty;
    public string FeedTitle { get; set; } = string.Empty;
    public List<string> StationIds { get; set; } = new();
    public bool CreateNewStation { get; set; }
    public string? NewStationName { get; set; }
}

public class RemoveFeedRequest
{
    public string FeedUrl { get; set; } = string.Empty;
    public string StationId { get; set; } = string.Empty;
}

[Authorize]
public class DiscoverController : Controller
{
    private readonly PodcastIndexApiService _podcastIndexApi;
    private readonly StationsApiService _stationsService;
    private readonly ProfilesApiService _profilesService;
    private readonly RecommendationService _recommendationService;

    public DiscoverController(PodcastIndexApiService podcastIndexApi, StationsApiService stationsService, ProfilesApiService profilesService, RecommendationService recommendationService)
    {
        _podcastIndexApi = podcastIndexApi;
        _stationsService = stationsService;
        _profilesService = profilesService;
        _recommendationService = recommendationService;
    }

    private string? GetAccountId() => User.FindFirst(Consts.OhrbobAccountIdClaim)?.Value;

    public async Task<IActionResult> Index(string? q)
    {
        ViewBag.Query = q;
        if (!string.IsNullOrWhiteSpace(q))
        {
            ViewBag.SearchResults = await _podcastIndexApi.SearchAsync(q);
        }

        ViewBag.CategoryRoster = await _recommendationService.GetCategoryRosterAsync();

        var accountId = GetAccountId();
        ViewBag.Stations = accountId != null
            ? await _stationsService.GetStationsByAccountIdAsync(accountId) ?? new List<Ohrbob.Server.Shared.Requests.StationWithFeedsDto>()
            : new List<Ohrbob.Server.Shared.Requests.StationWithFeedsDto>();

        return View(await _recommendationService.BuildLanesAsync());
    }

    [HttpGet]
    public async Task<IActionResult> Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Content(""); 
        }

        var results = await _podcastIndexApi.SearchAsync(query);

        return PartialView("_SearchResults", results);
    }

    [HttpGet]
    public async Task<IActionResult> Feed(
        string url,
        string? title,
        string? author,
        string? image,
        string? description)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var feedUri) ||
            (feedUri.Scheme != Uri.UriSchemeHttp && feedUri.Scheme != Uri.UriSchemeHttps))
        {
            return RedirectToAction(nameof(Index));
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var feedTask = _podcastIndexApi.GetFeedByUrlAsync(url, timeout.Token);
        var episodesTask = _podcastIndexApi.GetEpisodesByFeedUrlAsync(url, 20, timeout.Token);

        var accountId = GetAccountId();
        var stationsTask = accountId != null
            ? _stationsService.GetStationsByAccountIdAsync(accountId)
            : Task.FromResult<List<Ohrbob.Server.Shared.Requests.StationWithFeedsDto>?>(null);

        await Task.WhenAll(feedTask, episodesTask, stationsTask);

        var model = FeedDetailsViewModel.Create(
            url,
            await feedTask,
            await episodesTask,
            title,
            image,
            author,
            description);

        ViewBag.Stations = await stationsTask;
        ViewData["Title"] = model.Title;
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> RemoveFeed([FromBody] RemoveFeedRequest request)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Unauthorized();

        if (string.IsNullOrEmpty(request.FeedUrl) || string.IsNullOrEmpty(request.StationId))
        {
            return StatusCode(422, "Invalid podcast data.");
        }

        var station = await _stationsService.GetStationByIdAsync(request.StationId);
        if (station == null || station.AccountId != accountId)
        {
            return StatusCode(404, "Station not found.");
        }

        station.Feeds = (station.Feeds ?? Array.Empty<string>())
            .Where(f => !string.Equals(f, request.FeedUrl, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (station.Schedule?.Feeds != null)
        {
            station.Schedule.Feeds.RemoveAll(f =>
                string.Equals(f.Url, request.FeedUrl, StringComparison.OrdinalIgnoreCase));
        }

        await _stationsService.UpdateStationAsync(station);

        var payload = new { showToast = new { message = $"Removed podcast from: {station.Name}", type = "success" } };
        Response.Headers["HX-Trigger"] = System.Text.Json.JsonSerializer.Serialize(payload);
        return StatusCode(204);
    }

    [HttpPost]
    public async Task<IActionResult> AddFeed([FromBody] AddFeedRequest request)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Unauthorized();

        if (string.IsNullOrEmpty(request.FeedUrl) || string.IsNullOrEmpty(request.FeedTitle))
        {
            return StatusCode(422, "Invalid podcast data.");
        }

        if (!request.CreateNewStation && (request.StationIds == null || request.StationIds.Count == 0))
        {
            return StatusCode(422, "No stations selected.");
        }

        try
        {
            var createdStationNames = new List<string>();
            var updatedStationNames = new List<string>();
            var addedStationId = string.Empty;
            var addedStationName = string.Empty;

            // 1. Create New Station if checked
            if (request.CreateNewStation)
            {
                var targetName = !string.IsNullOrWhiteSpace(request.NewStationName) 
                    ? request.NewStationName.Trim() 
                    : request.FeedTitle;

                var newStation = new Station
                {
                    AccountId = accountId,
                    Name = targetName,
                    Feeds = new[] { request.FeedUrl }
                };
                var created = await _stationsService.CreateStationAsync(accountId, newStation);
                createdStationNames.Add(targetName);
                addedStationId = created?.Id ?? string.Empty;
                addedStationName = targetName;

                // Add to active profile
                var activeId = HttpContext.Request.Cookies["Ohrbob_ActiveProfileId"];
                if (string.IsNullOrEmpty(activeId))
                {
                    var profiles = await _profilesService.GetProfilesByAccountIdAsync(accountId);
                    activeId = profiles?.FirstOrDefault()?.Id;
                }
                if (!string.IsNullOrEmpty(activeId) && created != null)
                {
                    await _profilesService.AddStationToProfileAsync(activeId, created.Id);
                }
            }

            // 2. Add to existing stations
            if (request.StationIds != null && request.StationIds.Count > 0)
            {
                foreach (var stationId in request.StationIds)
                {
                    var station = await _stationsService.GetStationByIdAsync(stationId);
                    if (station == null || station.AccountId != accountId) continue;

                    var feeds = station.Feeds?.ToList() ?? new List<string>();
                    if (feeds.Any(f => string.Equals(f, request.FeedUrl, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    feeds.Add(request.FeedUrl);
                    station.Feeds = feeds.ToArray();

                    if (station.Schedule == null) station.Schedule = new StationSchedule();
                    if (station.Schedule.Feeds == null) station.Schedule.Feeds = new List<StationFeedSchedule>();
                    station.Schedule.Feeds.Add(new StationFeedSchedule { Url = request.FeedUrl });

                    await _stationsService.UpdateStationAsync(station);
                    updatedStationNames.Add(station.Name);
                    if (string.IsNullOrEmpty(addedStationId))
                    {
                        addedStationId = station.Id;
                        addedStationName = station.Name;
                    }
                }
            }

            // 3. Formulate success toast response
            string msg;
            if (createdStationNames.Count > 0 && updatedStationNames.Count > 0)
            {
                msg = $"Created station '{createdStationNames[0]}' and added to: {string.Join(", ", updatedStationNames)}";
            }
            else if (createdStationNames.Count > 0)
            {
                msg = $"Created new station: {createdStationNames[0]}";
            }
            else if (updatedStationNames.Count > 0)
            {
                msg = $"Added podcast to: {string.Join(", ", updatedStationNames)}";
            }
            else
            {
                msg = "This podcast is already in the selected station.";
            }

            var payload = new { 
                stationAdded = addedStationId,
                stationName = addedStationName,
                showToast = new { message = msg, type = "success" } 
            };
            Response.Headers["HX-Trigger"] = System.Text.Json.JsonSerializer.Serialize(payload);
            return StatusCode(204);
        }
        catch (LimitExceededException ex)
        {
            var payload = new { showToast = new { message = ex.Message, type = "danger" } };
            Response.Headers["HX-Trigger"] = System.Text.Json.JsonSerializer.Serialize(payload);
            return StatusCode(422, ex.Message);
        }
        catch (Exception)
        {
            var payload = new { showToast = new { message = "Error adding podcast.", type = "danger" } };
            Response.Headers["HX-Trigger"] = System.Text.Json.JsonSerializer.Serialize(payload);
            return StatusCode(422, "Error adding podcast.");
        }
    }
}