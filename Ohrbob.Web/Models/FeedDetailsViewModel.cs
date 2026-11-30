using System.Globalization;
using Ohrbob.Server.Shared.Text;

namespace Ohrbob.Web.Models;

/// <summary>
/// Everything the feed-details view renders, resolved from PodcastIndex with the
/// Discover summary as a fallback when PodcastIndex has no data for the URL.
/// </summary>
public class FeedDetailsViewModel
{
    public string FeedUrl { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string OwnerName { get; init; } = string.Empty;
    public string ImageUrl { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Link { get; init; } = string.Empty;
    public string Language { get; init; } = string.Empty;
    public string LanguageCode { get; init; } = "—";
    public string Category { get; init; } = string.Empty;
    public string ReleaseFrequency { get; init; } = "Unknown";
    public bool Explicit { get; init; }
    public DateTimeOffset? LastUpdated { get; init; }
    public int EpisodeCount { get; init; }
    public int? AverageDurationMinutes { get; init; }
    public int ReleasedThisYear { get; init; }
    public IReadOnlyList<string> Topics { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<PodcastEpisode> Episodes { get; init; } = Array.Empty<PodcastEpisode>();
    public string FeedColor { get; init; } = "#FC5D00";
    public bool HasFeedData { get; init; }

    public PodcastEpisode? LatestEpisode =>
        Episodes.Count == 0 ? null : Episodes[0];

    public static FeedDetailsViewModel Create(
        string feedUrl,
        PodcastFeedDetails? feed,
        IEnumerable<PodcastEpisode>? episodes,
        string? fallbackTitle = null,
        string? fallbackImage = null,
        string? fallbackAuthor = null,
        string? fallbackDescription = null)
    {
        var ordered = (episodes ?? Enumerable.Empty<PodcastEpisode>())
            .OrderByDescending(e => e.DatePublished)
            .ToList();

        var categories = new List<string>();
        if (feed?.Categories is { Count: > 0 })
        {
            categories.AddRange(feed.Categories.Values);
        }
        if (!string.IsNullOrWhiteSpace(feed?.Category) &&
            !categories.Contains(feed.Category, StringComparer.OrdinalIgnoreCase))
        {
            categories.Insert(0, feed.Category);
        }

        var topics = categories
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        var tags = new List<string>();
        if (!string.IsNullOrWhiteSpace(feed?.Keywords))
        {
            tags.AddRange(feed.Keywords
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        tags.AddRange(topics);

        var keywordTags = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => "#" + t.Trim().ToLowerInvariant().Replace(' ', '-'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        var durations = ordered
            .Where(e => e.Duration is > 0)
            .Select(e => e.Duration!.Value)
            .ToList();

        DateTimeOffset? latestDate = null;
        foreach (var published in ordered.Select(e => e.PublishedAt).Where(d => d.HasValue))
        {
            if (latestDate is null || published > latestDate)
            {
                latestDate = published;
            }
        }

        var lastUpdated = feed?.LastUpdateTime is > 0
            ? DateTimeOffset.FromUnixTimeSeconds(feed.LastUpdateTime.Value)
            : latestDate;

        return new FeedDetailsViewModel
        {
            FeedUrl = feedUrl,
            Title = FirstNonEmpty(feed?.Title, fallbackTitle, feedUrl),
            Author = FirstNonEmpty(feed?.Author, fallbackAuthor, feed?.OwnerName, string.Empty),
            OwnerName = FirstNonEmpty(feed?.OwnerName, feed?.Author, fallbackAuthor, string.Empty),
            ImageUrl = FirstNonEmpty(feed?.Image, feed?.Artwork, fallbackImage, string.Empty),
            Description = HtmlText.ToDisplayText(
                FirstNonEmpty(feed?.Description, fallbackDescription, string.Empty)),
            Link = FirstNonEmpty(feed?.Link, string.Empty),
            Language = LanguageName(feed?.Language),
            LanguageCode = string.IsNullOrWhiteSpace(feed?.Language)
                ? "—"
                : feed.Language.Trim().Split('-')[0].ToUpperInvariant(),
            Category = FirstNonEmpty(feed?.Category, topics.FirstOrDefault(), "Podcast"),
            ReleaseFrequency = NormaliseFrequency(feed?.UpdateFrequency, ordered),
            Explicit = feed?.IsExplicit == true || ordered.Any(e => e.IsExplicit),
            LastUpdated = lastUpdated,
            EpisodeCount = feed?.EpisodeCount > 0 ? feed.EpisodeCount : ordered.Count,
            AverageDurationMinutes = durations.Count == 0
                ? null
                : (int)Math.Round(durations.Average() / 60d, MidpointRounding.AwayFromZero),
            ReleasedThisYear = ordered.Count(e => e.PublishedAt?.Year == DateTimeOffset.UtcNow.Year),
            Topics = topics,
            Tags = keywordTags,
            Episodes = ordered,
            FeedColor = FeedDetailColours.For(feedUrl),
            HasFeedData = feed is not null
        };
    }

    /// <summary>
    /// Turns Podcasting 2.0 update-frequency declarations (plain words or an RRULE)
    /// into a short label, falling back to the median gap between recent episodes.
    /// </summary>
    public static string NormaliseFrequency(string? updateFrequency, IReadOnlyList<PodcastEpisode> episodes)
    {
        if (!string.IsNullOrWhiteSpace(updateFrequency))
        {
            var value = updateFrequency.Trim();

            if (value.StartsWith("FREQ=", StringComparison.OrdinalIgnoreCase))
            {
                var rule = value
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault(part => part.StartsWith("FREQ=", StringComparison.OrdinalIgnoreCase));

                var frequency = rule is null
                    ? null
                    : rule["FREQ=".Length..].Trim().ToUpperInvariant();
                return frequency switch
                {
                    "DAILY" => "Daily",
                    "WEEKLY" => "Weekly",
                    "MONTHLY" => "Monthly",
                    "YEARLY" => "Yearly",
                    "HOURLY" => "Hourly",
                    _ => "Irregular"
                };
            }

            return value.Length == 0
                ? "Unknown"
                : char.ToUpperInvariant(value[0]) + value[1..];
        }

        var dates = episodes
            .Select(e => e.PublishedAt)
            .Where(d => d.HasValue)
            .Select(d => d!.Value)
            .OrderByDescending(d => d)
            .Take(9)
            .ToList();

        if (dates.Count < 2) return "Unknown";

        var gaps = new List<double>();
        for (var i = 0; i < dates.Count - 1; i++)
        {
            gaps.Add(Math.Abs((dates[i] - dates[i + 1]).TotalDays));
        }

        gaps.Sort();
        var median = gaps[gaps.Count / 2];

        return median switch
        {
            <= 1.5 => "Daily",
            <= 3.5 => "Several times a week",
            <= 8.5 => "Weekly",
            <= 16 => "Fortnightly",
            <= 35 => "Monthly",
            _ => "Irregular"
        };
    }

    private static string LanguageName(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return "Unknown";

        try
        {
            return CultureInfo.GetCultureInfo(language.Trim()).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return language.Trim().ToUpperInvariant();
        }
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;
}

/// <summary>A stable feed colour drawn from the Metro palette, so a feed keeps its stripe.</summary>
public static class FeedDetailColours
{
    private static readonly string[] Palette =
    {
        "#FC5D00", // orange
        "#544FF4", // violet
        "#FDB200", // yellow
        "#001957", // navy
        "#FF3D8B", // pink
        "#1BA1E2"  // blue
    };

    public static string For(string feedUrl)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var character in (feedUrl ?? string.Empty).ToLowerInvariant())
            {
                hash ^= character;
                hash *= 16777619u;
            }
            return Palette[hash % (uint)Palette.Length];
        }
    }
}
