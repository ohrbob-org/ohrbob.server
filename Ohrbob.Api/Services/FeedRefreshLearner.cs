namespace Ohrbob.Api.Services;

/// <summary>One episode as the feed store knows it: when it claimed to be published and when we first saw it.</summary>
public sealed record FeedEpisodeObservation(DateTime? PublishedAt, DateTime? FirstSeenAt);

/// <summary>When an episode actually appeared to listeners, and what it claimed as its publication date.</summary>
public sealed record ResolvedFeedObservation(DateTime AppearanceAt, DateTime? PublishedAt);

/// <summary>
/// Learns a feed's publishing rhythm from what we have actually observed. Feeds lie or drift on
/// their publication dates, so "appearance" prefers the moment we first saw an episode — as long as
/// that moment is close enough to the claimed publication date to be plausible. Also owns the retry
/// timeline used while an episode is expected, and the step-down intervals for feeds that miss.
/// </summary>
public static class FeedRefreshLearner
{
    /// <summary>Older history stops describing today's rhythm, so it is ignored.</summary>
    public const int HistoryDays = 365;

    /// <summary>
    /// Only the newest appearances describe today's rhythm; keeping a decade of history would
    /// let a stale pattern outvote a rhythm change or a DST shift for far too long.
    /// </summary>
    public const int MaxRecentObservations = 10;

    /// <summary>How far apart first sighting and publication date may be and still be the same event.</summary>
    public static readonly TimeSpan ReliabilityTolerance = TimeSpan.FromHours(6);

    /// <summary>Attempts are dense for the expected publishing window, then hourly.</summary>
    public static readonly TimeSpan DenseRetryWindow = TimeSpan.FromHours(2);

    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(5);

    public static IReadOnlyList<ResolvedFeedObservation> ResolveObservations(
        DateTime now, IEnumerable<FeedEpisodeObservation> observations)
    {
        now = NormalizeUtc(now);
        var horizon = now.AddDays(-HistoryDays);

        return (observations ?? Enumerable.Empty<FeedEpisodeObservation>())
            .Select(Resolve)
            .Where(resolved => resolved != null)
            .Select(resolved => resolved!)
            .Where(resolved => resolved.AppearanceAt >= horizon && resolved.AppearanceAt <= now)
            .OrderBy(resolved => resolved.AppearanceAt)
            .ToList();
    }

    private static ResolvedFeedObservation? Resolve(FeedEpisodeObservation observation)
    {
        var published = Normalize(observation.PublishedAt);
        var firstSeen = Normalize(observation.FirstSeenAt);

        if (firstSeen.HasValue && published.HasValue
            && (firstSeen.Value - published.Value).Duration() <= ReliabilityTolerance)
            return new ResolvedFeedObservation(firstSeen.Value, published);

        if (published.HasValue)
            return new ResolvedFeedObservation(published.Value, published);

        if (firstSeen.HasValue)
            return new ResolvedFeedObservation(firstSeen.Value, null);

        return null;
    }

    /// <summary>
    /// Newest appearance across all episodes, ignoring the learning horizon. Quiet-mode
    /// decisions care how long a feed has been silent, so a feed that has been quiet for over
    /// a year must still see its last episode instead of looking like it never published.
    /// </summary>
    public static DateTime? NewestAppearance(DateTime now, IEnumerable<FeedEpisodeObservation> observations)
    {
        now = NormalizeUtc(now);

        return (observations ?? Enumerable.Empty<FeedEpisodeObservation>())
            .Select(Resolve)
            .Where(resolved => resolved != null)
            .Select(resolved => resolved!)
            .Where(resolved => resolved.AppearanceAt <= now)
            .Select(resolved => (DateTime?)resolved.AppearanceAt)
            .Max();
    }

    /// <summary>
    /// The moments to retry while waiting for an episode that should have appeared: five-minute
    /// attempts for the first half hour, then every thirty minutes up to the dense window, and
    /// hourly to the end of the retry window.
    /// </summary>
    public static IReadOnlyList<TimeSpan> RetryOffsets(TimeSpan retryWindow)
    {
        var offsets = new List<TimeSpan>
        {
            FirstRetryDelay,
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(20),
            TimeSpan.FromMinutes(30)
        };

        var denseEnd = retryWindow < DenseRetryWindow ? retryWindow : DenseRetryWindow;
        for (var minutes = 60; TimeSpan.FromMinutes(minutes) <= denseEnd; minutes += 30)
            offsets.Add(TimeSpan.FromMinutes(minutes));

        if (offsets[^1] < denseEnd)
            offsets.Add(denseEnd);

        for (var hour = 3; hour <= (int)Math.Floor(retryWindow.TotalHours); hour++)
            offsets.Add(TimeSpan.FromHours(hour));

        return offsets.Distinct().OrderBy(offset => offset).ToList();
    }

    /// <summary>The next retry after <paramref name="now"/>, or <c>null</c> once the window has closed.</summary>
    public static DateTime? NextRetryAt(DateTime pendingSince, DateTime now, TimeSpan retryWindow)
    {
        pendingSince = NormalizeUtc(pendingSince);
        now = NormalizeUtc(now);

        foreach (var offset in RetryOffsets(retryWindow))
        {
            var at = pendingSince + offset;
            if (at > now) return at;
        }

        return null;
    }

    /// <summary>Maximum normal-poll interval for the miss count; null means no step-down.</summary>
    public static TimeSpan? StepDownInterval(int consecutiveMisses) => consecutiveMisses switch
    {
        >= 14 => TimeSpan.FromDays(7),
        >= 7 => TimeSpan.FromDays(3),
        >= 3 => TimeSpan.FromDays(1),
        _ => null
    };

    /// <summary>Interval for a feed with no learned slot; null while it is still fresh.</summary>
    public static TimeSpan? QuietIntervalWithoutSlot(DateTime? newestAppearance, DateTime now)
    {
        if (!newestAppearance.HasValue) return null;

        var elapsedDays = (NormalizeUtc(now) - NormalizeUtc(newestAppearance.Value)).TotalDays;
        if (elapsedDays >= 30) return TimeSpan.FromDays(7);
        if (elapsedDays >= 14) return TimeSpan.FromDays(1);
        return null;
    }

    private static DateTime? Normalize(DateTime? value) => value.HasValue ? NormalizeUtc(value.Value) : null;

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
