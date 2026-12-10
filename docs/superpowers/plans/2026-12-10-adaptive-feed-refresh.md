# Adaptive Feed Refresh Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Learn when each feed actually publishes, poll just after that slot, retry quickly when a release is late, and back off when a feed goes quiet.

**Architecture:** A pure `FeedRefreshLearner` resolves appearance times from episode history (≤ 1 year) and provides the retry timeline, step-down and quiet-mode intervals. `FeedRefreshScheduler` keeps its existing slot/cadence logic but consumes the learner's observations. `FeedUpdateService` runs the state machine on `Feed.PendingSince` / `Feed.ConsecutiveMisses` and persists `Episode.FirstSeenAt`.

**Tech Stack:** .NET 10, ASP.NET Core, MongoDB driver, NUnit, `Microsoft.Extensions.Options`.

**Spec:** `docs/superpowers/specs/2026-12-10-adaptive-feed-refresh-design.md`

## Global Constraints

- All scheduling times are UTC (`DateTimeKind.Utc`).
- Episodes are append-only; never delete episodes.
- Every new field is added to the owning service's `GetUpdateDefinition`, or updates silently drop it.
- Schema change ships as idempotent `IMigration` version `0.0.19`, registered in `Ohrbob.Api/Program.cs`.
- `FeedRefresh__RetryWindowHours` default `2`; values ≤ 0 or unparsable → `2`; clamp to `24`.
- Retry timeline: `+5, +10, +20, +30` min, then every 30 min up to `min(max, 2 h)`, then one try per full hour (`3 h, 4 h, …`) up to the maximum.
- Step-down by consecutive misses: `0–2` normal, `3–6` at most daily, `7–13` at most every 3 days, `14+` at most weekly.
- No new API route; no UI change.

## Known Limitations

- Crash between episode writes and feed-state writes can cost one wasted retry cycle / one spurious miss (no write transaction).
- Multiple API instances would poll the same feed concurrently (pre-existing, no feed claim).

## Review Focus

- An episode with no `PublishedAt` and no `FirstSeenAt` must be ignored, not crash the learner, and the feed must stay on the hourly fallback. Pinned in Task 2.
- A retry computed at exactly a timeline boundary must pick the *next* offset, never return the current time (no busy loop). Pinned in Task 2.
- A first-seen timestamp far after `PublishedAt` (stale poll) must fall back to `PublishedAt`. Pinned in Task 2.
- `RetryWindowHours` of `0`, a negative number, or `999` must fall back/clamp instead of producing a zero or huge window. Pinned in Task 1.
- A manual refresh while a retry window is open must keep the window alive (schedule its next retry), not cancel it. Pinned in Task 4.

---

### Task 1: Schema, options, and migration

**Files:**
- Modify: `Ohrbob.Server.Shared/Data/Episode.cs`
- Modify: `Ohrbob.Server.Shared/Data/Feed.cs`
- Modify: `Ohrbob.Api/Services/EpisodesService.cs:13-25`
- Modify: `Ohrbob.Api/Services/FeedsService.cs:21-33`
- Create: `Ohrbob.Api/Configuration/FeedRefreshOptions.cs`
- Create: `Ohrbob.Api/Migrations/Migration_0_0_19_FeedFirstSeen.cs`
- Modify: `Ohrbob.Api/Program.cs` (option registration near line 89, migration registration near line 116)
- Modify: `Ohrbob.Api/appsettings.json`
- Modify: `.env-example`
- Test: `Ohrbob.Api.Tests/ServiceTests/FeedFirstSeenMigrationTests.cs`
- Test: `Ohrbob.Api.Tests/ServiceTests/FeedRefreshOptionsTests.cs`

**Interfaces:**
- Produces: `Episode.FirstSeenAt : DateTime?`, `Feed.PendingSince : DateTime?`, `Feed.ConsecutiveMisses : int`.
- Produces: `FeedRefreshOptions { const string ConfigSection = "FeedRefresh"; int RetryWindowHours { get; set; } = 2; TimeSpan RetryWindow { get; } }`.

- [ ] **Step 1: Write the failing options test**

