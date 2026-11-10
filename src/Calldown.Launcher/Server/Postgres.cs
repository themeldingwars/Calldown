using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Npgsql;

namespace Calldown.Launcher.Server;

/// <summary>
/// The bundled PostgreSQL, run from db\ through pg_ctl and only reachable on 127.0.0.1.
/// </summary>
public sealed class Postgres(LauncherSettings settings)
{
    // RIN's schema dump assigns every object to this role
    public const string User = "tmwadmin";
    public const string Database = "TMW";

    private int _port;

    public string ConnectionString(string database = Database) =>
        new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = _port,
            Username = User,
            Password = Password,
            Database = database,
        }.ConnectionString;

    private string Password => settings.Secret(s => s.PostgresPassword, (s, v) => s.PostgresPassword = v);

    private static bool IsInitialized => File.Exists(Path.Combine(Paths.DbDir, "PG_VERSION"));

    public async Task StartAsync(ServerPart part, CancellationToken ct)
    {
        part.Set(PartState.Starting, "Starting");
        Directory.CreateDirectory(Paths.LogsDir);

        if (!IsInitialized)
        {
            part.Set(PartState.Starting, "Creating the database");
            await InitializeAsync(part, ct);
        }

        // A server left over from a launcher that didn't get to stop it
        if (await RunAsync(part, "pg_ctl", ct, "status", "-D", Paths.DbDir) == 0)
        {
            await RunAsync(part, "pg_ctl", ct, "stop", "-D", Paths.DbDir, "-m", "fast", "-w");
        }

        _port = FreePort();
        var exit = await RunAsync(
            part,
            "pg_ctl",
            ct,
            "start",
            "-D",
            Paths.DbDir,
            "-w",
            "-t",
            "60",
            "-l",
            Path.Combine(Paths.LogsDir, "postgres-server.log"),
            "-o",
            $"-p {_port} -h 127.0.0.1"
        );
        if (exit != 0)
        {
            throw new InvalidOperationException($"PostgreSQL didn't start, see {Path.Combine(Paths.LogsDir, "postgres-server.log")}");
        }

        await EnsureDatabaseAsync(ct);
        part.Set(PartState.Ready, $"Running on port {_port}");
    }

    public async Task StopAsync(ServerPart part)
    {
        if (!IsInitialized)
        {
            return;
        }

        await RunAsync(part, "pg_ctl", CancellationToken.None, "stop", "-D", Paths.DbDir, "-m", "fast", "-w");
        if (part.State != PartState.Failed)
        {
            part.Set(PartState.Stopped, "Stopped");
        }
    }

    private async Task InitializeAsync(ServerPart part, CancellationToken ct)
    {
        var passwordFile = Path.Combine(Paths.DataDir, "pgpass.tmp");
        try
        {
            await File.WriteAllTextAsync(passwordFile, Password, ct);
            var exit = await RunAsync(
                part,
                "initdb",
                ct,
                "-D",
                Paths.DbDir,
                "-U",
                User,
                "-A",
                "scram-sha-256",
                "--pwfile",
                passwordFile,
                "-E",
                "UTF8",
                "--locale=C"
            );
            if (exit != 0)
            {
                Directory.Delete(Paths.DbDir, recursive: true);
                throw new InvalidOperationException($"initdb failed, see {part.LogFile}");
            }
        }
        finally
        {
            File.Delete(passwordFile);
        }
    }

    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres"));
        await connection.OpenAsync(ct);

        await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        exists.Parameters.AddWithValue("name", Database);
        if (await exists.ExecuteScalarAsync(ct) is null)
        {
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{Database}\"", connection);
            await create.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<int> RunAsync(ServerPart part, string tool, CancellationToken ct, params string[] args)
    {
        // The server started by pg_ctl would inherit redirected pipes and keep them open, its output goes to -l instead
        var capture = args[0] != "start";
        var info = new ProcessStartInfo(Path.Combine(Paths.PostgresBin, tool + ".exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
            WorkingDirectory = Paths.DataDir,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info)!;
        var output = new StringBuilder();
        if (capture)
        {
            process.OutputDataReceived += (_, e) => output.AppendLine(e.Data);
            process.ErrorDataReceived += (_, e) => output.AppendLine(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        await process.WaitForExitAsync(ct);

        await File.AppendAllTextAsync(
            part.LogFile,
            $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {tool} {string.Join(' ', args)} exited with {process.ExitCode}{Environment.NewLine}{output}",
            CancellationToken.None
        );
        return process.ExitCode;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
