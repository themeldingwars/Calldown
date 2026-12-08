using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Calldown.Launcher.Server;

public enum UpdateStage
{
    Download,
    Check,
    Install,
}

public sealed record UpdateProgress(UpdateStage Stage, string Detail, double? Fraction = null);

/// <summary>
/// A newer server in the latest release. Blocked says why this launcher can't run it, then only the full package helps.
/// </summary>
public sealed record ServerUpdate(StackManifest Manifest, string ZipSource, string? ReleasePage, string? Blocked);

/// <summary>
/// Finds the newest server in Calldown's latest GitHub release and installs it next to the one in use.
/// CALLDOWN_RELEASES points it at a folder with package.ps1's output instead, for testing.
/// </summary>
public sealed class ServerUpdates(LauncherSettings settings)
{
    private static readonly HttpClient Http = CreateClient();

    private static string? LocalReleases =>
        Environment.GetEnvironmentVariable("CALLDOWN_RELEASES") is { Length: > 0 } folder ? Path.GetFullPath(folder) : null;

    /// <summary>
    /// Null when the server in use is the newest.
    /// </summary>
    public async Task<ServerUpdate?> CheckAsync(CancellationToken ct)
    {
        var latest = LocalReleases is { } folder ? FindLocal(folder) : await FindOnGitHubAsync(ct);
        if (latest is null || !latest.Manifest.IsNewerThan(ServerStacks.Active))
        {
            return null;
        }

        return latest with { Blocked = ServerStacks.Fits(latest.Manifest) };
    }

    private static ServerUpdate? FindLocal(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, "Calldown-stack-*.json")
                .Select(path => StackManifest.Read(path))
                .Where(m => m?.Zip is not null)
                .OrderByDescending(m => m!, Comparer<StackManifest>.Create((a, b) => StackManifest.Compare(a.Version, b.Version)))
                .Select(m => new ServerUpdate(m!, Path.Combine(folder, m!.Zip!), null, null))
                .FirstOrDefault()
            : null;

    private async Task<ServerUpdate?> FindOnGitHubAsync(CancellationToken ct)
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{settings.ReleaseSource}/releases/latest", ct);
        if (!response.IsSuccessStatusCode)
        {
            // 404 until the first release
            return null;
        }

        using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var page = release.RootElement.TryGetProperty("html_url", out var url) ? url.GetString() : null;
        var assets = release.RootElement.GetProperty("assets").EnumerateArray()
            .Select(a => (Name: a.GetProperty("name").GetString() ?? "", Url: a.GetProperty("browser_download_url").GetString() ?? ""))
            .ToList();

        var manifestAsset = assets.FirstOrDefault(a => a.Name.StartsWith("Calldown-stack-", StringComparison.Ordinal) && a.Name.EndsWith(".json", StringComparison.Ordinal));
        if (manifestAsset.Url.Length == 0
            || StackManifest.Parse(await Http.GetStringAsync(manifestAsset.Url, ct)) is not { Zip: { } zipName } manifest
            || assets.FirstOrDefault(a => a.Name == zipName) is not { Url.Length: > 0 } zip)
        {
            return null;
        }

        return new ServerUpdate(manifest, zip.Url, page, null);
    }

    /// <summary>
    /// Downloads, checks and unpacks the update next to the server in use and switches to it, the next start runs it.
    /// Leaves the server in use as it was when anything fails or is cancelled.
    /// </summary>
    public static async Task InstallAsync(ServerUpdate update, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        var manifest = update.Manifest;
        var name = Folder(manifest.Version);
        Directory.CreateDirectory(ServerStacks.Dir);
        var zip = Path.Combine(ServerStacks.Dir, name + ".zip");
        var unpack = Path.Combine(ServerStacks.Dir, name + ".unpack");
        var target = Path.Combine(ServerStacks.Dir, name);

        try
        {
            await DownloadAsync(update.ZipSource, zip, manifest.Size, progress, ct);

            progress.Report(new UpdateProgress(UpdateStage.Check, "SHA-256"));
            string hash;
            await using (var file = File.OpenRead(zip))
            {
                hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
            }

            if (!string.Equals(hash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The download doesn't match the release, its SHA-256 is {hash}");
            }

            progress.Report(new UpdateProgress(UpdateStage.Install, "Unpacking"));
            DeleteFolder(unpack);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpack), ct);
            if (StackManifest.Read(Path.Combine(unpack, StackManifest.FileName))?.Version != manifest.Version)
            {
                throw new InvalidDataException($"The zip doesn't hold server {manifest.Version}");
            }

            if (!Directory.Exists(Path.Combine(unpack, "runtime")))
            {
                throw new InvalidDataException($"Server {manifest.Version} has no .NET runtime, its apps couldn't start");
            }

            ct.ThrowIfCancellationRequested();
            DeleteFolder(target);
            Directory.Move(unpack, target);
            ServerStacks.Use(name);
            ServerStacks.Prune();
            progress.Report(new UpdateProgress(UpdateStage.Install, $"Server {manifest.Version} in use"));
        }
        finally
        {
            File.Delete(zip);
            DeleteFolder(unpack);
        }
    }

    // Versions are file name safe, a prerelease suffix only has letters, digits, dots and dashes
    private static string Folder(string version) => string.Concat(version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));

    private static async Task DownloadAsync(string source, string target, long? size, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        progress.Report(new UpdateProgress(UpdateStage.Download, "Connecting", 0));
        HttpResponseMessage? response = null;
        try
        {
            Stream input;
            long? total = size;
            if (File.Exists(source))
            {
                input = File.OpenRead(source);
                total ??= new FileInfo(source).Length;
            }
            else
            {
                response = await Http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                total ??= response.Content.Headers.ContentLength;
                input = await response.Content.ReadAsStreamAsync(ct);
            }

            await using (input)
            await using (var output = File.Create(target))
            {
                var buffer = new byte[81920];
                long done = 0;
                var reported = DateTime.MinValue;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (DateTime.UtcNow - reported > TimeSpan.FromMilliseconds(200))
                    {
                        reported = DateTime.UtcNow;
                        progress.Report(new UpdateProgress(UpdateStage.Download, Of(done, total), total > 0 ? (double)done / total : null));
                    }
                }

                progress.Report(new UpdateProgress(UpdateStage.Download, Of(done, total), 1));
            }
        }
        finally
        {
            response?.Dispose();
        }
    }

    private static string Of(long done, long? total) =>
        total > 0 ? $"{done / 1048576.0:N0} of {total / 1048576.0:N0} MB" : $"{done / 1048576.0:N0} MB";

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Calldown", "1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
