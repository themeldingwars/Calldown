namespace Calldown.Launcher;

public static class Paths
{
    // CALLDOWN_PACKAGE_ROOT points a launcher run from source at a package folder built by package.ps1
    public static string PackageRoot { get; } =
        Environment.GetEnvironmentVariable("CALLDOWN_PACKAGE_ROOT") is { Length: > 0 } root
            ? Path.GetFullPath(root)
            : AppContext.BaseDirectory;

    public static string PackageServerDir => Path.Combine(PackageRoot, "server");

    // An installed server update, otherwise the package's own
    public static string ServerDir => Server.ServerStacks.ActiveDir ?? PackageServerDir;
    public static string PostgresBin => Path.Combine(PackageRoot, "postgres", "bin");

    public static string HomeDir { get; } =
        Environment.GetEnvironmentVariable("CALLDOWN_DATA") is { Length: > 0 } data
            ? Path.GetFullPath(data)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Calldown");

    public static string SettingsFile => Path.Combine(HomeDir, "settings.json");

    public static string DataDir { get; private set; } = HomeDir;

    public static void UseDataDir(string? path) => DataDir = path is { Length: > 0 } ? Path.GetFullPath(path) : HomeDir;

    public static string DbDir => Path.Combine(DataDir, "db");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string CertsDir => Path.Combine(DataDir, "certs");
    public static string StreamingAssetsDir => Path.Combine(DataDir, "streaming-assets");

    // Shared with the AppHost as long as the files weren't moved, both build the same cache
    public static string CollisionDir => Path.Combine(DataDir, "collision", "1962");

    public static string App(string name) => Path.Combine(ServerDir, name);
}
