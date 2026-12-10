using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Ohrbob.Player.Services;
using Ohrbob.Player.Configuration;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Helpers;
using MongoDB.Driver;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Player.Controllers;

[ApiController]
[Route("stream")]
public class StreamController : ControllerBase
{
    private readonly PlayerContextService _contextService;
    private readonly ListenStateService _listenStateService;
    private readonly ListeningStatsService _listeningStats;
    private readonly PlaybackStrategyService _playbackStrategy;
    private readonly FeedMarkersService _feedMarkers;
    private readonly IMongoCollection<Station> _stations;
    private readonly IMongoCollection<Episode> _episodes;
    private readonly IMongoCollection<Profile> _profiles;
    private readonly IMongoCollection<Feed> _feeds;
    private readonly IMongoCollection<Account> _accounts;
    private readonly SubscriptionTiersOptions _tierOptions;
    private readonly IConfiguration _configuration;
    private readonly PortraitCatalogueService _portraits;

    public StreamController(
        PlayerContextService contextService, 
        ListenStateService listenStateService, 
        ListeningStatsService listeningStats,
        PlaybackStrategyService playbackStrategy,
        FeedMarkersService feedMarkers,
        MongoDbContext dbContext,
        IOptions<SubscriptionTiersOptions> tierOptions,
        IConfiguration configuration,
        PortraitCatalogueService portraits)
    {
        _contextService = contextService;
        _listenStateService = listenStateService;
        _listeningStats = listeningStats;
        _playbackStrategy = playbackStrategy;
        _feedMarkers = feedMarkers;
        _stations = dbContext.GetCollection<Station>("StationCollection");
        _episodes = dbContext.GetCollection<Episode>("EpisodeCollection");
        _profiles = dbContext.GetCollection<Profile>("ProfileCollection");
        _feeds = dbContext.GetCollection<Feed>("FeedCollection");
        _accounts = dbContext.GetCollection<Account>("AccountCollection");
        _tierOptions = tierOptions.Value;
        _configuration = configuration;
        _portraits = portraits;
    }

    private async Task<string?> BuildPortraitUrlAsync(Profile profile)
    {
        var webBaseUrl = _configuration["OhrbobPlayer:WebPublicUrl"];
        if (string.IsNullOrWhiteSpace(webBaseUrl)) return null;

        var catalogue = await _portraits.GetAsync();
        return ProfilePortraits.AbsoluteUrl(webBaseUrl, profile, catalogue);
    }

    private async Task<bool> IsStreamEnabledAsync(Profile profile)
    {
        var account = await _accounts.Find(a => a.Id == profile.AccountId && a.DeletedAt == null).FirstOrDefaultAsync();
        return _tierOptions.For(account?.Tier ?? SubscriptionTier.Free).StreamEnabled;
    }

    private async Task<Profile?> GetProfile()
    {
        return await _contextService.GetProfileByStreamTokenAsync();
    }

    [HttpGet("stations")]
    public async Task<IActionResult> GetStations()
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        var accessibleStationIds = (profile.AllowedStationIds ?? Array.Empty<string>())
            .Concat(profile.SubscribedStationIds ?? Array.Empty<string>())
            .Distinct()
            .ToArray();
        var stations = await _stations.Find(s => accessibleStationIds.Contains(s.Id) && s.DeletedAt == null).ToListAsync();

        
        var stationIds = stations.Select(s => s.Id).ToList();
        var allFeedUrls = stations.SelectMany(s => s.Feeds ?? Array.Empty<string>()).Distinct().ToList();
        var allFeeds = await _feeds.Find(f => allFeedUrls.Contains(f.Url)).ToListAsync();

        var dtos = stations.Select(s => new StationWithFeedsDto
        {
            Station = s,
            Feeds = s.Feeds?.Select(fUrl => 
            {
                var f = allFeeds.FirstOrDefault(x => x.Url == fUrl);
                return new FeedStatsDto { Url = fUrl, ImageUrl = f?.ImageUrl };
            }).ToList() ?? new System.Collections.Generic.List<FeedStatsDto>()
        });

