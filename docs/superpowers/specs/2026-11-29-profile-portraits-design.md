# Profile portraits — design

## Intent

Profiles are identified by a name, a colour and an initial today. Portraits give
each profile a face: 100 bundled images, one per profile by default, user
selectable in the profile editor. The profile colour tints the portrait so the
existing colour identity stays recognisable.

Clients that only speak the player API (Wi-Fi radios, widgets) must be able to
show the same picture, so the player API returns an absolute URL.

## Catalogue

- Portraits live in `Ohrbob.Web/wwwroot/images/portraits/`. Any `.jpg`, `.jpeg`,
  `.png` or `.webp` file is usable; 512×512 is the intended size. A README in
  that folder documents the contract.
- The list is **discovered at startup** by `PortraitCatalog` (Ohrbob.Web):
  supported images are normalized (bare file name, known extension), sorted
  ordinally and capped to the files that actually exist. Non-images and
  subfolders are ignored, so a missing or renamed file can never produce an
  empty avatar.
- The file name is the key stored on the profile. `ProfilePortraits`
  (Ohrbob.Server.Shared) normalizes, validates, derives defaults and builds
  root-relative or absolute URLs.
- Ohrbob.Web publishes the list to the API (`PUT /api/portraits`, API key) at
  startup (retrying while the API comes up, once per process). The API stores it
  as the single `PortraitCatalogueCollection` document; the player reads it to
  resolve picks and defaults for devices.

Replacing the folder's contents is therefore enough: restart the web, and the
picker, defaults and player URLs follow the installed images.

## Data model

`Profile.Portrait` holds the key (`portrait-042`) or `null`. Explicit choices are
stored; everything else is derived.

There is deliberately **no migration**: `Resolve(profile)` falls back to the
**first installed portrait** (`ProfilePortraits.Default`) when a profile has not
picked one. Existing profiles therefore show a portrait immediately, and no
backfill is required; if that file disappears, the next installed portrait is
used. When the folder is empty, web and player fall back to the ohrbob logo
(`/images/ohrbob-logo.svg`) instead of showing no avatar.

`ProfilesService.GetUpdateDefinition` includes `Portrait`. On update, an empty
`Portrait` means "unchanged", so clients that predate portraits cannot wipe an
explicit choice. Create and update reject values that are not a bare image file
name (no paths, known extension); membership is enforced by the web picker and
re-checked when a profile is rendered, so a deleted file quietly falls back to
the default.

## Web frontend

- Profile cards and the header/menu avatars render the portrait as an `<img>`
  inside the existing `.profile-avatar` tile.
- The colour palette is replaced by a single **hue shift slider** (`_HueSlider`,
  `profile-hue.js`): -180..180, default 0 (centre tick), signed readout.
  `0` keeps the portrait's own colours; the value rotates every colour of the
  artwork via `filter: hue-rotate(var(--avatar-hue))` on
  `.profile-avatar img`, and `--avatar-hue` is rendered server-side from
  `Profile.HueOffset`.
- The profile colour follows the portrait: `profile-hue.js` reads the image's
  first pixel (top left), rotates its hue by the slider value and writes the
  resulting hex into the hidden `Color` field (and the preview tile), so saving
  persists a colour that matches the artwork's background. Measurements are
  cached per image URL in the browser; if the image cannot be read, the stored
  colour is left untouched.
- The selected tile in the picker is outlined; the selector targets
  `button.profile-portrait-option.is-selected` so the theme's
  `button:focus:not(:focus-visible)` reset cannot remove the outline after a
  click.
- `Profiles/Edit` shows the portrait picker first (a 96 px tinted preview plus
  the installed thumbnails, untinted and scrollable) and then the hue slider.
  `profile-portrait.js` keeps the hidden `Portrait` field, the preview and its
  reference hue in sync; `profile-hue.js` keeps the colour, the slider readout
  and the tint in sync.
- The picker is on Create and Edit; leaving it untouched keeps the automatic
  default (the first installed portrait).

## Rolling deployments

Adding a field to `Profile` breaks older services that deserialize the document
(the first run of this feature made the pre-portrait player return 500s). Both
`MongoDbContext` implementations (Api and Player) now register an
`IgnoreExtraElementsConvention`, so a build that does not know a field keeps
working. Deploy the player together with the API anyway; the convention makes
the next schema addition safe, it does not make old binaries read new fields.

## Player API

`GET /stream/status` now includes
`profilePortraitUrl` (absolute, e.g.
`https://web.example/images/portraits/portrait-042.jpg`). It is built from
`OhrbobPlayer:WebPublicUrl`, the same setting `/weburi` already uses, and is
`null` when that setting is missing. The raw image is served by the web
frontend; the tint is a web-only presentation detail.

## Tests

- `ProfilePortraitsTests`: normalization, validation, deterministic defaults,
  explicit-choice precedence, relative/absolute URLs.
- `PortraitCatalogTests`: startup discovery from a real folder, removal
  fallback, empty/missing folder.
- `PortraitsControllerTests`: publishing normalizes the list; reading returns
  what was stored.
- `ProfilesControllerTests`: update persists `Portrait`, empty update keeps the
  choice, invalid keys are rejected, create keeps a valid key.
- `StreamControllerTests`: `/stream/status` exposes the absolute URL, explicit
  or derived.
- E2E `MetroProfilesTests`: avatars render images, the picker selects and
  persists a portrait that the profile card and header then use.
