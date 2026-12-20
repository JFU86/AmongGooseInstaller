<#
  Copies the published .exe into the release folder and writes the matching launcher.json there.

  Runs automatically after publishing the launcher (target "WriteLauncherJson" in
  src\AmongGooseInstaller.App\AmongGooseInstaller.App.csproj, only when publish.cmd
  passes a release folder). Do not call by hand.

  The version number comes from the version resource of the .exe (FileVersion, three parts). On update, older launchers
  compare launcher.json with their AssemblyVersion and read the FileVersion only from the installed copy.
  The SDK sets both from <Version> (src\Directory.Build.props), so from the same source. A revision (fourth part)
  other than 0 aborts, because older launchers cut it off when comparing. -Version is only a cross-check: if it differs,
  the script aborts.

  Protection rules before anything is written:
    - If the target folder already holds a launcher.json with a higher version, the script aborts (no downgrade,
      e.g. an accidental build with a lower version). The same version may overwrite.
    - If the .exe contains the name of the test variable AMONGUSMODLAUNCHER_ROOT (UTF-16), it is a test EXE
      (-p:LauncherTestRoot=true) and is never published.

  With -Linux the same for the Linux file: AmongUsModInstaller and launcher-linux.json, Drive ID from the
  line "linux=". The file has no version resource, so -Version is required. Without the line "linux=" (before the first
  upload) only the file is copied. The search for the test variable finds nothing in the compressed file; the target
  CheckLauncherReleaseDir keeps test builds out.

  There is no update text: "notes" stays empty.

  Format of launcher.json, kept compatible with older launchers (UTF-8 without BOM, CRLF, order version, file, sha256, notes, escaping
  only \ and "): older launchers read the fields with a regular expression and take the first match. The newer
  field is "drive" at the very end, after "notes": the Google Drive ID of the EXE, read from the line "exe=" in
  publishing\drive-ids.txt (if the file or the line is missing, the script aborts). Older launchers ignore the field;
  a "drive" inside the notes text appears as \"drive\" and does not match.

  Deliberately uses .NET instead of Get-FileHash, ConvertFrom-Json etc.: when the build is started from PowerShell 7,
  Windows PowerShell inherits its module paths and does not always find such commands. The checksum is the same as
  (Get-FileHash -Algorithm SHA256).Hash.ToLower().
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$Version,
    # Target for .exe and launcher.json; if omitted, the release\ folder in the repository
    [string]$Out,
    [switch]$Linux
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)

if (-not $Out) { $Out = Join-Path (Split-Path $PSScriptRoot -Parent) 'release' }
$jsonName  = if ($Linux) { 'launcher-linux.json' } else { 'launcher.json' }
$idName    = if ($Linux) { 'linux' } else { 'exe' }
$jsonFile  = Join-Path $Out $jsonName
$idsFile   = Join-Path $PSScriptRoot 'drive-ids.txt'

