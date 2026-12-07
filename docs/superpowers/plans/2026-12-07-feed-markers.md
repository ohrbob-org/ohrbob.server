# Feed Markers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship per-feed start/end markers (own override + averaged suggestion), a browser waveform editor, and marker-aware playback in the Player API and web player.

**Architecture:** Two Mongo collections (overrides + stored suggestion) owned by `Ohrbob.Api`. `Ohrbob.Player` resolves the effective pair per track. `Ohrbob.Web` renders a client-side waveform editor and proxies episode audio same-origin for browser decoding. The web audio widget consumes the new fields.

**Tech Stack:** .NET 10 / ASP.NET Core, MongoDB driver, Razor + HTMX + Bootstrap, vanilla JS Web Audio API, Playwright/NUnit E2E.

**Spec:** `docs/superpowers/specs/2026-12-07-feed-markers-design.md`

## Global Constraints

- Migration version `0.0.18`, idempotent, registered in `Ohrbob.Api/Program.cs`.
- Markers are `double`; start from beginning, end offset from the end.
- Effective markers: own override, else suggestion, else none.
- Never break feeds without markers or missing marker collections.
- JS lives in `wwwroot/js`, not in `.cshtml`.
- Confirmations/toasts use Bootstrap + `showToast`, never native dialogs.
- All new API routes get unit tests; the editor flow gets an E2E test.
- Use unique GUID fixtures in E2E tests.

## Review Focus

- A feed whose first published episode is shorter than `start + endOffset`: ignore markers, play normally.
- An episode with a saved playhead beyond the start marker: resume there, do not rewind.
- Clearing an override: the suggestion must remain and become effective again.
- A marker edit while another account has an override: the suggestion is the mean of both, and the editor's own pair does not silently change.
- Browser decoding failure (silent/unreachable media): the page must still allow setting and saving markers.

---

### Task 1: Shared marker models and DTOs

**Files:**
- Create: `Ohrbob.Server.Shared/Data/FeedMarker.cs`
- Create: `Ohrbob.Server.Shared/Data/FeedMarkerSuggestion.cs`
- Create: `Ohrbob.Server.Shared/Requests/FeedMarkersDto.cs`
- Test: `Ohrbob.Api.Tests/ApiTests/FeedMarkersServiceTests.cs` (later task)

**Interfaces:**
- `FeedMarker : DbEntry` with `FeedId`, `FeedUrl`, `AccountId`, `StartSeconds`, `EndOffsetSeconds`.
- `FeedMarkerSuggestion : DbEntry` with `FeedId`, `FeedUrl`, `StartSeconds`, `EndOffsetSeconds`, `SampleCount`, `ComputedAt`.
- `FeedMarkersDto` with `FeedId`, `FeedUrl`, `HasOverride`, `double? StartSeconds`, `double? EndOffsetSeconds`, `double? SuggestedStartSeconds`, `double? SuggestedEndOffsetSeconds`, `int SuggestionSampleCount`.
- `SaveFeedMarkersRequest` with `double StartSeconds`, `double EndOffsetSeconds`.

- [ ] Add the four types.
- [ ] Build the shared project.

### Task 2: Migration 0.0.18 + indexes

**Files:**
- Create: `Ohrbob.Api/Migrations/Migration_0_0_18_FeedMarkers.cs`
- Modify: `Ohrbob.Api/Program.cs` (register migration + service)

**Interfaces:**
- Creates `FeedMarkerCollection` with unique index `{ AccountId: 1, FeedId: 1 }`.
- Creates `FeedMarkerSuggestionCollection` with unique index `{ FeedId: 1 }`.
- Idempotent via `CreateIndexes` (safe to rerun).

- [ ] Implement `IMigration` with `Version => "0.0.18"`.
- [ ] Register `AddSingleton<IMigration, Migration_0_0_18_FeedMarkers>()`.
- [ ] Build.

### Task 3: Api marker service + tests

**Files:**
- Create: `Ohrbob.Api/Services/FeedMarkersService.cs`
- Create: `Ohrbob.Api.Tests/ApiTests/FeedMarkersServiceTests.cs`

