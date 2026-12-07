# Feed Markers — Design

**Date:** 2026-12-07
**Status:** Approved for implementation (feature branch `feat/feed-markers`)

## Intent

Podcast episodes often start with a housekeeping intro and end with an outro.
Listeners want the player to jump past the intro and advance to the next
episode when the real content ends.

Markers are a per-feed pair: a **start marker** measured from the beginning of
the episode and an **end marker** measured backwards from the end of the
episode. Because both are measured relative to an edge, the same pair works for
episodes of different lengths.

## Goals

- Let an account set a start/end marker pair for any feed it has in a station.
- Show the pair on a real waveform in the browser, with draggable bars and a
  test player.
- Store an account's own pair (the override).
- Aggregate every account's pair for a feed into a stored "most likely"
  suggestion (the arithmetic mean), used when an account has no override.
- Expose the effective pair through the Player API and apply it in the web
  player: skip to the start marker, advance to the next episode at the end
  marker.
- Make markers optional for clients.

## Non-goals

- Per-episode marker values. The marker pair is per feed; any episode is only a
  canvas for setting it.
- Server-side waveform generation or audio processing.
- Transcoding or downloading audio permanently.
- Marker-aware "previous" behaviour. Previous still starts the episode from the
  beginning (subject to the start marker).

## Anti-goals

- Breaking playback for feeds without markers.
- Making the marker editor a full-page navigation that interrupts the global
  audio widget. Episode switching inside the editor is client-side.
- Requiring other clients to understand markers.

## Data model

Two new collections, both versioned by migration `0.0.18`.

### `FeedMarkerCollection` (`FeedMarker : DbEntry`)

One document per account + feed, including soft-deleted rows so a cleared
override can be restored in place.

| Field | Type | Meaning |
|---|---|---|
| `AccountId` | string | Owner of the override |
| `FeedId` | string | Feed document id |
| `FeedUrl` | string | Feed URL (stable key for old episodes) |
| `StartSeconds` | double | Distance from the beginning |
| `EndOffsetSeconds` | double | Distance backwards from the end |

Index: unique on `(AccountId, FeedId)`.

### `FeedMarkerSuggestionCollection` (`FeedMarkerSuggestion : DbEntry`)

One document per feed, the stored aggregate.

| Field | Type | Meaning |
|---|---|---|
| `FeedId` | string | Feed document id |
| `FeedUrl` | string | Feed URL |
| `StartSeconds` | double | Mean start offset |
| `EndOffsetSeconds` | double | Mean end offset |
| `SampleCount` | int | Number of active overrides averaged |
| `ComputedAt` | DateTime | Last recompute |

Index: unique on `FeedId`.

The suggestion is recomputed whenever an override is saved or cleared. Cleared
(soft-deleted) overrides never contribute. When no active override remains the
suggestion document is hard-deleted.

## API

### Ohrbob.Api

- `GET /api/feeds/{id}` — feed by id.
- `GET /api/feeds/{id}/episodes` — episodes of the feed, newest first.
- `GET /api/feeds/{id}/markers?accountId=` — effective markers:
  - `HasOverride`, `StartSeconds`, `EndOffsetSeconds`
  - `SuggestedStartSeconds`, `SuggestedEndOffsetSeconds`, `SuggestionSampleCount`
  - Effective fields are the override when present, else the suggestion, else
    `null`.
- `PUT /api/feeds/{id}/markers?accountId=` with `{ startSeconds,
  endOffsetSeconds }` — upsert override, recompute suggestion, return the DTO.
- `DELETE /api/feeds/{id}/markers?accountId=` — soft-delete override, recompute,
  return the DTO.
- `GET /api/episodes/{id}` — episode by id (used by the audio proxy).

Validation: both values must be finite and `>= 0`; their sum must be less than
12 hours. The API does not know the episode duration, so the editor validates
against the selected episode.

### Ohrbob.Player

`/stream/status`, `/stream/playlist` and the completed playlist add two optional
fields to each track:

- `startMarkerSeconds`: number or `null`
- `endMarkerOffsetSeconds`: number or `null`

Values come from the profile's account override, else the feed suggestion. The
Player API never fails because of missing marker collections.

## Marker editor (Ohrbob.Web)

