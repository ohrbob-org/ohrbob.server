# Profile portraits

Square avatars that a profile can pick. `ProfilePortraits`
(`Ohrbob.Server.Shared/Data/ProfilePortraits.cs`) is the single source of truth
for the catalogue.

- Files: `portrait-001.jpg` … `portrait-100.jpg`, 512×512, JPEG, sRGB.
- A profile stores only the key (`portrait-042`, or `null` for the
  deterministic default). Ohrbob.Web turns it into
  `/images/portraits/portrait-042.jpg`; Ohrbob.Player turns it into an absolute
  URL with `OhrbobPlayer:WebPublicUrl` for clients that only speak the player
  API.
- The avatar is tinted with the profile colour in the web UI, so the artwork
  should read well as a duotone (clear light/dark shapes).
- These 100 files are generated placeholders. Replace them with the final
  artwork using the same names (or update `ProfilePortraits.Count` and the
  `portrait-NNN` naming together).
