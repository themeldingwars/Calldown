namespace Calldown.Launcher.Server;

/// <summary>
/// The server versions on disk: the one in the package and the updates in stack\&lt;version&gt;. stack\current names
/// the update the supervisor starts, without it the package's server runs.
/// </summary>
public static class ServerStacks
{
    public static string Dir => Path.Combine(Paths.DataDir, "stack");

    private static string CurrentFile => Path.Combine(Dir, "current");

    /// <summary>
    /// The folder of the update in use, null for the package's server. An update that can't run counts as gone, see Runs.
    /// </summary>
    public static string? ActiveDir =>
        ReadCurrent() is { } version && Path.Combine(Dir, version) is var dir && Runs(dir) ? dir : null;

    public static StackManifest? Package => StackManifest.Read(Path.Combine(Paths.PackageServerDir, StackManifest.FileName));

    public static StackManifest? Active => StackManifest.Read(Path.Combine(Paths.ServerDir, StackManifest.FileName));

    /// <summary>
    /// Every server that can run, the package's first, the updates newest first.
    /// </summary>
    public static IReadOnlyList<(StackManifest Manifest, string? Folder)> Installed()
    {
        var installed = new List<(StackManifest, string?)>();
        if (Package is { } package)
        {
            installed.Add((package, null));
        }

        if (Directory.Exists(Dir))
        {
            installed.AddRange(
                Directory.GetDirectories(Dir)
                    .Select(dir => (Manifest: StackManifest.Read(Path.Combine(dir, StackManifest.FileName)), Folder: dir))
                    .Where(s => s.Manifest is not null && Runs(s.Folder))
                    .OrderByDescending(s => s.Manifest!, Comparer<StackManifest>.Create((a, b) => StackManifest.Compare(a.Version, b.Version)))
                    .Select(s => (s.Manifest!, (string?)Path.GetFileName(s.Folder)))
            );
        }

        return installed;
    }

    /// <summary>
    /// Switches to an update's folder, or with null back to the package's server. Takes effect on the next start.
    /// </summary>
    public static void Use(string? folder)
    {
        Directory.CreateDirectory(Dir);
        if (folder is null)
        {
            File.Delete(CurrentFile);
            return;
        }

        File.WriteAllText(CurrentFile + ".new", folder);
        File.Move(CurrentFile + ".new", CurrentFile, overwrite: true);
    }

    /// <summary>
    /// Null when this launcher can run the server, otherwise why not.
    /// </summary>
    public static string? Fits(StackManifest manifest)
    {
        if (manifest.Contract != StackManifest.LauncherContract)
        {
            return manifest.Contract > StackManifest.LauncherContract
                ? $"Server {manifest.Version} needs a newer Calldown"
                : $"Server {manifest.Version} is for an older Calldown";
        }

        return null;
    }

    // Without its manifest an update counts as gone, without a contract this launcher speaks it's from an older or
    // newer package. Server 0.1.62 shipped without runtime\ and its apps can't start
    private static bool Runs(string dir) =>
        StackManifest.Read(Path.Combine(dir, StackManifest.FileName)) is { } manifest
        && Fits(manifest) is null
        && Directory.Exists(Path.Combine(dir, "runtime"));

    /// <summary>
    /// Deletes every update but the one in use and the newest other one, so going back stays possible.
    /// </summary>
    public static void Prune()
    {
        if (!Directory.Exists(Dir))
        {
            return;
        }

        var current = ReadCurrent();
        var keep = Installed()
            .Where(s => s.Folder is not null && s.Folder != current)
            .Select(s => s.Folder)
            .Take(1)
            .Append(current)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in Directory.GetDirectories(Dir))
        {
            if (!keep.Contains(Path.GetFileName(dir)))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Still open somewhere, the next update tries again
                }
            }
        }
    }

    private static string? ReadCurrent()
    {
        try
        {
            return File.Exists(CurrentFile) ? File.ReadAllText(CurrentFile).Trim() is { Length: > 0 } version ? version : null : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
