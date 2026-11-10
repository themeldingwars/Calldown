using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Calldown.Launcher.Server;

/// <summary>
/// The player's own account, created through the same endpoint as the client's sign-up form, so the client can log in
/// with it right away.
/// </summary>
public static class RinAccount
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string Email(LauncherSettings settings) =>
        settings.AccountEmail ??= "player@calldown.local";

    public static string Password(LauncherSettings settings) =>
        settings.Secret(s => s.AccountPassword, (s, v) => s.AccountPassword = v);

    /// <summary>
    /// Creates the account unless RIN has it already. Returns null when it's there, otherwise what went wrong.
    /// </summary>
    public static async Task<string?> EnsureAsync(LauncherSettings settings, CancellationToken ct)
    {
        var email = Email(settings);
        var request = new
        {
            email,
            password = Password(settings),
            country = RegionInfo.CurrentRegion.TwoLetterISORegionName,
            birthday = "1990-01-01",
            referral_key = "",
            email_optin = false,
        };

        try
        {
            using var response = await Http.PostAsJsonAsync(
                $"{settings.OperatorHost}/clientapi/api/v2/accounts",
                request,
                ct
            );
            var body = await response.Content.ReadAsStringAsync(ct);

            // RIN answers {} for a new account and an object with "code" for an error
            var code = JsonDocument.Parse(body).RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;
            if (code is null || code == "ERR_ACCOUNT_EXISTS")
            {
                settings.Save();
                return null;
            }

            return $"RIN didn't create the account {email}: {body}";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return $"Couldn't reach RIN to create the account {email}: {e.Message}";
        }
    }
}
