using Calldown.Launcher.Server;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Calldown.Launcher.ViewModels;

/// <summary>
/// One row of a server update in the SERVER tab, drawn like a server part.
/// </summary>
public sealed partial class UpdateStep(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProgress))]
    private PartState _state = PartState.Waiting;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProgress))]
    private double? _progress;

    public bool ShowProgress => Progress is not null && State == PartState.Starting;

    public void Set(PartState state, string status, double? progress = null)
    {
        State = state;
        Status = status;
        Progress = progress;
    }
}

/// <summary>
/// A server version on disk, for the settings page.
/// </summary>
public sealed partial class ServerVersionRow(StackManifest manifest, string? folder, bool inUse, Action<ServerVersionRow> use)
{
    public string Version { get; } = manifest.Version;
    public string? Folder { get; } = folder;
    public bool InUse { get; } = inUse;
    public bool CanUse => !InUse;

    public string Detail { get; } =
        (folder is null ? "in the package" : "update")
        + (manifest.Commits.TryGetValue("PIN", out var pin) && pin.Length >= 7 ? $", PIN {pin[..7]}" : "")
        + (manifest.Commits.TryGetValue("RIN.WebAPI", out var rin) && rin.Length >= 7 ? $", RIN {rin[..7]}" : "");

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Use() => use(this);
}