```csharp
[TestCase(2, 2)]
[TestCase(4, 4)]
[TestCase(1, 1)]
[TestCase(0, 2)]
[TestCase(-5, 2)]
[TestCase(999, 24)]
public void RetryWindow_HonoursValidHours_AndFallsBackOrClamps(int configured, int expectedHours)
{
    var options = new FeedRefreshOptions { RetryWindowHours = configured };
    Assert.That(options.RetryWindow, Is.EqualTo(TimeSpan.FromHours(expectedHours)));
}
```

- [ ] **Step 2: Run it to see it fail**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedRefreshOptionsTests"`
Expected: FAIL — `FeedRefreshOptions` does not exist.

- [ ] **Step 3: Implement the model fields, options, and update definitions**

Add to `Episode`:

```csharp
/// <summary>When this episode was first observed in its feed. Seeded from
/// <see cref="PublishedAt"/> for episodes that predate observation tracking.</summary>
public DateTime? FirstSeenAt { get; set; }
```

Add to `Feed`:

```csharp
/// <summary>Set when a poll at an expected slot found nothing; cleared on the next new episode.</summary>
public DateTime? PendingSince { get; set; }

/// <summary>Consecutive expected slots that produced no new episode; drives quiet mode.</summary>
public int ConsecutiveMisses { get; set; }
```

`FeedRefreshOptions`:

```csharp
namespace Ohrbob.Api.Configuration;

public sealed class FeedRefreshOptions
{
    public const string ConfigSection = "FeedRefresh";

    public int RetryWindowHours { get; set; } = 2;

    /// <summary>Validated retry-window length: defaults to 2 h, clamped to 1–24 h.</summary>
    public TimeSpan RetryWindow => TimeSpan.FromHours(RetryWindowHours is < 1 or > 24 ? 2 : RetryWindowHours);
}
```

Add `.Set(e => e.FirstSeenAt, entryIn.FirstSeenAt)` to `EpisodesService.GetUpdateDefinition`, and
`.Set(f => f.PendingSince, entryIn.PendingSince)` plus `.Set(f => f.ConsecutiveMisses, entryIn.ConsecutiveMisses)`
to `FeedsService.GetUpdateDefinition`.

In `Program.cs`: `builder.Services.Configure<FeedRefreshOptions>(configuration.GetSection(FeedRefreshOptions.ConfigSection));`
and `builder.Services.AddSingleton<IMigration, Migration_0_0_19_FeedFirstSeen>();`
In `appsettings.json` add `"FeedRefresh": { "RetryWindowHours": 2 }`.

- [ ] **Step 4: Write the failing migration test**

Mirror `FeedScheduleMigrationTests` (real Mongo, drop database in setup/teardown, `DatabaseMigrator` with only `Migration_0_0_19_FeedFirstSeen`). Insert into `EpisodeCollection`:

- `_id = "with-pubdate"`, `PublishedAt = 2026-11-01T05:00:00Z`, no `FirstSeenAt`
- `_id = "already-seen"`, `PublishedAt = 2026-10-01…`, `FirstSeenAt = 2026-10-02…`
- `_id = "no-pubdate"` (neither)

and into `FeedCollection` a feed with no `ConsecutiveMisses` and one with `ConsecutiveMisses = 5`.

Assert after `MigrateAsync()`:

```csharp
Assert.That(withPubdate!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(published));
Assert.That(alreadySeen!["FirstSeenAt"].ToUniversalTime(), Is.EqualTo(originalFirstSeen));
Assert.That(noPubdate!.Contains("FirstSeenAt"), Is.False);
Assert.That(freshFeed!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(0));
Assert.That(missedFeed!["ConsecutiveMisses"].ToInt32(), Is.EqualTo(5));
```

Then run `MigrateAsync()` again and assert the values are unchanged.

- [ ] **Step 5: Run it to see it fail**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedFirstSeenMigrationTests"`
Expected: FAIL — migration class missing.

- [ ] **Step 6: Implement the migration**

`Version => "0.0.19"`. Use the collection names `nameof(Episode) + "Collection"` and `nameof(Feed) + "Collection"`. Load episodes where `FirstSeenAt` is null and `PublishedAt` is not null, then set each `FirstSeenAt = PublishedAt` with `UpdateOneAsync` by `_id`. Load feeds where `ConsecutiveMisses` does not exist (`Filter.Exists(nameof(Feed.ConsecutiveMisses), false)`), set `0`. Both passes are naturally idempotent; do not touch `PendingSince` or `NextUpdateAt`.