        return Ok(dtos);
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        bool streamEnabled = await IsStreamEnabledAsync(profile);
        var portraitUrl = await BuildPortraitUrlAsync(profile);

        var station = await GetActiveStationAsync(profile);
        if (station == null)
        {
            // Additive fields: older apps ignore them, newer apps can still show
            // which profile is connected even when it has no stations.
            return Ok(new
            {
                profileName = profile.Name,
                profileColor = ProfileColors.Resolve(profile),
                profilePortraitUrl = portraitUrl,
                streamEnabled
            });
        }

        var currentEpisode = await ResolveCurrentEpisodeAsync(station, profile);

        if (currentEpisode == null)
        {
            var feeds = await _feeds.Find(f => station.Feeds.Contains(f.Url)).ToListAsync();
            bool isCompiling = station.Feeds.Length > 0 && (!feeds.Any() || feeds.Any(f => !f.LastUpdated.HasValue));

            return Ok(new 
            {
                stationId = station.Id,
                profileName = profile.Name,
                profileColor = ProfileColors.Resolve(profile),
                profilePortraitUrl = portraitUrl,
                stationName = station.Name,
                isCompiling = isCompiling,
                isEmpty = !isCompiling,
                streamEnabled
            });
        }

        var listenState = await _listenStateService.GetStateAsync(profile.Id, currentEpisode.Id);
        int position = listenState?.PositionSeconds ?? 0;

        var nextEpisode = await _playbackStrategy.GetNextEpisodeAsync(station, currentEpisode.Id, profile);
        var prevEpisode = await _playbackStrategy.GetPreviousEpisodeAsync(station, currentEpisode.Id, profile);

        var markerUrls = new[] { currentEpisode.FeedUrl, nextEpisode?.FeedUrl, prevEpisode?.FeedUrl }
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Select(url => url!)
            .ToArray();
        var markers = await _feedMarkers.GetEffectiveByFeedUrlAsync(profile.AccountId, markerUrls);

        double? StartMarker(Episode episode) =>
            markers.TryGetValue(episode.FeedUrl, out var marker) ? marker.StartSeconds : null;
        double? EndMarkerOffset(Episode episode) =>
            markers.TryGetValue(episode.FeedUrl, out var marker) ? marker.EndOffsetSeconds : null;

        // Resolve feed titles for artist display (feed title fallback to station name)
        var stationFeeds = await _feeds.Find(f => station.Feeds.Contains(f.Url)).ToListAsync();
        string ResolveArtist(Episode ep) =>
            stationFeeds.FirstOrDefault(f => f.Url == ep.FeedUrl || f.Id == ep.FeedId)?.Title
            ?? station.Name;

