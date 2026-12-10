using Ohrbob.Api.Services;

namespace Ohrbob.Api.Tests.ServiceTests;

public class FeedRefreshLearnerTests
{
    private static readonly DateTime Now = Utc(11, 4, 12);

    private static DateTime Utc(int month, int day, int hour, int minute = 0) =>
        new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    [Test]
    public void ResolveObservations_IgnoresEpisodesWithoutAnyDate()
    {
        var resolved = FeedRefreshLearner.ResolveObservations(Now, new[]
        {
            new FeedEpisodeObservation(null, null),
            new FeedEpisodeObservation(null, Utc(11, 1, 5))
        });
        Assert.That(resolved, Has.Count.EqualTo(1));
        Assert.That(resolved[0].AppearanceAt, Is.EqualTo(Utc(11, 1, 5)));
    }

    [Test]
    public void ResolveObservations_PrefersFirstSeen_WhenCloseToPublished()
    {
        var resolved = FeedRefreshLearner.ResolveObservations(Now, new[]
        {
            new FeedEpisodeObservation(Utc(11, 1, 5), Utc(11, 1, 5, 7))
        });
        Assert.That(resolved[0].AppearanceAt, Is.EqualTo(Utc(11, 1, 5, 7)));
    }

    [Test]
    public void ResolveObservations_FallsBackToPublished_WhenFirstSeenIsStale()
    {
        var resolved = FeedRefreshLearner.ResolveObservations(Now, new[]
        {
            new FeedEpisodeObservation(Utc(11, 1, 5), Utc(11, 1, 20, 5))
        });
        Assert.That(resolved[0].AppearanceAt, Is.EqualTo(Utc(11, 1, 5)));
    }

    [Test]
    public void ResolveObservations_DropsHistoryOlderThanOneYear()
    {
        var resolved = FeedRefreshLearner.ResolveObservations(Now, new[]
        {
            new FeedEpisodeObservation(Utc(11, 1, 5).AddDays(-400), Utc(11, 1, 5).AddDays(-400))
        });
        Assert.That(resolved, Is.Empty);
    }

    [Test]
    public void RetryOffsets_DefaultWindow_EndsAtTwoHours()
    {
        var offsets = FeedRefreshLearner.RetryOffsets(TimeSpan.FromHours(2));
        Assert.That(offsets.Take(4), Is.EqualTo(new[] { TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30) }));
        Assert.That(offsets[^1], Is.EqualTo(TimeSpan.FromHours(2)));
        Assert.That(offsets, Does.Contain(TimeSpan.FromMinutes(60)));
        Assert.That(offsets, Does.Not.Contain(TimeSpan.FromMinutes(180)));
    }

    [Test]
    public void RetryOffsets_FourHours_AddsThreeAndFourHourAttempts()
    {
        var offsets = FeedRefreshLearner.RetryOffsets(TimeSpan.FromHours(4));
        Assert.That(offsets.TakeLast(2), Is.EqualTo(new[] { TimeSpan.FromHours(3), TimeSpan.FromHours(4) }));
        Assert.That(offsets.Count(o => o > TimeSpan.FromHours(2)), Is.EqualTo(2));
    }

    [Test]
    public void NextRetryAt_AtABoundary_ReturnsTheNextOffset()
    {
        var pendingSince = Utc(11, 4, 5);
        var atFiveMinutes = pendingSince.AddMinutes(5);
        Assert.That(
            FeedRefreshLearner.NextRetryAt(pendingSince, atFiveMinutes, TimeSpan.FromHours(2)),
            Is.EqualTo(pendingSince.AddMinutes(10)));
    }

    [Test]
    public void NextRetryAt_AfterTheWindow_ReturnsNull()
    {
        var pendingSince = Utc(11, 4, 5);
        Assert.That(
            FeedRefreshLearner.NextRetryAt(pendingSince, pendingSince.AddHours(2), TimeSpan.FromHours(2)),
            Is.Null);
    }

    [TestCase(0, 0)]
    [TestCase(2, 0)]
    [TestCase(3, 1)]
    [TestCase(6, 1)]
    [TestCase(7, 3)]
    [TestCase(13, 3)]
    [TestCase(14, 7)]
    [TestCase(50, 7)]
    public void StepDownInterval_UsesTheMissTable(int misses, int expectedDays)
    {
        var interval = FeedRefreshLearner.StepDownInterval(misses);
        Assert.That(interval, Is.EqualTo(expectedDays == 0 ? null : TimeSpan.FromDays(expectedDays)));
    }

    [Test]
    public void QuietIntervalWithoutSlot_StepsDownByElapsedDays()
    {
        Assert.That(FeedRefreshLearner.QuietIntervalWithoutSlot(Now.AddDays(-13), Now), Is.Null);
        Assert.That(FeedRefreshLearner.QuietIntervalWithoutSlot(Now.AddDays(-14), Now), Is.EqualTo(TimeSpan.FromDays(1)));
        Assert.That(FeedRefreshLearner.QuietIntervalWithoutSlot(Now.AddDays(-30), Now), Is.EqualTo(TimeSpan.FromDays(7)));
    }
}