- [ ] **Step 7: Run both tests**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedFirstSeenMigrationTests|FullyQualifiedName~FeedRefreshOptionsTests"`
Expected: PASS (migration test needs MongoDB from `docker compose up -d mongodb`; it is the same connection string the existing migration tests use).

- [ ] **Step 8: Document the setting**

Add to `.env-example`:

```dotenv
# Ohrbob.Api — feed refresh (consumed by Api)
# Maximum time to keep retrying a feed after an expected release did not appear.
# Default 2. The first 2 hours retry every few minutes; with 4 there is one extra
# try at 3 h and one final try at 4 h. Values <= 0 fall back to 2; max 24.
FeedRefresh__RetryWindowHours=2
```

No `docker-compose.yml` change: the Api already receives the file via `env_file: .env`.

- [ ] **Step 9: Commit**

```bash
git add Ohrbob.Server.Shared/Data/Episode.cs Ohrbob.Server.Shared/Data/Feed.cs \
  Ohrbob.Api/Services/EpisodesService.cs Ohrbob.Api/Services/FeedsService.cs \
  Ohrbob.Api/Configuration/FeedRefreshOptions.cs Ohrbob.Api/Migrations/Migration_0_0_19_FeedFirstSeen.cs \
  Ohrbob.Api/Program.cs Ohrbob.Api/appsettings.json .env-example \
  Ohrbob.Api.Tests/ServiceTests/FeedFirstSeenMigrationTests.cs Ohrbob.Api.Tests/ServiceTests/FeedRefreshOptionsTests.cs
git commit -m "feat: add feed observation fields, refresh options and 0.0.19 migration"
```

---

### Task 2: The learner (observations, retry timeline, step-down)

**Files:**
- Create: `Ohrbob.Api/Services/FeedRefreshLearner.cs`
- Modify: `Ohrbob.Api/Services/FeedRefreshScheduler.cs`
- Modify: `Ohrbob.Api.Tests/ServiceTests/FeedRefreshSchedulerTests.cs`
- Test: `Ohrbob.Api.Tests/ServiceTests/FeedRefreshLearnerTests.cs`

**Interfaces:**
- Consumes: nothing from Task 1.
- Produces:

```csharp
public sealed record FeedEpisodeObservation(DateTime? PublishedAt, DateTime? FirstSeenAt);
public sealed record ResolvedFeedObservation(DateTime AppearanceAt, DateTime? PublishedAt);

public static class FeedRefreshLearner
{
    public const int HistoryDays = 365;
    public static readonly TimeSpan ReliabilityTolerance = TimeSpan.FromHours(6);
    public static readonly TimeSpan DenseRetryWindow = TimeSpan.FromHours(2);
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(5);

    public static IReadOnlyList<ResolvedFeedObservation> ResolveObservations(
        DateTime now, IEnumerable<FeedEpisodeObservation> observations);

    public static IReadOnlyList<TimeSpan> RetryOffsets(TimeSpan retryWindow);

    public static DateTime? NextRetryAt(DateTime pendingSince, DateTime now, TimeSpan retryWindow);

    /// <summary>Maximum normal-poll interval for the miss count; null means no step-down.</summary>
    public static TimeSpan? StepDownInterval(int consecutiveMisses);

    /// <summary>Interval for a feed with no learned slot; null while it is still fresh.</summary>
    public static TimeSpan? QuietIntervalWithoutSlot(DateTime? newestAppearance, DateTime now);
}
```

- Produces: `FeedRefreshScheduler.Compute(DateTime now, string? updateFrequencyRrule, DateTime? lastUpdated, IEnumerable<FeedEpisodeObservation> observations)` → unchanged `FeedRefreshPlan` record.

- [ ] **Step 1: Write the failing learner tests**

```csharp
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
    Assert.That(offsets[..4], Is.EqualTo(new[] { TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30) }));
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
    var pendingSince = Utc(11, 4, 5, 0);
    var atFiveMinutes = pendingSince.AddMinutes(5);
    Assert.That(
        FeedRefreshLearner.NextRetryAt(pendingSince, atFiveMinutes, TimeSpan.FromHours(2)),
        Is.EqualTo(pendingSince.AddMinutes(10)));
}

[Test]
public void NextRetryAt_AfterTheWindow_ReturnsNull()
{
    var pendingSince = Utc(11, 4, 5, 0);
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
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedRefreshLearnerTests"`
Expected: FAIL — learner types missing.

