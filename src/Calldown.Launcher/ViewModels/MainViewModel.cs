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
    Settings,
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
    private readonly ServerUpdates _updates;
    private Process? _game;
    private CancellationTokenSource? _updateCancel;

    // The server update the player said "Later" to, offered again on the next start
    private string? _skippedVersion;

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

        _updates = new ServerUpdates(_settings);
        _ = CheckForUpdatesAsync();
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
    public bool ShowNotSetUp => !ServerSetUp && !Busy && !ShowUpdateSteps && Supervisor.Parts.All(p => p.State == PartState.Waiting);

    public bool ShowParts => !ShowNotSetUp && !ShowUpdateSteps;

    public bool IsSettingUp => Busy && !ServerSetUp && Supervisor.IsRunning;

    public string Version { get; } =
        typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    // Set by the window, opens a folder picker
    public Func<string, Task<string?>>? PickFolder { get; set; }

    private const string PickFirefallTitle = "Pick the Firefall folder, the one with system\\ and firefall.ini";

    // Set by the window, puts text on the clipboard
    public Func<string, Task>? CopyText { get; set; }

    public string AccountEmail => RinAccount.Email(_settings);

    public IReadOnlyList<ChangelogRelease> Releases { get; }

    public bool HasNews =>
        Releases.Count > 0 && Changelog.Hash != _settings.ChangelogShownHash && IsNewer(Version, _settings.ChangelogShownVersion);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsHome), nameof(IsSettings))]
    private Page _page;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(ServerCommand), nameof(RunSetupCommand), nameof(RestoreClientCommand), nameof(MoveDataCommand), nameof(ChangeInstallCommand), nameof(UpdateServerCommand))]
    [NotifyPropertyChangedFor(nameof(PlayText), nameof(ServerText), nameof(ServerButtonText), nameof(ShowNotSetUp), nameof(ShowParts), nameof(IsSettingUp))]
    private bool _busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(MoveDataCommand))]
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
    public bool IsSettings => Page == Page.Settings;

    public string DataDir => Paths.DataDir;

    // Built again after a move, the paths change with the data folder
    public IReadOnlyList<DataFolder> DataFolders =>
    [
        new("World cache", "collision\\1962, the zones' collision and navmeshes", Paths.CollisionDir),
        new("Database", "db, accounts and characters", Paths.DbDir),
        new("Streaming assets", "streaming-assets, textures and voice for the client", Paths.StreamingAssetsDir),
        new("Logs", "every server part's log", Paths.LogsDir),
    ];

    private IReadOnlyList<DataFolder> _shownFolders = [];

    public IReadOnlyList<DataFolder> ShownFolders
    {
        get => _shownFolders;
        private set => SetProperty(ref _shownFolders, value);
    }

    [ObservableProperty]
    // The server would open the files that are being copied
    [NotifyCanExecuteChangedFor(nameof(MoveDataCommand), nameof(PlayCommand), nameof(ServerCommand), nameof(CloseSettingsCommand), nameof(ChangeInstallCommand))]
    private bool _moving;

    [ObservableProperty]
    private string _dataSummary = "";

    [ObservableProperty]
    private string _clientStatus = "";

    [ObservableProperty]
    private string _settingsMessage = "";

    public string PlayText => Playing ? "PLAYING…" : Busy ? Updating ? "UPDATING…" : "STARTING…" : "PLAY";

    public string ServerText =>
        Updating && Update is { } updating ? $"updating to {updating.Manifest.Version}"
        : Busy ? ServerSetUp ? "starting" : "setting up"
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
        if (PickFolder is null || await PickFolder(PickFirefallTitle) is not { } folder)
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

    public string ServerVersion => ServerStacks.Active?.Version ?? "unknown";

    // The newest server, when it's newer than the one in use
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUpdateOffer), nameof(UpdateTitle), nameof(UpdateDetail), nameof(UpdateText), nameof(CanInstallUpdate), nameof(HasReleasePage))]
    [NotifyCanExecuteChangedFor(nameof(UpdateServerCommand))]
    private ServerUpdate? _update;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUpdateOffer), nameof(PlayText), nameof(ServerText))]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    private bool _updating;

    // Stays after a failed update, so its rows keep the reason until the next start
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowParts), nameof(ShowNotSetUp))]
    private bool _showUpdateSteps;

    [ObservableProperty]
    private string _updateStatus = "";

    public ObservableCollection<UpdateStep> UpdateSteps { get; } = [];

    public bool ShowUpdateOffer => Update is not null && !Updating;

    public string UpdateTitle => Update is { } update ? $"Server {update.Manifest.Version} is out" : "";

    public string UpdateDetail =>
        Update is { Manifest.Size: { } size } ? $"you have {ServerVersion} · {DataFolder.Format(size)}" : $"you have {ServerVersion}";

    public string UpdateText =>
        Update is not { } update ? ""
        : update.Blocked is { } blocked ? $"{blocked}, the full package has it."
        : Supervisor.IsRunning ? "The server keeps running while it downloads, then restarts, so everyone on it gets logged out."
        : "It downloads now and runs from the next start.";

    public bool CanInstallUpdate => Update is { Blocked: null };

    public bool HasReleasePage => Update?.ReleasePage is not null;

    public IReadOnlyList<ServerVersionRow> ServerVersions =>
        ServerStacks.Installed()
            .Select(s => new ServerVersionRow(s.Manifest, s.Folder, s.Manifest.Version == ServerVersion && (s.Folder is null) == (ServerStacks.ActiveDir is null), UseServerVersion))
            .ToList();

    // The launcher stays open for days on a host, so a check at start isn't enough
    private async Task CheckForUpdatesAsync()
    {
        await CheckForUpdateAsync(ignoreSkipped: false);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(3));
        while (await timer.WaitForNextTickAsync())
        {
            if (!Updating)
            {
                await CheckForUpdateAsync(ignoreSkipped: false);
            }
        }
    }

    private async Task CheckForUpdateAsync(bool ignoreSkipped)
    {
        try
        {
            var update = await _updates.CheckAsync(CancellationToken.None);
            var skipped = !ignoreSkipped && update?.Manifest.Version == _skippedVersion;
            Ui.Run(() =>
            {
                Update = skipped ? null : update;
                UpdateStatus = update is null ? $"Server {ServerVersion} is the newest"
                    : skipped ? $"Server {update.Manifest.Version} is out, offered again on the next start"
                    : update.Blocked ?? $"Server {update.Manifest.Version} is out, UPDATE is in the SERVER tab";
            });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            FileLogger.Instance.LogWarning("Checking for a server update failed: {Error}", e.Message);
            Ui.Run(() => UpdateStatus = $"Couldn't check for a server update: {e.Message}");
        }
    }

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        UpdateStatus = "Checking…";
        await CheckForUpdateAsync(ignoreSkipped: true);
    }

    [RelayCommand]
    private void SkipUpdate()
    {
        if (Update is { } update)
        {
            _skippedVersion = update.Manifest.Version;
            Update = null;
        }
    }

    [RelayCommand]
    private void OpenRelease()
    {
        if (Update?.ReleasePage is { } page)
        {
            Shell.Open(page);
        }
    }

    /// <summary>
    /// Downloads and installs the newest server while the old one keeps running, then restarts it if it ran.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateServer))]
    private async Task UpdateServerAsync()
    {
        if (Update is not { Blocked: null } update)
        {
            return;
        }

        Message = "";
        ShowNews = false;
        var download = new UpdateStep("Download");
        var check = new UpdateStep("Check");
        var installStep = new UpdateStep("Install");
        var restart = new UpdateStep("Restart");
        var wasRunning = Supervisor.IsRunning;
        UpdateSteps.Clear();
        foreach (var step in wasRunning ? [download, check, installStep, restart] : new[] { download, check, installStep })
        {
            UpdateSteps.Add(step);
        }

        ShowUpdateSteps = true;
        Updating = true;
        Busy = true;
        _updateCancel = new CancellationTokenSource();
        var current = download;
        try
        {
            var progress = new Progress<UpdateProgress>(p =>
            {
                current = p.Stage switch
                {
                    UpdateStage.Download => download,
                    UpdateStage.Check => check,
                    _ => installStep,
                };
                foreach (var done in UpdateSteps.TakeWhile(s => s != current).Where(s => s.State != PartState.Ready))
                {
                    done.Set(PartState.Ready, done == download ? "Done" : done.Status);
                }

                current.Set(PartState.Starting, p.Detail, p.Fraction);
            });

            await ServerUpdates.InstallAsync(update, progress, _updateCancel.Token);
            check.Set(PartState.Ready, "SHA-256 matches");
            installStep.Set(PartState.Ready, $"Server {update.Manifest.Version}");
            FileLogger.Instance.LogInformation("Installed server {Version}", update.Manifest.Version);
            Update = null;
            UpdateStatus = $"Server {update.Manifest.Version} in use";
            OnPropertyChanged(nameof(ServerVersion));
        }
        catch (OperationCanceledException)
        {
            current.Set(PartState.Failed, "Cancelled");
            Message = $"Server {ServerVersion} stays.";
            return;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            FileLogger.Instance.LogError(e, "Installing server {Version} failed", update.Manifest.Version);
            current.Set(PartState.Failed, e.Message);
            Message = $"The update failed, server {ServerVersion} stays.";
            return;
        }
        finally
        {
            _updateCancel.Dispose();
            _updateCancel = null;
            Updating = false;
            Busy = false;
        }

        if (wasRunning && Install is { IsValid: true } install)
        {
            restart.Set(PartState.Starting, "Stopping the old server");
            await Supervisor.StopAsync();
            ShowUpdateSteps = false;
            await StartServerAsync(install);
        }
        else
        {
            ShowUpdateSteps = false;
        }
    }

    private bool CanUpdateServer() => Update is { Blocked: null } && !Busy && !Moving;

    // Only while it downloads and unpacks, switching over isn't cancelled halfway
    [RelayCommand(CanExecute = nameof(Updating))]
    private void CancelUpdate() => _updateCancel?.Cancel();

    private void UseServerVersion(ServerVersionRow row)
    {
        if (Supervisor.IsRunning || Busy)
        {
            SettingsMessage = "Stop the server first, it runs from that folder";
            return;
        }

        ServerStacks.Use(row.Folder);
        FileLogger.Instance.LogInformation("Switched to server {Version}", row.Version);
        SettingsMessage = $"Server {row.Version} runs from the next start";
        OnPropertyChanged(nameof(ServerVersion));
        OnPropertyChanged(nameof(ServerVersions));
        _ = CheckForUpdateAsync(ignoreSkipped: false);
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

    private bool CanPlay() => !Busy && !Playing && !Moving;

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
        ShowUpdateSteps = false;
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

    private bool CanChangeServer() => !Busy && !Moving;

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
        SettingsMessage = result.Message;
        UpdateClientStatus();
    }

    private bool CanRestoreClient() => !Busy && !Playing;

    [RelayCommand]
    public async Task OpenSettingsAsync()
    {
        SettingsMessage = "";
        UpdateClientStatus();
        OnPropertyChanged(nameof(ServerVersions));
        Page = Page.Settings;

        await MeasureAsync();
    }

    private async Task<long> MeasureAsync()
    {
        OnPropertyChanged(nameof(DataDir));
        ShownFolders = DataFolders;
        DataSummary = "Measuring…";
        await Task.WhenAll(ShownFolders.Select(f => f.MeasureAsync()));
        var total = await Task.Run(() => DataFolder.SizeOf(Paths.DataDir));
        DataSummary = FreeSpace(Paths.DataDir) is { } free
            ? $"{DataFolder.Format(total)} in all, {DataFolder.Format(free.Bytes)} free on {free.Drive}"
            : $"{DataFolder.Format(total)} in all";
        return total;
    }

    /// <summary>
    /// Moves Calldown's files to a picked folder, settings.json stays where it is and points at them.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanMoveData))]
    private async Task MoveDataAsync()
    {
        SettingsMessage = "";
        if (Supervisor.IsRunning || Supervisor.Database.State is PartState.Ready or PartState.Starting)
        {
            SettingsMessage = "Stop the server first, it has the files open";
            return;
        }

        if (PickFolder is null || await PickFolder("Pick where Calldown keeps its files") is not { } picked)
        {
            return;
        }

        Moving = true;
        var from = Paths.DataDir;
        try
        {
            var target = DataMove.Target(picked);
            var total = await Task.Run(() => DataFolder.SizeOf(Paths.DataDir));
            if (DataMove.Check(target, total) is { } problem)
            {
                SettingsMessage = problem;
                return;
            }

            var progress = new Progress<long>(done =>
                DataSummary = $"Moving, {DataFolder.Format(done)} of {DataFolder.Format(total)}");
            DataSummary = "Moving…";
            await DataMove.MoveAsync(target, progress, () =>
            {
                _settings.DataPath = string.Equals(target, Paths.HomeDir, StringComparison.OrdinalIgnoreCase) ? null : target;
                _settings.Save();
                Paths.UseDataDir(_settings.DataPath);
            });

            FileLogger.Instance.LogInformation("Moved Calldown's files from {From} to {To}", from, target);
        }
        catch (Exception e)
        {
            FileLogger.Instance.LogError(e, "Moving Calldown's files from {From} failed", from);
            SettingsMessage = $"Moving the files failed: {e.Message}";
        }
        finally
        {
            Moving = false;
            await MeasureAsync();
        }
    }

    private bool CanMoveData() => !Moving && !Busy && !Playing;

    [RelayCommand(CanExecute = nameof(CanCloseSettings))]
    private void CloseSettings() => Page = Page.Home;

    private bool CanCloseSettings() => !Moving;

    [RelayCommand]
    private static void OpenDataFolder() => DataFolder.OpenFolder(Paths.DataDir);

    [RelayCommand]
    private void OpenFirefallFolder()
    {
        if (Install is { } install)
        {
            DataFolder.OpenFolder(install.Root);
        }
    }

    /// <summary>
    /// Switches to another install and configures it, the server picks up its SDB and maps on the next start.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChangeServer))]
    private async Task ChangeInstallAsync()
    {
        if (PickFolder is null || await PickFolder(PickFirefallTitle) is not { } folder)
        {
            return;
        }

        var install = new FirefallInstall(folder);
        if (!install.IsValid)
        {
            SettingsMessage = $"{folder} has no system\\db\\clientdb.sd2, pick the folder that contains system\\ and firefall.ini";
            return;
        }

        UseInstall(install);
        var configured = ClientSetup.Configure(install, _settings.OperatorHost, FileLogger.Instance);
        SettingsMessage = configured.Success
            ? Supervisor.IsRunning ? "Switched, the server uses it after its next start" : ""
            : configured.Message;
        UpdateClientStatus();
        OnPropertyChanged(nameof(Install));
    }

    private void UpdateClientStatus() =>
        ClientStatus = Install is not { IsValid: true } install ? "No Firefall install found"
            : ClientSetup.IsConfigured(install, _settings.OperatorHost) ? "Configured for Calldown, the originals are kept as backups"
            : "Not configured, PLAY NOW! configures it";

    private static (string Drive, long Bytes)? FreeSpace(string path)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
            return (drive.Name.TrimEnd('\\'), drive.AvailableFreeSpace);
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return null;
        }
    }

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
            OnPropertyChanged(nameof(UpdateText));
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
