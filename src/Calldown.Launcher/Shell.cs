using System.Diagnostics;

namespace Calldown.Launcher;

public static class Shell
{
    /// <summary>
    /// Opens a folder or a link the way a double click would. Everything the launcher starts itself sits in its
    /// kill-on-close job, explorer.exe hands the target to the running shell and exits, so the browser or the folder
    /// window stays open when Calldown closes.
    /// </summary>
    public static void Open(string target)
    {
        var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        info.ArgumentList.Add(target);
        using var _ = Process.Start(info);
    }
}