- [ ] **Step 3: Implement `FeedRefreshLearner`**

Rules to encode:

- `ResolveObservations`: appearance = `FirstSeenAt` when both dates exist and `|FirstSeenAt - PublishedAt| <= ReliabilityTolerance`; otherwise `PublishedAt` when present; otherwise `FirstSeenAt` when present; otherwise skip. Filter `AppearanceAt >= now.AddDays(-HistoryDays)` and `AppearanceAt <= now`. Sort ascending.
- `RetryOffsets`: start `[5, 10, 20, 30]` min; `denseEnd = min(retryWindow, 2 h)`; add every 30 min from 60 min while `<= denseEnd`; if the last added is below `denseEnd`, add `denseEnd`; then for each whole hour `h = 3 … floor(retryWindow.TotalHours)` add `h` hours. Result ascending, distinct.
- `NextRetryAt`: `offsets.Select(pendingSince + o).FirstOrDefault(t => t > now)`, `null` if none.
- `StepDownInterval`: `>=14 → 7 d`, `>=7 → 3 d`, `>=3 → 1 d`, else `null`.
- `QuietIntervalWithoutSlot`: `now - newestAppearance >= 30 d → 7 d`, `>= 14 d → 1 d`, else `null`; `newestAppearance == null → null`.

- [ ] **Step 4: Run the learner tests to verify they pass**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedRefreshLearnerTests"`
Expected: PASS.

- [ ] **Step 5: Update `FeedRefreshScheduler.Compute` to take observations**

Change the signature to accept `IEnumerable<FeedEpisodeObservation>`, resolve via `FeedRefreshLearner.ResolveObservations(now, observations)`, and keep the rest of the rrule/cadence logic. Two changes inside:

1. The slot time is the **20th percentile** of the appearance times in the dominant minute bucket:

```csharp
var slotTimes = slot.Select(o => o.AppearanceAt.TimeOfDay).OrderBy(t => t).ToList();
var timeOfDay = slotTimes[(int)Math.Floor((slotTimes.Count - 1) * 0.2)];
```

2. Clamp it so it never precedes the earliest reliable `PublishedAt` time of day in the bucket by more than 15 minutes:

```csharp
var publishedSlots = slot.Where(o => o.PublishedAt.HasValue)
    .Select(o => o.PublishedAt!.Value.TimeOfDay);
if (publishedSlots.Any())
{
    var floor = publishedSlots.Min() - TimeSpan.FromMinutes(15);
    if (timeOfDay < floor) timeOfDay = floor;
}
```

Use `o.AppearanceAt` everywhere the old code used a published date (gaps, weekdays, `lastDate`).

- [ ] **Step 6: Update the existing scheduler tests to the new input**

Wrap dates with `new FeedEpisodeObservation(d, d)` in the test helper. Add one test:

```csharp
[Test]
public void Compute_UsesFirstSeenInsteadOfPublished_WhenTheyDiffer()
{
    var days = Enumerable.Range(0, 8).Select(i => Utc(2026, 10, 20, 5).AddDays(i)).ToArray();
    var observations = days.Select(d => new FeedEpisodeObservation(d, d.AddMinutes(7))).ToList();

    var plan = FeedRefreshScheduler.Compute(Utc(2026, 10, 27, 6), null, Utc(2026, 10, 27, 6), observations);

    Assert.That(plan.PublishTimeOfDay, Is.EqualTo(TimeSpan.FromHours(5) + TimeSpan.FromMinutes(7)));
    Assert.That(plan.NextUpdateAt, Is.EqualTo(Utc(2026, 10, 28, 5).AddMinutes(8)));
}
```

- [ ] **Step 7: Run the scheduler tests**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedRefreshSchedulerTests"`
Expected: PASS, including the pre-existing weekly / twice-weekly / monthly / stale cases.

- [ ] **Step 8: Commit**

```bash
git add Ohrbob.Api/Services/FeedRefreshLearner.cs Ohrbob.Api/Services/FeedRefreshScheduler.cs \
  Ohrbob.Api.Tests/ServiceTests/FeedRefreshLearnerTests.cs Ohrbob.Api.Tests/ServiceTests/FeedRefreshSchedulerTests.cs
git commit -m "feat: learn feed refresh rhythm from observed appearances"
```

