namespace Ohrbob.Api.Configuration;

public sealed class FeedRefreshOptions
{
    public const string ConfigSection = "FeedRefresh";

    /// <summary>Raw configured value; unparsable or absent means the default.</summary>
    public string? RetryWindowHours { get; set; }

    /// <summary>Validated retry-window length: 2 h when absent/unparsable or &lt;= 0, clamped to at most 24 h.</summary>
    public TimeSpan RetryWindow =>
        int.TryParse(RetryWindowHours, out var hours) && hours > 0
            ? TimeSpan.FromHours(Math.Min(hours, 24))
            : TimeSpan.FromHours(2);
}
