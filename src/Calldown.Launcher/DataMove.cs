namespace Calldown.Launcher;

/// <summary>
/// Moves everything Calldown writes, except settings.json, to another folder. The server has to be stopped.
/// </summary>
public static class DataMove
{
    private static readonly string[] Folders = ["db", "collision", "streaming-assets", "logs", "certs"];

    /// <summary>
    /// Where the data goes for a picked folder: a "Calldown" folder in it, unless it's called that already.
    /// </summary>
    public static string Target(string picked) =>
        string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(picked)), "Calldown", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(picked)
            : Path.Combine(Path.GetFullPath(picked), "Calldown");

    /// <summary>
    /// Returns why the data can't go there, or null.
    /// </summary>
    public static string? Check(string target, long bytes)
    {
        if (string.Equals(
                Path.TrimEndingDirectorySeparator(Paths.DataDir),
                Path.TrimEndingDirectorySeparator(target),
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "Calldown's files are already there";
        }

        if (!SameDrive(Paths.DataDir, target) && new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace < bytes)
        {
            return $"There isn't enough space on {Path.GetPathRoot(target)}";
        }

        return null;
    }

    /// <summary>
    /// Moves the folders, copying them first when the target is on another drive.
    /// </summary>
    /// <param name="arrived">Runs once the data is complete in the target, before the old copy is deleted, so a
    /// launcher that stops during the delete still finds it on the next start.</param>
    public static async Task MoveAsync(string target, IProgress<long> copied, Action arrived)
    {
        var source = Paths.DataDir;
        Directory.CreateDirectory(target);
        var present = Folders.Where(f => Directory.Exists(Path.Combine(source, f))).ToList();

        if (SameDrive(source, target))
        {
            foreach (var folder in present)
            {
                Directory.Move(Path.Combine(source, folder), Path.Combine(target, folder));
            }

            arrived();
            return;
        }

        // Gigabytes of world cache, not on the UI thread
        await Task.Run(() =>
        {
            long done = 0;
            foreach (var folder in present)
            {
                Copy(Path.Combine(source, folder), Path.Combine(target, folder), ref done, copied);
            }
        });

        arrived();
        await Task.Run(() => present.ForEach(f => Directory.Delete(Path.Combine(source, f), recursive: true)));
    }

    private static void Copy(string from, string to, ref long done, IProgress<long> copied)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        }

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            info.CopyTo(Path.Combine(to, Path.GetRelativePath(from, file)));
            done += info.Length;
            copied.Report(done);
        }
    }

    private static bool SameDrive(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
