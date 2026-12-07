using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;
using Ohrbob.Web.Models;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Controllers;

[Authorize]
public class FeedsController : Controller
{
    private const string AudioProxyClientName = "FeedAudioProxy";
    private const int MaxAudioRedirects = 5;

    private readonly FeedsApiService _feedsService;
    private readonly EpisodesApiService _episodesService;
    private readonly StationsApiService _stationsService;
    private readonly IHttpClientFactory _httpClientFactory;

    public FeedsController(
        FeedsApiService feedsService,
        EpisodesApiService episodesService,
        StationsApiService stationsService,
        IHttpClientFactory httpClientFactory)
    {
        _feedsService = feedsService;
        _episodesService = episodesService;
        _stationsService = stationsService;
        _httpClientFactory = httpClientFactory;
    }

    private string? GetAccountId() => User.FindFirst(Consts.OhrbobAccountIdClaim)?.Value;

    [HttpGet]
    public async Task<IActionResult> Markers(string id, string? stationId = null, string? episodeId = null)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var feed = await _feedsService.GetFeedAsync(id);
        if (feed == null) return NotFound();

        var owningStations = await FindOwningStationsAsync(accountId, feed.Url);
        if (owningStations.Count == 0) return NotFound();

        var station = owningStations.FirstOrDefault(s =>
                string.Equals(s.Station.Id, stationId, StringComparison.Ordinal))
            ?? owningStations[0];

        var episodes = await _feedsService.GetEpisodesAsync(id) ?? new();
        var markers = await _feedsService.GetMarkersAsync(id, accountId) ?? new FeedMarkersDto
        {
            FeedId = feed.Id,
            FeedUrl = feed.Url
        };

        var selectedEpisode = episodes.FirstOrDefault(e => e.Id == episodeId) ?? episodes.FirstOrDefault();
        var selectedIndex = selectedEpisode == null ? 0 : episodes.FindIndex(e => e.Id == selectedEpisode.Id);
        var initialPages = selectedIndex < 0 ? 1 : (selectedIndex / FeedMarkersViewModel.PageSize) + 1;

