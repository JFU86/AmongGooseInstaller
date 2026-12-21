# Changelog

All notable changes to the Among Goose Mod Launcher (until 2.0.0 "Among Us Mod Launcher"). Newest version first.

## 2.0.0

### Changed
- **Loading animation at start:** Until the mod rows are built, the "Play" tab shows a moving bar with "Loading mods …"
  instead of the link row alone.
- **Reload in the "Play" tab:** A button next to the tabs reloads the list, like the one next to the version
  selection in the "Install" tab (same lock during work, spins while loading).
- **Operating system in the subtitle:** The header reads "v2.0.0 · Windows" or "v2.0.0 · Linux" and is shown right at
  the start instead of only after the list is built.
- **Texts from tables, English and German:** Every text players see now comes from `Core\Text\Strings.resx` (English) and
  `Strings.de.resx` (German) instead of being written into the code; the German wording is unchanged. The message
  texts that the log, the self-test and `--check-sources` write follow the chosen language as well. Number formats follow it too
  ("1,4 GB" in German, "1.4 GB" in English; `GermanFormat` became `PlayerFormat`). The context menu of the detail fields
  (`GermanTextMenu` became `LocalizedTextMenu`) says "Copy" / "Select all" in English.
- **Update hint without text:** The banner shows only the new version and "You have <version>";
  `publishing\release-notes.txt` is gone, the field `notes` in `launcher.json` stays empty (1.x still reads it).
- **No text per mod version:** Under the version selection only the date is shown; `notes` in `mods.json` is no longer
  read (older lists with the field still work).
- **New name: "Among Goose – Mod Launcher".** Window and message titles, product name, problem report and the dialogs
  for setting up carry the new name; the shortcuts in the Start menu and on the desktop and the entry under
  Windows → Apps are now called the same. In the source code the solution, projects, namespaces and test project are called
  `AmongGooseInstaller.*`. Unchanged are `AmongUsModInstaller.exe`, data folder, program folder, the key of the
  Apps entry and the mutex name, so that existing installations and the update from 1.x keep working.
  Shortcuts with the old name ("Among Us Mod Launcher.lnk") are replaced by the new ones when setting up; an old
  desktop icon is kept as the new one, uninstalling removes both names.
- **Rebuilt on Avalonia 12 and .NET 10 (Native AOT).** Name `AmongUsModInstaller.exe`, installation location,
  data folder, `installed.json`, profiles, shortcuts, entry under Windows → Apps and start arguments stay
  the same; a copy set up by 1.3.0 still counts as set up, old mod icons keep working.
- **One file, but bigger:** almost 40 MB instead of 0.4 MB. The update from 1.3.0 only swaps the EXE, as before.
  On the first start the launcher unpacks the graphics libraries (Skia, HarfBuzz) to
  `%LOCALAPPDATA%\AmongUsModLauncher\native\`; uninstalling deletes this folder again.
- **Prerequisite:** Windows 10 from version 1607 or Windows 11, 64-bit (like Steam). 1.3.0 still ran on
  .NET Framework 4.8.
- Download with `HttpClient` instead of `WebClient`; the hint after 5 s and the abort after 30 s without data stay as before.
- **Sources:** The launcher no longer reads anything from the Nextcloud and no longer carries a share token. `versions.json` and
  the fallback to the Nextcloud are dropped; 1.x keeps reading from the Nextcloud. The two text files come from fixed
  GitHub addresses (constant in the code, `feed/` folder in the repo `JFU86/AmongGooseInstaller`); `publishing\drive-ids.txt`
  now lists only the Drive ID of the `.exe` and is copied into the `.exe` at build time. GitHub holds back a new version for up
  to 5 minutes.
- Procedures that 1.3.0 computed in the window (Steam query, folder sizes, game version, check of the storage location,
  repairing the profile) now run in the background; the window stays usable meanwhile.
- Animations draw with at most 60 frames per second and only redraw the changed area (less CPU).
- Error texts from Windows and .NET under "Show details" are partly in English (.NET 10 has no German
  message texts); the messages themselves stay German.

### New
- **English and German:** Until a language is chosen, the launcher follows the Windows display language (German if it is German, otherwise
  English). Under Settings → Launcher → Sprache / Language it can be switched; the choice is remembered in `language.txt`. A
  switch applies after a restart: the launcher asks "Restart now?" / "Restart now?" and starts itself again
  (new start argument `--restart <pid>`, waits for the old window like `--after-setup`, without a message). Nothing is restarted during
  an installation or a game; the language then applies at the next start.
- **`text_de` and `text_en` in `mods.json`:** The line of a link entry in German and English, replacing `text` (schema stays 1). If one is missing, the launcher shows the other.
  `publishing\mods.example.json` shows the field.
- **Mod list `mods.json` from GitHub** (`feed/mods.json`) instead of `versions.json` from the Nextcloud (schema 1): entries of the kind `mod`
  (folder, icon, versions with the newest first) and `link`. Each entry is read individually; a faulty one is
  skipped and appears in the log with the reason, only a file without JSON or without `entries` counts as broken. Folder names
  are checked (never "Among Us", no reserved Windows names, no duplicates).
- **Mod ZIPs and new `.exe` only from Google Drive,** without a fallback to another source. The `launcher.json` for the
  self-update comes from GitHub (`feed/launcher.json`) and has a new field `drive` (Drive ID of the `.exe`) after
  `notes`; 1.x skips it and keeps reading from the Nextcloud.
- **Message when the mod list is refused:** If GitHub refuses the list (for example 404), the launcher no longer names Google
  Drive but says "The mod list cannot be loaded right now."
- **Links:** `mods.json` can name links to the web. They appear in the "Play" tab below the mods (tag
  WEBSEITE (WEBSITE), opens in the browser, `https://` only). As long as no list has been loaded yet, the built-in row
  "Shadow Saloon" is shown there; a failed reload keeps the last loaded links.