---

### Task 3: Record `FirstSeenAt` when episodes are discovered

**Files:**
- Modify: `Ohrbob.Api/Services/FeedEpisodeSyncService.cs:16-62`
- Test: `Ohrbob.Api.Tests/ServiceTests/FeedEpisodeSyncServiceTests.cs`

**Interfaces:**
- Consumes: `Episode.FirstSeenAt` (Task 1).
- Produces: `SyncAsync(EpisodesService episodesService, OhrbobFeed feed, IEnumerable<FeedItem> items, DateTime now, bool isInitialHydration)`.

- [ ] **Step 1: Write the failing tests**

```csharp
private static readonly DateTime Now = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);

private async Task<OhrbobFeed> CreateFeedAsync()
{
    var feed = new OhrbobFeed { Url = $"https://example.com/{Guid.NewGuid()}.xml", Title = "Feed" };
    await _feedsService.CreateAsync(feed);
    return feed;
}
```

```csharp
[Test]
public async Task SyncAsync_NewEpisodeDuringNormalPoll_RecordsFirstSeenAsNow()
{
    var feed = await CreateFeedAsync();
    var item = new FeedItem { Id = "ep-1", Title = "One", PublishingDate = Now.AddDays(-1) };

    await FeedEpisodeSyncService.SyncAsync(_episodesService, feed, new[] { item }, Now, isInitialHydration: false);

    var stored = await _episodesService.FindByGuidAndFeedIdAsync("ep-1", feed.Id);
    Assert.That(stored!.FirstSeenAt, Is.EqualTo(Now));
}

[Test]
public async Task SyncAsync_InitialHydration_SeedsFirstSeenFromPublishedAt()
{
    var feed = await CreateFeedAsync();
    var published = Now.AddDays(-3);
    var item = new FeedItem { Id = "ep-1", Title = "One", PublishingDate = published };

    await FeedEpisodeSyncService.SyncAsync(_episodesService, feed, new[] { item }, Now, isInitialHydration: true);

    var stored = await _episodesService.FindByGuidAndFeedIdAsync("ep-1", feed.Id);
    Assert.That(stored!.FirstSeenAt, Is.EqualTo(published));
}

[Test]
public async Task SyncAsync_ReseenItemWithMissingFirstSeen_BackfillsFromPublishedAt()
{
    var feed = await CreateFeedAsync();
    // An episode stored before observation tracking existed: no FirstSeenAt, no PublishedAt.
    await _episodesService.CreateAsync(new Episode
    {
        Guid = "ep-1", FeedId = feed.Id, FeedUrl = feed.Url, Title = "One"
    });

    var published = Now.AddDays(-2);
    var item = new FeedItem { Id = "ep-1", Title = "One", PublishingDate = published };
    await FeedEpisodeSyncService.SyncAsync(_episodesService, feed, new[] { item }, Now, false);

    var stored = await _episodesService.FindByGuidAndFeedIdAsync("ep-1", feed.Id);
    Assert.That(stored!.FirstSeenAt, Is.EqualTo(published));
}
```

The existing `_episodesService` / `_feedsService` fields and `Setup`/`TearDown` are reused as-is.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedEpisodeSyncServiceTests"`
Expected: FAIL — `SyncAsync` has no `now`/`isInitialHydration` parameters.

- [ ] **Step 3: Implement**

On create:

```csharp
FirstSeenAt = isInitialHydration ? item.PublishingDate : now
```

On update, also set when missing:

```csharp
existingEpisode.FirstSeenAt ??= item.PublishingDate;
```

and include `existingEpisode.FirstSeenAt != (previous value)` in the changed check, simplest by computing `FirstSeenAt` before reassigning and adding it to the OR chain.

- [ ] **Step 4: Run to verify they pass**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedEpisodeSyncServiceTests"`
Expected: PASS.

- [ ] **Step 5: Update `FeedUpdateService` call site**

`RefreshAsync` passes `now` and `isInitialHydration`; the full rewrite is Task 4. Until then, pass
`now` and `countBefore == 0` so the solution compiles.

- [ ] **Step 6: Commit**

