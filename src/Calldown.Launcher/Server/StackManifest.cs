using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Calldown.Launcher.Server;

/// <summary>
/// What package.ps1 writes about a server: into its folder as stack.json, and next to its zip with the zip's name,
/// size and SHA-256.
/// </summary>
public sealed record StackManifest
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public const string FileName = "stack.json";

    public static int LauncherContract { get; } =
        int.TryParse(
            typeof(StackManifest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "StackContract")?.Value,
            out var contract
        )
            ? contract
            : 0;

    public string Version { get; init; } = "";
    public int Contract { get; init; }
    public string Runtime { get; init; } = "";
    public DateTimeOffset? Built { get; init; }
    public Dictionary<string, string> Commits { get; init; } = [];

    // Only in the manifest next to the zip
    public string? Zip { get; init; }
    public long? Size { get; init; }
    public string? Sha256 { get; init; }

    public static StackManifest? Read(string path)
    {
        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static StackManifest? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<StackManifest>(json, Json) is { Version.Length: > 0 } manifest ? manifest : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Compares the numbers before a prerelease suffix, 0.1.45 is newer than 0.1.9. A version that isn't a number is
    /// older than every one that is.
    /// </summary>
    public static int Compare(string? a, string? b) => Number(a).CompareTo(Number(b));

    private static Version Number(string? version) =>
        System.Version.TryParse(version?.Split('-', '+')[0], out var number) ? number : new Version(0, 0);

    public bool IsNewerThan(StackManifest? other) => Compare(Version, other?.Version) > 0;
}