- **Checksum of the ZIP:** If `mods.json` names a `sha256`, it is checked after the download (also with "Reinstall
  mod"). With a wrong checksum the ZIP is deleted and the process aborted: "The downloaded file is
  damaged. Please try again." Without `sha256` there is no check.
- **Among Us version:** If `mods.json` names `amongUs`, it appears in the version list in the "Install" tab and in the
  hint of a mod that is not installed ("Version 4.8.1 available · Among Us 2026.12.1").
- **New error texts:** "The mod list on the server is faulty." (file broken), "The mod list cannot
  be loaded right now. Please try again later." (GitHub refuses the list) and "Google Drive is not handing out the
  file right now. Please try again later." (Drive refuses the file, for example with a notice page or response 403, 404,
  429); "No connection to the mod server." remains for a missing network. If the list is empty, it says "No mods in the list. Reload the list on the Install tab." (formerly: "No mods found. Check your internet connection …"). Responses 5xx advise "Please try again
  later." instead of checking the internet connection. Installed mods remain startable meanwhile.
- **The check for a launcher update** now writes an error to the log (`launcher.log`) instead of
  hiding it.
- **Start argument `--check-sources`** (without a window, output on the console, exit code 0 = good): checks whether the two text files
  on GitHub (`mods.json`, `launcher.json`) and the `.exe` on Drive are reachable without signing in. With `--check-sources
  --after-upload` it additionally checks after uploading the path of the self-update (version, `file`, `sha256`, `drive`,
  checksum of the `.exe`) and the `mods.json` together with its ZIPs with checksum.
- **Release by double-click:** `publishing\publish.cmd` builds the release and puts `.exe` and `launcher.json` into
  `release\`, together with the files for Linux.
- **Keyboard and screen reader:** Status line, Steam chip, update hint and messages about the storage location are
  read out as soon as they change; all buttons have unambiguous names (for example "Start: {Mod}");
  Minimize and Close are reachable by Tab and show a hint; after
  Welcome and Settings, focus returns to the previous place; behind an open dialog the rest
  of the window is hidden from screen readers.
- Detail fields have a German context menu ("Copy", "Select all").

### Fixed
- **Mods sorted by name:** The rows no longer jump when the mod list has loaded; before, installed mods first appeared in the order of `installed.json` and then moved to the order of `mods.json`.
- A storage location with a folder name of exactly 255 characters made the launcher crash.
- ZIP entries with characters that Windows does not allow in file names no longer abort the installation; they
  are replaced by "_".
- If the disk is full during the download, the message now says so instead of naming a network error.
- If "Reload list" fails, the version selection and "Install" remain usable with the previous list.

## 1.3.0

### New
- **Among Us (Original)** appears as its own row at the very top and starts via Steam (`steam://rungameid/945360`),
  with the same Steam and profile preparation as the mods. If the game is missing, there is "Install in Steam"
  and a link to the shop page; if Steam is missing, "Download Steam". Without the original the "Install"
  tab is locked, installed mods stay startable.
- **Several versions of a mod side by side:** one row per mod with a version selection from two versions on.
  Start and the ⋯ menu apply to the selected version. In the "Install" tab a choice between
  "ersetzen" (replace) and "Install as an extra copy" (Install additionally; own folder with a version number, mod settings are
  taken over). `versions.json` stays unchanged, `installed.json` gets the fields `mod` and `selected`.
