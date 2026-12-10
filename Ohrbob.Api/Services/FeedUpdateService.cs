using Microsoft.Extensions.Options;
using Ohrbob.Api.Configuration;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Text;
using Feed = Ohrbob.Server.Shared.Data.Feed;

namespace Ohrbob.Api.Services;

/// <summary>Result of refreshing one feed.</summary>
public sealed record FeedRefreshOutcome(bool Success, string? Error, long EpisodeCount);

/// <summary>What caused a refresh: the background schedule or a user's "refresh now".</summary>
public enum RefreshTrigger
{
    Scheduled,
    Manual
}

/// <summary>
/// Fetches one feed, stores its metadata and episodes, and deduces when it should be
/// polled again (see <see cref="FeedRefreshScheduler"/>). Shared by the background
/// <see cref="FeedUpdateWorker"/> and the manual "refresh" endpoint.
/// </summary>
public class FeedUpdateService
{
    /// <summary>How long to wait before retrying a feed that could not be read.</summary>
    public static readonly TimeSpan RetryDelayAfterFailure = TimeSpan.FromMinutes(15);

    private readonly IFeedReader _reader;
    private readonly FeedsService _feedsService;
    private readonly EpisodesService _episodesService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FeedUpdateService> _logger;
    private readonly TimeSpan _retryWindow;

    public FeedUpdateService(
        IFeedReader reader,
        FeedsService feedsService,
        EpisodesService episodesService,
        TimeProvider timeProvider,
        IOptions<FeedRefreshOptions> refreshOptions,
        ILogger<FeedUpdateService> logger)
    {
        _reader = reader;
        _feedsService = feedsService;
        _episodesService = episodesService;
        _timeProvider = timeProvider;
        _logger = logger;
        _retryWindow = refreshOptions.Value.RetryWindow;
    }

    /// <summary>
    /// True when the feed's deduced schedule says it is worth fetching now. Feeds that
    /// predate scheduling fall back to the historic hourly cadence.
    /// </summary>
    public static bool IsDue(Feed feed, DateTime now)
    {
        if (feed.NextUpdateAt.HasValue)
            return now >= feed.NextUpdateAt.Value;

        return !feed.LastUpdated.HasValue || feed.LastUpdated.Value <= now.AddHours(-1);
    }

