# Rewind — Design

Date: 2026-12-10
Status: Draft for approval

## Intent

Every account gets a **Rewind**: a celebratory, slideshow-style summary of how it
listened during its current *account year*. It lives behind a new **Rewind** entry in
the profile dropdown so a listener can open it from anywhere in the app, flip through
large stat slides from left to right, and see how the current year compares with the
same point in the previous account year.

This is per-account only. There is no admin or cross-account view.

## Goals

- Measure real listening time server-side, autonomously, for every client that uses
  the Player streaming API (web player and native apps).
- Keep a compact, queryable rollup so the Rewind page is cheap to render.
- Return current account-year-to-date stats plus a fair previous-year comparison.
- Build a visually distinctive slideshow with geometric background animation that
  does not interrupt audio playback and respects reduced-motion.
- Ship with API/service tests, controller tests, a migration, and an E2E shell test.

## Non-goals

- Admin dashboards or viewing other accounts' stats.
- Calendar-year periods (January–December).
- Sharing or exporting a Rewind.
- Live-updating stats while the rewind page is open.
- Rewinding to arbitrary historical years beyond "current" and "previous".

## Definitions

- **Account year**: a 12-month period beginning on the anniversary of
  `Account.CreatedAt`. If the account was created on 2025-03-14, account year 2 is
  2026-03-14 → 2027-03-14. Account year 1 starts at creation.
- **Current period**: the account year containing "now", truncated at "now"
  (year-to-date).
- **Comparison period**: the previous account year, truncated to the same elapsed
  duration. If 100 days have passed in the current year, compare against the first
  100 days of the previous account year. This avoids comparing a partial year
  against a full year.
- **Stats coverage**: the earliest `ListeningDay.Day` for an account. It tells us
  whether the comparison window was actually measured. All stats dates are UTC.
  `Account.CreatedAt` is treated as UTC (`DateTime.SpecifyKind(..., Utc)` when its
  kind is unspecified), matching the UTC day buckets.
- **Listening minutes**: accumulated actual playback seconds divided by 60, rounded
  down. Playback seconds are measured from playback heartbeats, not from episode
  duration, so skipped or unplayed audio is not counted.
- **Counted episode**: an episode with at least **60 accumulated playback seconds**
  inside the period. This filters out accidental taps and skips.
- **Counted feed**: the feed of at least one counted episode.
- **Counted station**: a station in which at least one counted episode was played.
- **Top profile**: the profile with the most accumulated playback seconds in the
  current period.

## Existing machinery we build on

- `ListenState` records the last playhead and completed flag per profile/episode.
- The web player POSTs `/stream/status` on the Player API every 5 seconds while
  playing (`player-integration.js`), and native clients use the same Player API.
  This is the heartbeat source.
- The web app talks to `Ohrbob.Api` with an API key; the player writes directly to
  the shared MongoDB database.
- Schema changes ship as `IMigration`s registered in `Ohrbob.Api/Program.cs`.
- Pages are HTMX-boosted; `_Layout.cshtml` targets `#main-content`, so navigation
  must not reload the page or disturb `<audio-widget>`.

## Data collection

### New model: `ListeningDay`

`Ohrbob.Server.Shared/Data/ListeningDay.cs`, collection
`ListeningDayCollection`, one document per account + profile + UTC day.

```csharp
public class ListeningDay : DbEntry
{
    public string AccountId { get; set; }    // owning account
    public string ProfileId { get; set; }    // listening profile
    public DateTime Day { get; set; }        // UTC midnight of the listening day
    public long ListenSeconds { get; set; }  // all playback seconds that day
    // episodeId -> accumulated playback seconds in that episode
    public Dictionary<string, int> EpisodeSeconds { get; set; }
    // episodeId -> feedId and stationId, for attribution of counted episodes
    public Dictionary<string, string> EpisodeFeeds { get; set; }
    public Dictionary<string, string> EpisodeStations { get; set; }
}
```

- Episode ids are GUID strings without `.` or `$`, so they are safe as Mongo field
  path segments.
- The rollup deliberately stores both the raw seconds and the episode/feed/station
  attribution; the 60-second threshold is applied at read time, so a future
  threshold change does not require a migration.
- Rationale for a per-day document: a year of heavy listening stays well below the
  Mongo document limit, and a panel query only touches ≤ ~365 documents per profile.

### Heartbeat clock

Add one field to `ListenState`:

