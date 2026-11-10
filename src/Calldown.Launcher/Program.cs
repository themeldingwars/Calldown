using System.Runtime.InteropServices;
using Avalonia;
using Calldown.Core.Firefall;
using Calldown.Launcher.Server;

namespace Calldown.Launcher;

internal static partial class Program
{
    // Avalonia's folder picker and clipboard need an STA thread
    [STAThread]
    private static int Main(string[] args)
    {
        ProcessJob.Enter();

        if (args.Contains("--headless"))
        {
            return RunHeadlessAsync().GetAwaiter().GetResult();
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // The previewer looks for this method
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    // Runs the server without a window until Ctrl+C, for a PC that only hosts
    private static async Task<int> RunHeadlessAsync()
    {
        AttachConsole(-1);

        var settings = LauncherSettings.Load();
        var root = settings.FirefallPath ?? FirefallInstall.Find();
        if (root is null || !new FirefallInstall(root).IsValid)
        {
            Console.Error.WriteLine("No Firefall install found, start Calldown once without --headless to pick it");
            return 1;
        }

        var supervisor = new Supervisor(settings);
        foreach (var part in supervisor.Parts)
        {
            part.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ServerPart.State))
                {
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss} {part.Name,-14} {part.State,-8} {part.Status}");
                }
            };
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        var started = await supervisor.StartAsync(new FirefallInstall(root), worldOnly: false, stop.Token);
        if (started)
        {
            Console.WriteLine($"Server is running, the client connects to {settings.OperatorHost}. Ctrl+C stops it.");
            try
            {
                await Task.Delay(Timeout.Infinite, stop.Token);
            }
            catch (OperationCanceledException)
            {
            }
        }
        else
        {
            foreach (var part in supervisor.Parts.Where(p => p.State == PartState.Failed))
            {
                Console.Error.WriteLine($"{part.Name} failed: {part.Status}");
            }
        }

        Console.WriteLine("Stopping");
        await supervisor.StopAsync();
        return started ? 0 : 1;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}
