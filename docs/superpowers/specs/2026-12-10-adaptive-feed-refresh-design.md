# Adaptive Feed Refresh Scheduling

## Intent and why

We listen to *Die Maus zum Hören* at about 06:04 every morning and expect that day's
episode. Mostly we get yesterday's. The feed itself is fine: manually refreshing it in
`Stations/Edit` immediately pulls in today's episode.

The current scheduler (`FeedRefreshScheduler`) does this:

1. If the feed declares a Podcasting 2.0 `podcast:updateFrequency` rrule, follow it.
2. Otherwise look at the episodes' `pubDate`, find the most common time of day, treat the
   gap between episodes as the cadence, and poll once, one minute after the expected slot.
3. Otherwise poll hourly.

That works on paper for *Die Maus*: its items all carry about `05:00 GMT` (06:00 CET), so
we should poll at 06:01. But the schedule fires **exactly once** per period. If the
publisher is late that morning, or a CDN serves a slightly stale copy at 06:01, the poll
sees nothing, computes "next: tomorrow 06:01", and the feed stays a day behind until the
next day. Manual refresh works because by 06:04 the item is really there.

The goal: make new episodes appear as soon as possible after a feed actually publishes,
while keeping the number of fetches low. The way to do that is to stop treating one poll
per period as the whole story: learn when episodes *actually* show up, poll just after
that, and keep checking for a short while when an expected release is missing.

## Goals

- An episode that appears in a feed at time T is discovered within minutes, not a day.
- Total feed fetches stay low: normal operation is still one poll per publishing cycle
  (plus a short retry window after a miss).
- The schedule is learned from observed behaviour (first time we saw each episode), using
  at most one year of history, and follows rhythm changes (daily → weekly, new slot).
- Feeds on a holiday break are probed progressively less often instead of daily forever.
- Manual refresh keeps working immediately, regardless of schedule.

## Non-goals

- Conditional HTTP (`ETag` / `If-Modified-Since`) fetches. A possible later optimisation,
  not needed to meet the latency goal.
- Push / WebSub / podcast feed pings.
- Any UI to view or edit a feed's learned schedule.
- Changing episode retention, station compilation, or playback behaviour.

## Anti-goals

- Polling every feed every few minutes.
- Trusting `pubDate` alone when observed behaviour says otherwise.
- Letting one missed poll push discovery out by a whole cycle.
- Hammering a feed that is broken, gone, or on a long break.

## Constraints

- `Ohrbob.Api` background worker (`FeedUpdateWorker`) polls due feeds every 5 seconds.
- Episodes are append-only and remain stored, so observation history already exists in
  the episodes collection; only a timestamp is missing.
- Every schema change ships as an idempotent `IMigration` (next version: `0.0.19`),
  registered in `Program.cs`.
- `GetUpdateDefinition` in `EpisodesService` / `FeedsService` must include every new
  field, otherwise updates silently drop it.
- `DateTime` values are stored/handled as UTC (feed dates arrive as GMT).

## Model changes

### `Episode.FirstSeenAt : DateTime?`

When the episode was first observed in the feed.

- New item discovered during a normal poll → `FirstSeenAt = now` (an *observed* appearance).
- Items created during the feed's initial hydration (feed had no episodes before) →
  `FirstSeenAt = PublishedAt` (a *seeded* estimate, because "now" would claim all historic
  episodes appeared at the same moment).
- Migration `0.0.19` backfills existing episodes with `FirstSeenAt = PublishedAt` where it
  is missing.

`FirstSeenAt` is only a usable observation when it is close to `PublishedAt`; the learner
decides that (see below).

### `Feed.PendingSince : DateTime?`

Set when a poll happened at an expected slot and found no new episode. Cleared on the next
poll that finds a new episode. `null` means "nothing outstanding".

### `Feed.ConsecutiveMisses : int`

Number of consecutive expected publishing slots that produced no new episode. Drives the
quiet-mode step-down. Reset to 0 whenever a new episode is found. Absent in Mongo ≈ 0.

## The learner

A new pure, testable class (working name `FeedRefreshLearner`) replaces the decision half of
`FeedRefreshScheduler`. It takes `now`, the feed's `UpdateFrequencyRrule`, `lastUpdated`,
`ConsecutiveMisses`, and the episode observations, and returns the next poll time plus the
reason.

### Observations

- Each episode yields one *appearance time*. It is `FirstSeenAt` when that is reliable,
  otherwise `PublishedAt` (see the reliability rule). Episodes with neither are ignored,
  so a feed whose items carry no date stays on the hourly fallback, as today.
- Keep at most **365 days** of history, windowed on the appearance time actually used
  (`now - appearance <= 365d`), so a just-backfilled old episode cannot smuggle a years-old
  timestamp into the cluster.
- **Reliability rule:** use `FirstSeenAt` as the appearance time only when
  `FirstSeenAt - PublishedAt <= 6h`. Otherwise the poll was too far from the real release
  (e.g. hourly fallback, long gap) and `PublishedAt` is the better signal. This is a
  builder-settled threshold; it stays a constant with a comment.