function Esc([string]$s) { $s.Replace('\', '\\').Replace('"', '\"') }

if (-not (Test-Path -LiteralPath $Exe -PathType Leaf)) { throw "The .exe $Exe does not exist." }

# Drive ID of the EXE from drive-ids.txt (line "exe=<ID>"): without it the launcher cannot load the new EXE
if (-not (Test-Path -LiteralPath $idsFile -PathType Leaf)) { throw "publishing\drive-ids.txt is missing: it names the Drive ID of the EXE (line exe=<ID>)." }
$idMatch = [regex]::Match([IO.File]::ReadAllText($idsFile, [Text.Encoding]::UTF8), ('(?m)^' + $idName + '=([A-Za-z0-9_-]{10,})[ \t]*\r?$'))
if (-not $idMatch.Success -and -not $Linux) { throw "publishing\drive-ids.txt has no usable line exe=<ID> (Drive ID of the EXE)." }
$driveId = $idMatch.Groups[1].Value

# Version from the version resource, three parts like LauncherSetup.InstalledVersion (build at least 0)
$fileVersion = if ($Linux) { $Version } else { [Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion }
$parsed = $null
if (-not [Version]::TryParse($fileVersion, [ref]$parsed)) {
    throw "The .exe $Exe has no readable version resource (FileVersion '$fileVersion')."
}
if ($parsed.Revision -gt 0) {
    throw "The .exe has version $fileVersion with a fourth part. Older launchers compare only three parts; use a three-part version."
}
$resourceVersion = (New-Object Version($parsed.Major, $parsed.Minor, [Math]::Max(0, $parsed.Build))).ToString(3)
if ($Version -and $Version -ne $resourceVersion) {
    throw "The .exe has version $resourceVersion, expected $Version."
}
$Version = $resourceVersion

# No downgrade: an existing launcher.json with a higher version stays (read like older launchers: first match)
if (Test-Path -LiteralPath $jsonFile) {
    $existing = [regex]::Match([IO.File]::ReadAllText($jsonFile, [Text.Encoding]::UTF8), '"version"\s*:\s*"([^"]*)"', 'IgnoreCase')
    $existingVersion = $null
    if ($existing.Success -and [Version]::TryParse($existing.Groups[1].Value.Trim(), [ref]$existingVersion) -and
        $existingVersion -gt [Version]$Version) {
        throw ("$Out already holds a $jsonName with version $($existing.Groups[1].Value.Trim()), newer than $Version. " +
               "The script does not downgrade and changes nothing. If the folder belongs to an earlier release, " +
               "back it up first and remove the files by hand.")
    }
}

# No test EXE: the name of the test variable only appears in builds with LAUNCHER_TEST_ROOT (Debug or LauncherTestRoot)
$latin1 = [Text.Encoding]::GetEncoding(28591)
$needle = $latin1.GetString([Text.Encoding]::Unicode.GetBytes('AMONGUSMODLAUNCHER_ROOT'))
if ($latin1.GetString([IO.File]::ReadAllBytes($Exe)).IndexOf($needle, [StringComparison]::Ordinal) -ge 0) {
    throw "The .exe $Exe is a test EXE (contains AMONGUSMODLAUNCHER_ROOT) and is never published."
}

# No update text: "notes" stays empty, but stays in fourth place for older launchers
$notes = ''

[void][IO.Directory]::CreateDirectory($Out)
# Fixed file name without version number: the download link stays the same on every update (Drive: fixed ID)
# (the version is in launcher.json, authenticity is secured by the SHA-256 checksum).
$fileName = if ($Linux) { 'AmongUsModInstaller' } else { 'AmongUsModInstaller.exe' }
$target = Join-Path $Out $fileName
[IO.File]::Copy($Exe, $target, $true)

if (-not $idMatch.Success) {
    [Console]::WriteLine("$fileName is in $Out. $jsonName was not written: upload the file to Drive once, enter its ID as linux=<ID> in publishing\drive-ids.txt and publish again.")
    return
}

# Checksum of the copied file, read as a stream (the AOT EXE is over 30 MB), hex in lower case
$sha = [Security.Cryptography.SHA256]::Create()
$stream = [IO.File]::OpenRead($target)
try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
finally { $stream.Dispose(); $sha.Dispose() }

$json = "{`r`n" +
        "  `"version`": `"$(Esc $Version)`",`r`n" +
        "  `"file`": `"$(Esc $fileName)`",`r`n" +
        "  `"sha256`": `"$hash`",`r`n" +
        "  `"notes`": `"$(Esc $notes)`",`r`n" +
        "  `"drive`": `"$(Esc $driveId)`"`r`n" +
        "}`r`n"
[IO.File]::WriteAllText($jsonFile, $json, (New-Object Text.UTF8Encoding($false)))

[Console]::WriteLine("$jsonName (version $Version) and $fileName are in $Out")
