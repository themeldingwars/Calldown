using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Calldown.Launcher.ViewModels;

/// <summary>
/// One folder under Calldown's data folder, with its size for the settings page.
/// </summary>
public sealed partial class DataFolder(string name, string detail, string path) : ObservableObject
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string Path { get; } = path;

    [ObservableProperty]
    private string _size = "…";

    public long Bytes { get; private set; }

    public async Task MeasureAsync()
    {
        Bytes = await Task.Run(() => SizeOf(Path));
        Size = Format(Bytes);
    }

    [RelayCommand]
    private void Open() => OpenFolder(Path);

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    // Files Postgres or a server part holds open still count, a folder that vanishes halfway is just smaller
    public static long SizeOf(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            try
            {
                total += file.Length;
            }
            catch (IOException)
            {
            }
        }

        return total;
    }

    public static string Format(long bytes) =>
        bytes switch
        {
            >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
            >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
            >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
            _ => $"{bytes} B",
        };
}
