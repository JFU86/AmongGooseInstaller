# Among Goose – Mod Launcher

A simple Windows tool for your gaming group: Avalonia 12, .NET 10, a single `.exe` (Native AOT). The tool:
1. **Downloads and installs the mods** – the version is selectable, the list comes from GitHub, the ZIPs from Google Drive
2. **Starts the mods** – and first checks whether Steam is running (if not, it starts Steam and waits)
3. **Uninstalls mods** – folder, shortcut and remembered version
4. **Applies the matching profile for each mod** – older and newer game versions need different profiles; after the game, your normal profile is restored
5. **Keeps several versions of a mod side by side**, if wanted – one folder per version
6. **Starts the original Among Us** through Steam, with the same profile protection
7. **Sets itself up** – fixed location, Start menu, desktop and an entry under Windows → Apps
8. **Speaks English and German** – the language follows the Windows display language until you pick one in the settings

**Name:** The tool is called "Among Goose – Mod Launcher". Code, projects,
namespaces and the test project are called `AmongGooseInstaller.*`, the repo is `JFU86/AmongGooseInstaller` on GitHub (the repo name,
the `main` branch and the `feed/` folder are never renamed). **These names stay as they are**, so that existing installations keep
working: the file name `AmongUsModInstaller.exe` (also the `AssemblyName`), the data folder
`%LOCALAPPDATA%\AmongUsModLauncher`, the program folder `%LOCALAPPDATA%\Programs\AmongUsModLauncher`, the Apps entry in
the registry and the mutex name.

---

## Requirements

- Windows 10 / 11
- Nothing extra: the `.exe` brings everything with it; Windows 10 from version 1607, 64-bit
- Among Us installed via Steam
- Internet access to GitHub (mod list and self-update file) and to Google Drive (mod ZIPs and new `.exe`),
  both without signing in

External programs such as 7-Zip are **not** needed – the ZIP archive is unpacked with built-in means (`System.IO.Compression`).

---

## Setup (one time, only you as the developer)

### 1. Preparing the sources (GitHub and Google Drive)

The two text files come from GitHub and the large files from Google Drive. There is no fallback and
no second address.

**GitHub (text files):** `mods.json` (list of mods and links, template: `publishing\mods.example.json`) and
`launcher.json` (self-update) live in the repo in the `feed/` folder and are loaded from fixed addresses (constant
`FeedSource.Base` in the code):

```
https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/mods.json
https://raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/launcher.json
```

You change a version by committing and pushing the file in `feed/`. **GitHub holds back a new version for up to
5 minutes** (`Cache-Control: max-age=300`, measured 2026-12-15): after every push to `feed/`, wait 5 minutes, then
check.

**Google Drive (large files):** The Drive folder, shared as "Anyone with the link", contains:

```
AmongUsModInstaller.exe    <- the launcher .exe
AmongUsModInstaller        <- the launcher for Linux
<one ZIP per mod version>  <- its file ID is in mods.json
```

**The ID of the `.exe`** is in `publishing\drive-ids.txt` (line `exe=`; not a secret, the file is checked in). The build
copies it into the `.exe` (if the file or the ID is missing, the build aborts); `write-launcher-json.ps1` writes it as
the field `drive` into `launcher.json`. The IDs of the mod ZIPs are in `mods.json` per version (file ID or
share link). Files are loaded without signing in from
`https://drive.usercontent.google.com/download?id=[ID]&export=download&confirm=t`.

**Rule: the ID of the `.exe` stays the same.** **Never delete and never recreate** the `.exe` in Drive, only replace it: click the file
in Drive, "Manage → Upload new version". Never revoke the sharing. A different ID no longer reaches the
installed launchers (it is also in `launcher.json`, so it could be changed there). A new mod ZIP, on the other hand, gets its own ID, which goes into `mods.json`. Whether all sources
are reachable is checked by `--check-sources` (see "Publishing a new launcher version"): the two addresses on GitHub
and the ID of the `.exe` on Drive.

**If GitHub does not hand out one of the two text files** (response 403, 404 or 429, or a notice page), the
launcher reports "The mod list cannot be loaded right now." (or, for the update, silently in the log). **If Drive does not hand out a file**
(response 403, 404 or 429, or a notice page instead of the file, for example because of too many downloads), the
launcher aborts with "Google Drive is not handing out the file right now. Please try again later."; the
technical details name the reason. Remedy for you in the case of a ZIP: upload a copy of the ZIP to Drive and enter its new
ID in `mods.json`.

**`mods.json`** (schema 1, in the repo at `feed\mods.json`, template `publishing\mods.example.json`) has a list `entries`; each entry is a mod
or a link:
- `"kind": "mod"`: `folder` (required), `icon` (`tor` or `gmia`; if missing, the assignment by folder name applies; images
  never come from the network), `guide_de` and `guide_en` (optional, absolute `https://` addresses of a guide for the
  mod; the row then shows a book button that opens the guide in the language of the launcher, or the other one if that is
  missing; an unusable address is ignored) and `versions`, newest version first. Per version `version` and `drive` (required,
  file ID or share link of the ZIP) and optionally `sha256` (SHA-256 of the ZIP, 64 hex characters), `amongUs` (the
  Among Us version the mod belongs to) and `date`. There is no text per version.
