# Profile portraits

Square avatars that a profile can pick.

- Put any `.jpg`, `.jpeg`, `.png` or `.webp` images in this folder (512×512 is
  the intended size).
- The catalogue is discovered **at startup**: whatever images are here become
  the pickable portraits, sorted by file name. The file name *is* the key stored
  on the profile (for example `arctic_fox_00001_.webp`), so renaming a file
  orphans the profiles that picked it — those fall back to a default.
- Anything that is not an image (this README, prompt metadata, subfolders) is
  ignored.
- `Ohrbob.Web` publishes the discovered list to the API at startup; the player
  reads that list so devices can build absolute portrait URLs and derive the
  same defaults.
- Profiles without a pick use the first image in this folder; if the folder is
  empty, the ohrbob logo (`/images/ohrbob-logo.svg`) is used instead.
- After changing the folder, restart/rebuild the web container so the scan runs.
