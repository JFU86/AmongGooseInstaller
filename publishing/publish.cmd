@echo off
rem Builds the current state as a release, everything ends up in release\:
rem   Windows: AmongUsModInstaller.exe and launcher.json (Native AOT)
rem   Linux:   AmongUsModInstaller and launcher-linux.json (single file, without Native AOT)
rem Version from src\Directory.Build.props. Uploads nothing.
cd /d "%~dp0.."
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
set "APP=src\AmongGooseInstaller.App\AmongGooseInstaller.App.csproj"

echo === Windows ===
dotnet publish %APP% -c Release -r win-x64 -o bin\avalonia\win-x64 "-p:LauncherReleaseDir=%CD%\release"
if errorlevel 1 goto failed

echo.
echo === Linux ===
dotnet publish %APP% -c Release -r linux-x64 -o bin\avalonia\linux-x64 "-p:LauncherReleaseDir=%CD%\release"
if errorlevel 1 goto failed

echo.
echo Done, see release\:
dir /b release
pause
exit /b 0

:failed
echo.
echo Build failed, see above.
pause
exit /b 1
