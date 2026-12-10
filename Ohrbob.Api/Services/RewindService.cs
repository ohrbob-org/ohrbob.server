using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Services;

/// <summary>
/// Aggregates the daily listening rollups into an account-year Rewind, including a
/// fair same-elapsed-length comparison against the previous account year.
/// </summary>
public class RewindService
{
    public const int CountedEpisodeSeconds = 60;

    private readonly ListeningStatsService _stats;
    private readonly ProfilesService _profiles;
    private readonly StationsService _stations;
    private readonly FeedsService _feeds;
    private readonly EpisodesService _episodes;

    public RewindService(
        ListeningStatsService stats,
        ProfilesService profiles,
        StationsService stations,
        FeedsService feeds,
        EpisodesService episodes)
    {
        _stats = stats;
        _profiles = profiles;
        _stations = stations;
        _feeds = feeds;
        _episodes = episodes;
    }

    public async Task<RewindDto> GetForAccountAsync(Account account, DateTime now)
    {
        var createdAt = AsUtc(account.CreatedAt);
        var currentNow = AsUtc(now);
        var current = CurrentPeriod(createdAt, currentNow);
        var previous = PreviousPeriod(createdAt, currentNow);

        var currentDays = await _stats.GetForAccountAsync(account.Id, current.Start, current.End);
        var currentAggregate = Aggregate(currentDays);
        await ApplyStationOwnershipAsync(currentAggregate, account.Id);

        var dto = new RewindDto
        {
            PeriodStart = current.Start,
            PeriodEnd = currentNow,
            YearNumber = YearNumber(createdAt, currentNow),
            Current = currentAggregate.Stats
        };

        var favoriteFeed = currentAggregate.FeedSeconds
            .OrderByDescending(kv => kv.Value)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(favoriteFeed.Key))
        {
            var feed = (await _feeds.GetByIdsAsync(new[] { favoriteFeed.Key })).FirstOrDefault();
            if (feed != null)
            {
                dto.FavoritePodcast = new RewindPodcastStatDto
                {
                    FeedId = feed.Id,
                    Title = feed.Title,
                    ImageUrl = await ResolvePodcastImageAsync(feed),
                    ListenMinutes = (int)(favoriteFeed.Value / 60)
                };
            }
        }