```csharp
public DateTime? LastPlaybackReportAt { get; set; }
```

Update both `GetUpdateDefinition` implementations (Api and Player) and
`UpsertStateAsync` so the field is persisted. Existing documents simply get `null`
and start counting on their next heartbeat.

### Measuring elapsed playback

Client cadence is not uniform: the web player reports every 5 s while playing, while
native clients may report less often. The measurement therefore uses both the
wall-clock gap and the playhead movement, so it degrades gracefully for either
cadence without a client change.

In `Ohrbob.Player`, when a status report arrives:

1. Load the previous `ListenState` for `(profileId, episodeId)`.
2. If there is no previous report, or the reported position is identical to the
   previous position, `elapsed = 0` (paused / first report).
3. Otherwise compute:
   - `wall = clamp(now - previous.LastPlaybackReportAt, 0, 6 hours)`
   - `forward = max(0, newPosition - previous.Position)`
   - `elapsed = min(wall, forward + 30 seconds)` when the playhead moved forward;
     `elapsed = min(wall, 30 seconds)` when it moved backwards. The +30 s grace
     tolerates a missed heartbeat; the wall-clock bound prevents a forward seek
     (e.g. jumping 50 minutes ahead) from being credited as listening.
4. Persist the new state including `LastPlaybackReportAt = now`.
5. If `elapsed > 0`, add it to the rollup for `profile.AccountId`, `profile.Id`,
   `req.StationId`, `req.EpisodeId`, and the UTC day of `now`.

Apply the same measurement to both Player entry points that accept a playhead:
`StreamController.SyncStatus` (primary, used by the web player) and
`PlaybackController.SetState` (API clients). The shared clock lives on
`ListenState`, so the two entry points cannot double-count the same interval.

### New Player service: `ListeningStatsService`

- Resolves the episode's `FeedId` from `EpisodeCollection` (once per heartbeat; an
  in-memory feed-id cache is optional).
- Upserts the day document atomically:
  - `$inc ListenSeconds`
  - `$inc EpisodeSeconds.{episodeId}`
  - `$set EpisodeFeeds.{episodeId}`, `EpisodeStations.{episodeId}`
  - `$setOnInsert Id`, `CreatedAt`
- Swallows and logs write failures. A stats write failure must never break playback
  status handling.

### Migration 0.0.20

`Migration_0_0_20_ListeningStats` creates the indexes and performs a one-time
best-effort backfill from the existing `ListenState` data; it is registered in
`Ohrbob.Api/Program.cs` and must be idempotent.

Indexes:

- Unique `(AccountId, ProfileId, Day)` — the upsert key. Name
  `ux_listening_day_account_profile_day`.
- `(AccountId, Day)` — the rewind panel query. Name
  `ix_listening_day_account_day`.

Backfill (Ohrbob is only weeks old, so the snapshot is still meaningful):

- Load non-deleted `ListenState` documents, the non-deleted `Profile` documents
  (for `AccountId`), and the `Episode` documents (for `FeedId`).
- Group by `(AccountId, ProfileId, UTC day of state.CreatedAt)`.
- Per state: `seconds = state.PositionSeconds`; if `state.IsListened` and that is
  below 60 s, use 60 s so completed episodes are counted even when the playhead was
  reset to zero by the `next` endpoint.
- Build `EpisodeSeconds`, `EpisodeFeeds`, and `EpisodeStations` for the group.
- Merge into the day document idempotently: per-episode seconds use `max(existing,
  backfill)`, `ListenSeconds` uses `max(existing, sum of merged episode seconds)`.
  Re-running the migration therefore does not double count.
- States whose profile no longer exists are skipped. States from deleted episodes
  are still attributed by their own `StationId`; a missing `FeedId` only omits feed
  attribution for that episode.

After deploy, the first Rewind already contains the account's pre-Rewind listening.
The approximation is deliberately conservative: it uses the stored playhead, not
episode duration.

### Deletion

- Account deletion hard-deletes all `ListeningDay` documents for the account. Add
  this to `Ohrbob.Api/Controllers/AccountController.Delete`.
- Profile deletion keeps the account's history. Profiles are resolved by id at read
  time; a deleted profile simply drops out of the "top profile" candidates.
- Deleting a station/feed/episode keeps historical stats. Rewind reports counts and
  minutes, and a past year should not shrink because an old station was deleted.

## API

### New endpoint

`Ohrbob.Api/Controllers/RewindController.cs`