```bash
git add Ohrbob.Api/Services/FeedEpisodeSyncService.cs Ohrbob.Api/Services/FeedUpdateService.cs \
  Ohrbob.Api.Tests/ServiceTests/FeedEpisodeSyncServiceTests.cs
git commit -m "feat: record first-seen time for newly discovered episodes"
```

---

### Task 4: Retry, step-down and manual-refresh state machine

**Files:**
- Modify: `Ohrbob.Api/Services/FeedUpdateService.cs`
- Modify: `Ohrbob.Api/Controllers/FeedsController.cs:120`
- Test: `Ohrbob.Api.Tests/ServiceTests/FeedUpdateServiceTests.cs`

**Interfaces:**
- Consumes: `FeedRefreshLearner.*` (Task 2), `FeedRefreshOptions` (Task 1), `Episode.FirstSeenAt` (Task 3).
- Produces: `enum RefreshTrigger { Scheduled, Manual }` in the `Ohrbob.Api.Services` namespace.
- Produces: `Task<FeedRefreshOutcome?> RefreshAsync(string feedId, CancellationToken cancellationToken = default, RefreshTrigger trigger = RefreshTrigger.Scheduled)`.

- [ ] **Step 1: Add a mutable time provider to the test file**

Replace `FixedTimeProvider` usage with:

```csharp
private sealed class MutableTimeProvider : TimeProvider
{
    public DateTime UtcNow { get; set; }
    public override DateTimeOffset GetUtcNow() => new(UtcNow);
}
```

Expose it as a field on the fixture and override `TimeProvider` with it, preserving the fixed-time behaviour for existing tests.

- [ ] **Step 2: Write the failing state-machine tests**

Use a daily feed whose items are generated relative to `_time.UtcNow`, and pre-seed episodes through `_episodesService` where needed. `_reader.Result` controls what the poll sees.

```csharp
[Test]
public async Task RefreshAsync_ExpectedSlotWithNoNewEpisode_RetriesInFiveMinutes()
{
    // 20 days of daily episodes already stored ⇒ learned daily slot at 05:00 UTC.
    var feed = await SeedDailyFeedAsync(days: 20);
    _time.UtcNow = feed.NextUpdateAt!.Value; // due at the slot
    _reader.Result = ParseStoredEpisodes(feed); // same items, nothing new

    await _service.RefreshAsync(feed.Id);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.EqualTo(_time.UtcNow));
    Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.AddMinutes(5)));
}

[Test]
public async Task RefreshAsync_RetryFindsEpisode_ResetsMissState()
{
    var feed = await SeedDailyFeedAsync(days: 20);
    var slot = feed.NextUpdateAt!.Value;
    _time.UtcNow = slot;
    _reader.Result = ParseStoredEpisodes(feed);
    await _service.RefreshAsync(feed.Id); // opens the window

    _time.UtcNow = slot.AddMinutes(5);
    feed = await _feedsService.GetAsync(feed.Id);
    feed!.ConsecutiveMisses = 2;
    await _feedsService.UpdateAsync(feed);
    _reader.Result = ParseStoredEpisodes(feed, extraEpisodeAt: _time.UtcNow);

    await _service.RefreshAsync(feed.Id);

    stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.Null);
    Assert.That(stored.ConsecutiveMisses, Is.EqualTo(0));
}

[Test]
public async Task RefreshAsync_RetryWindowExhausted_CountsMissAndBacksOff()
{
    var feed = await SeedDailyFeedAsync(days: 20);
    var slot = feed.NextUpdateAt!.Value;
    feed.PendingSince = slot;
    feed.ConsecutiveMisses = 2;
    feed.NextUpdateAt = slot.AddHours(2);
    await _feedsService.UpdateAsync(feed);
    _time.UtcNow = slot.AddHours(2);
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.Null);
    Assert.That(stored.ConsecutiveMisses, Is.EqualTo(3));
    Assert.That(stored.NextUpdateAt, Is.EqualTo(_time.UtcNow.AddDays(1)));
}

[Test]
public async Task RefreshAsync_ManualRefreshWhilePending_KeepsTheRetryWindow()
{
    var feed = await SeedDailyFeedAsync(days: 20);
    var slot = feed.NextUpdateAt!.Value;
    feed.PendingSince = slot;
    feed.NextUpdateAt = slot.AddMinutes(5);
    await _feedsService.UpdateAsync(feed);
    _time.UtcNow = slot.AddMinutes(5);
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id, trigger: RefreshTrigger.Manual);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.EqualTo(slot));
    Assert.That(stored.NextUpdateAt, Is.EqualTo(slot.AddMinutes(10)));
    Assert.That(stored.ConsecutiveMisses, Is.EqualTo(0));
}

[Test]
public async Task RefreshAsync_ManualRefreshWithoutPending_DoesNotOpenARetryWindow()
{
    var feed = await SeedDailyFeedAsync(days: 20);
    _time.UtcNow = feed.NextUpdateAt!.Value;
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id, trigger: RefreshTrigger.Manual);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.Null);
}

[Test]
public async Task RefreshAsync_CatchUpPollLongAfterSlot_DoesNotOpenARetryWindow()
{
    var feed = await SeedDailyFeedAsync(days: 20);
    _time.UtcNow = feed.NextUpdateAt!.Value.AddHours(5);
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.PendingSince, Is.Null);
}

[Test]
public async Task RefreshAsync_LearnedSlot_StopsAtMostDaily_AfterThreeMisses()
{
    var feed = await SeedWeeklyFeedAsync(); // learned weekly slot
    feed.ConsecutiveMisses = 3;
    feed.NextUpdateAt = _time.UtcNow.AddMinutes(-1);
    await _feedsService.UpdateAsync(feed);
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.NextUpdateAt, Is.GreaterThanOrEqualTo(_time.UtcNow.AddDays(1)));
}

[Test]
public async Task RefreshAsync_NoLearnedSlot_GoesQuietAfterTwoWeeksWithoutEpisodes()
{
    // A feed with < 4 dated episodes stays on the hourly fallback.
    var feed = await SeedFeedWithEpisodesAsync(new[] { _time.UtcNow.AddDays(-15) });
    _reader.Result = ParseStoredEpisodes(feed);

    await _service.RefreshAsync(feed.Id);

    var stored = await _feedsService.GetAsync(feed.Id);
    Assert.That(stored!.NextUpdateAt, Is.GreaterThanOrEqualTo(_time.UtcNow.AddDays(1)));
}
```