Route: `GET /Feeds/Markers/{feedId}?stationId=&episodeId=`.

Entry point: feed ⋮ menu in `Stations/Edit` gets a **Markers** item.

The controller:

- Requires an authenticated account.
- Loads the feed and episodes from the API.
- Verifies the feed URL appears in at least one of the account's stations.
- Resolves the feed colour from the station schedule.
- Renders all episodes with their audio proxy URLs so switching episodes is
  client-side and does not reload the page.

The page mirrors the station editor hierarchy: the top bar carries the station
name and back arrow. Below it, the two panes use the station editor's pivot:
large **episodes** / **markers** tabs and a swipeable 88%-wide pane on narrow
screens; both panes sit side by side above 992px. Each pane has its own title
above 992px. The right pane is titled **Markers**.

The page contains:

- A vertical, scrollable episode list built from the same colourful playlist
  cards as the station editor (cover watermark, feed title/date, episode title,
  short description), with the selected card highlighted; selecting one swaps
  the waveform in place. The list is paged 50 at a time with the station
  editor's **Load more episodes** button.
- A waveform canvas with draggable start/end bars. The trimmed intro and outro
  are flattened and tinted, and the bars carry distinct **IN**/**OUT** labels
  and colours so they cannot be confused.
- A playhead.
- Controls: play/pause, back 10 s, forward 10 s, time display.
- Numeric inputs for both markers.
- Save, and "Use suggestion" (clears the override).
- A status line: own markers, or "using suggestion (average of N)".
- Toasts for success and failure.

### Waveform

Generated in the browser:

1. `fetch` the episode audio from `/Feeds/Audio/{episodeId}` (a same-origin
   proxy that validates the account owns the feed). The proxy follows up to five
   public redirect hops (tracking/redirect enclosures such as podtrac), validating
   every hop, and forwards range requests so the test player can seek.
2. Decode the buffer in an `OfflineAudioContext` at 8 kHz, which resamples while
   decoding and keeps a long episode's decoded memory roughly 5x smaller.
3. Extract a coarse peak array (about 600 buckets, striding through samples
   rather than visiting every sample).
4. Cache `{ duration, peaks, cachedAt }` in `localStorage` per episode id. Entries
   older than 24 hours are discarded and removed on read, so a replaced audio
   file cannot serve a stale waveform indefinitely.
5. Draw bars on a canvas; draw markers as absolutely positioned bars.
6. If decoding fails (codec, memory, CORS), fall back to a flat timeline. The
   markers and inputs still work.

Dragging a bar updates the numeric values. The start bar is clamped to
`[0, end - 1]`; the end bar to `[start + 1, duration]`. The end offset is always
`duration - endAbsolute`. When the duration is unknown, values remain editable
and are validated on save only when a duration is available.

### Test playback and the global widget

The editor has its own `<audio>` element. When the user starts test playback,
`window._ohrbobPauseForPreview()` pauses the global widget without setting the
persistent-pause cookie. A preview flag prevents the player's periodic recovery
from restarting the global audio. The flag is cleared by `initPlayer` on the
next page.

## Web player behaviour

For the current episode, with a known duration:

- On load/resume: if the saved playhead is before the start marker (including
  0), seek to the start marker. Otherwise keep the saved position.
- On `timeupdate` while playing: when `currentTime >= duration -
  endMarkerOffsetSeconds`, run the normal next-episode transition (optimistic
  swap + `POST /stream/next`).
- Ignore markers when `duration <= start + endOffset + 1`.
- The next/prev cached tracks carry their own markers; transitions use the
  next track's start marker.

## UX / visual rules

- Feed colour as a 4 px left border and marker accent.
- Bootstrap components, no native dialogs.
- No inline JS in the view; logic lives in `wwwroot/js/feed-markers.js`.
- HTMX navigation stays intact; the page lives inside `#main-content`.
- Toasts follow the existing `showToast` event.

## Constraints

- Migrations are idempotent and registered in `Ohrbob.Api/Program.cs`.
- `GetUpdateDefinition` is implemented for the new model if the service derives
  from `MongoDbService<T>`.
- API routes have unit tests.
- The UI flow has an E2E test using the testcasts fixture.
- No schema-level change without a migration.