- `[Authorize(Policy = Consts.GetAccountPolicy)]`
- `GET /api/rewind/account/{accountId}`
- `404` when the account does not exist.

### Shared DTOs: `Ohrbob.Server.Shared/Requests/RewindDto.cs`

```csharp
public class RewindDto
{
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }        // "now"
    public int YearNumber { get; set; }            // 1-based
    public bool HasComparison { get; set; }
    public RewindStatsDto Current { get; set; }
    public RewindStatsDto? Previous { get; set; }  // same elapsed window, previous year
    public List<RewindProfileStatDto> Profiles { get; set; } // current period, > 0 only
    public RewindPodcastStatDto? FavoritePodcast { get; set; }
}

public class RewindStatsDto
{
    public int ListenMinutes { get; set; }
    public int EpisodeCount { get; set; }
    public int FeedCount { get; set; }
    public int StationCount { get; set; }
}

public class RewindProfileStatDto
{
    public string ProfileId { get; set; }
    public string Name { get; set; }
    public int ListenMinutes { get; set; }
    public string? Portrait { get; set; }
    public string? Color { get; set; }
    public int HueOffset { get; set; }
}
```

`Previous` is `null` in two cases, and the UI copy differs:

1. The account is younger than one account year.
2. The comparison window starts before the account's stats coverage (its earliest
   `ListeningDay.Day`). This keeps accounts that existed before stats collection
   started from being shown "0 minutes last year" as if that were a real result.

The service also exposes `bool HasComparison` (`Previous != null`) so the view can
render "not enough history yet" rather than a fake 0.

### New `RewindService` (Api)

- Loads the account to compute boundaries from `Account.CreatedAt`.
- Loads `ListeningDay` docs for the account in the current window and in the
  comparison window.
- Aggregates in memory:
  - `ListenSeconds` summed per profile and in total.
  - `EpisodeSeconds` entries with ≥ 60 s → distinct episode ids per profile.
  - For counted episodes, union `EpisodeFeeds[episodeId]` and
    `EpisodeStations[episodeId]`.
- Resolves profile names/portrait/color from `ProfilesService`.
- `ListenMinutes = ListenSeconds / 60` (integer flooring).
- Day-granular boundaries: windows are compared in UTC instants, but documents are
  keyed by UTC day, so both current and comparison windows query the inclusive
  range from `floor(start)` to `floor(end)`. The ±1 day at the edges cancels
  between the two equally long windows and is documented in the service.

## Web UI

### Entry point

Add a Rewind item to the profile dropdown in
`Views/Shared/Components/ProfileSelector/Default.cshtml`, placed directly after
**Profiles**:

```html
<a class="dropdown-item py-2" asp-controller="Rewind" asp-action="Index" ...>
    <i class="bi bi-stars me-2"></i> Rewind
</a>
```

It uses the same conditional `hx-boost` helper as the other entries. Add `/Rewind`
to `HtmxNavigation:EnabledEndpoints` in `appsettings.json` so boosted navigation
never interrupts playback.

### Web controller and client

- `RewindController` (`[Authorize]`, `GET /Rewind`) reads the account id claim,
  fetches the account through `AccountApiService` (name + `CreatedAt`) and the stats
  through a new `RewindApiService` calling the endpoint above.
- View model carries: account name, period bounds and year number, current stats,
  optional previous stats, profile list, top profile (if any), and the accent color.
