using System.Diagnostics;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Platform.Linux;

/// <summary>Starts a mod copy directly with Proton, in the prefix of the real game: same profile and sign-in.</summary>
public sealed class LinuxGameLauncher(string home) : IGameLauncher
{
    private const string GameExe = "Among Us.exe";

    /// <summary>The game and the Proton processes around it carry the path of the game file as an argument.</summary>
    public bool IsGameRunning() => LinuxProcesses.WithArgument(IsGameArgument).Count > 0;

    internal static bool IsGameArgument(string arg) =>
        arg == GameExe
        || arg.EndsWith("/" + GameExe, StringComparison.Ordinal)
        || arg.EndsWith("\\" + GameExe, StringComparison.Ordinal);

    public void StartGame(string gameExe, Action onExited)
    {
        var process = new Process { StartInfo = StartInfo(home, gameExe), EnableRaisingEvents = true };
        // Register before the start so that a game that exits immediately is also noticed
        process.Exited += (_, _) =>
        {
            process.Dispose();
            onExited();
        };
        process.Start();
    }

    /// <summary>Call of Proton for this game file; throws if Steam, Proton or the prefix is missing.</summary>
    internal static ProcessStartInfo StartInfo(string home, string gameExe)
    {
        if (LinuxSteam.Find(home) is not { } steam) throw new PlainException(Strings.Steam_NotFound, home);
        // Proton of a sandboxed Steam needs its sandbox; that start is not built yet
        if (steam.Package != SteamPackage.System) throw new PlainException(Strings.Proton_Sandboxed, steam.Path);

        string library = LinuxSteam.GameLibrary(steam.Path);
        string compatData = LinuxSteam.CompatData(library);
        string? proton = Directory.Exists(Path.Combine(compatData, "pfx"))
            ? LinuxSteam.FindProton(compatData, [steam.Path, library])
            : null;
        if (proton == null) throw new PlainException(Strings.Proton_Missing, compatData);

        return new ProcessStartInfo(proton, ["run", gameExe])
        {
            WorkingDirectory = Path.GetDirectoryName(gameExe),
            UseShellExecute = false,
            Environment =
            {
                ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam.Path,
                ["STEAM_COMPAT_DATA_PATH"] = compatData,
                ["SteamAppId"] = Steam.SteamLibrary.AmongUsAppId,
                ["SteamGameId"] = Steam.SteamLibrary.AmongUsAppId,
                // BepInEx hooks in through its own winhttp.dll in the game folder
                ["WINEDLLOVERRIDES"] = "winhttp=n,b",
            },
        };
    }
}
