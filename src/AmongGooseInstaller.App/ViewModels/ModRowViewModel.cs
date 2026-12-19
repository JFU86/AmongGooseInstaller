using AmongGooseInstaller.App.Services;
using AmongGooseInstaller.Core.Data;
using AmongGooseInstaller.Core.Mods;
using AmongGooseInstaller.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmongGooseInstaller.App.ViewModels;

/// <summary>Entry in the version menu of a mod row: "{Version}  installiert {YYYY-MM-DD}", selected copy bold with a tick.</summary>
public sealed class CopyItemViewModel(InstalledMod copy, bool isSelected, System.Windows.Input.ICommand select)
{
    public InstalledMod Copy { get; } = copy;
    public string Label { get; } = ModCopyInfo.Label(copy);
    /// <summary>"  installiert 2026-11-03" (first 10 characters of installedAt, dimmed) or null.</summary>
    public string? When { get; } = copy.InstalledAt != null && copy.InstalledAt.Length >= 10 ? "  " + string.Format(Strings.ModRow_Installed, copy.InstalledAt[..10]) : null;
    public bool IsSelected { get; } = isSelected;
    public System.Windows.Input.ICommand SelectCommand { get; } = select;
}

/// <summary>
/// A row in the "Spielen" tab with its buttons and menus. What the commands do is decided by the
/// <see cref="PlayViewModel"/>.
/// </summary>
public sealed partial class ModRowViewModel : ObservableObject
{
    private readonly PlayViewModel _owner;
    private readonly BusyState _busy;

    public static string ReinstallUnavailableTip => Strings.ModRow_ReinstallUnavailableTip;

    public ModRowViewModel(PlayViewModel owner, BusyState busy, ModEntry entry, bool hasReinstallVersion)
    {
        _owner = owner;
        _busy = busy;
        Entry = entry;
        HasReinstallVersion = !entry.IsOriginal && hasReinstallVersion;
        string? v = entry.HasVersions ? entry.SelectedLabel : null;   // number only with several versions
        FilesHeader = v == null ? Strings.ModRow_FilesNoVersion : string.Format(Strings.ModRow_FilesVersion, v);
        ReinstallHeader = v == null ? Strings.ModRow_ReinstallNoVersion : string.Format(Strings.ModRow_ReinstallVersion, v);
        UninstallHeader = v == null ? Strings.Dialog_UninstallMod_Button : string.Format(Strings.ModRow_UninstallVersion, v, ModUninstaller.FormatSize(entry.SelectedSize));
        CopyItems = entry.Copies.Select(c => new CopyItemViewModel(c, c == entry.Selected, SelectCopyCommand)).ToList();
        UpdateMenuText = entry.HasUpdate && entry.Latest != null && entry.Newest != null
            ? string.Format(Strings.ModRow_UpdateMenu, ModCopyInfo.Label(entry.Newest), entry.Latest.VersionLabel)
            : null;
    }

    public ModEntry Entry { get; }

    public string DisplayName => Entry.DisplayName;
    public bool IsOriginal => Entry.IsOriginal;
    public bool IsInstalled => Entry.IsInstalled;
    public bool ShowInstall => Entry.ShowInstall;
    public bool HasUpdate => Entry.HasUpdate;
    public bool IsDim => Entry.IsDim;
    public ModTag Tag => Entry.Tag;
    public string StatusText => Entry.StatusText;
    public string MetaText => Entry.MetaText;
    public bool HasVersions => Entry.HasVersions;
    public string SelectedLabel => Entry.SelectedLabel;
    public string? IconName => Entry.IconName;
    public string? OriginalExe => Entry.OriginalExe;
    public bool HasOriginalAction => Entry.HasOriginalAction;
    public string? OriginalActionText => Entry.OriginalActionText;
    public bool HasSubText => Entry.HasSubText;
    public string? SubText => Entry.SubText;
    public string? SubLinkText => Entry.SubLinkText;
    public bool HasGuide => Entry.GuideUri != null;

    /// <summary>Buttons of the row other than the menu are locked during work.</summary>
    public bool CanAct => _busy.CanAct;

    // ── Menu "⋯" ────────────────────────────────────────────────────────

    public string FilesHeader { get; }
    public string ReinstallHeader { get; }
    public string UninstallHeader { get; }

    /// <summary>"Neu installieren" needs the version list (download address of the ZIP); never for the original.</summary>
    public bool HasReinstallVersion { get; }

    public bool ReinstallEnabled => CanAct && HasReinstallVersion;

    /// <summary>Tooltip also on the disabled entry.</summary>
    public string? ReinstallTip => HasReinstallVersion ? null : ReinstallUnavailableTip;

    // ── Version menu ────────────────────────────────────────────────────

    public IReadOnlyList<CopyItemViewModel> CopyItems { get; }

    /// <summary>"{alt} auf {neu} aktualisieren" (amber) or null.</summary>
    public string? UpdateMenuText { get; }

    public bool HasUpdateMenu => UpdateMenuText != null;

    /// <summary>Lock changed: re-read the bound enabled states.</summary>
    internal void NotifyBusy()
    {
        OnPropertyChanged(nameof(CanAct));
        OnPropertyChanged(nameof(ReinstallEnabled));
        GoInstallCommand.NotifyCanExecuteChanged();
        InstallAnotherCommand.NotifyCanExecuteChanged();
        UpdateFromMenuCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private Task PlayAsync() => _owner.PlayAsync(this);

    /// <summary>
    /// "Installieren" for a mod that is not installed and "Aktualisieren": to the Installieren tab. Like the menu entries
    /// below, locked during work.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void GoInstall()
    {
        if (CanAct) _owner.GoInstall(this, addCopy: false);
    }

    [RelayCommand]
    private void OriginalAction()
    {
        if (Entry.OriginalActionUri != null) _owner.OpenUri(Entry.OriginalActionUri);
    }

    [RelayCommand]
    private void SubLink()
    {
        if (Entry.SubLinkUri != null) _owner.OpenUri(Entry.SubLinkUri);
    }

    /// <summary>Guide of the mod in the browser (also during work).</summary>
    [RelayCommand]
    private void OpenGuide()
    {
        if (Entry.GuideUri != null) _owner.OpenUri(Entry.GuideUri);
    }

    [RelayCommand]
    private Task ShowFilesAsync() => _owner.ShowFilesAsync(this);

    [RelayCommand]
    private Task ReinstallAsync() => _owner.ReinstallAsync(this);

    [RelayCommand]
    private Task RepairAsync() => _owner.RepairAsync(this);

    [RelayCommand]
    private Task UninstallAsync() => _owner.UninstallAsync(this);

    [RelayCommand]
    private void OpenInSteam() => _owner.OpenUri(PlayViewModel.SteamDetailsUri);

    /// <summary>Click on a copy in the version menu: remember the choice.</summary>
    [RelayCommand]
    private Task SelectCopyAsync(InstalledMod? copy) => copy == null ? Task.CompletedTask : _owner.SelectCopyAsync(this, copy);

    /// <summary>"Weitere Version installieren …" (locked during work).</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void InstallAnother()
    {
        if (CanAct) _owner.GoInstall(this, addCopy: true);
    }

    /// <summary>"{alt} auf {neu} aktualisieren" (locked during work).</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void UpdateFromMenu()
    {
        if (CanAct) _owner.GoInstall(this, addCopy: false);
    }
}
