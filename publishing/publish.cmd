@echo off
rem Builds the current state as a release: AmongUsModInstaller.exe and launcher.json end up in release\.
rem Version from src\Directory.Build.props. Uploads nothing.
cd /d "%~dp0.."
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
dotnet publish src\AmongGooseInstaller.App\AmongGooseInstaller.App.csproj -c Release -r win-x64 -o bin\avalonia\win-x64 "-p:LauncherReleaseDir=%CD%\release"
if errorlevel 1 (
  echo.
  echo Build failed, see above.
  pause
  exit /b 1
)
echo.
echo Done: release\AmongUsModInstaller.exe und release\launcher.json
pause
