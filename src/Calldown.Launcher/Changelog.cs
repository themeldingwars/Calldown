using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Calldown.Launcher;

public sealed partial class ChangelogItem(string text, string? reference, string? url)
{
    public string Text { get; } = text;
    public string? Reference { get; } = reference;
    public string? Url { get; } = url;

    [RelayCommand]
    private void Open()
    {
        if (Url is not null)
        {
            Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
        }
    }
}

public sealed record ChangelogSection(string Name, IReadOnlyList<ChangelogItem> Items);

public sealed partial class ChangelogRelease(
    string title,
    string date,
    string headsUp,
    string summary,
    IReadOnlyList<ChangelogSection> sections,
    IReadOnlyList<ChangelogSection> underTheHood
) : ObservableObject
{
    public string Title { get; } = title;
    public string Date { get; } = date;
    public string HeadsUp { get; } = headsUp;
    public string Summary { get; } = summary;
    public IReadOnlyList<ChangelogSection> Sections { get; } = sections;
    public IReadOnlyList<ChangelogSection> UnderTheHood { get; } = underTheHood;

    public bool HasHeadsUp => HeadsUp.Length > 0;
    public bool HasSummary => Summary.Length > 0;
    public bool HasUnderTheHood => UnderTheHood.Count > 0;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _showUnderTheHood;

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private void ToggleUnderTheHood() => ShowUnderTheHood = !ShowUnderTheHood;
}

/// <summary>
/// Reads CHANGELOG.md, which the launcher carries from the commit it was built from.
/// </summary>
public static partial class Changelog
{
    private static readonly Dictionary<string, string> Repositories = new()
    {
        [""] = "Calldown",
        ["PIN"] = "PIN",
        ["RIN"] = "RIN.WebAPI",
        ["SDBrowser"] = "SDBrowser",
    };

    // For developers, folded under "Under the Hood" so players see what they notice first
    private static readonly HashSet<string> Internal = new(StringComparer.OrdinalIgnoreCase)
    {
        "Server",
        "Build and Infrastructure",
    };

    public static string Text { get; } = Read();

    /// <summary>
    /// Tells whether the file changed between two builds, every commit is a version but few touch the changelog.
    /// </summary>
    public static string Hash { get; } =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ReplaceLineEndings("\n"))))[..16];

    public static IReadOnlyList<ChangelogRelease> Load() => Parse(Text);

    private static string Read()
    {
        using var stream = typeof(Changelog).Assembly.GetManifestResourceStream("CHANGELOG.md");
        return stream is null ? "" : new StreamReader(stream).ReadToEnd();
    }

    public static IReadOnlyList<ChangelogRelease> Parse(string markdown)
    {
        var releases = new List<ChangelogRelease>();
        string? heading = null;
        var summary = new List<string>();
        var headsUp = new List<string>();
        var sections = new List<(string Name, List<string> Items)>();

        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var items = sections.Count > 0 ? sections[^1].Items : null;
            if (line.StartsWith("## "))
            {
                Finish();
                heading = line[3..].Trim();
            }
            else if (heading is null)
            {
                // The file's own introduction
            }
            else if (line.StartsWith("### "))
            {
                sections.Add((line[4..].Trim(), []));
            }
            else if (line.StartsWith("- ") && items is not null)
            {
                items.Add(line[2..].Trim());
            }
            else if (line.StartsWith("  ") && items is { Count: > 0 })
            {
                // A bullet that wrapped
                items[^1] += " " + line.Trim();
            }
            else if (items is null && line.StartsWith('>'))
            {
                headsUp.Add(line.TrimStart('>').Trim());
            }
            else if (items is null && line.Trim().Length > 0)
            {
                summary.Add(line.Trim());
            }
        }

        Finish();
        if (releases.Count > 0)
        {
            releases[0].IsExpanded = true;
        }

        return releases;

        void Finish()
        {
            var filled = sections.Where(s => s.Items.Count > 0)
                .Select(s => new ChangelogSection(s.Name, [.. s.Items.Select(Item)]))
                .ToList();
            if (heading is not null && (filled.Count > 0 || summary.Count > 0 || headsUp.Count > 0))
            {
                var (title, date) = Heading(heading);
                var note = HeadsUpLabel().Replace(string.Join(' ', headsUp), "");
                releases.Add(new ChangelogRelease(
                    title,
                    date,
                    Plain(note),
                    Plain(string.Join(' ', summary)),
                    [.. filled.Where(f => !Internal.Contains(f.Name))],
                    [.. filled.Where(f => Internal.Contains(f.Name))]
                ));
            }

            summary.Clear();
            headsUp.Clear();
            sections.Clear();
        }
    }

    // "1.0 - 2027-01-15", "Multiplayer preview - 2026-12-20" or just "2026-12-02"
    private static (string Title, string Date) Heading(string heading)
    {
        if (Day(heading) is { } only)
        {
            return (only, "");
        }

        var parts = heading.Split(" - ", 2);
        var name = parts[0].Trim();
        var title = name.Length > 0 && char.IsDigit(name[0]) ? $"Calldown {name}" : name;
        var date = parts.Length > 1 ? Day(parts[1]) ?? parts[1].Trim() : "";
        return (title, date);
    }

    private static string? Day(string text) =>
        DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", out var day) ? day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : null;

    private static ChangelogItem Item(string text)
    {
        var match = ReferencePattern().Match(text);
        if (!match.Success || !Repositories.TryGetValue(match.Groups["repo"].Value, out var repository))
        {
            return new ChangelogItem(Plain(text), null, null);
        }

        var repo = match.Groups["repo"].Value;
        var number = match.Groups["number"].Value;
        return new ChangelogItem(
            Plain(text[..match.Index]),
            repo.Length > 0 ? $"{repo} #{number}" : $"#{number}",
            $"https://github.com/themeldingwars/{repository}/pull/{number}"
        );
    }

    // The launcher shows plain text, backticks and emphasis would show up as they are
    private static string Plain(string text) => text.Replace("`", "").Replace("**", "").Trim();

    // The launcher labels the note itself
    [GeneratedRegex(@"^\s*\**Heads-up:?\**:?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex HeadsUpLabel();

    [GeneratedRegex(@"\s*\((?:(?<repo>[A-Za-z.]+)\s+)?#(?<number>\d+)\)\s*$")]
    private static partial Regex ReferencePattern();
}