        return Ok(new 
        { 
            stationId = station.Id,
            profileName = profile.Name,
            profileColor = ProfileColors.Resolve(profile),
            profilePortraitUrl = portraitUrl,
            stationName = station.Name, 
            streamEnabled,
            current = new {
                episodeId = currentEpisode.Id,
                title = currentEpisode.Title,
                description = currentEpisode.Description,
                artist = ResolveArtist(currentEpisode),
                coverUrl = string.IsNullOrWhiteSpace(currentEpisode.ImageUrl) ? null : currentEpisode.ImageUrl,
                streamUri = currentEpisode.AudioUrl, // Using AudioUrl from Episode
                link = string.IsNullOrWhiteSpace(currentEpisode.AudioUrl) ? null : currentEpisode.AudioUrl,
                playheadPositionSeconds = position,
                startMarkerSeconds = StartMarker(currentEpisode),
                endMarkerOffsetSeconds = EndMarkerOffset(currentEpisode)
            },
            next = nextEpisode == null ? null : new {
                episodeId = nextEpisode.Id,
                title = nextEpisode.Title,
                description = nextEpisode.Description,
                artist = ResolveArtist(nextEpisode),
                coverUrl = string.IsNullOrWhiteSpace(nextEpisode.ImageUrl) ? null : nextEpisode.ImageUrl,
                streamUri = nextEpisode.AudioUrl,
                link = string.IsNullOrWhiteSpace(nextEpisode.AudioUrl) ? null : nextEpisode.AudioUrl,
                startMarkerSeconds = StartMarker(nextEpisode),
                endMarkerOffsetSeconds = EndMarkerOffset(nextEpisode)
            },
            prev = prevEpisode == null ? null : new {
                episodeId = prevEpisode.Id,
                title = prevEpisode.Title,
                description = prevEpisode.Description,
                artist = ResolveArtist(prevEpisode),
                coverUrl = string.IsNullOrWhiteSpace(prevEpisode.ImageUrl) ? null : prevEpisode.ImageUrl,
                streamUri = prevEpisode.AudioUrl,
                link = string.IsNullOrWhiteSpace(prevEpisode.AudioUrl) ? null : prevEpisode.AudioUrl,
                startMarkerSeconds = StartMarker(prevEpisode),
                endMarkerOffsetSeconds = EndMarkerOffset(prevEpisode)
            }
        });
    }

    [HttpGet("playlist")]
    public async Task<IActionResult> GetPlaylist(
        [FromQuery] int limit = 50,
        [FromQuery] bool includeCompleted = false)
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        var station = await GetActiveStationAsync(profile);
        if (station == null)
        {
            return Ok(new
            {
                stationId = (string?)null,
                hostPaceEnabled = false,
                isAging = false,
                includesCompleted = includeCompleted,
                episodes = Array.Empty<object>()
            });
        }

        var current = await ResolveCurrentEpisodeAsync(station, profile);
        var feeds = await _feeds.Find(f => station.Feeds.Contains(f.Url)).ToListAsync();
        var markers = await _feedMarkers.GetEffectiveByFeedUrlAsync(
            profile.AccountId, station.Feeds ?? Array.Empty<string>());
        string Artist(Episode ep) =>
            feeds.FirstOrDefault(f => f.Url == ep.FeedUrl || f.Id == ep.FeedId)?.Title ?? station.Name;

        if (includeCompleted)
        {
            // The metro playlist shows the whole station, including episodes the
            // listener already finished, so they can be marked uncompleted again.
            var stationEpisodes = await _episodes.Find(e => station.Feeds.Contains(e.FeedUrl)).ToListAsync();
            var hostCompleted = await _listenStateService.GetHostCompletedEpisodeIdsAsync(station, stationEpisodes);
            var allowed = HostPaceHelper.GetAllowedEpisodes(station, profile.Id, stationEpisodes, hostCompleted);
            var completed = (await _listenStateService.GetListenedEpisodeIdsAsync(
                profile.Id, allowed.Select(e => e.Id))).ToHashSet();

            var ordered = PlaybackStrategyHelper.GetOrderedPlaylist(
                allowed, station, new HashSet<string>(), profile.LastActiveEpisodeId);

            var completeList = ordered
                .Select(e => Track(e, current?.Id == e.Id, Artist(e), completed.Contains(e.Id)))
                .ToList();

            return Ok(new
            {
                stationId = station.Id,
                hostPaceEnabled = station.HostPaceEnabled,
                isAging = station.IsAging,
                includesCompleted = true,
                episodes = completeList
            });
        }

        var take = Math.Clamp(limit, 1, 100);
        var upcoming = current == null
            ? new List<Episode>()
            : await _playbackStrategy.GetUpcomingEpisodesAsync(station, current.Id, profile, Math.Max(0, take - 1));

        var episodes = new List<object>();
        if (current != null)
            episodes.Add(Track(current, true, Artist(current), false));
        episodes.AddRange(upcoming.Select(e => Track(e, false, Artist(e), false)));

        return Ok(new
        {
            stationId = station.Id,
            hostPaceEnabled = station.HostPaceEnabled,
            isAging = station.IsAging,
            includesCompleted = false,
            episodes
        });

        object Track(Episode ep, bool isCurrent, string artist, bool isCompleted) => new
        {
            episodeId = ep.Id,
            title = ep.Title,
            description = ep.PlainDescription,
            artist,
            coverUrl = string.IsNullOrWhiteSpace(ep.ImageUrl) ? null : ep.ImageUrl,
            streamUri = ep.AudioUrl,
            publishedAt = ep.PublishedAt,
            isCurrent,
            isCompleted,
            startMarkerSeconds = markers.TryGetValue(ep.FeedUrl, out var marker) ? marker.StartSeconds : (double?)null,
            endMarkerOffsetSeconds = markers.TryGetValue(ep.FeedUrl, out marker) ? marker.EndOffsetSeconds : (double?)null
        };
    }

    [HttpPost("episodes/{episodeId}/complete")]
    public Task<IActionResult> CompleteEpisode(string episodeId) =>
        SetEpisodeCompletionAsync(episodeId, isCompleted: true);

    [HttpPost("episodes/{episodeId}/uncomplete")]
    public Task<IActionResult> UncompleteEpisode(string episodeId) =>
        SetEpisodeCompletionAsync(episodeId, isCompleted: false);

    private async Task<IActionResult> SetEpisodeCompletionAsync(string episodeId, bool isCompleted)
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        var station = await GetActiveStationAsync(profile);
        if (station == null) return BadRequest();

        var episode = await _episodes
            .Find(e => e.Id == episodeId && station.Feeds.Contains(e.FeedUrl))
            .FirstOrDefaultAsync();
        if (episode == null) return NotFound();

        // Host-paced listeners may only complete episodes the host has released.
        if (isCompleted && !await _playbackStrategy.IsEpisodePlayableAsync(station, episode, profile))
            return Forbid();

        var state = await _listenStateService.GetStateAsync(profile.Id, episodeId);
        if (state == null && !isCompleted)
            return Ok(new { episodeId, isCompleted = false });

        await _listenStateService.UpsertStateAsync(
            profile.Id,
            station.Id,
            episodeId,
            state?.PositionSeconds ?? 0,
            isCompleted);

        return Ok(new { episodeId, isCompleted });
    }

    private async Task<Station?> GetActiveStationAsync(Profile profile)
    {
        var activeStationId = profile.LastActiveStationId;
        if (string.IsNullOrEmpty(activeStationId) && profile.AllowedStationIds?.Length > 0)
            activeStationId = profile.AllowedStationIds[0];
        if (string.IsNullOrEmpty(activeStationId)) return null;
        return await _stations.Find(s => s.Id == activeStationId && s.DeletedAt == null).FirstOrDefaultAsync();
    }

    private async Task<Episode?> ResolveCurrentEpisodeAsync(Station station, Profile profile)
    {
        Episode? currentEpisode = null;
        if (!string.IsNullOrEmpty(profile.LastActiveEpisodeId))
        {
            currentEpisode = await _episodes.Find(e => e.Id == profile.LastActiveEpisodeId).FirstOrDefaultAsync();
            // Ignore stale episodes that do not belong to the active station (e.g. left over from a deleted station)
            if (currentEpisode != null && !station.Feeds.Contains(currentEpisode.FeedUrl))
                currentEpisode = null;
        }
        if (currentEpisode != null &&
            !await _playbackStrategy.IsEpisodePlayableAsync(station, currentEpisode, profile))
            currentEpisode = null;
        return currentEpisode ?? await _playbackStrategy.GetNextEpisodeAsync(station, null, profile);
    }

    [HttpPost("status")]
    public async Task<IActionResult> SyncStatus([FromBody] SyncStatusRequest req)
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        var now = DateTime.UtcNow;
        var previous = await _listenStateService.GetStateAsync(profile.Id, req.EpisodeId);
        var elapsed = ListeningStatsService.MeasureElapsedSeconds(previous, req.PositionSeconds, now);

        await _listenStateService.UpsertStateAsync(profile.Id, req.StationId, req.EpisodeId, req.PositionSeconds, false,
            reportedAt: now);

        if (elapsed > 0)
            await _listeningStats.RecordAsync(profile.AccountId, profile.Id, req.StationId, req.EpisodeId, elapsed, now);
        
        if (profile.LastActiveStationId != req.StationId || profile.LastActiveEpisodeId != req.EpisodeId)
        {
             var update = Builders<Profile>.Update
                .Set(p => p.LastActiveStationId, req.StationId)
                .Set(p => p.LastActiveEpisodeId, req.EpisodeId);
             await _profiles.UpdateOneAsync(p => p.Id == profile.Id, update);
        }

        return Ok();
    }

    [HttpPost("play-station/{stationId}")]
    public async Task<IActionResult> PlayStation(string stationId)
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();

        var station = await _stations.Find(s => s.Id == stationId && s.DeletedAt == null).FirstOrDefaultAsync();
        if (station == null) return NotFound();

        var accessibleStationIds = (profile.AllowedStationIds ?? Array.Empty<string>())
            .Concat(profile.SubscribedStationIds ?? Array.Empty<string>())
            .ToHashSet();
        if (!accessibleStationIds.Contains(stationId)) return Forbid();

        // Clients re-select the station that is already active (e.g. on startup). That must
        // not discard the episode in progress -- otherwise a feed update in between makes
        // the strategy pick the newly added episode instead of the unfinished one (see #9).
        if (profile.LastActiveStationId == stationId && !string.IsNullOrEmpty(profile.LastActiveEpisodeId))
        {
            return Ok();
        }

        // Clear active episode to let the strategy pick the next one based on the new station
        var update = Builders<Profile>.Update
            .Set(p => p.LastActiveStationId, stationId)
            .Set(p => p.LastActiveEpisodeId, null);
            
        await _profiles.UpdateOneAsync(p => p.Id == profile.Id, update);
        
        return Ok();
    }

    [HttpPost("next")]
    public async Task<IActionResult> Next()
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();
        
        if (string.IsNullOrEmpty(profile.LastActiveStationId)) return BadRequest();
        var station = await _stations.Find(s => s.Id == profile.LastActiveStationId && s.DeletedAt == null).FirstOrDefaultAsync();
        if (station == null) return BadRequest();

        // Current episode has been fully listened
        if (!string.IsNullOrEmpty(profile.LastActiveEpisodeId))
        {
            await _listenStateService.UpsertStateAsync(profile.Id, station.Id, profile.LastActiveEpisodeId, 0, true);
        }

        var nextEpisode = await _playbackStrategy.GetNextEpisodeAsync(station, profile.LastActiveEpisodeId, profile);
        if (nextEpisode == null) return Ok();

        var update = Builders<Profile>.Update.Set(p => p.LastActiveEpisodeId, nextEpisode.Id);
        await _profiles.UpdateOneAsync(p => p.Id == profile.Id, update);
        
        // Ensure state is 0 for next
        await _listenStateService.UpsertStateAsync(profile.Id, station.Id, nextEpisode.Id, 0, false);

        return Ok();
    }

    [HttpPost("prev")]
    public async Task<IActionResult> Prev()
    {
        var profile = await GetProfile();
        if (profile == null) return Unauthorized();
        
        if (string.IsNullOrEmpty(profile.LastActiveStationId)) return BadRequest();
        var station = await _stations.Find(s => s.Id == profile.LastActiveStationId && s.DeletedAt == null).FirstOrDefaultAsync();
        if (station == null) return BadRequest();

        var prevEpisode = await _playbackStrategy.GetPreviousEpisodeAsync(station, profile.LastActiveEpisodeId, profile);
        if (prevEpisode == null) return Ok();

        var update = Builders<Profile>.Update.Set(p => p.LastActiveEpisodeId, prevEpisode.Id);
        await _profiles.UpdateOneAsync(p => p.Id == profile.Id, update);
        
        // Ensure state is 0 for prev so it plays from the start and isn't skipped as listened
        await _listenStateService.UpsertStateAsync(profile.Id, station.Id, prevEpisode.Id, 0, false);

        return Ok();
    }
}

public class SyncStatusRequest
{
    public string EpisodeId { get; set; } = string.Empty;
    public string StationId { get; set; } = string.Empty;
    public int PositionSeconds { get; set; }
}