        var favoriteStation = currentAggregate.StationSeconds
            .OrderByDescending(kv => kv.Value)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(favoriteStation.Key))
        {
            var station = (await _stations.GetByIdsAsync(new[] { favoriteStation.Key })).FirstOrDefault();
            if (station != null)
            {
                dto.FavoriteStation = new RewindStationStatDto
                {
                    StationId = station.Id,
                    Name = station.Name,
                    ListenMinutes = (int)(favoriteStation.Value / 60),
                    FeedCount = station.Feeds?.Length ?? 0,
                    IsOwned = station.AccountId == account.Id
                };
            }
        }

        if (previous is { } previousPeriod)
        {
            var earliest = await _stats.GetEarliestDayAsync(account.Id);
            // Only compare when we have been collecting long enough to cover the whole
            // previous window. Otherwise an older account would look like it suddenly
            // had zero listening last year.
            if (earliest.HasValue && earliest.Value.Date <= previousPeriod.Start.Date)
            {
                var previousDays = await _stats.GetForAccountAsync(
                    account.Id, previousPeriod.Start, previousPeriod.End);
                var previousAggregate = Aggregate(previousDays);
                await ApplyStationOwnershipAsync(previousAggregate, account.Id);
                dto.Previous = previousAggregate.Stats;
                dto.HasComparison = true;
            }
        }

        var profiles = await _profiles.GetByAccountIdAsync(account.Id);
        var byId = profiles.ToDictionary(p => p.Id);
        dto.Profiles = currentAggregate.ProfileSeconds
            .Where(kv => kv.Value > 0 && byId.ContainsKey(kv.Key))
            .OrderByDescending(kv => kv.Value)
            .Select(kv =>
            {
                var profile = byId[kv.Key];
                return new RewindProfileStatDto
                {
                    ProfileId = profile.Id,
                    Name = profile.Name,
                    ListenMinutes = (int)(kv.Value / 60),
                    Portrait = profile.Portrait,
                    Color = profile.Color,
                    HueOffset = profile.HueOffset
                };
            })
            .ToList();

        return dto;
    }

    public static (DateTime Start, DateTime End) CurrentPeriod(DateTime createdAt, DateTime now)
    {
        var created = AsUtc(createdAt);
        var current = AsUtc(now);
        if (current <= created)
            return (created, created);

        var start = created;
        while (start.AddYears(1) <= current)
            start = start.AddYears(1);

        return (start, current);
    }

    public static (DateTime Start, DateTime End)? PreviousPeriod(DateTime createdAt, DateTime now)
    {
        var created = AsUtc(createdAt);
        var current = CurrentPeriod(created, now);
        if (current.Start <= created)
            return null;

        var start = current.Start.AddYears(-1);
        var end = start + (current.End - current.Start);
        if (end > current.Start)
            end = current.Start;

        return (start, end);
    }

    public static int YearNumber(DateTime createdAt, DateTime now)
    {
        var cursor = AsUtc(createdAt);
        var current = AsUtc(now);
        var year = 1;
        while (cursor.AddYears(1) <= current)
        {
            cursor = cursor.AddYears(1);
            year++;
        }
        return year;
    }

    private static AggregateResult Aggregate(IEnumerable<ListeningDay> days)
    {
        var result = new AggregateResult();
        var episodeFeeds = new Dictionary<string, string>();
        var episodeStations = new Dictionary<string, string>();
        var countedEpisodes = new HashSet<string>();

        foreach (var day in days)
        {
            result.TotalSeconds += day.ListenSeconds;
            result.ProfileSeconds[day.ProfileId] =
                result.ProfileSeconds.GetValueOrDefault(day.ProfileId) + day.ListenSeconds;

            foreach (var (episodeId, seconds) in day.EpisodeSeconds ?? new Dictionary<string, int>())
            {
                var feedId = day.EpisodeFeeds?.GetValueOrDefault(episodeId);
                var stationId = day.EpisodeStations?.GetValueOrDefault(episodeId);
                if (!string.IsNullOrEmpty(feedId))
                {
                    episodeFeeds[episodeId] = feedId;
                    result.FeedSeconds[feedId] = result.FeedSeconds.GetValueOrDefault(feedId) + seconds;
                }
                if (!string.IsNullOrEmpty(stationId))
                {
                    episodeStations[episodeId] = stationId;
                    result.StationSeconds[stationId] =
                        result.StationSeconds.GetValueOrDefault(stationId) + seconds;
                }

                if (seconds >= CountedEpisodeSeconds)
                    countedEpisodes.Add(episodeId);
            }
        }

        result.StationIds = countedEpisodes
            .Select(id => episodeStations.GetValueOrDefault(id))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet();

        result.Stats = new RewindStatsDto
        {
            ListenMinutes = (int)(result.TotalSeconds / 60),
            EpisodeCount = countedEpisodes.Count,
            FeedCount = countedEpisodes
                .Select(id => episodeFeeds.GetValueOrDefault(id))
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct()
                .Count(),
            StationCount = result.StationIds.Count
        };

        return result;
    }

    private async Task<string> ResolvePodcastImageAsync(Feed feed)
    {
        if (!string.IsNullOrWhiteSpace(feed.ImageUrl))
            return feed.ImageUrl;

        // Some feeds omit a channel image; the episodes usually still carry one.
        var episodes = await _episodes.FindByFeedIdAsync(feed.Id);
        return episodes
            .Select(e => e.ImageUrl)
            .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url)) ?? string.Empty;
    }

    private async Task ApplyStationOwnershipAsync(AggregateResult aggregate, string accountId)
    {
        if (aggregate.StationIds.Count == 0)
        {
            aggregate.Stats.OwnedStationCount = 0;
            aggregate.Stats.FollowedStationCount = 0;
            return;
        }

        var stations = await _stations.GetByIdsAsync(aggregate.StationIds);
        var owned = stations.Count(s => s.AccountId == accountId);
        aggregate.Stats.OwnedStationCount = owned;
        aggregate.Stats.FollowedStationCount = Math.Max(0, aggregate.StationIds.Count - owned);
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private sealed class AggregateResult
    {
        public long TotalSeconds { get; set; }
        public Dictionary<string, long> ProfileSeconds { get; } = new();
        public Dictionary<string, long> FeedSeconds { get; } = new();
        public Dictionary<string, long> StationSeconds { get; } = new();
        public HashSet<string> StationIds { get; set; } = new();
        public RewindStatsDto Stats { get; set; } = new();
    }
}
