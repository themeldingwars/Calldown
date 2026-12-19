using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Calldown.Core;
using Calldown.Core.Firefall;

namespace Calldown.Launcher.Server;

/// <summary>
/// Runs the server in the AppHost's order: database, database setup, RIN, collision cache, game server, Matrix.
/// </summary>
public sealed class Supervisor
{
    private const int MaxRestarts = 3;

    // RIN's appsettings.Development.json has it, the package runs RIN as Production
    private const string DevSessionId = "e331e168-77ae-11ec-90d6-0242ac120003";

    private static readonly HttpClient Http = new(
        new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator }
    ) { Timeout = TimeSpan.FromSeconds(5) };

    private readonly LauncherSettings _settings;
    private readonly Postgres _postgres;
    private readonly Dictionary<ServerPart, int> _restarts = [];
    private readonly CollisionProgress _collisionProgress = new();
    private CancellationTokenSource? _run;

    public Supervisor(LauncherSettings settings)
    {
        _settings = settings;
        _postgres = new Postgres(settings);

        Database = new ServerPart("postgres", "Database");
        DbSetup = new ServerPart("db-setup", "Game data") { RunOnce = true };
        RinInternal = new ServerPart("rin-internal", "RIN internal");
        RinWebApi = new ServerPart("rin-webapi", "RIN");
        Collision = new ServerPart("collision", "World") { RunOnce = true, OutputParser = _collisionProgress.OnLine };
        GameServer = new ServerPart("pin-gameserver", "Game server") { StartTimeout = TimeSpan.FromMinutes(10) };
        Matrix = new ServerPart("pin-matrix", "Matrix");

        foreach (var part in new[] { RinInternal, RinWebApi, GameServer, Matrix })
        {
            part.Crashed += OnCrashed;
        }
    }

    public ServerPart Database { get; }
    public ServerPart DbSetup { get; }
    public ServerPart RinInternal { get; }
    public ServerPart RinWebApi { get; }
    public ServerPart Collision { get; }
    public ServerPart GameServer { get; }
    public ServerPart Matrix { get; }

    public IReadOnlyList<ServerPart> Parts => [Database, DbSetup, RinInternal, RinWebApi, Collision, GameServer, Matrix];

    public bool IsRunning => _run is not null;

    /// <summary>
    /// Returns false and leaves the failed part with its reason when something doesn't come up.
    /// </summary>
    public async Task<bool> StartAsync(FirefallInstall install, CancellationToken ct)
    {
        _run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _run.Token;
        _restarts.Clear();
        foreach (var part in Parts)
        {
            part.Set(PartState.Waiting, "");
        }

        try
        {
            if (BusyPort() is { } busy)
            {
                RinWebApi.Set(PartState.Failed, $"Port {busy} is in use, is another Firefall server running?");
                return false;
            }

            try
            {
                await _postgres.StartAsync(Database, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Database.Set(PartState.Failed, e.Message);
                return false;
            }

            try
            {
                Configure(install);
            }
            catch (CryptographicException e)
            {
                RinWebApi.Set(
                    PartState.Failed,
                    $"Windows didn't trust RIN's certificate, the game only talks to RIN when it does: {e.Message}"
                );
                return false;
            }

            if (!await DbSetup.StartAsync(token))
            {
                return false;
            }

            if (CollisionScope.Parse(_settings.Collision) is { Enabled: true } collision && !await BuildWorldAsync(collision, token))
            {
                return false;
            }

            var rin = await Task.WhenAll(RinInternal.StartAsync(token), RinWebApi.StartAsync(token));
            return rin.All(ok => ok) && await GameServer.StartAsync(token) && await Matrix.StartAsync(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> BuildWorldAsync(CollisionScope collision, CancellationToken ct)
    {
        _collisionProgress.Reset(collision.IncludeAssets);
        await using var ticks = new Timer(_ => _collisionProgress.Tick(Collision), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        return await Collision.StartAsync(ct);
    }

    public async Task StopAsync()
    {
        _run?.Cancel();
        _run = null;

        foreach (var part in new[] { Matrix, GameServer, Collision, RinWebApi, RinInternal, DbSetup })
        {
            await part.StopAsync();
        }

        await _postgres.StopAsync(Database);
    }

    private void Configure(FirefallInstall install)
    {
        var ports = _settings.Ports;
        var connection = _postgres.ConnectionString();
        var collision = CollisionScope.Parse(_settings.Collision);

        App(DbSetup, "db-setup", "Calldown.DbSetup.exe");
        DbSetup.Environment["ConnectionStrings__tmw"] = connection;
        DbSetup.Environment["Calldown__RinSqlPath"] = Paths.App("rin-sql");
        DbSetup.Environment["Calldown__StaticDbPath"] = install.StaticDb;

        App(Collision, "collision", "CollisionGenerator.exe");
        Collision.Arguments.AddRange(
            [
                "--cache-path", Paths.CollisionDir, "--maps-path", install.MapsDir, "--zone-id", _settings.ZoneId.ToString(), "--navmesh",
                "--sdb", install.StaticDb, "--movement-blockers", "--flyers", "--climbers",
            ]
        );
        if (collision.IncludeAssets)
        {
            Collision.Arguments.AddRange(["--asset-db-path", install.AssetDbDir, "--all-assets"]);
        }

        RinApp(RinInternal, "rin-internal", "RIN.InternalAPI.exe");
        RinInternal.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{ports.InternalApi}";
        RinInternal.Environment["DBConnConfig__DBConnStr"] = connection + ";Search Path=webapi";
        RinInternal.Environment["DBConnConfig__SDBConnStr"] = connection + ";Search Path=sdb";
        RinInternal.HealthCheck = ct => IsHealthyAsync($"http://127.0.0.1:{ports.InternalApi}/health", http2: true, ct);

        RinApp(RinWebApi, "rin-webapi", "RIN.WebAPI.exe");
        RinWebApi.Environment["ASPNETCORE_URLS"] = _settings.OperatorHost;
        RinWebApi.Environment["Kestrel__Certificates__Default__Path"] = RinCertificate.Path;
        RinWebApi.Environment["Kestrel__Certificates__Default__Password"] = RinCertificate.Ensure(_settings);
        RinWebApi.Environment["DBConnConfig__DBConnStr"] = connection + ";Search Path=webapi";
        RinWebApi.Environment["DBConnConfig__SDBConnStr"] = connection + ";Search Path=sdb";
        RinWebApi.Environment["DevServer__EnableLocalDev"] = "true";
        RinWebApi.Environment["DevServer__DevGameServerURL"] = $"localhost:{ports.Matrix}";
        RinWebApi.Environment["DevServer__DevSessionId"] = DevSessionId;
        RinWebApi.Environment["WebApiConfig__BaseURL"] = _settings.OperatorHost;
        RinWebApi.Environment["WebApiConfig__StreamingAssetsPath"] = Paths.StreamingAssetsDir;
        RinWebApi.HealthCheck = ct => IsHealthyAsync($"{_settings.OperatorHost}/health", http2: false, ct);

        App(GameServer, "pin-gameserver", "GameServer.exe");
        GameServer.Environment["GameServer__Port"] = ports.GameServer.ToString();
        GameServer.Environment["GameServer__HealthUrl"] = $"http://localhost:{ports.GameServerHealth}/";
        GameServer.Environment["GameServer__GrpcChannelAddress"] = $"http://127.0.0.1:{ports.InternalApi}";
        GameServer.Environment["GameServer__StaticDBPath"] = install.StaticDb;
        GameServer.Environment["GameServer__MapsPath"] = install.MapsDir;
        GameServer.Environment["GameServer__AssetDBPath"] = install.AssetDbDir;
        GameServer.Environment["GameServer__ZoneId"] = _settings.ZoneId.ToString();
        GameServer.Environment["GameServer__PreloadZones"] = _settings.PreloadZones;
        GameServer.Environment["GameServer__LoadMapsCollision"] = collision.Enabled ? "true" : "false";
        GameServer.Environment["GameServer__NavMeshFlyers"] = "true";
        GameServer.Environment["GameServer__NavMeshClimbers"] = "true";
        GameServer.Environment["GameServer__CachePath"] = Paths.CollisionDir;
        GameServer.Environment["GameServer__LogOutputs"] = "Console";
        GameServer.Environment["GameServer__LogLevel"] = "Information";
        GameServer.Environment["GameServer__ContentPath"] = Path.Combine(Paths.App("pin-gameserver"), "Content");
        GameServer.Environment["GameServer__WatchContent"] = "false";
        GameServer.HealthCheck = ct => IsHealthyAsync($"http://localhost:{ports.GameServerHealth}/", http2: false, ct);

        App(Matrix, "pin-matrix", "MatrixServer.exe");
        Matrix.Environment["MatrixServer__Port"] = ports.Matrix.ToString();
        Matrix.Environment["MatrixServer__GameServerPort"] = ports.GameServer.ToString();
        Matrix.Environment["MatrixServer__HealthUrl"] = $"http://localhost:{ports.MatrixHealth}/";
        Matrix.HealthCheck = ct => IsHealthyAsync($"http://localhost:{ports.MatrixHealth}/", http2: false, ct);
    }

    private static void App(ServerPart part, string folder, string exe)
    {
        part.Exe = Path.Combine(Paths.App(folder), exe);
        part.WorkingDirectory = Paths.App(folder);
        part.Arguments.Clear();
        part.Environment.Clear();
    }

    // RIN writes its own log files to ./logs, so it runs in the data folder and finds its appsettings.json through the content root
    private static void RinApp(ServerPart part, string folder, string exe)
    {
        App(part, folder, exe);
        part.WorkingDirectory = Path.Combine(Paths.LogsDir, folder);
        part.Environment["ASPNETCORE_CONTENTROOT"] = Paths.App(folder);
    }

    private static async Task<bool> IsHealthyAsync(string url, bool http2, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (http2)
            {
                request.Version = HttpVersion.Version20;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            }

            using var response = await Http.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private int? BusyPort()
    {
        var ports = _settings.Ports;
        foreach (var port in new[] { ports.WebApi, ports.InternalApi, ports.MatrixHealth, ports.GameServerHealth })
        {
            try
            {
                using var listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
            }
            catch (SocketException)
            {
                return port;
            }
        }

        foreach (var port in new[] { ports.Matrix, ports.GameServer })
        {
            try
            {
                using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            }
            catch (SocketException)
            {
                return port;
            }
        }

        return null;
    }

    private async void OnCrashed(ServerPart part)
    {
        if (_run is not { IsCancellationRequested: false } run)
        {
            return;
        }

        var restarts = _restarts.GetValueOrDefault(part) + 1;
        _restarts[part] = restarts;
        if (restarts > MaxRestarts)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(3));
        if (!run.IsCancellationRequested)
        {
            await part.StartAsync(run.Token);
        }
    }
}