- `"kind": "link"`: `name` and `url` (required, absolute `https://` address) and optionally `text_de` and `text_en` (line under the
  name in German and English; the launcher shows the one of its language, and the other one if it is missing; a
  `text_en` that is not a string is ignored, a `text_de` that is not a string skips the link) and `icon` (`saloon` or empty). Mods have no
  text, so nothing else in the file is translated.

**Rules for `folder`:** The folder name is the name of the mod's folder on the players' computers (it is also
used in the dialog, in shortcuts and in `installed.json`). It must match the mod's previous folder name
letter for letter (case counts) and must **never be changed**, otherwise the launcher no longer recognizes
the existing installations (the full name in `installed.json` is folder + space + version, for example
"Among Us The Other Roles 4.8.0"). Rejected are: an empty name; characters that are not allowed in file names;
a dot or space at the beginning or end; only dots; reserved Windows names (`CON`, `PRN`, `AUX`, `NUL`,
`COM1`–`COM9`, `LPT1`–`LPT9`, also with an extension such as `CON.txt`); "Among Us" (that is the folder of the original); a folder
that an earlier valid entry already has (ignoring case; a rejected entry does not block the folder).

**What the launcher reads from the file:** Each entry is read individually. A faulty entry or a
faulty version is skipped and written to `launcher.log` with the reason, the rest of the list still applies. Only
a file that is not JSON at all or has no `entries` counts as broken ("The mod list on the server is
faulty."). Keys may be written in any case, comments and a trailing comma are
allowed, unknown fields and other `kind` values are skipped, `schema` is read but not enforced.
A version is rejected if `version` does not consist only of digits and dots (`4.8.1`), occurs twice in the same mod,
`drive` is not a usable file ID or share link, or `sha256` does not have 64 hex characters.
A link is skipped if `url` is not an absolute `https://` address or its `name` (ignoring case) is already taken.

**Guides:** `guides\` holds a guide for each mod in German (`tor-de.html`, `gmia-de.html`) and English (`tor-en.html`,
`gmia-en.html`), one file each, images included. They are served by GitHub Pages (repo settings → Pages → "Deploy from a
branch", branch `main`, folder `/ (root)`) under `https://jfu86.github.io/AmongGooseInstaller/guides/`; the addresses are in
`mods.json`. They are generated outside the repo, so do not edit them by hand. Their graphics come from The Other Roles and
The Other Roles GMIA (GPL-3.0).

### 2. Building the project

The launcher is in the projects under `src\` (Avalonia, .NET 10). It is published as a single `.exe`
without further files (Native AOT). For that you need the .NET SDK and Visual Studio with the
C++ tools ("Desktop development with C++"), because the AOT linker comes from there.

```powershell
# To try it out (Debug), also from Visual Studio via AmongGooseInstaller.sln:
dotnet build src\AmongGooseInstaller.App

# Tests:
dotnet test tests\AmongGooseInstaller.Tests

# Test .exe (Release, Native AOT like the real one) that keeps its data in a test folder instead of the real one:
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
dotnet publish src\AmongGooseInstaller.App -c Release -r win-x64 -o bin\avalonia\win-x64-testroot -p:LauncherTestRoot=true
$env:AMONGUSMODLAUNCHER_ROOT = "C:\Temp\launcher-test"; .\bin\avalonia\win-x64-testroot\AmongUsModInstaller.exe
```

The `$env:PATH` line is needed because the AOT linker looks for `vswhere.exe` from the Visual Studio installer. The test
`.exe` reads `AMONGUSMODLAUNCHER_ROOT` and puts its data folder, install folder, shortcuts and the game profile below
that folder. Steam and the mod folders it finds there stay the real ones. It is never published
(`write-launcher-json.ps1` refuses it). The `.exe` for the players comes only from `publishing\publish.cmd`
(see "Publishing a new launcher version").

**Linux (experimental):** `publishing\publish.cmd` also builds a single file for `linux-x64` to `release\AmongUsModInstaller`,
directly on Windows. It is published without Native AOT, because AOT can only be built on the target system; .NET is inside
the file. On Linux make it executable once (`chmod +x AmongUsModInstaller`). Mods start through the Proton version Among Us
last ran with, in the prefix of the real game, so Among Us must have been started once through Steam. Steam from Flatpak or
Snap is recognized, but mods cannot be started with it yet. The self-update works as on
Windows, with its own file `launcher-linux.json` (see "Publishing a new launcher version"). The tests in
`LinuxPlatformTests` that need a real Linux are skipped on Windows.

When building, Avalonia sends usage data about the build machine (not at the launcher's runtime). It is switched off
only with the environment variable `AVALONIA_TELEMETRY_OPTOUT=1` and without an Avalonia license; the extension "Avalonia for
Visual Studio" brings a community license that requires telemetry.

The solution `AmongGooseInstaller.sln` contains the projects Core, App and Tests.

### 3. Handing it out to players

Your players only need:
```
AmongUsModInstaller.exe
```

The folder does not matter, the `.exe` may also be moved. It stores its state (`installed.json`, `profile.json`)
under `%LOCALAPPDATA%\AmongUsModLauncher`. If these files still sit next to the `.exe` (older
launcher versions), they are copied there once on the first start.

**Welcome on the first start:** If the `.exe` is not started from its fixed location and has never asked yet,
the dialog "Welcome to the Among Goose Mod Launcher" appears: one sentence on what it is about, three tiles
(Install, Start, Profile) and, in green, what happens with the recommended settings. Anyone who changes
nothing just clicks **Let's go**. Under **Advanced options** (collapsed) there are four settings:
set up the launcher, the launcher's icon on the desktop (only together with setting up), storage location for new mods
(same rules as in the "Install" tab) and a desktop icon for every installed mod (default for the
switch in the "Install" tab, remembered in `mod-shortcut.txt`). If anything differs from the recommendation,
the summary turns turquoise ("Custom settings chosen") with **Restore recommended settings**.
Esc closes without setting up; the storage location and the desktop icon per mod still apply. If the dialog does not fit
on the screen, its middle scrolls.

With **Set up** the launcher copies itself to `%LOCALAPPDATA%\Programs\AmongUsModLauncher`
(first as `.part`, then renamed), creates the shortcut "Among Goose Mod Launcher" in the Start menu and (if
chosen) on the desktop, and registers itself in the Windows program list (*Windows Settings → Apps*,
publisher "Ayur", for the user only, without admin rights). Afterwards it restarts from the fixed location and
reports "The launcher is set up." Desktop shortcuts of mods that pointed to the old `.exe` then point to the fixed
location. The downloaded file is deleted only if it is in the Downloads folder, is exactly the same
(SHA-256) and has already exited; otherwise the status says that it can be deleted (path under details).
- Without setting up, the Welcome dialog counts as **Not now**. After that the small dialog
  "Set up Among Goose Mod Launcher?" asks, at most three times in total. After that the "Play" tab shows
  only a hint line with a small button **Set up**.
- It does not ask when started via a mod shortcut (`--launch`) and in the update file.
- If the set-up `.exe` is missing although the Apps entry is still there, the launcher offers **Set up again**.
- If the started file is newer than the set-up one, it offers to update the set-up one
  (the same way as the self-update; an open set-up launcher is closed for this).

**Settings (gear in the title bar):** The gear to the left of Minimize opens the dialog
"Settings". Every change applies immediately, **Done** and Esc only close it. During an installation
or a game the gear is locked.
- **Launcher:** "Set up" with the switch **Icon on the desktop** (creates or removes
  the launcher's icon). If the launcher is not set up, it says **Set up …** (the same dialog as
  at start; "Not now" does not count as a refusal here).
- **Mods:** **Storage location for new mods** (the same rules and the same remembered setting as in the
  "Install" tab; a location that is not allowed is rejected with a reason, the previous one stays) and
  **Desktop icon for every installed mod** (default for the switch in the "Install" tab).
- **Language** (in the "Launcher" group): **Deutsch** and **English**, the chosen one has a tick. The choice is remembered in
  `language.txt` in the data folder. The texts are read once at the start, so after a change the launcher asks
  "Restart now?" and, on **Restart**, starts itself again (`--restart <pid>`; it waits for the old window to end like
  after setting up, without a message). With **Later** the language applies at the next start. During an installation or a game
  the settings are locked, so no restart happens then. On the very first start (no `language.txt` yet) the language is German if the
  Windows display language is German, otherwise English.
- **Help**: **Welcome page · Show** opens the Welcome dialog with the current state instead of the
  recommendation. If the launcher is set up, "Set up launcher" is locked there ("Already set up.")
  and "Let's go" only adds the desktop icon afterwards. Opened from the settings,
  the dialog never counts as "Not now".
  **Report problem · Copy report** puts a problem report for the developers on the clipboard
  (version, Windows, Steam, mods with Among Us version and location, free space, the last 40 lines of the
  log); the button briefly shows "✔ Copied". The launcher sends nothing by itself. The user folder
  appears in it as `%USERPROFILE%`; profile contents and the Steam account name are never in it.
- **Advanced options**: **Launcher data · Open folder**
  (`%LOCALAPPDATA%\AmongUsModLauncher`, which also holds the log `launcher.log`) and, if set up, **Uninstall launcher** – the same
  procedure as under Windows → Apps; Cancel leaves the window open.

**Uninstalling via Windows → Apps:** shows a dialog with the launcher, its icons and the entry
in the Windows program list; the folders are under **Show details**.
With the checkbox **Remove the mods too** the mod folders are added with their size, and the button is then called
"Delete everything for good". Without the checkbox, mods and `installed.json` stay. If Among Us is still running or
your normal profile has not been restored yet, "Close Among Us first" appears instead. The
launcher folder is deleted by a briefly started copy from the TEMP folder, only exactly that folder.
The original Among Us, saved games and profiles always stay.

---

## Usage

The window has two tabs, **Play** and **Install**. At the top right a chip shows the
Steam status ("Steam is running" / "Steam not started" / "Steam not installed").

**Status as a footer bar:** Messages appear in a bar at the bottom edge of the window, one line at rest. The
line at the top of the bar shows the state: progress while working, green after success, red after an error
(with a red glow), otherwise grey. On the right are the percentage and **Cancel**, below them if needed
**Show details**.

**Small screens:** The window becomes at most as tall as the free space on the screen it is on
(without the taskbar). If the content does not fit, the area between the tabs and the status scrolls; header,
tabs and status bar stay in place. In dialogs the title and buttons stay, the middle scrolls.
If the window grows (dialog, message), it moves up instead of sticking out at the bottom of the screen.

**Only one launcher at a time:** A second start (Start menu, downloaded file, a mod's desktop icon, uninstalling
under Windows → Apps) does not open a second window but brings the open one to the front. If it was a mod's icon,
the open window starts that mod; if the start came from Windows → Apps, it asks about uninstalling as it does
there. If something is currently running or a dialog is open, the status says that nothing was
started. If a second start arrives before the window has finished loading, it is carried out afterwards.
Update and cleanup mode always run. After setting up, the new copy waits up to 20 seconds for the
old one to end and then starts anyway. A downloaded file that is newer than the set-up
launcher does not hand over but offers to replace it, closing it for that purpose; with "Not now"
it closes itself and brings the set-up one to the front.

**Closing during an installation:** Before copying, the launcher aborts and then closes;
if copying has already begun, it finishes the installation and then closes, so that no half mod
is left behind.

**Languages:** All texts that players see (window, dialogs, status bar, error messages, the early messages before the window,
context menu, problem report, log file, self-test and `--check-sources`) come from two tables: `src\AmongGooseInstaller.Core\Text\Strings.resx`
(English, the neutral language) and `Strings.de.resx` (German). The build writes the public class `Strings` from the first table (one
property per text); XAML binds with `{x:Static}`, code reads `Strings.Name` and fills in values with `string.Format`. The German texts are
embedded in the single `.exe` (no `de\` folder is published); because of `InvariantGlobalization` the project sets
`PredefinedCulturesOnly=false`. Number formats stay fixed and follow the language (`PlayerFormat`: "1,4 GB" in German, "1.4 GB" in English). Names
(launcher, Apps entry, shortcuts, `Among Us`) are not translated. Anything a player never sees (internal errors, test messages,
comments, scripts) is English only. New text: add the key to both files; the tests fail if a key is missing, empty or has different
`{0}` placeholders in one language.

**Plain language:** By default the launcher speaks everyday language, without paths, file names and
technical terms. Technical details remain reachable in place:
- **Advanced options** for settings: in the Welcome dialog, in the settings and in the
  "Install" tab.
- **Show details** under messages and in dialogs: cause, paths, format numbers in small
  monospaced type, selectable for copying and passing on. New content collapses it again.

Error messages always say first what did not work, then what you can do. For this, services throw
`PlainException` (text for players, technical details in `Details`); other exceptions are translated by
`PlainError` into advice (internet connection, file open, not enough space, incomplete file) and
passed on with the original message as details.

**Unexpected errors:** Instead of the window disappearing, "Something went wrong" appears with
**Show details**, **Copy problem report** and **OK**; the launcher keeps running. Errors outside the
user interface end the program; then the dialog is called "The launcher has to close" with **Close**,
and the report can still be copied beforehand. A profile switch that was begun is reset on the next start.
The message lies above all other dialogs; an open dialog is closed without consequences for this.
If even opening the window fails, a simple message appears and the launcher ends.
If the same error repeats quickly, it appears in full in the log only once.

**Log:** `launcher.log` in the data folder, one line per step (start, each new message, while working
only the first line, errors with cause), time in UTC. Over 1 MB it becomes `launcher.old.log` and a new one
begins. The user folder appears as `%USERPROFILE%`.

### Tab "Play"

- **At the top there is always "Among Us (Original)"** with the tag STEAM and the game version. The
  original counts as present only if `Among Us.exe` **and** `appmanifest_945360.acf` are in a Steam library; the
  launcher checks this every two seconds. **Start** prepares Steam and the profile as for a mod and
  then starts via `steam://rungameid/945360`; it detects the end of the game by the process. The ⋯ menu has only
  **View game files** and **Open in Steam** here.
  - If the original is missing: tag "NOT INSTALLED", hint "Base game for all mods", button **Install in
    Steam** (`steam://install/945360`) and below it a link to the shop page. Installed mods stay
    visible and startable, only the "Install" tab is locked with a hint.
  - If Steam is missing entirely: chip "Steam not installed", button **Download Steam**.
- The mods follow the original **by name**, the same before and after `mods.json` has loaded, so no row jumps.
- A mod with a guide (`guide_de`, `guide_en` in `mods.json`) has a **book button** in its row, also while it is not installed. It opens the
  guide in the language of the launcher in the browser. Without the list (no internet) the button is missing.
- Each mod appears as one row: **Installed**, **Update available** or **Not installed**.
  For an installed version the hint shows its version number and the Among Us version it
  is based on (read from the mod's game files), e.g. "Version 4.8.0 · Among Us 2024.11.26".
  "Update available" appears when the newest version in `mods.json` (first version of the mod) is
  not installed in any installed copy; the hint next to it shows "4.9.0 → 4.9.1" (newest installed
  → new). "Update" and "Install" lead to the second tab with the matching version.
  For a mod that is not installed, the hint names the newest version and, if `mods.json` gives it
  (`amongUs`), the Among Us version too: "Version 4.8.1 available · Among Us 2026.12.1".
- **Below the mods are the links** from `mods.json` (`"kind": "link"`), in the order of the file, each with
  the tag WEBSITE: **Open** opens the address in the default browser (the button is called "Open {Name} in the browser", the
  message "{Name} is being opened in the browser."). Only an `https://` address is opened, and it is checked once more when opening.
  The launcher stays open and Steam is not checked. Tab order: mod rows, links,
  status bar. As long as no list has been loaded yet, the built-in row "Shadow Saloon" is shown there
  (`https://shadowsaloon.net`). Once a list has been loaded, its links apply (even if it names
  none); a failed reload keeps the last loaded ones.
- **Several versions of a mod:** There stays one row per mod. From two installed versions on, a selection
  appears ("4.9.0 ▾"), the hint shows "2 versions · 2.9 GB". **Start** and ⋯ apply to the
  selected version, the launcher remembers the selection per mod. The selection lists the installed
  versions (checkmark on the selected one), then **Install another version …** and, if there is an update,
  **Update 4.9.0 to 4.9.1**.
- **Start** checks Steam first. If Steam is not running (or nobody is signed in), the tool starts it with a
  visible window (or brings the running Steam to the front so that you can sign in) and waits
  up to 60 seconds (with "Cancel"). Then the mod's `Among Us.exe` starts,
  the launcher is minimized to the taskbar and comes back as soon as the game has ended.
- **Offline and errors when loading the list:** If the mod list cannot be loaded, mods that are already installed
  can still be started – they appear in the list with "Start", and the status points this out. Only installing and
  update hints need the list. The status names the reason separately (there is no fallback to another
  source):
  - no network: "No connection to the mod server."
  - `mods.json` is not valid JSON or has no `entries`: "The mod list on the server is faulty."
    (entry in the log)
  - GitHub refuses the file (404, 403, 429 or a notice page, for example as long as `feed/` is missing in the repo): "The mod
    list cannot be loaded right now. Please try again later."
- **Matching profile:** With the profile of a newer game version, the screen of older versions stays
  black. The tool therefore stores a separate profile per profile format and applies the matching one before starting.
  Mods with the same format share one. For a game with an older version, your normal
  profile is backed up and restored afterwards; changes made in the game stay saved for that mod.
  If there is no matching profile yet, the tool takes over a matching `.bak` file (it stays unchanged).
  Otherwise it asks whether the game should create a new profile.
- **After an interruption:** If the launcher is closed during the game, it switches back on the next start
  as soon as no Among Us is running any more. **Limit:** If you start the original through Steam beforehand, it still runs
  with the mod's profile. So after an interruption, start the launcher first. If an
  Among Us is already running, the launcher does not start a second one.
- **⋯ menu** next to "Start" (with several versions with the number of the selected one, e.g. "View game
  files 4.8.0", "Reinstall 4.8.0", "Uninstall 4.8.0 · 1.4 GB"; "Repair profile" without a number):
  - **View game files** opens the mod's folder in Explorer (also while the game is running).
  - **Reinstall mod** repairs a mod with errors or damaged files. After a confirmation prompt
    the installed version is downloaded again. If it is no longer in the version list, the
    newest is taken, and the dialog says so – but only for the copy without a number in the folder name; a
    copy such as "… 4.8.0" never gets a different version, the entry is greyed out then. Unlike an installation via the "Install" tab,
    it replaces the folder completely, so that no old files are left behind. Only
    `BepInEx\config` with the mod settings is kept. Procedure: download and unpack, rename the old folder,
    fill it anew, copy the settings back and delete the old folder. Until the
    renaming, the mod stays unchanged, for example without internet or if the game is still running. If
    copying fails, the old folder is restored. The desktop shortcut stays as it is. Without a
    loaded version list the entry is greyed out.
  - **Repair profile** helps with a defective profile of this mod. After a confirmation prompt, the profile
    is kept under another name, and the game creates a new one on the next start. The dialog says whether
    it affects your normal profile (then also the original and mods with the same format) or only the
    game version's own profile. The normal profile is then called `settings.amogus.bak` or
    `settings.amogus.JJJJMMTT_HHMMSS.bak` (JJJJMMTT = YYYYMMDD), a stored one `LauncherProfiles\reset-format-….amogus`.
  - **Uninstall** opens a confirmation. Removed are the mod folder (under `steamapps\common` or at the chosen location)
    (permanently, not to the recycle bin), the desktop shortcut (only if it comes from the launcher) and the
    entry in `installed.json`. The original Among Us, saved games and all profiles stay untouched. If
    a file is in use (game still running), the rest stays and the message says what to do.

The profiles are in `%USERPROFILE%\AppData\LocalLow\Innersloth\Among Us`, those stored by the tool there
in the folder `LauncherProfiles`. Do not delete this folder: as long as a mod with its own profile is running, your
backed-up normal profile is in there too. The tool never touches `player.amogus`.

### Tab "Install"

- On start the tool loads the version list; the first entry is preselected (no "Neueste" (Newest)
  marker, see above). The installed version is marked in the dropdown in green with ✔ and "INSTALLED".
  The date of the selected version is shown under the selection; in the version list the date is on the right and,
  if `mods.json` names it, the Among Us version ("… · Among Us 2026.12.1"). The round arrow button reloads the
  list.
- **Storage location** (under **Advanced options**, collapsed; expanded as soon as a custom location is remembered):
  preselected, as before, is `steamapps\common` of the Steam library with Among Us. **Change …** opens the Windows dialog "Select folder"; the mod then goes into its own
  subfolder there. The launcher remembers the location for the next new mod, **Back to the Steam folder** restores
  the default. An additional version suggests the location of the existing copy; when replacing and
  reinstalling, the mod stays in its folder (the row only displays it).
  Not allowed are a drive root, the Windows and Program Files folders (except in a Steam library), the
  folder of the original Among Us or of another Among Us installation, the launcher's folder,
  network drives, non-writable folders and paths that are too long – then installing is locked and the reason
  is shown below, even if the options are collapsed. With too little free space there is only a warning.
- The switch **Create desktop icon** (on by default, the choice is remembered) creates a shortcut per mod.
  It starts the launcher in launcher mode (`--launch "<folder name>"`): window with status display,
  Steam check, then game start – the same check as when starting in the "Play" tab.
- **Install** performs these steps (with a progress bar):
  1. Determine the storage location: the chosen location, otherwise the Steam library with Among Us, otherwise the one with already
     installed mods, otherwise the default library
  2. Download the ZIP archive from Google Drive (the ID is in `mods.json`; there is no fallback to another
     source). The second line in the status shows size, speed and remaining time
     ("640 MB of 1.4 GB · 12 MB/s · about 1 minute left"). If no data arrives for 30 seconds (also while
     connecting), the download counts as stuck: "The download has stalled." If Drive does not hand out the file,
     "Google Drive is not handing out the file right now. Please try again later." appears.
     If `mods.json` names a `sha256` for the version, the checksum of the ZIP is compared afterwards (ignoring
     case). If it does not match, the ZIP is deleted and the process is aborted:
     "The downloaded file is damaged. Please try again." (under "Show details" both
     checksums are shown). Without `sha256` there is no check. The same applies to "Reinstall mod".
  3. Unpack the archive into a temp folder. Up to here you can stop with **Cancel** without
     anything changing in the mods (an empty mod folder that was just created is removed again); from
     copying on, the button disappears so that no half mod is created. The same applies to "Reinstall
     mod" and the launcher update.
  4. Copy the files into the mod's folder, e.g. `steamapps\common\Among Us The Other Roles GMIA`
     or `D:\Games\Among Us Mods\Among Us The Other Roles GMIA`
     (existing files are overwritten). If the ZIP contains a single top-level folder with the
     `Among Us.exe`, it is flattened – there is no duplicate subfolder.
  5. Create a desktop shortcut for this mod if the switch is on (name = folder name, e.g. "Among Us The Other Roles GMIA")
  6. Save the installed version per mod in `installed.json` (with a custom location with the field `root`)

  After a successful installation the tool automatically switches to the "Play" tab.

- **If the mod is already installed**, the tab asks before the button:
  - **Replace 4.9.0** (preselected): as before, the files are overwritten, the mod settings
    stay. If the folder carries a version number ("… 4.8.0"), it is renamed in the process ("… 4.9.1");
    shortcut and `installed.json` move along. If copying fails, it gets its old name back.
  - **Install as an extra copy**: its own copy in its own folder with its own shortcut (about 1.5 GB),
    the mod settings of the newest installed version are taken over.
  - If exactly this version is already installed, there is only **Reinstall**.
- **Folder names:** The first copy of a mod is called, as before, without a number (`Among Us The Other Roles`). Only
  an additional copy gets the version number appended (`Among Us The Other Roles 4.9.0`). If the
  name without a number is free (the first copy was uninstalled), the next additional copy takes it.
  `installed.json` keeps its format (one entry per folder) and additionally remembers which mod the
  copy belongs to (`mod`), which one is selected (`selected`) and, with a self-chosen location, where it is (`root`). Existing
  installations need no change: the full name in `installed.json` (folder + space + version) matches
  the one from `mods.json`, so "Update available" applies as before. The profile per copy follows, as
  before, its game version.

---

## Publishing a new launcher version (self-update)

The launcher has a version number (in the header, for example "v2.0.0", set as `<Version>` in
`src\Directory.Build.props`).
On start it checks `launcher.json` on GitHub in the background (fixed address, `feed/launcher.json`);
if the version there is newer, a hint appears under the tabs with **Update now** / **Later**. When
updating, the tool downloads the new `.exe` from Drive (field `drive` of `launcher.json`), checks the
**SHA-256 checksum** (with a wrong or missing checksum nothing is installed) and restarts itself; the old file
stays as `AmongUsModInstaller.exe.bak`. If `drive` is missing or unusable, `launcher.json` counts as
faulty. Without internet the hint is simply not shown; if the check fails, the reason is in `launcher.log`.
When started via a desktop shortcut, no check is made.

This is how you publish an update:

1. Raise the `<Version>` in `src\Directory.Build.props` (e.g. `2.0.1` or `2.1.0`)
2. Write a section `## <Version>` in `CHANGELOG.md`
3. Commit everything
4. Close the launcher and double-click `publishing\publish.cmd`. It builds the release with `dotnet publish` and
   replaces in `release\` the files for Windows and Linux (Linux: see the end of this section). For Windows these are
   exactly two: `AmongUsModInstaller.exe` (deliberately without a version number in the
   name, so that the download link stays the same) and the matching `launcher.json` (version from the `.exe`,
   SHA-256 checksum in lowercase, empty `notes`, Drive ID of the `.exe` from `drive-ids.txt` in the
   field `drive` after `notes`). It uploads nothing. Before uploading you can check the sources with
   `release\AmongUsModInstaller.exe --check-sources`.

   `write-launcher-json.ps1` aborts without writing anything if a `launcher.json` with a
   higher version is already in the target folder (no downgrading) or if the `.exe` is a test EXE.
5. Release in stages, both files **from `release\`**. The `.exe`
   is **replaced** in Drive: click the file, "Manage → Upload new version", never delete and recreate (its ID
   then stays the same, see "Preparing the sources"). The `launcher.json` goes to `feed/` via the repo. All commands
   in PowerShell 7 in the repo folder. The check one-liner compares a Drive file with a local file (set `$id` and `$f`
   per step; the ID of the `.exe` is in `publishing\drive-ids.txt`), `True` is expected:

   `$ProgressPreference='SilentlyContinue'; $id='<ID>'; $f='<local file>'; Invoke-WebRequest "https://drive.usercontent.google.com/download?id=$id&export=download&confirm=t" -OutFile "$env:TEMP\drive-check.bin"; (Get-FileHash "$env:TEMP\drive-check.bin").Hash -eq (Get-FileHash $f).Hash; Remove-Item "$env:TEMP\drive-check.bin"`

   1. Upload **only** the `.exe` to Drive as a new version under the existing `.exe` ID (line `exe=`). The
      one-liner with this ID and `$f='release\AmongUsModInstaller.exe'` must return `True` (it also shows whether Drive
      blocks the file). On `False`, upload the `.exe` again.
   2. Close the preliminary build, start the new `.exe` from `release\` by hand and load the list. Close a set-up copy of the same version beforehand,
      otherwise the new `.exe` hands over to it. An offer "update the set-up copy" does not come with the same version.
   3. Copy `release\launcher.json` to `feed\launcher.json`, commit, push and **wait 5 minutes**. **From
      now on the launchers see the update.**
   4. Check the path of the self-update and of the list:
      `$p = Start-Process .\release\AmongUsModInstaller.exe -ArgumentList '--check-sources','--after-upload' -Wait -PassThru -NoNewWindow; $p.ExitCode`
      (the EXE is a window application: without `Start-Process -Wait` PowerShell does not wait and returns no exit code).
      It must end without a finding (exit code 0; 1 = at least one finding, even if GitHub or Drive is not
      reachable at all; 2 = the check itself aborted with an unexpected error). In addition to the first stage
      (both addresses on GitHub and the `.exe` ID reachable, no notice page, no 403/404/429) it checks: the
      `launcher.json` on GitHub has the version of this `.exe`, `file`, `sha256` and a usable `drive`; the `.exe`
      under this ID has the checksum from `launcher.json` and is this file; the `mods.json` on GitHub can
      be read, names no rejected entries, and every version with `sha256` is reachable as a ZIP (only the header and
      first bytes, no full download). The output is also in `%TEMP%\AmongUsModLauncher-check-sources.log`. It
      uploads nothing.
**Linux** has the same steps with its own files: `publishing\publish.cmd` writes `AmongUsModInstaller` (without extension)
and `launcher-linux.json` to `release\`. The file goes to Drive under its own ID, the JSON to `feed\launcher-linux.json`.
Only the first time: run `publish.cmd` (for Linux it writes just the file), upload it to the Drive folder, enter its ID as the
line `linux=<ID>` in `publishing\drive-ids.txt` and run `publish.cmd` again; upload that build as a new version of the
same file. As long as `feed\launcher-linux.json` is missing, launchers on Linux find no update.
`--check-sources` run on Linux checks the Linux file.

`publishing\launcher.example.json` shows the format (`version`, `file`, `sha256`, `notes` and `drive` with the Drive ID
of the `.exe`; `notes` stays empty because there is no update text, `drive` comes last).

---

## Publishing a new TOR version

The ZIP goes to Google Drive, the list `mods.json` is in the repo under `feed/`.

1. Upload the ZIP to the shared Drive folder (file ID from the link `…/file/d/[ID]/view`; the whole link
   works too). This is a new file with its own ID.
2. Compute the checksum of the **local** ZIP that was uploaded: `(Get-FileHash '<ZIP>').Hash` (SHA-256).
   Check with the check one-liner (see "Publishing a new launcher version", step 5) with the ID of the ZIP and `$f` set to
   this file; it must return `True` (it downloads the whole ZIP, for TOR about 806 MB).
3. In `feed\mods.json`, insert a new entry **at the top** of `versions` of the mod (newest version first):

```json
{
  "version": "4.8.1",
  "drive": "<file ID or share link of the ZIP>",
  "sha256": "<checksum of the ZIP from step 2>",
  "amongUs": "2026.12.1",
  "date": "2026-12-15"
}
```

   Required are `version` (digits and dots only) and `drive`; `sha256`, `amongUs` and `date` are
   optional, but `sha256` is recommended: only with it does the launcher check the ZIP after the download. Template:
   `publishing\mods.example.json`.
4. Commit and push `feed\mods.json`, wait 5 minutes (GitHub holds back the old version until then) and check with
   `--check-sources --after-upload`.
5. Done – all players see the new version on their next start (or after clicking the arrow button).

A new mod (not just a new version) goes into the list as its own entry with `"kind": "mod"` and `folder`.

**Target folder per mod:** Each mod gets its own folder; an update replaces the files in it. Only an
additionally installed version gets its own folder with a version number (see the "Install" tab).
The folder is called exactly like `folder` in `mods.json`; the rules for it (never change, no reserved names,
not "Among Us") are under "Preparing the sources". There is no `name` field for mods, so that the row
is called the same online, offline and in dialogs ("Start: {Mod}", Reinstall, Uninstall).

---

## Project structure

| File / folder | Contents |
|---|---|
| `AmongGooseInstaller.sln` | Solution with Core, App and Tests |
| `src\Directory.Build.props` / `.targets` | Shared settings: version (`<Version>`), publisher, .NET 10, warnings as errors, release without `.pdb`, test redirection `LAUNCHER_TEST_ROOT` |
| `src\AmongGooseInstaller.Core\` | Logic without a user interface: `Data\` (data folder, `installed.json`, `launcher.log`, remembered defaults), `Mods\` (install, uninstall, storage location, `mods.json`), `Net\` (download: text files from GitHub, large files from Google Drive, no second source), `Profiles\` (profile per format, game version, repair), `Launcher\` (self-update, set-up, only one launcher at a time, start arguments, problem report), `Steam\`, `Icons\` (icon of `Among Us.exe`), `Startup\` (`NativeLoader`), `Text\` (the two text tables `Strings.resx`/`Strings.de.resx`, language choice `UiLanguage`, number format `PlayerFormat`, messages in everyday language), `Platform\` (interfaces, including `Windows\` and `Linux\`) |
| `src\AmongGooseInstaller.App\` | User interface (Avalonia, `AssemblyName` `AmongUsModInstaller`, Native AOT): `Program.cs` (start, update and cleanup mode), `Startup\` (including `--check-sources`), `Services\` (procedures, `LauncherContext`), `ViewModels\`, `Views\` (main window, tabs, overlays), `Styles\` (colors, icons, styles), `Platform\`, `Design\` (sample data for the preview; the Avalonia extension for Visual Studio is currently not installed because its community license requires telemetry, the sample data stays) |
| `src\AmongGooseInstaller.App\Assets\` | `launcher.ico`, `logo-64.png`, `saloon.png` (Shadow Saloon sign for the link in the "Play" tab) and `ModIcons\` (tile icons of the known mods) |
| `tests\AmongGooseInstaller.Tests\` | xUnit with Avalonia.Headless: Core (golden files, test server), procedures, views, styles, start, publishing |
| `publishing\` | `drive-ids.txt` (Drive ID of the `.exe`, checked in, not a secret), `publish.cmd` (release for Windows and Linux by double-click), `write-launcher-json.ps1` (writes `.exe` and `launcher.json` to `release\`, caller: `dotnet publish` with `-p:LauncherReleaseDir=<folder>` from `publish.cmd` (target `WriteLauncherJson` in the App project); never downgrades and takes no test EXE.), templates `launcher.example.json` and `mods.example.json` |
| `feed\` | `mods.json` and `launcher.json`, which the launcher loads from GitHub (`raw.githubusercontent.com/JFU86/AmongGooseInstaller/main/feed/…`) |
| `CHANGELOG.md` | Changes per version |
| `bin\avalonia\` | Output of `publish.cmd` (`win-x64\`, `linux-x64\`) and of the test `.exe` (`win-x64-testroot\`), not in the repository |
| `release\` | Output of `publish.cmd`: `.exe` and `launcher.json` for Windows, `AmongUsModInstaller` and `launcher-linux.json` for Linux, only these files, not in the repository; exactly these files are uploaded |

---

## Notes

- Steam is found via `HKLM\SOFTWARE\Valve\Steam` (64- and 32-bit view); libraries on
  other drives are detected via `libraryfolders.vdf`.
- "Steam is ready" means: The Steam process from `HKCU\Software\Valve\Steam\ActiveProcess` is running
  and a user is signed in. Steam is deliberately started without `-silent`: A Steam started in the background may,
  without a visible sign-in window, be unable to sign in.
- Hard-coded profile formats: game version `2024.11.26` → 8, `2026.9.29` → 12 (`BuiltInFormats` in
  `ProfileStore.cs`). For other game versions the tool learns the format; as long as it is unknown, it
  estimates as before from the game versions and asks when in doubt.
- A mod counts as "installed" only if its `Among Us.exe` is in the target folder – a mod deleted
  by hand therefore no longer appears as installed, even if `installed.json` still knows it.
- The mod is placed **next to** the normal installation, the original `Among Us` stays untouched.
- `mods.json` is read by `System.Text.Json` (`JsonDocument`, without a generator, because of Native AOT) with tolerance per entry.