        var model = new FeedMarkersViewModel
        {
            Feed = feed,
            Episodes = episodes,
            Markers = markers,
            SelectedEpisodeId = selectedEpisode?.Id,
            InitialTake = initialPages * FeedMarkersViewModel.PageSize,
            StationId = station.Station.Id,
            StationName = station.Station.Name,
            FeedColor = station.Station.Schedule?.Feeds?
                .FirstOrDefault(f => string.Equals(f.Url, feed.Url, StringComparison.OrdinalIgnoreCase))
                ?.Color
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> EpisodesPage(string id, int skip = 0, string? stationId = null)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var feed = await _feedsService.GetFeedAsync(id);
        if (feed == null) return NotFound();

        var owningStations = await FindOwningStationsAsync(accountId, feed.Url);
        if (owningStations.Count == 0) return NotFound();

        var episodes = await _feedsService.GetEpisodesAsync(id) ?? new();
        var pageSize = FeedMarkersViewModel.PageSize;
        var normalizedSkip = Math.Max(0, skip);
        var page = episodes.Skip(normalizedSkip).Take(pageSize).ToList();

        Response.Headers["X-Has-More"] =
            normalizedSkip + page.Count < episodes.Count ? "true" : "false";

        var station = owningStations.FirstOrDefault(s =>
                string.Equals(s.Station.Id, stationId, StringComparison.Ordinal))
            ?? owningStations[0];

        var model = new FeedMarkersViewModel
        {
            Feed = feed,
            Episodes = page,
            SelectedEpisodeId = null,
            FeedColor = station.Station.Schedule?.Feeds?
                .FirstOrDefault(f => string.Equals(f.Url, feed.Url, StringComparison.OrdinalIgnoreCase))
                ?.Color
        };

        return PartialView("_MarkerEpisodes", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveMarkers(string feedId, double startSeconds, double endOffsetSeconds)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        if (!double.IsFinite(startSeconds) || startSeconds < 0 ||
            !double.IsFinite(endOffsetSeconds) || endOffsetSeconds < 0)
        {
            return BadRequest("Markers must be non-negative numbers of seconds.");
        }

        var feed = await _feedsService.GetFeedAsync(feedId);
        if (feed == null) return NotFound();
        if ((await FindOwningStationsAsync(accountId, feed.Url)).Count == 0) return NotFound();

        var dto = await _feedsService.SaveMarkersAsync(feedId, accountId, startSeconds, endOffsetSeconds);
        if (dto == null) return BadRequest("The markers could not be saved.");
        return Json(dto);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearMarkers(string feedId)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var feed = await _feedsService.GetFeedAsync(feedId);
        if (feed == null) return NotFound();
        if ((await FindOwningStationsAsync(accountId, feed.Url)).Count == 0) return NotFound();

        var dto = await _feedsService.ClearMarkersAsync(feedId, accountId);
        if (dto == null) return BadRequest("The marker override could not be cleared.");
        return Json(dto);
    }

    /// <summary>
    /// Same-origin audio proxy for the marker editor. The browser fetches the
    /// episode's audio from here so it can decode a waveform without relying on
    /// the podcast host's CORS headers; range requests are forwarded so the
    /// preview player can seek.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Audio(string episodeId)
    {
        var accountId = GetAccountId();
        if (string.IsNullOrEmpty(accountId)) return Forbid();

        var episode = await _episodesService.GetEpisodeAsync(episodeId);
        if (episode == null || string.IsNullOrWhiteSpace(episode.AudioUrl)) return NotFound();

        var stations = await _stationsService.GetStationsByAccountIdAsync(accountId) ?? new();
        if (!stations.Any(s => s.Station?.Feeds?.Contains(episode.FeedUrl, StringComparer.OrdinalIgnoreCase) == true))
            return NotFound();

        if (!Uri.TryCreate(episode.AudioUrl, UriKind.Absolute, out var audioUri) ||
            (audioUri.Scheme != Uri.UriSchemeHttp && audioUri.Scheme != Uri.UriSchemeHttps))
        {
            return BadRequest("The episode audio URL is not supported.");
        }

        // Enclosure URLs come straight from feed XML. Refuse loopback/private
        // targets so a malicious feed cannot use the proxy as an SSRF gadget.
        if (!await IsPublicHostAsync(audioUri))
            return StatusCode(StatusCodes.Status502BadGateway);

        using var client = _httpClientFactory.CreateClient(AudioProxyClientName);
        client.Timeout = TimeSpan.FromMinutes(3);

        var rangeValues = Request.Headers.TryGetValue("Range", out var range) ? range.ToArray() : null;
        HttpResponseMessage? upstream = null;
        var currentUri = audioUri;

        try
        {
            for (var hop = 0; hop <= MaxAudioRedirects; hop++)
            {
                // Re-validate every hop: a public enclosure URL can redirect to
                // an internal address, so redirects are followed manually.
                if (!await IsPublicHostAsync(currentUri))
                {
                    upstream?.Dispose();
                    return StatusCode(StatusCodes.Status502BadGateway);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                if (rangeValues != null && rangeValues.Length > 0)
                    request.Headers.TryAddWithoutValidation("Range", rangeValues);

                upstream = await client.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, HttpContext.RequestAborted);

                if ((int)upstream.StatusCode is < 300 or >= 400)
                    break;

                var location = upstream.Headers.Location;
                upstream.Dispose();
                upstream = null;

                if (location == null) return StatusCode(StatusCodes.Status502BadGateway);
                var next = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps)
                    return StatusCode(StatusCodes.Status502BadGateway);
                if (hop == MaxAudioRedirects)
                    return StatusCode(StatusCodes.Status502BadGateway);

                currentUri = next;
            }
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            upstream?.Dispose();
            return StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (HttpRequestException)
        {
            upstream?.Dispose();
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        if (upstream == null) return StatusCode(StatusCodes.Status502BadGateway);

        using (upstream)
        {
            // The endpoint is same-origin, so never relay markup or other
            // script-capable content that a feed could point an enclosure at.
            var contentType = upstream.Content.Headers.ContentType;
            var mediaType = contentType?.MediaType ?? "application/octet-stream";
            var isAudio = mediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ||
                          mediaType.Equals("video/mp4", StringComparison.OrdinalIgnoreCase) ||
                          mediaType.Equals("application/ogg", StringComparison.OrdinalIgnoreCase) ||
                          mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
                          mediaType.Equals("binary/octet-stream", StringComparison.OrdinalIgnoreCase);
            if (!isAudio) return StatusCode(StatusCodes.Status502BadGateway);

            Response.StatusCode = (int)upstream.StatusCode;
            Response.ContentType = contentType?.ToString() ?? "application/octet-stream";
            Response.Headers["X-Content-Type-Options"] = "nosniff";

            if (upstream.Content.Headers.ContentLength.HasValue)
                Response.ContentLength = upstream.Content.Headers.ContentLength;
            if (upstream.Content.Headers.ContentRange != null)
                Response.Headers.ContentRange = upstream.Content.Headers.ContentRange.ToString();
            if (upstream.Headers.AcceptRanges.Any())
                Response.Headers.AcceptRanges = upstream.Headers.AcceptRanges.ToString();

            if (upstream.IsSuccessStatusCode)
            {
                await upstream.Content.CopyToAsync(Response.Body, HttpContext.RequestAborted);
            }

            return new EmptyResult();
        }
    }

    private async Task<List<StationWithFeedsDto>> FindOwningStationsAsync(string accountId, string feedUrl)
    {
        var stations = await _stationsService.GetStationsByAccountIdAsync(accountId) ?? new();
        return stations
            .Where(s => s.Station?.Feeds?.Contains(feedUrl, StringComparer.OrdinalIgnoreCase) == true)
            .ToList();
    }

    /// <summary>
    /// True when every resolved address of the URI is a public unicast address.
    /// Any private/link-local/loopback answer rejects the host.
    /// </summary>
    protected virtual async Task<bool> IsPublicHostAsync(Uri uri)
    {
        if (string.IsNullOrWhiteSpace(uri.Host)) return false;

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var literal))
            return IsPublicAddress(literal);

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost);
        }
        catch (SocketException)
        {
            return false;
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress);
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6) return IsPublicAddress(address.MapToIPv4());
            var bytes6 = address.GetAddressBytes();
            if ((bytes6[0] & 0xFE) == 0xFC) return false; // unique local fc00::/7
            if (bytes6[0] == 0xFE && (bytes6[1] & 0xC0) == 0x80) return false; // link local
            if (bytes6[0] == 0xFE && (bytes6[1] & 0xC0) == 0xC0) return false; // site local
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (bytes[0] == 0 || bytes[0] == 10 || bytes[0] == 127) return false;
        if (bytes[0] == 169 && bytes[1] == 254) return false; // link local / metadata
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return false;
        if (bytes[0] == 192 && bytes[1] == 168) return false;
        if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) return false; // CGNAT
        if (bytes[0] >= 224) return false; // multicast / reserved
        return true;
    }
}
