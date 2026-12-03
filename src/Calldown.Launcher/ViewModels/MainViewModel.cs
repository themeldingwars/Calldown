using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Calldown.Core.Firefall;
using Calldown.Launcher.Server;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Calldown.Launcher.ViewModels;

public enum Page
{
    Setup,
    Home,
}

public sealed partial class SetupStep(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    private PartState _state = PartState.Waiting;

    [ObservableProperty]
    private string _detail = "";

    public void Set(PartState state, string detail)
    {
        State = state;
        Detail = detail;
    }
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly LauncherSettings _settings = LauncherSettings.Load();
    private Process? _game;

    public MainViewModel()
    {
        Supervisor = new Supervisor(_settings);
        Install = _settings.FirefallPath is { } path ? new FirefallInstall(path) : null;
        Page = _settings.SetupDone && Install is { IsValid: true } ? Page.Home : Page.Setup;

        FindStep = new SetupStep("Firefall found");
        ConfigureStep = new SetupStep("Client configured");
        Steps = [FindStep, ConfigureStep];

        foreach (var part in Supervisor.Parts)
        {
            part.PropertyChanged += (_, _) => OnServerChanged();
        }

        if (GameClient.FindRunning() is { } running)
        {
            Track(running);
        }

        Releases = Changelog.Load();
    }

    public Supervisor Supervisor { get; }

    public SetupStep FindStep { get; }
    public SetupStep ConfigureStep { get; }
    public ObservableCollection<SetupStep> Steps { get; }

    // Every part runs on every start, so any of them can be the one that fails. In the order they start
    public IReadOnlyList<ServerPart> RunningParts =>
    [
        Supervisor.Database, Supervisor.DbSetup, Supervisor.Collision, Supervisor.RinInternal, Supervisor.RinWebApi,
        Supervisor.GameServer, Supervisor.Matrix,
    ];

    public bool ServerSetUp => _settings.ServerSetUp;

    // Until something was tried, so a failed setup keeps its rows with the reason
    public bool ShowNotSetUp => !ServerSetUp && !Busy && Supervisor.Parts.All(p => p.State == PartState.Waiting);

    public bool ShowParts => !ShowNotSetUp;

    public bool IsSettingUp => Busy && !ServerSetUp && Supervisor.IsRunning;

    public string Version { get; } =
        typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    // Set by the window, opens a folder picker
    public Func<Task<string?>>? PickFolder { get; set; }

    // Set by the window, puts text on the clipboard
    public Func<string, Task>? CopyText { get; set; }

    public string AccountEmail => RinAccount.Email(_settings);

    public IReadOnlyList<ChangelogRelease> Releases { get; }

    public bool HasNews =>
        Releases.Count > 0 && Changelog.Hash != _settings.ChangelogShownHash && IsNewer(Version, _settings.ChangelogShownVersion);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsHome))]
    private Page _page;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(ServerCommand), nameof(RunSetupCommand), nameof(RestoreClientCommand))]
    [NotifyPropertyChangedFor(nameof(PlayText), nameof(ServerText), nameof(ServerButtonText), nameof(ShowNotSetUp), nameof(ShowParts), nameof(IsSettingUp))]
    private bool _busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
    private bool _playing;

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowServer))]
    private bool _showNews;

    public bool ShowServer => !ShowNews;

    [ObservableProperty]
    private bool _setupFailed;

    public FirefallInstall? Install { get; private set; }

    public bool IsSetup => Page == Page.Setup;
    public bool IsHome => Page == Page.Home;

    public string PlayText => Playing ? "PLAYING…" : Busy ? "STARTING…" : "PLAY";

    public string ServerText =>
        Busy ? ServerSetUp ? "starting" : "setting up"
        : !ServerSetUp && Supervisor.Parts.All(p => p.State == PartState.Waiting) ? "not set up yet"
        : Supervisor.IsRunning && Supervisor.Matrix.State == PartState.Ready ? "running"
        : Supervisor.Parts.Any(p => p.State == PartState.Failed) ? "failed"
        : "stopped";

    public string ServerButtonText => Supervisor.IsRunning ? "STOP SERVER" : "START SERVER";

    [RelayCommand(CanExecute = nameof(CanRunSetup))]
    private async Task RunSetupAsync()
    {
        Busy = true;
        SetupFailed = false;
        Message = "";
        try
        {
            if (!await FindInstallAsync())
            {
                SetupFailed = true;
                return;
            }

            var configured = ClientSetup.Configure(Install!, _settings.OperatorHost, FileLogger.Instance);
            ConfigureStep.Set(configured.Success ? PartState.Ready : PartState.Failed, configured.Message);
            if (!configured.Success)
            {
                SetupFailed = true;
                return;
            }

            _settings.SetupDone = true;
            _settings.Save();
            Page = Page.Home;
        }
        finally
        {
            Busy = false;
        }
    }

    private bool CanRunSetup() => !Busy;

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        if (PickFolder is null || await PickFolder() is not { } folder)
        {
            return;
        }

        var install = new FirefallInstall(folder);
        if (!install.IsValid)
        {
            FindStep.Set(PartState.Failed, $"{folder} has no system\\db\\clientdb.sd2, pick the folder that contains system\\ and firefall.ini");
            return;
        }

        UseInstall(install);
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task PlayAsync()
    {
        Message = "";
        if (Install is not { IsValid: true } install)
        {
            Page = Page.Setup;
            return;
        }

        if ((!Supervisor.IsRunning || Supervisor.Parts.Any(p => p.State == PartState.Failed))
            && !await StartServerAsync(install))
        {
            return;
        }

        string? email = null;
        string? password = null;
        if (await RinAccount.EnsureAsync(_settings, CancellationToken.None) is { } accountError)
        {
            // The game still starts, the player can sign up on its login screen
            Message = accountError;
            FileLogger.Instance.LogWarning("{Error}", accountError);
        }
        else
        {
            email = RinAccount.Email(_settings);
            password = RinAccount.Password(_settings);
        }

        try
        {
            Track(GameClient.Start(install, email, password));
        }
        catch (Exception e)
        {
            Message = $"Firefall didn't start: {e.Message}";
        }
    }

    private bool CanPlay() => !Busy && !Playing;

    [RelayCommand]
    private void ShowTab(string tab) => ShowNews = tab == "news";

    partial void OnShowNewsChanged(bool value)
    {
        if (value && HasNews)
        {
            _settings.ChangelogShownVersion = Version;
            _settings.ChangelogShownHash = Changelog.Hash;
            _settings.Save();
            OnPropertyChanged(nameof(HasNews));
        }
    }

    // Going back to an older build shows no dot, neither does a build without a number
    private static bool IsNewer(string version, string? shown) =>
        shown is null
        || (System.Version.TryParse(version.Split('-')[0], out var current)
            && System.Version.TryParse(shown.Split('-')[0], out var before)
            && current > before);

    private async Task<bool> StartServerAsync(FirefallInstall install)
    {
        Busy = true;
        ShowNews = false;
        try
        {
            // Whatever is left of a start that failed would hold the ports
            if (Supervisor.IsRunning)
            {
                await Supervisor.StopAsync();
            }

            if (!ClientSetup.IsConfigured(install, _settings.OperatorHost))
            {
                var configured = ClientSetup.Configure(install, _settings.OperatorHost, FileLogger.Instance);
                if (!configured.Success)
                {
                    Message = configured.Message;
                    return false;
                }
            }

            if (!await Supervisor.StartAsync(install, CancellationToken.None))
            {
                Message = ServerSetUp
                    ? "The server didn't come up, the logs folder has the details."
                    : "The server's setup didn't finish, the logs folder has the details.";
                return false;
            }

            if (!ServerSetUp)
            {
                _settings.ServerSetUp = true;
                _settings.Save();
                OnPropertyChanged(nameof(ServerSetUp));
            }

            return true;
        }
        finally
        {
            Busy = false;
            OnServerChanged();
        }
    }

    /// <summary>
    /// Stops the server when it runs, even half-started after a failure, otherwise starts it without the game.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChangeServer))]
    private async Task ServerAsync()
    {
        Message = "";
        if (!Supervisor.IsRunning)
        {
            if (Install is { IsValid: true } install)
            {
                await StartServerAsync(install);
            }
            else
            {
                Page = Page.Setup;
            }

            return;
        }

        Busy = true;
        try
        {
            await Supervisor.StopAsync();
        }
        finally
        {
            Busy = false;
            OnServerChanged();
        }
    }

    private bool CanChangeServer() => !Busy;

    [RelayCommand]
    private static void OpenLogs()
    {
        Directory.CreateDirectory(Paths.LogsDir);
        Process.Start(new ProcessStartInfo(Paths.LogsDir) { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task CopyPasswordAsync()
    {
        if (CopyText is not null)
        {
            await CopyText(RinAccount.Password(_settings));
            Message = "Copied the password";
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestoreClient))]
    private void RestoreClient()
    {
        if (Install is null)
        {
            return;
        }

        var result = ClientSetup.Restore(Install, FileLogger.Instance);
        RinCertificate.Untrust();
        Message = result.Message;
    }

    private bool CanRestoreClient() => !Busy && !Playing;

    public async Task ShutdownAsync()
    {
        if (Supervisor.IsRunning || Supervisor.Database.State is PartState.Ready or PartState.Starting)
        {
            await Supervisor.StopAsync();
        }
    }

    private async Task<bool> FindInstallAsync()
    {
        if (Install is { IsValid: true })
        {
            UseInstall(Install);
            return true;
        }

        FindStep.Set(PartState.Starting, "Looking for Firefall");
        if (await Task.Run(FirefallInstall.Find) is { } found)
        {
            UseInstall(new FirefallInstall(found));
            return true;
        }

        FindStep.Set(PartState.Failed, "Not found, pick the Firefall folder, the one that contains system\\ and firefall.ini");
        return false;
    }

    private void UseInstall(FirefallInstall install)
    {
        Install = install;
        _settings.FirefallPath = install.Root;
        _settings.Save();
        FindStep.Set(PartState.Ready, install.Root);
        FileLogger.Instance.LogInformation("Using the Firefall install in {Root}", install.Root);
    }

    private void OnServerChanged() =>
        Ui.Run(() =>
        {
            OnPropertyChanged(nameof(ServerText));
            OnPropertyChanged(nameof(ServerButtonText));
            OnPropertyChanged(nameof(ShowNotSetUp));
            OnPropertyChanged(nameof(ShowParts));
            OnPropertyChanged(nameof(IsSettingUp));
        });

    private void Track(Process game)
    {
        try
        {
            game.EnableRaisingEvents = true;
            game.Exited += (_, _) => Ui.Run(OnGameExited);
            _game = game;
            Playing = !game.HasExited;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // A client started elevated can't be watched, Play stays available
        }
    }

    private void OnGameExited()
    {
        Playing = false;
        _game = null;
    }
}
