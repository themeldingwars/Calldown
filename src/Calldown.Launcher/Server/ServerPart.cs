using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Calldown.Launcher.Server;

public enum PartState
{
    Waiting,
    Starting,
    Ready,
    Failed,
    Stopped,
}

/// <summary>
/// One process of the server. A run-once part is ready when it exits with 0, any other part when its health check passes.
/// </summary>
public sealed partial class ServerPart(string key, string name) : ObservableObject
{
    private Process? _process;
    private StreamWriter? _log;
    private bool _stopping;
    private long _lastOutput;

    public string Key { get; } = key;
    public string Name { get; } = name;

    [ObservableProperty]
    private PartState _state = PartState.Waiting;

    [ObservableProperty]
    private string _status = "";

    // 0 to 1 for a part that can tell how far it is, null for the others
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProgress))]
    private double? _progress;

    public bool ShowProgress => Progress is not null && State == PartState.Starting;

    partial void OnStateChanged(PartState value) => OnPropertyChanged(nameof(ShowProgress));

    public string LogFile => Path.Combine(Paths.LogsDir, Key + ".log");

    public string Exe { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public List<string> Arguments { get; } = [];
    public Dictionary<string, string> Environment { get; } = [];
    public bool RunOnce { get; set; }
    public Func<CancellationToken, Task<bool>>? HealthCheck { get; set; }
    // Since the last output line, the game server may load several zones before it's ready
    public TimeSpan StartTimeout { get; set; } = TimeSpan.FromMinutes(2);

    // Takes over the status from the plain last output line
    public Action<ServerPart, string>? OutputParser { get; set; }

    // Raised when a long running part exits without being stopped
    public event Action<ServerPart>? Crashed;

    public void Set(PartState state, string? status = null) =>
        Ui.Run(() =>
        {
            // Status first, so whoever watches State reads the matching status
            if (status is not null)
            {
                Status = status;
            }

            State = state;
        });

    public async Task<bool> StartAsync(CancellationToken ct)
    {
        _stopping = false;
        Ui.Run(() => Progress = null);
        Set(PartState.Starting, "Starting");

        if (!File.Exists(Exe))
        {
            Set(PartState.Failed, $"{Exe} is missing, the package is incomplete");
            return false;
        }

        Directory.CreateDirectory(Paths.LogsDir);
        Directory.CreateDirectory(WorkingDirectory);
        _log = new StreamWriter(new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8)
        {
            AutoFlush = true,
        };
        _log.WriteLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} starting {Exe} {string.Join(' ', Arguments)}");

        var info = new ProcessStartInfo(Exe)
        {
            WorkingDirectory = WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in Environment)
        {
            info.Environment[key] = value;
        }

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => OnOutput(e.Data);
        process.ErrorDataReceived += (_, e) => OnOutput(e.Data);
        process.Exited += (_, _) => OnExited(process);

        try
        {
            process.Start();
        }
        catch (Exception e)
        {
            Set(PartState.Failed, $"Couldn't start: {e.Message}");
            return false;
        }

        _process = process;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return RunOnce ? await WaitForExitAsync(process, ct) : await WaitForHealthAsync(process, ct);
    }

    public async Task StopAsync()
    {
        _stopping = true;
        if (_process is { HasExited: false } process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException)
            {
                // Already gone, or the job object takes care of it when the launcher exits
            }
        }

        if (State != PartState.Failed)
        {
            Set(PartState.Stopped, "Stopped");
        }

        _log?.Dispose();
        _log = null;
    }

    private async Task<bool> WaitForExitAsync(Process process, CancellationToken ct)
    {
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            await StopAsync();
            return false;
        }

        if (process.ExitCode == 0)
        {
            Set(PartState.Ready, "Done");
            return true;
        }

        Set(PartState.Failed, $"Exited with {process.ExitCode}: {Status}");
        return false;
    }

    private async Task<bool> WaitForHealthAsync(Process process, CancellationToken ct)
    {
        Volatile.Write(ref _lastOutput, DateTime.UtcNow.Ticks);
        while (DateTime.UtcNow.Ticks - Volatile.Read(ref _lastOutput) < StartTimeout.Ticks)
        {
            if (ct.IsCancellationRequested)
            {
                await StopAsync();
                return false;
            }

            if (process.HasExited)
            {
                Set(PartState.Failed, $"Exited with {process.ExitCode}: {Status}");
                return false;
            }

            if (HealthCheck is null || await HealthCheck(ct))
            {
                Set(PartState.Ready, "Running");
                return true;
            }

            await Task.Delay(500, CancellationToken.None);
        }

        Set(PartState.Failed, $"Not healthy and silent for {StartTimeout.TotalSeconds:0} s, see {LogFile}");
        await StopAsync();
        Set(PartState.Failed);
        return false;
    }

    private void OnOutput(string? line)
    {
        if (line is null)
        {
            return;
        }

        Volatile.Write(ref _lastOutput, DateTime.UtcNow.Ticks);
        try
        {
            _log?.WriteLine(line);
        }
        catch (ObjectDisposedException)
        {
        }

        if (State == PartState.Starting && OutputParser is not null)
        {
            OutputParser(this, line);
        }
        else if (State == PartState.Starting && line.Trim().Length > 0)
        {
            var status = LogPrefix().Replace(line, "").Trim();
            Ui.Run(() => Status = status.Length > 160 ? status[..160] + "…" : status);
        }
    }

    // Serilog's "[11:07:37 INF] ", only the log file needs it
    [GeneratedRegex(@"^\[\d{2}:\d{2}:\d{2}(\.\d+)? [A-Z]{3}\] ")]
    private static partial Regex LogPrefix();

    private void OnExited(Process process)
    {
        try
        {
            _log?.WriteLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} exited with {process.ExitCode}");
        }
        catch (ObjectDisposedException)
        {
        }

        if (!_stopping && !RunOnce && State == PartState.Ready)
        {
            Set(PartState.Failed, $"Stopped unexpectedly with {process.ExitCode}, see {LogFile}");
            Crashed?.Invoke(this);
        }
    }
}