- If an episode has no `FirstSeenAt` (e.g. it gained a `PublishedAt` on a later re-seen
  item), the sync service sets `FirstSeenAt = PublishedAt` so it can take part in learning.
- Sort ascending. Fewer than 4 usable observations → hourly fallback, as today.

### Slot and cadence

- Determine the dominant time-of-day cluster (existing bucket-by-minute approach, but
  resolve the representative time as the **20th percentile** of the observations in the
  cluster rather than the mean/median, so the estimate drifts toward the true first
  appearance as retries tighten it; clamped so it never precedes the earliest reliable
  `PublishedAt` time of day by more than 15 minutes).
- Derive the cadence from gaps inside the cluster, as today: daily (≤ 2 days), monthly
  (≥ 25 days), weekly (≤ 3 weekdays, ≥ 2.5 days), otherwise periodic. Multiple weekdays
  per week are supported as today (up to 3).
- Keep the `podcast:updateFrequency` rrule as the preferred source for cadence and
  weekdays. When the rrule has no `BYHOUR`, the learned time of day fills in the slot.
- `NextUpdateAt` = slot + 1 minute grace. Recompute from `now` when the computed slot is
  already past (existing behaviour).

### Time zones / DST

Slots are learned in UTC, because that is what feeds and polls carry. When a publisher
follows local wall-clock time, the UTC slot moves by an hour at DST changes. Slot and
cadence are learned from the **most recent 10 usable appearances** within the one-year
window, so the schedule follows a rhythm change or a DST shift within a handful of
publishing cycles — roughly ten days for a daily feed, a couple of months for a weekly
one — instead of most of a year, and the retry window (below) absorbs the transition.
This is our call, not something the user specified.

## Polling, retries, and step-down

Decision flow for one feed on each worker tick (all times UTC):

1. **Not due** → do nothing.
2. **Poll succeeds and finds at least one new episode** → clear `PendingSince`, set
   `ConsecutiveMisses = 0`, recompute the normal schedule from the new history.
3. **Poll succeeds but finds nothing new.**
   - If this was a retry (`PendingSince` already set): schedule the next retry on the
     backoff. When the retry window is exhausted, count the slot as missed.
   - If this was the normal scheduled poll for an expected slot
     (cadence Daily/Weekly/Periodic/Monthly or an rrule): start a retry window
     (`PendingSince = now`) and schedule a retry.
   - If this was the hourly fallback poll: just schedule the next hourly poll.
4. **Poll fails (network/parse)** → keep the existing 15-minute retry
   (`RetryDelayAfterFailure`), independent of this logic.

**"Expected slot" definition.** A poll counts as the normal expected-slot poll only when it
runs within the retry window after the slot it was scheduled for (the configured maximum,
2 hours by default). A poll that runs later — e.g. after the API was down all morning — is
a catch-up: it can still succeed and feed the learner, but it neither opens a retry window
nor counts as a miss, and it schedules the next normal slot. This keeps a restart from
starting retry windows across every feed at once.

**Manual refresh semantics.** `POST /feeds/{id}/refresh` and the background worker share
`RefreshAsync`, but a manual refresh is an explicit user action and is treated differently
for the *miss* path only:

- A manual refresh that **finds a new episode** is a normal success: it records the
  appearance, clears `PendingSince`, and resets `ConsecutiveMisses`.
- A manual refresh that **finds nothing** does not open a retry window and does not count
  as a miss. If a retry window is already open it is preserved (the next retry is
  scheduled), so clicking refresh cannot cancel the automatic checking.

**Retry window.** Retry every ~5 minutes with gently increasing spacing (+5, +10, +20,
+30, then every 30 min) for the first **2 hours**. Beyond that, one attempt at each full
hour (3 h, 4 h, …) up to the configured maximum. Worst-case discovery delay is therefore a
few minutes in practice, and never more than the next retry inside the window. If the
window runs out with nothing: increment `ConsecutiveMisses`, clear `PendingSince`, and fall
back to the normal cadence (so the next normal slot is tried).

**Configurable maximum.** The window length is read from configuration
(`FeedRefresh:RetryWindowHours`, i.e. `FeedRefresh__RetryWindowHours` in `.env`), default
**2**. Examples:

- `2` (default): +5, +10, +20, +30, then every 30 min until 2 h; the 2 h attempt is the last.
- `4`: the dense schedule up to 2 h, then one attempt at 3 h and one last attempt at 4 h.
- `1`: the dense schedule truncated at 1 h.

The dense part is always `min(max, 2 h)`; the sparse tail adds one attempt per full hour up
to the maximum. Values ≤ 0 or unparsable fall back to the default; values are clamped to
24 h. Read once at startup through the existing `IConfiguration`/options pattern; add the
default to `Ohrbob.Api/appsettings.json` and the key with an explanatory comment to
`.env-example` (it already reaches the API through `env_file: .env`).

**Step-down after misses.** On top of the normal cadence:

| Consecutive misses | Normal polling becomes |
|---|---|
| 0–2 | learned cadence at the learned slot |
| 3–6 | once a day at the learned slot |
| 7–13 | every 3 days at the learned slot |
| 14+ | once a week at the learned slot |

