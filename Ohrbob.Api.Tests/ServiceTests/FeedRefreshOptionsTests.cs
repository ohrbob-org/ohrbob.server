using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ohrbob.Api.Configuration;

namespace Ohrbob.Api.Tests.ServiceTests;

public class FeedRefreshOptionsTests
{
    [TestCase("2", 2)]
    [TestCase("4", 4)]
    [TestCase("1", 1)]
    [TestCase("24", 24)]
    [TestCase("0", 2)]
    [TestCase("-5", 2)]
    [TestCase("999", 24)]
    [TestCase("abc", 2)]
    [TestCase(null, 2)]
    public void RetryWindow_HonoursValidHours_AndFallsBackOrClamps(string? configured, int expectedHours)
    {
        var options = new FeedRefreshOptions { RetryWindowHours = configured };
        Assert.That(options.RetryWindow, Is.EqualTo(TimeSpan.FromHours(expectedHours)));
    }

    [Test]
    public void RetryWindow_DefaultsToTwoHours_WhenNotConfigured()
    {
        var options = new FeedRefreshOptions();
        Assert.That(options.RetryWindow, Is.EqualTo(TimeSpan.FromHours(2)));
    }

    [TestCase("abc", 2)]
    [TestCase("0", 2)]
    [TestCase("24", 24)]
    [TestCase("999", 24)]
    public void ConfigurationBinding_NeverThrows_AndFallsBackOrClamps(string raw, int expectedHours)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{FeedRefreshOptions.ConfigSection}:RetryWindowHours"] = raw
            })
            .Build();

        var services = new ServiceCollection();
        services.Configure<FeedRefreshOptions>(configuration.GetSection(FeedRefreshOptions.ConfigSection));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<FeedRefreshOptions>>().Value;

        Assert.That(options.RetryWindow, Is.EqualTo(TimeSpan.FromHours(expectedHours)));
    }

    [Test]
    public void ConfigurationBinding_DefaultsToTwoHours_WhenAbsent()
    {
        var configuration = new ConfigurationBuilder().Build();

        var services = new ServiceCollection();
        services.Configure<FeedRefreshOptions>(configuration.GetSection(FeedRefreshOptions.ConfigSection));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<FeedRefreshOptions>>().Value;

        Assert.That(options.RetryWindow, Is.EqualTo(TimeSpan.FromHours(2)));
    }
}