Implement the helpers in the test fixture with exact names above. `ParseStoredEpisodes` builds a
`ParsedFeed` with one `FeedItem` per stored episode (`Id = episode.Guid`, `PublishingDate = episode.PublishedAt`),
plus `extraEpisodeAt` if given.

- [ ] **Step 3: Run to verify they fail**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedUpdateServiceTests"`
Expected: FAIL — `RefreshTrigger` and the new behaviour missing.

- [ ] **Step 4: Implement the state machine**

Add `IOptions<FeedRefreshOptions>` as a constructor dependency and the `RefreshTrigger` enum. In the success path, after the sync and recomputing `plan`:

```csharp
var countBefore = await _episodesService.CountByFeedIdAsync(feed.Id);
var isInitialHydration = countBefore == 0;
await FeedEpisodeSyncService.SyncAsync(_episodesService, feed, parsed.Items, now, isInitialHydration);
var episodes = await _episodesService.FindByFeedIdAsync(feed.Id);
var foundNew = episodes.Count > countBefore;
var observations = episodes.Select(e => new FeedEpisodeObservation(e.PublishedAt, e.FirstSeenAt));
var plan = FeedRefreshScheduler.Compute(now, feed.UpdateFrequencyRrule, feed.LastUpdated, observations);
var wasRetry = feed.PendingSince.HasValue;
var nearSlot = feed.NextUpdateAt.HasValue && now <= feed.NextUpdateAt.Value + retryWindow;
```

Branching, in order:

1. `episodes.Count == 0` → clear pending/misses, `NextUpdateAt = now + 1 min`.
2. `foundNew` → clear pending/misses, `NextUpdateAt = ApplyQuietMode(plan, episodes, now, feed.ConsecutiveMisses)`.
3. `trigger == Manual` → never open a window and never count a miss. If `wasRetry`, schedule `NextRetryAt(...)`; when that returns null, clear `PendingSince` and use `ApplyQuietMode(...)` without changing `ConsecutiveMisses`. Otherwise `NextUpdateAt = ApplyQuietMode(...)`.
4. Scheduled poll and (`wasRetry` or (`plan.Cadence != Hourly` and `nearSlot`)) → `feed.PendingSince ??= now;` then `NextRetryAt(feed.PendingSince.Value, now, retryWindow)`. If it returns a time, use it; otherwise increment `ConsecutiveMisses`, clear pending, apply quiet mode.
5. Otherwise (catch-up poll or hourly fallback) → `NextUpdateAt = ApplyQuietMode(...)`, state unchanged.

