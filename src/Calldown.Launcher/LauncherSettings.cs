using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Calldown.Launcher;

public sealed class PortSettings
{
    public int WebApi { get; set; } = 5001;
    public int InternalApi { get; set; } = 5201;
    public int Matrix { get; set; } = 25000;
    public int GameServer { get; set; } = 25001;
    public int MatrixHealth { get; set; } = 25080;
    public int GameServerHealth { get; set; } = 25081;
}

public sealed class LauncherSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string? FirefallPath { get; set; }

    // Calldown's files, when they were moved away from next to this file
    public string? DataPath { get; set; }

    // The first start only gets the client ready, the server's database and world are built on its own first start
    public bool SetupDone { get; set; }
    public bool ServerSetUp { get; set; }
    public int ZoneId { get; set; } = 448;
    public string PreloadZones { get; set; } = "1030";
    public string Collision { get; set; } = "zone+assets";
    public PortSettings Ports { get; set; } = new();

    // Where server updates come from, a fork's repository for its own releases
    public string ReleaseSource { get; set; } = "themeldingwars/Calldown";

    // The version that last showed WHAT'S NEW and its changelog, a newer version with another changelog gets the dot
    public string? ChangelogShownVersion { get; set; }
    public string? ChangelogShownHash { get; set; }

    // The account the launcher made, the client logs in with it on Play
    public string? AccountEmail { get; set; }

    // DPAPI for the current user, so the file alone doesn't give the database or the account away
    public string? PostgresPassword { get; set; }
    public string? CertificatePassword { get; set; }
    public string? AccountPassword { get; set; }

    [JsonIgnore]
    public string OperatorHost => $"https://localhost:{Ports.WebApi}";

    public static LauncherSettings Load()
    {
        var settings = Read();
        Paths.UseDataDir(settings.DataPath);
        return settings;
    }

    private static LauncherSettings Read()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
            {
                return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(Paths.SettingsFile), Json) ?? new();
            }
        }
        catch (JsonException)
        {
            File.Copy(Paths.SettingsFile, Paths.SettingsFile + ".broken", overwrite: true);
        }

        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Paths.HomeDir);
        File.WriteAllText(Paths.SettingsFile, JsonSerializer.Serialize(this, Json));
    }

    public string Secret(Func<LauncherSettings, string?> get, Action<LauncherSettings, string> set)
    {
        if (get(this) is { Length: > 0 } stored)
        {
            try
            {
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)
                );
            }
            catch (CryptographicException)
            {
                // Protected by another Windows user, a new secret means a new database or certificate
            }
        }

        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        set(this, Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser)
        ));
        Save();
        return secret;
    }
}
