using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>
/// Banner "Neue Launcher-Version verfügbar" above the tabs. Both buttons are locked during work (bound to <see cref="BusyState.CanAct"/>).
/// </summary>
public sealed partial class UpdateBannerViewModel(LauncherContext ctx, LauncherUpdateService update) : ObservableObject
{
    public LauncherManifest? Manifest { get; private set; }

    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Sub { get; private set; } = "";

    public void Show(LauncherManifest manifest)
    {
        Manifest = manifest;
        string current = ctx.Core.Update.CurrentText;
        Title = string.Format(Strings.UpdateBanner_Title, manifest.Version);
        Sub = string.Format(Strings.UpdateBanner_Sub, current);
        IsVisible = true;
    }

    /// <summary>"Später": hide only for this session.</summary>
    [RelayCommand]
    private void Later() => IsVisible = false;

    /// <summary>"Jetzt aktualisieren".</summary>
    [RelayCommand]
    private Task NowAsync() => ctx.Crash.Guard(() =>
    {
        var manifest = Manifest;
        if (ctx.IsBusy || manifest == null) return Task.CompletedTask;
        return update.UpdateNowAsync(manifest);
    });
}