- **Setting up on the first start:** fixed location under `%LOCALAPPDATA%\Programs\AmongUsModLauncher`,
  shortcuts in the Start menu and on the desktop, entry under Windows → Apps (without admin rights).
  Plus "Set up again" and updating an older set-up copy.
- **Welcome on the first start** instead of the question "Set up launcher?": a short explanation of what it is about, and the
  recommended settings in everyday words; anyone who changes nothing just clicks "Let's go". Under "Advanced
  options" you can choose setting up, desktop icon of the launcher, storage location and desktop icon per mod.
- **Uninstalling via Windows → Apps**, optionally with all mods.
- **Settings via the gear** in the title bar: icon of the launcher on the desktop, storage location
  for new mods, desktop icon per mod, the Welcome page to view again and, under "Advanced
  options", the data folder and uninstalling. Changes apply immediately.
- **Download with size, speed, remaining time and Cancel:** "640 MB von 1,4 GB · 12 MB/s · noch etwa 1 Minute" (640 MB of 1.4 GB · 12 MB/s · about 1 minute left).
  Cancel works until before copying into the mod folder, nothing changes in the mods then. If no data arrives for
  30 seconds, the launcher switches to the Nextcloud or reports "The download has
  stalled." This also applies to "Reinstall mod" and the launcher update.
- **Only one launcher at a time:** A second start brings the open window to the front; the desktop icon
  of a mod starts it there, uninstalling under Windows → Apps asks there. A newer downloaded
  file can still replace the open set-up launcher.
- **Closing during an installation:** Before copying, the launcher aborts, afterwards it finishes the installation;
  only then does it close, so that no half mod is left behind.
- **Report a problem:** In the settings under Help and in the error dialog, "Copy problem report" copies
  version, Windows, Steam, mods and the last messages to the clipboard, without passwords and
  profile contents. Plus a log `launcher.log` in the data folder. Error messages refer to "Problem
  melden" (Report problem) instead of to a person.
- **Safety net for unexpected errors:** message in plain language with details instead of a vanished
  window.
- **Link to Shadow Saloon** in the "Play" tab below the mods: same row as a mod,
  **Open** opens shadowsaloon.net in the browser.
- **Selectable storage location for mods:** In the "Install" tab a row shows the location, preselected as before
  `steamapps\common` of the Steam library. "Change …" opens the Windows dialog "Select folder", the location is
  remembered for the next new mod. Additional versions suggest the location of the existing copy, replacing
  and reinstalling stay in the existing folder. Locations that are not allowed (drive root, Windows, Program Files,
  folders of Among Us or of the launcher, network drives) lock installing with a reason, little free space
  gives a warning. `installed.json` stores the location per copy in the new field `root`.

### Changed
- **Plain language throughout the launcher:** messages, progress and dialogs without paths, file names and
  technical terms; errors say what did not work and what you can do. Technical details are under "Show
  details", the storage location in the "Install" tab under "Advanced options". The switch is called
  "Create desktop icon" and remembers the choice.
- **Status as a footer bar** at the bottom edge of the window instead of a card: one line at rest, the line at the top shows
  progress, success (green) or error (red).
- **Small screens:** The window becomes at most as tall as the screen; the mod rows and the middle
  of the dialogs scroll, buttons stay reachable. The Welcome dialog no longer pins the window to 760 px when
  expanded.
- Mod rows show the mod's Among Us version instead of the installation date ("Version 4.8.0 · Among Us
  2024.11.26"). The gap above the Shadow Saloon row is as large as between the mods.
- Window 680 px wide, compact header with the Steam chip at the top right, subtitle "von Ayur" (by Ayur). The planet in the header is
  smaller and sits fully visible to the right of the Steam chip instead of cut off at the edge.
- Contrasts according to WCAG 2.2 AA: tags 12 px, stronger borders on buttons, highlighted menu item with
  turquoise border, lighter red and lighter secondary text in the menu, red buttons with white text, clearly visible
  scroll bar.
- Keyboard and screen reader: In dialogs Tab stays in the dialog and reaches the content before the buttons;
  afterwards focus returns to the previous place. Tabs, switches and links have names, hidden
  links can no longer be reached by Tab. Messages about unexpected errors lie above all dialogs.
- The Steam library for mods is also found without a folder "Among Us".
- The tile of the original shows the icon from the `Among Us.exe` of the installed game (before, the logo of the
  launcher); the launcher itself contains no game graphics for this.