`ApplyQuietMode(plan, episodes, now, misses)`:

```csharp
var next = plan.NextUpdateAt;
if (plan.Cadence != FeedRefreshCadence.Hourly)
{
    var floor = FeedRefreshLearner.StepDownInterval(misses);
    if (floor.HasValue && now + floor.Value > next) next = now + floor.Value;
}
else
{
    var newest = FeedRefreshLearner.ResolveObservations(now, episodes.Select(e => new FeedEpisodeObservation(e.PublishedAt, e.FirstSeenAt)))
        .Select(o => (DateTime?)o.AppearanceAt).LastOrDefault();
    var quiet = FeedRefreshLearner.QuietIntervalWithoutSlot(newest, now);
    if (quiet.HasValue && now + quiet.Value > next) next = now + quiet.Value;
}
return next;
```

Keep the read-failure path unchanged (`RetryDelayAfterFailure` = 15 min), and keep the
"feed has never produced an episode → retry in 1 minute" behaviour.

- [ ] **Step 5: Mark the manual refresh as manual**

In `FeedsController` change the call to
`await _feedUpdateService.RefreshAsync(id, trigger: RefreshTrigger.Manual)`. Leave the worker's
`RefreshAsync(feed.Id, cancellationToken)` untouched (defaults to `Scheduled`).

- [ ] **Step 6: Run the feed update tests**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj --filter "FullyQualifiedName~FeedUpdateServiceTests"`
Expected: PASS, including the pre-existing weekly-schedule, rrule, failure-retry and empty-feed tests.

- [ ] **Step 7: Run the full API test suite**

Run: `dotnet test Ohrbob.Api.Tests/Ohrbob.Api.Tests.csproj`
Expected: PASS. This catches any other call site of the changed scheduler/sync signatures.

- [ ] **Step 8: Commit**

```bash
git add Ohrbob.Api/Services/FeedUpdateService.cs Ohrbob.Api/Controllers/FeedsController.cs \
  Ohrbob.Api.Tests/ServiceTests/FeedUpdateServiceTests.cs
git commit -m "feat: retry late releases and back off quiet feeds"
```

---

### Task 5: End-to-end verification against the real stack

**Files:**
- No source changes expected.

- [ ] **Step 1: Build and start the stack**

Run: `docker compose up -d --build`
Expected: api, player, web healthy.

- [ ] **Step 2: Verify startup and the migration**

Run: `docker compose logs ohrbob.api | grep -i -E "migrat|Updated feed|next poll"`
Expected: migration `0.0.19` applied (or "already up to date"), and feed log lines naming a next poll time.

- [ ] **Step 3: Verify the target feed's learned schedule**

Add `https://kinder.wdr.de/radio/diemaus/audio/diemaus-60/diemaus-60-106.podcast` to a station, wait for the background worker to refresh it, and inspect the stored feed via the API (`GET /api/feeds/{id}`). Expected: `LastUpdated` set, `NextUpdateAt` around `05:01 UTC` on the next day (or `05:06`, `05:11`, … while a retry window is open), `PendingSince` either null or a recent retry start.

- [ ] **Step 4: Verify manual refresh still works immediately**

Trigger a manual refresh from `Stations/Edit`; expected: it succeeds and the feed's episodes update without waiting for `NextUpdateAt`.

- [ ] **Step 5: Clean up**

Run: `docker compose down`

---

## Self-Review Notes

- Spec coverage: model/migration/options (Task 1), learning and retry timeline (Task 2), first-seen capture (Task 3), retries/step-down/manual/catch-up (Task 4), real-stack check (Task 5).
- Type consistency: `FeedEpisodeObservation`, `ResolvedFeedObservation`, `RefreshTrigger`, `FeedRefreshOptions.RetryWindow`, `ApplyQuietMode` names are used identically across tasks.
- The scheduler keeps returning `FeedRefreshPlan` (unchanged record), so existing consumers stay source-compatible.