    /// <summary>
    /// Refreshes the feed with the given id. Returns <c>null</c> when no such feed exists.
    /// Failures are reported in <see cref="FeedRefreshOutcome"/> and schedule a retry.
    /// </summary>
    public async Task<FeedRefreshOutcome?> RefreshAsync(
        string feedId,
        CancellationToken cancellationToken = default,
        RefreshTrigger trigger = RefreshTrigger.Scheduled)
    {
        var feed = await _feedsService.GetAsync(feedId);
        if (feed == null) return null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            var parsed = await _reader.ReadAsync(feed.Url, cancellationToken);

            feed.Title = HtmlText.ToPlainText(parsed.Title ?? feed.Title);
            feed.Description = parsed.Description ?? feed.Description;
            feed.ImageUrl = parsed.ImageUrl ?? feed.ImageUrl;
            feed.Category = FeedMetadataParser.ParseCategory(parsed.Xml);
            feed.Keywords = FeedMetadataParser.ParseKeywords(parsed.Xml) ?? feed.Keywords;
            feed.UpdateFrequencyRrule = FeedMetadataParser.ParseUpdateFrequencyRrule(parsed.Xml);
            feed.LastUpdated = now;

            // Append-only episode sync: historic episodes are retained, new items are added,
            // re-seen items get refreshed metadata.
            var countBefore = await _episodesService.CountByFeedIdAsync(feed.Id);
            var isInitialHydration = countBefore == 0;
            await FeedEpisodeSyncService.SyncAsync(
                _episodesService, feed, parsed.Items, now, isInitialHydration);

            var episodes = await _episodesService.FindByFeedIdAsync(feed.Id);
            var foundNew = episodes.Count > countBefore;
            var plan = FeedRefreshScheduler.Compute(
                now,
                feed.UpdateFrequencyRrule,
                feed.LastUpdated,
                episodes.Select(e => new FeedEpisodeObservation(e.PublishedAt, e.FirstSeenAt)));

            var wasRetry = feed.PendingSince.HasValue;
            // Requests that land shortly after the expected slot are the interesting ones:
            // catch-up polls much later must not open a retry window for a missed release.
            var nearSlot = feed.NextUpdateAt.HasValue
                && now <= feed.NextUpdateAt.Value + _retryWindow;

            if (episodes.Count == 0)
            {
                // A feed that has never produced an episode has no pattern to schedule
                // from; check back soon instead of making the user wait an hour.
                feed.PendingSince = null;
                feed.ConsecutiveMisses = 0;
                feed.NextUpdateAt = now.AddMinutes(1);
            }
            else if (foundNew)
            {
                feed.PendingSince = null;
                feed.ConsecutiveMisses = 0;
                feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
            }
            else if (trigger == RefreshTrigger.Manual)
            {
                // A manual refresh never opens a window and never counts a miss, but while
                // one is already open it keeps polling on the existing retry timeline.
                if (wasRetry)
                {
                    var retryAt = FeedRefreshLearner.NextRetryAt(
                        feed.PendingSince!.Value, now, _retryWindow);
                    if (retryAt.HasValue)
                    {
                        feed.NextUpdateAt = retryAt.Value;
                    }
                    else
                    {
                        feed.PendingSince = null;
                        feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
                    }
                }
                else
                {
                    feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
                }
            }
            else if (wasRetry && now > feed.PendingSince!.Value + _retryWindow)
            {
                // Catch-up after downtime: the retry window already closed before this
                // poll ran, so it is not a miss and must not be punished.
                feed.PendingSince = null;
                feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
            }
            else if (wasRetry || (plan.Cadence != FeedRefreshCadence.Hourly && nearSlot))
            {
                // An expected release did not show up: retry densely for a while, then
                // count the miss and step the normal schedule down.
                feed.PendingSince ??= now;
                var retryAt = FeedRefreshLearner.NextRetryAt(
                    feed.PendingSince.Value, now, _retryWindow);
                if (retryAt.HasValue)
                {
                    feed.NextUpdateAt = retryAt.Value;
                }
                else
                {
                    feed.ConsecutiveMisses++;
                    feed.PendingSince = null;
                    feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
                }
            }
            else
            {
                // Catch-up poll or hourly fallback: reschedule normally, state unchanged.
                feed.NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses);
            }

            await _feedsService.UpdateAsync(feed);

            _logger.LogInformation(
                "Updated feed {Url}: {EpisodeCount} episodes, next poll {NextUpdateAt:u} ({Cadence}{Rrule})",
                feed.Url, episodes.Count, feed.NextUpdateAt, plan.Cadence,
                plan.FromRrule ? ", from rrule" : string.Empty);

            return new FeedRefreshOutcome(true, null, episodes.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update feed: {Url}", feed.Url);

            feed.NextUpdateAt = now.Add(RetryDelayAfterFailure);
            await _feedsService.UpdateAsync(feed);

            var episodeCount = await _episodesService.CountByFeedIdAsync(feed.Id);
            return new FeedRefreshOutcome(false, ex.Message, episodeCount);
        }
    }

    /// <summary>
    /// Applies the quiet-mode floors on top of a normal schedule: after repeated misses a
    /// learned slot is stretched to at least the step-down interval, and a feed with no
    /// learned slot is polled less often once it has been silent for weeks.
    /// </summary>
    private static DateTime ApplyQuietMode(
        FeedRefreshPlan plan, IReadOnlyList<Episode> episodes, DateTime now, int consecutiveMisses)
    {
        var next = plan.NextUpdateAt;

        if (plan.Cadence != FeedRefreshCadence.Hourly)
        {
            var floor = FeedRefreshLearner.StepDownInterval(consecutiveMisses);
            if (floor.HasValue && now + floor.Value > next) next = now + floor.Value;
        }
        else
        {
            var newest = FeedRefreshLearner
                .ResolveObservations(now, episodes.Select(e => new FeedEpisodeObservation(e.PublishedAt, e.FirstSeenAt)))
                .Select(o => (DateTime?)o.AppearanceAt)
                .LastOrDefault();

            var quiet = FeedRefreshLearner.QuietIntervalWithoutSlot(newest, now);
            if (quiet.HasValue && now + quiet.Value > next) next = now + quiet.Value;
        }

        return next;
    }
}