- The dialogs for setting up name the Among Us Mod Launcher by name.
- File properties: product "Among Us Mod Launcher", publisher "Ayur".
- Project sorted into folders: `Models`, `ViewModels`, `Views`, `Themes`, `Services` (Mods, Steam, Profiles,
  Launcher), `Interop`, `Assets`, `publishing`, `docs`.

## 1.2.0

### New
- Menu ⋯ of each mod: "Reinstall mod" downloads the mod fresh and replaces its files completely;
  the mod settings are kept.
- **Mods come from Google Drive:** If an entry in `versions.json` has the new field `drive`, the
  launcher loads the mod ZIP from there first and, on an error, from the Nextcloud as before. `versions.json` and
  the launcher update keep coming from the Nextcloud.

### Changed
- The progress bar counts up while downloading, for mod ZIPs as well as for the launcher update.
- `installed.json` and `profile.json` are under `%LOCALAPPDATA%\AmongUsModLauncher` instead of next to the EXE;
  existing files next to the EXE are taken over once on the first start.

## 1.1.0

### New
- **Matching profile per mod with automatic switching:** The launcher reads the format of the profile file
  `settings.amogus` and knows the format per game version (Among Us 2024.11.26 → 8, 2026.9.29 → 12; other
  versions it learns after a game that rewrote the profile itself). If the active profile does not
  fit, it backs it up before the start and applies the matching one, without asking. After the game it saves
  the changes in the mod's profile and restores the normal profile. If the launcher was closed beforehand
  or crashed, it catches up on the next start. The profiles are in
  `LauncherProfiles\` next to `settings.amogus`. If a format still lacks a profile, it takes over a copy
  of the newest matching `.bak` file. `.bak` files and `player.amogus` stay unchanged.
- **Menu ⋯ of each mod** instead of the recycle bin button: "View game files" (View game files; opens the game folder in
  Explorer, also while a game is running), "Repair profile" (per mod, with confirmation) and "Uninstall".

### Changed
- The card "Profildatei umbenennen (reparieren)" (Rename profile file (repair)) under the mods is dropped, the function is in the ⋯ menu.
- The warning about an unsuitable profile now appears only if the format is not readable; its
  main button is called "Mit neuem Profil" (With new profile). A missing `profile.json` no longer leads to a false warning.
- If an Among Us is already running, the launcher starts no further one and switches no profile.
- The "Start" button has a name for screen readers.
- Every release build puts the EXE and the matching `launcher.json` in the `release` folder, also from Visual
  Studio. The text for the update hint is in `release-notes.txt`.

## 1.0.0

First version with a version number. The previous mod installer (Windows Forms, only installing a
TOR version and renaming the profile) becomes an installer and launcher.

### New
- **User interface in WPF** with its own title bar, logo and program icon, the tabs "Play" and
  "Install" and a Steam chip at the top right ("Steam is running" / "Steam not started").
- **Tab "Play":** one row per mod with "Installed", "Update available" or "Not installed".
  "Update" and "Install" lead to the second tab with the matching version.
- **Starting with a Steam check:** If Steam is not running or nobody is signed in, the launcher starts it visibly
  and waits up to 60 seconds (with "Cancel"). During the game the launcher sits in the taskbar and
  comes back after the game ends.
- **Several mods:** Each mod gets its own folder, named after `name` without a version number or after
  the new field `folder` in `versions.json`. `installed.json` remembers the state per mod.
- **Desktop shortcut per mod** (switch, on by default). It starts the launcher with
  `--launch "<folder>"`, i.e. with the same Steam check as in the "Play" tab.
- **Uninstalling** via the recycle bin button next to "Start": mod folder, own shortcut and entry in
  `installed.json`. The original, saved games and the profile file stay untouched.
- **Profile detection:** The launcher reads the game version of every installation and remembers in `profile.json`
  which version the profile last wrote. If a profile that is too new is suspected (black
  screen), it asks before the start: "Repair and start", "Start anyway" or "Cancel".
- **Without internet** installed mods stay startable, only installing and update hints need the
  connection.
- **Self-update:** Version in the header ("v1.0.0"). If the `launcher.json` on the Nextcloud is newer, a
  hint appears with "Update now" and "Later". The new EXE is installed only with a matching SHA-256 checksum,
  the old one stays as `AmongUsModInstaller.exe.bak`. `make-release.ps1` builds the release and
  writes the `launcher.json`.

### Changed
- `versions.json`: All entries are read, not only the first.
- If a mod ZIP contains a single top-level folder, it is flattened; the `Among Us.exe` is also found in
  subfolders.
- After installing, the launcher switches to the "Play" tab.
- Release builds without `.pdb`.