Any new episode resets this to `0`. The step-down applies to the *normal* poll; a miss at
that slot still opens a fresh retry window, so an unexpected return from a break is still
discovered within minutes.

**Quiet feeds without a learned slot.** Feeds on the hourly fallback have no slot to miss,
and counting every empty hourly poll would drive them into quiet mode within hours. For
them the step-down is time-based instead: after **14 days** with no new episode, poll once a
day; after **30 days**, once a week. Any new episode returns them to hourly until enough
observations exist. This applies to any feed that has no learned slot, so a completely
quiet feed costs at most one fetch per week either way.

**Load guardrails.** No feed is fetched more than once per 5 minutes by the scheduler,
except an explicit manual refresh. Retries are the only source of sub-hourly polls and
never extend past the configured maximum (2 h by default).

## Where it lives

- `Ohrbob.Api/Configuration/FeedRefreshOptions.cs` (new) or an equivalent small options
  type for `FeedRefresh:RetryWindowHours`; default `2` in `appsettings.json`, documented in
  `.env-example`.
- `Ohrbob.Api/Services/FeedRefreshScheduler.cs` — keep it as the pure scheduling API, but
  take the richer inputs (observations with `PublishedAt` + `FirstSeenAt`) and delegate to
  the learner. Existing tests are updated; new tests cover the learner.
- `Ohrbob.Api/Services/FeedRefreshLearner.cs` (new) — observation filtering, slot/cadence
  learning, retry/step-down decisions.
- `Ohrbob.Api/Services/FeedUpdateService.cs` — pass `now` and initial-hydration state into
  the sync, compare episode counts before/after to detect "found something new", apply the
  retry/step-down state transitions, persist `PendingSince` / `ConsecutiveMisses`.
- `Ohrbob.Api/Services/FeedEpisodeSyncService.cs` — set `FirstSeenAt` on created episodes.
- `Ohrbob.Api/Services/EpisodesService.cs`, `FeedsService.cs` — extend
  `GetUpdateDefinition` with the new fields.
- `Ohrbob.Api/Migrations/Migration_0_0_19_FeedFirstSeen.cs` (new) — backfill
  `Episode.FirstSeenAt` from `PublishedAt`, initialise `Feed.ConsecutiveMisses = 0` where
  missing. Registered in `Program.cs`. The migration does **not** recompute existing
  `NextUpdateAt` values; every feed adopts the new logic at its next natural poll, which
  also keeps the migration to plain update statements and idempotent.

## Tests

Unit tests (`Ohrbob.Api.Tests/ServiceTests/`):

- Daily feed whose episodes appear at 05:00 UTC → poll at 05:01.
- Episode appears late → retry at +5 min, then +10, +20, +30, capped at 2 h; step-down
  after the window.
- New episode resets `ConsecutiveMisses` and closes `PendingSince`.
- 3 / 7 / 14 consecutive misses step down to daily / every-3-days / weekly; any success
  restores the learned cadence.
- History older than 365 days is ignored; a show that switches daily → weekly follows the
  new rhythm.
- Unreliable `FirstSeenAt` (far from `PublishedAt`) falls back to `PublishedAt`.
- Initial hydration seeds `FirstSeenAt` from `PublishedAt`, not `now`.
- rrule cadence plus learned time-of-day.
- Manual refresh that finds nothing neither opens a retry window nor counts a miss; one
  that finds an episode resets the state.
- A catch-up poll later than the configured retry window after its slot does not open a
  retry window.
- Retry timeline honours the configured maximum: 4 h yields the dense schedule, then 3 h
  and 4 h; invalid/≤ 0 falls back to 2 h; values are clamped to 24 h.
- An hourly-fallback feed with no new episode for 14 / 30 days steps down to daily / weekly.
- Existing scheduler cases (weekly, twice-weekly, monthly, stale fallback) still pass.

Migration test in the style of `FeedScheduleMigrationTests`: backfill is idempotent and
does not overwrite an existing `FirstSeenAt`.

No new API route, so no route test; no UI change, so no E2E test.

## Known limitations

Accepted deliberately; not part of this work.

- **Crash between episode writes and feed-state write.** Episode sync is idempotent, so the
  restart re-fetches. If the process dies after storing new episodes but before writing
  `NextUpdateAt` / `PendingSince`, the next poll sees "nothing new" and opens a retry
  window, costing one wasted cycle and at most one spurious miss. `FirstSeenAt` is already
  correct, so learning still trends right.
- **Multiple API instances.** There is no exclusive claim on a feed; two workers would poll
  it concurrently. This predates the feature.

## Left to the builder


- Exact clustering/threshold constants, backoff interpolation, and how the "expected slot"
  flag is threaded through (`FeedRefreshPlan` can carry a `IsExpectedSlot` boolean).
- Whether the retry state lives on `Feed` as two flat fields (as described) or as a small
  embedded object; flat fields match the rest of the model.
- Logging detail (one line per scheduling decision is enough).
