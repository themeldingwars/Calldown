using System.Diagnostics;
using System.Text;
using Calldown.Core.Firefall;
using Microsoft.Win32;

namespace Calldown.Launcher;

public static class GameClient
{
    // Where the client remembers the email of its last login
    private const string ClientKey = @"Software\Red 5 Studios\Firefall";

    /// <summary>
    /// With an account, the login screen opens with the email and the password filled in, so Log in is all that's left.
    /// </summary>
    public static Process Start(FirefallInstall install, string? email = null, string? password = null)
    {
        var info = new ProcessStartInfo(install.ClientExe)
        {
            WorkingDirectory = install.BinDir,
            UseShellExecute = false,
        };

        if (email is not null && password is not null)
        {
            RememberEmail(email);

            // The stock login screen puts this into the password field when it opens
            info.ArgumentList.Add($"--autofillpassword={password}");
        }

        // Same as the AppHost's firefall resource
        info.Environment["_NO_DEBUG_HEAP"] = "1";
        info.Environment["OMP_WAIT_POLICY"] = "PASSIVE";

        return Process.Start(info) ?? throw new InvalidOperationException($"{install.ClientExe} didn't start");
    }

    public static Process? FindRunning() =>
        Process.GetProcessesByName("FirefallClient").FirstOrDefault();

    // The client keeps the email as a zero-terminated byte string and shows it when LoginRemember is set
    private static void RememberEmail(string email)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(ClientKey);
        key.SetValue("LoginName", Encoding.ASCII.GetBytes(email + "\0"), RegistryValueKind.Binary);
        key.SetValue("LoginRemember", 1, RegistryValueKind.DWord);
    }
}