**Interfaces:**
- `FeedMarkersService : MongoDbService<FeedMarker>`:
  - `Task<FeedMarkersDto> GetAsync(string feedId, string feedUrl, string accountId)`
  - `Task<FeedMarkersDto> SaveAsync(string feedId, string feedUrl, string accountId, double startSeconds, double endOffsetSeconds)`
  - `Task<FeedMarkersDto> ClearOverrideAsync(string feedId, string feedUrl, string accountId)`
  - Overrides `GetUpdateDefinition` with every model field.
- Suggestion recompute is private and called by save/clear.

**Tests (ApiTestApp with a unique database):**
- `SaveAsync_FirstOverride_CreatesSuggestionWithSameValues`
- `SaveAsync_TwoAccounts_AveragesSuggestionAndKeepsOwnOverride`
- `ClearOverrideAsync_FallsBackToSuggestion`
- `GetAsync_NoMarkers_ReturnsNullEffectiveValues`
- `SaveAsync_SoftDeletedOverride_IsNotAveraged`

- [ ] Write tests, run to fail.
- [ ] Implement service, run to pass.

### Task 4: Api endpoints

**Files:**
- Modify: `Ohrbob.Api/Controllers/FeedsController.cs`
- Create: `Ohrbob.Api/Controllers/EpisodesController.cs`
- Test: `Ohrbob.Api.Tests/ApiTests/FeedMarkersControllerTests.cs`

**Interfaces:**
- `GET /api/feeds/{id}` → `Feed` or 404.
- `GET /api/feeds/{id}/episodes` → `List<Episode>` newest first.
- `GET /api/feeds/{id}/markers?accountId=` → `FeedMarkersDto`.
- `PUT /api/feeds/{id}/markers?accountId=` body `SaveFeedMarkersRequest` → `FeedMarkersDto` or 400.
- `DELETE /api/feeds/{id}/markers?accountId=` → `FeedMarkersDto`.
- `GET /api/episodes/{id}` → `Episode` or 404.
- Reads use `GetStationsPolicy`, writes use `UpdateStationPolicy`.

**Tests:**
- `PutMarkers_ReturnsEffectiveOverrideAndSuggestion`
- `PutMarkers_RejectsNegativeValues`
- `DeleteMarkers_ClearsOverrideKeepsSuggestion`
- `GetFeedEpisodes_ReturnsNewestFirst`
- `GetEpisodeById_ReturnsEpisode`

- [ ] Write tests, run to fail.
- [ ] Implement, run to pass.

### Task 5: Player API markers + tests

**Files:**
- Create: `Ohrbob.Player/Services/FeedMarkersService.cs`
- Modify: `Ohrbob.Player/Controllers/StreamController.cs`
- Modify: `Ohrbob.Player/Program.cs` (register service)
- Modify: `Ohrbob.Player.Tests/StreamControllerTests.cs` (`TrackInfo`, `PlaylistTrackInfo` get marker fields)

**Interfaces:**
- `FeedMarkersService.GetEffectiveByFeedUrlAsync(string accountId, IEnumerable<string> feedUrls)` returns `IReadOnlyDictionary<string, (double StartSeconds, double EndOffsetSeconds)>`.
- Player status `current`/`next`/`prev` and playlist tracks include `startMarkerSeconds` and `endMarkerOffsetSeconds` (nullable).

**Tests:**
- `GetStatus_WithOwnOverride_ExposesMarkerFields`
- `GetStatus_WithoutOverride_FallsBackToSuggestion`
- `GetStatus_WithoutMarkers_LeavesFieldsNull`
- `GetPlaylist_IncludesMarkers`

- [ ] Write tests, run to fail.
- [ ] Implement, run to pass.

### Task 6: Web API services + controller

**Files:**
- Create: `Ohrbob.Web/Services/EpisodesApiService.cs`
- Modify: `Ohrbob.Web/Services/FeedsApiService.cs`
- Create: `Ohrbob.Web/Controllers/FeedsController.cs`
- Create: `Ohrbob.Web/Models/FeedMarkersViewModel.cs`
- Modify: `Ohrbob.Web/Program.cs` (register service)
- Test: `Ohrbob.Web.Tests/FeedsControllerTests.cs`