- The accent is the **active profile's `Profile.Color`** — the portrait's top-left
  pixel rotated by the profile's hue shift, computed and persisted by the existing
  profile hue picker. The controller mirrors the profile switcher's active profile
  resolution (cookie, then account's last used profile, then first profile).
- Stored colours can be stale (for example after a portrait change raced the save).
  On the Rewind page the client recomputes the portrait pixel with the profile's
  hue shift, applies it immediately, and `POST /Rewind/StoreAccent` writes it back
  to the active profile so later lookups are cheap and correct.
- `Views/Rewind/Index.cshtml` + `wwwroot/js/rewind.js` +
  `wwwroot/css/rewind.css` (CSS linked from `_Layout`, JS via the `Scripts` section).

### Slides (left to right)

1. **Intro** — "Your Rewind", account name, date range, "Year N", Start button.
2. **Minutes listened** — giant minutes number, with an optional
   "+X% vs same point last year" line.
3. **Top profile** — portrait, profile name, its minutes. Hidden/skipped when no
   profile has listening time.
4. **Podcasts** — count of distinct feeds.
5. **Favorite podcast** — the feed with the most listening time across all
   profiles in the account, with its cover art (feed image, falling back to an
   episode image), title and minutes.
6. **Episodes** — count of distinct episodes.
7. **Stations** — count of distinct stations, with wording tailored to whether
   the account built them, followed them, or both.
8. **Favorite station** — the station with the most listening time across all
   profiles, rendered with the standard Listen station card component (cover
   collage, title, podcast count), plus minutes listened and whether it is owned or
   a community station.
9. **Comparison / summary** — current vs same point last year for minutes, feeds,
   episodes, stations. If there is no previous data: "This is your first year —
   nothing to compare yet."

Each stat slide shows a compact previous-year comparison line when available. All
counts are whole numbers; minutes are formatted with thousands separators.

### Empty state

When the current period has zero listening: a single intro-style slide with
"Your Rewind is warming up", a short explanation that listening time is counted as
they play, and a button back to Listen. No stat slides are shown.

### Interaction and motion

- Slides sit side by side and move left/right via `transform: translateX()`.
- Controls: previous/next buttons, dot indicators, Left/Right arrow keys, swipe,
  and tapping the left/right half of the slide area. Buttons use
  `<button type="button">` (never `href="#"`).
- Slides advance automatically every 5 seconds. The active dot doubles as a
  countdown progress bar, and clicking the active dot pauses or resumes autoplay.
  Reaching the summary stops autoplay; manual navigation restarts the 5 second
  countdown and keeps the pause state.
- Background: layered abstract geometry (translucent squares, rotating outlined
  polygons, vertical bars) rendered with CSS behind the slides. Layers oscillate in
  place and never snap back at the end of a cycle. Only `transform` and `opacity`
  animate. The Rewind UI is angular: no rounded borders.
- `prefers-reduced-motion: reduce` disables background drift and uses instant or
  fade-only slide changes.
- `aria-live="polite"` announces the active slide; controls have labels; the
  decorative background is `aria-hidden`.

### Playback safety

- Page is navigated to through boosted HTMX; no full page reload.
- `rewind.js` binds listeners and starts nothing on load except slide setup. It
  removes document-level listeners on `htmx:beforeSwap` and re-initializes on
  `htmx:afterSettle`, mirroring `player-integration.js`.
- The page never touches the audio element or player state.

## Tests

- **Api service tests** (`Ohrbob.Api.Tests/ServiceTests/RewindServiceTests.cs`):
  period boundary math (before/after anniversary), same-elapsed comparison window,
  the 60 s episode threshold, distinct feed/station counts, profile ranking, and
  no-previous-year behaviour. Seed `ListeningDay` directly.
- **Api controller tests** (`Ohrbob.Api.Tests/ApiTests/RewindControllerTests.cs`):
  authorized 200 shape, 404 for unknown account, API-key required.
- **Player tests** (`Ohrbob.Player.Tests`): a status heartbeat with a prior
  timestamp and changed position accumulates capped elapsed seconds; identical
  position adds nothing; the rollup lands in the right day/profile buckets.
- **Web controller test**: `/Rewind` for an authenticated account renders the view
  model with stats; unauthenticated/forbidden paths.
- **E2E** (`Ohrbob.E2ETests/RewindTests.cs`): fresh account → Rewind appears in the
  dropdown → opens with HTMX and does not reload the page → shows the empty state →
  keyboard/next navigation works on a seeded-free shell. Use a Guid-suffixed
  account email as required.
- **Migration test**: idempotent index creation and backfill (running twice does
  not change totals; completed zero-position states still count as one minute and
  one episode).

## Privacy

Update section 5 of `Views/Home/Privacy.cshtml` to mention that aggregated daily
listening time (minutes, distinct episodes/feeds/stations, and which profile
listened) is stored to power the Rewind, and is removed with the account.

## Decisions left explicitly to the builder

- Exact CSS colour palette and geometric composition beyond "derived from the
  active profile accent, low-opacity, layered".
- Whether the feed-id resolution in the stats service uses a small cache.
- Exact wording of slide copy and empty-state copy.
- Whether the API returns extra fields the web view does not strictly need.

## Resolved with the human partner

- Backfill existing `ListenState` data into `ListeningDay` so the first Rewind is
  not empty. Because Ohrbob is only weeks old, the stored playheads are still a
  reasonable snapshot. The backfill is conservative and idempotent (see migration
  0.0.20).
