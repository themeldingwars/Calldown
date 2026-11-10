using System.Diagnostics;
using Calldown.Core.Firefall;

namespace Calldown.Launcher;

public static class GameClient
{
    public static Process Start(FirefallInstall install)
    {
        var info = new ProcessStartInfo(install.ClientExe)
        {
            WorkingDirectory = install.BinDir,
            UseShellExecute = false,
        };

        // Same as the AppHost's firefall resource
        info.Environment["_NO_DEBUG_HEAP"] = "1";
        info.Environment["OMP_WAIT_POLICY"] = "PASSIVE";

        return Process.Start(info) ?? throw new InvalidOperationException($"{install.ClientExe} didn't start");
    }

    public static Process? FindRunning() =>
        Process.GetProcessesByName("FirefallClient").FirstOrDefault();
}
