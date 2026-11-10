using Microsoft.Extensions.Logging;

namespace Calldown.Core.Firefall;

public sealed record SetupResult(bool Success, string Message);

public static class ClientSetup
{
    public const string BackupSuffix = ".calldown.bak";

    /// <summary>
    /// Points firefall.ini at the operator host and patches out RedHanded, keeping the original files as backups.
    /// </summary>
    public static SetupResult Configure(FirefallInstall install, string operatorHost, ILogger logger)
    {
        if (!File.Exists(install.FirefallIni))
        {
            return new(false, $"{install.FirefallIni} doesn't exist, start the client once through Steam first");
        }

        try
        {
            Backup(install.FirefallIni, logger);

            var lines = File.ReadAllLines(install.FirefallIni).ToList();
            lines = IniFile.SetValue(lines, "Config", "OperatorHost", $"\"{operatorHost}\"");
            lines = IniFile.SetValue(lines, "UI", "PlayIntroMovie", "false");
            foreach (var (key, value) in StreamingAssets.IniValues(operatorHost))
            {
                lines = IniFile.SetValue(lines, "FilePaths", key, $"\"{value}\"");
            }

            File.WriteAllLines(install.FirefallIni, lines);
            logger.LogInformation("Set OperatorHost and the streaming asset paths to {OperatorHost}", operatorHost);
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                false,
                $"No write access to {install.Root}. Give your user write access to that folder, or run Calldown elevated."
            );
        }

        var redHanded = RedHandedPatch.Detect(install.ClientExe);
        logger.LogInformation("RedHanded check of {Exe}: {State}", install.ClientExe, redHanded);

        return redHanded switch
        {
            RedHandedState.Patched => new(true, $"Client now uses {operatorHost}"),
            RedHandedState.Unpatched => PatchRedHanded(install, operatorHost, logger),
            _ => new(true, $"Client now uses {operatorHost}. Couldn't tell whether FirefallClient.exe bypasses RedHanded."),
        };
    }

    /// <summary>
    /// True when firefall.ini already points at the operator host and the client bypasses RedHanded.
    /// </summary>
    public static bool IsConfigured(FirefallInstall install, string operatorHost)
    {
        if (!File.Exists(install.FirefallIni))
        {
            return false;
        }

        var lines = File.ReadAllLines(install.FirefallIni);
        return string.Equals(
                IniFile.GetValue(lines, "Config", "OperatorHost"),
                operatorHost,
                StringComparison.OrdinalIgnoreCase
            )
            && StreamingAssets.IniValues(operatorHost).All(v => IniFile.GetValue(lines, "FilePaths", v.Key) == v.Value)
            && RedHandedPatch.Detect(install.ClientExe) != RedHandedState.Unpatched;
    }

    public static SetupResult Restore(FirefallInstall install, ILogger logger)
    {
        var restored = new List<string>();

        try
        {
            foreach (var file in new[] { install.FirefallIni, install.ClientExe, install.SettingsCon, install.Keybinds })
            {
                var backup = file + BackupSuffix;
                if (!File.Exists(backup))
                {
                    continue;
                }

                File.Copy(backup, file, overwrite: true);
                File.Delete(backup);
                restored.Add(Path.GetFileName(file));
                logger.LogInformation("Restored {File} from {Backup}", file, backup);
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, $"No write access to {install.Root} or {install.WritePath}");
        }

        return restored.Count == 0
            ? new(false, "There are no backups, Calldown hasn't changed the client yet")
            : new(true, $"Restored {string.Join(", ", restored)}");
    }

    // Only the first backup is kept, so it always holds the file from before Calldown touched it
    public static void Backup(string file, ILogger logger)
    {
        var backup = file + BackupSuffix;
        if (!File.Exists(file) || File.Exists(backup))
        {
            return;
        }

        File.Copy(file, backup);
        logger.LogInformation("Backed up {File} to {Backup}", file, backup);
    }

    private static SetupResult PatchRedHanded(FirefallInstall install, string operatorHost, ILogger logger)
    {
        try
        {
            Backup(install.ClientExe, logger);

            var result = RedHandedPatch.Apply(install.ClientExe);
            if (!result.Success)
            {
                return new(
                    false,
                    $"Client now uses {operatorHost}, but FirefallClient.exe couldn't be patched to bypass RedHanded: {result.Message}"
                );
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                false,
                $"Client now uses {operatorHost}, but there's no write access to {install.BinDir} to patch out RedHanded. Give your user write access to that folder, or run Calldown elevated."
            );
        }
        catch (IOException e)
        {
            return new(
                false,
                $"Client now uses {operatorHost}, but FirefallClient.exe couldn't be patched to bypass RedHanded, close the client and try again: {e.Message}"
            );
        }

        logger.LogInformation("Patched {Exe} to bypass RedHanded", install.ClientExe);
        return new(true, $"Client now uses {operatorHost} and bypasses RedHanded");
    }
}
