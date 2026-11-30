using System.Text.Json.Serialization;

namespace Ohrbob.Web.Models;

/// <summary>
/// The PodcastIndex <c>podcasts/byfeedurl</c> payload. Only the fields the
/// feed-details page renders are modelled; the API keeps adding fields.
/// </summary>
public class PodcastFeedDetails
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("link")]
    public string Link { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("author")]
    public string Author { get; set; } = string.Empty;

    [JsonPropertyName("ownerName")]
    public string OwnerName { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("artwork")]
    public string Artwork { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; set; } = string.Empty;

    /// <summary>
    /// PodcastIndex has historically reported this as 0/1 and more recently as a
    /// JSON boolean, so keep it loose and expose <see cref="IsExplicit"/>.
    /// </summary>
    [JsonPropertyName("explicit")]
    public object? Explicit { get; set; }

    [JsonIgnore]
    public bool IsExplicit => ExplicitValue.IsTrue(Explicit);

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("categories")]
    public Dictionary<string, string>? Categories { get; set; }

    [JsonPropertyName("episodeCount")]
    public int EpisodeCount { get; set; }

    /// <summary>Unix seconds.</summary>
    [JsonPropertyName("lastUpdateTime")]
    public long? LastUpdateTime { get; set; }

    [JsonPropertyName("updateFrequency")]
    public string? UpdateFrequency { get; set; }

    [JsonPropertyName("contentType")]
    public string? ContentType { get; set; }

    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("dead")]
    public int Dead { get; set; }

    [JsonPropertyName("keywords")]
    public string? Keywords { get; set; }
}

public class PodcastIndexFeedResponse
{
    [JsonPropertyName("feed")]
    public PodcastFeedDetails? Feed { get; set; }
}

public class PodcastEpisode
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("link")]
    public string Link { get; set; } = string.Empty;

    [JsonPropertyName("guid")]
    public string Guid { get; set; } = string.Empty;

    /// <summary>Unix seconds.</summary>
    [JsonPropertyName("datePublished")]
    public long DatePublished { get; set; }

    [JsonPropertyName("datePublishedPretty")]
    public string DatePublishedPretty { get; set; } = string.Empty;

    [JsonPropertyName("enclosureUrl")]
    public string EnclosureUrl { get; set; } = string.Empty;

    [JsonPropertyName("duration")]
    public int? Duration { get; set; }

    [JsonPropertyName("explicit")]
    public object? Explicit { get; set; }

    [JsonIgnore]
    public bool IsExplicit => ExplicitValue.IsTrue(Explicit);

    [JsonPropertyName("episode")]
    public int? EpisodeNumber { get; set; }

    [JsonPropertyName("season")]
    public int? Season { get; set; }

    [JsonPropertyName("episodeType")]
    public string? EpisodeType { get; set; }

    [JsonIgnore]
    public DateTimeOffset? PublishedAt =>
        DatePublished > 0 ? DateTimeOffset.FromUnixTimeSeconds(DatePublished) : null;
}

public class PodcastIndexEpisodesResponse
{
    [JsonPropertyName("items")]
    public List<PodcastEpisode>? Items { get; set; }

    [JsonPropertyName("count")]
    public int Count { get; set; }
}

internal static class ExplicitValue
{
    public static bool IsTrue(object? value)
    {
        return value switch
        {
            bool boolean => boolean,
            int number => number == 1,
            long number => number == 1,
            string text => text is "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase),
            System.Text.Json.JsonElement element => element.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.Number => element.TryGetInt32(out var number) && number == 1,
                System.Text.Json.JsonValueKind.String => element.GetString() is "1" or "true",
                _ => false
            },
            _ => false
        };
    }
}