**Interfaces:**
- `FeedsApiService`: `GetFeedAsync`, `GetEpisodesAsync`, `GetMarkersAsync`, `SaveMarkersAsync`, `ClearMarkersAsync`.
- `EpisodesApiService.GetEpisodeAsync`.
- `FeedsController.Markers(string id, string? stationId, string? episodeId)` → View.
- `FeedsController.SaveMarkers(string feedId, double startSeconds, double endOffsetSeconds)` → JSON DTO.
- `FeedsController.ClearMarkers(string feedId)` → JSON DTO.
- `FeedsController.Audio(string episodeId)` → streams upstream audio, forwards Range.
- All POST actions `[ValidateAntiForgeryToken]`.

**Tests (mocked services):**
- `Markers_WhenFeedNotInUsersStations_ReturnsNotFound`
- `Markers_WhenOwned_ReturnsViewWithModel`
- `SaveMarkers_DelegatesToApiAndReturnsDto`
- `Audio_WhenEpisodeNotOwned_ReturnsNotFound`
- `Audio_ForwardsBytesAndContentType`

- [ ] Write tests, run to fail.
- [ ] Implement, run to pass.

### Task 7: Marker editor view + CSS

**Files:**
- Create: `Ohrbob.Web/Views/Feeds/Markers.cshtml`
- Create: `Ohrbob.Web/wwwroot/css/feed-markers.css`
- Modify: `Ohrbob.Web/Views/Shared/_Layout.cshtml` (stylesheet + script)

**Structure:**
- Header with back link, title, feed colour accent.
- Episode `<select>` with `data-audio-src="/Feeds/Audio/{id}"`.
- Waveform root with `data-*` values for markers and suggestion.
- Canvas, start/end bars, suggestion ghost bars, playhead.
- Test controls and numeric inputs.
- Save / Use suggestion buttons.
- Anti-forgery token.

- [ ] Build the view and styles; build the web project.

### Task 8: Marker editor JS

**Files:**
- Create: `Ohrbob.Web/wwwroot/js/feed-markers.js`

**Behaviour:**
- Init on `DOMContentLoaded` and `htmx:afterSettle`; guard with `data-fm-bound`.
- Episode switching is client-side (no navigation); `history.replaceState` updates the query.
- Fetch + `decodeAudioData` + coarse peaks + `localStorage` cache (24 h TTL) + canvas draw.
- Marker drag (pointer + keyboard), clamp, sync numeric inputs.
- Test audio: play/pause/seek ±10 s, starts at the start marker, playhead follows.
- `window._ohrbobPauseForPreview()` before test playback.
- Save/clear via fetch with the anti-forgery header; toasts; update state and suggestion.
- Fallback flat waveform on decode failure.

- [ ] Implement, then build.

### Task 9: Popover entry + web player markers

**Files:**
- Modify: `Ohrbob.Web/Views/Stations/Edit.cshtml` (Markers menu item)
- Modify: `Ohrbob.Web/wwwroot/js/player-integration.js`
  - `_ohrbobPauseForPreview` + preview flag guards.
  - Start-marker seek in `setupAudio`, `transitionToNextEpisode`, `playEpisodeDirect`.
  - End-marker auto-advance in `audio.ontimeupdate`.
  - Pass markers through cached next/prev cards (they already flow with the episode object).

**Tests:** covered by E2E; no unit harness for this JS.

- [ ] Implement, build.

### Task 10: E2E test

**Files:**
- Create: `Ohrbob.E2ETests/FeedMarkersTests.cs`

**Flow:**
- `[Category("TestCasts")] [Category("TestCastsA")] [NonParallelizable]`.
- Unique account, unique testcasts slug, station with the feed.
- Open Station Edit, feed menu, click Markers.
- Assert the page, canvas, controls, and episode selector.
- Set start/end inputs, Save, expect toast, reload, assert persisted.
- Click Use suggestion, assert the override is gone.
- Optionally assert the waveform canvas has non-zero size.

- [ ] Implement.
- [ ] Run `./test-e2e.sh --build` (Docker stack) or the focused class after `docker compose up -d --build`.

### Task 11: Verification

- [ ] `dotnet build ohrbob2.slnx`
- [ ] Focused Api tests (the full Api suite crashes on this machine's baseline after ~38 tests).
- [ ] `Ohrbob.Player.Tests` and `Ohrbob.Web.Tests` (all pass).
- [ ] E2E marker class against Docker.
- [ ] `git status`/diff review; commit on `feat/feed-markers`.
