using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Calldown.Launcher.ViewModels;

namespace Calldown.Launcher.Views;

public sealed partial class MainWindow : Window
{
    private bool _closing;
    private bool _stopped;

    /// <summary>
    /// The original launcher's banners without text, one is picked at random on every start.
    /// </summary>
    public static IReadOnlyList<Uri> Banners { get; } =
        AssetLoader.GetAssets(new Uri("avares://Calldown/Assets/Banners/"), null).OrderBy(b => b.ToString()).ToList();

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        ShowBanner(Banners[Random.Shared.Next(Banners.Count)]);
    }

    public void ShowBanner(Uri banner)
    {
        using var stream = AssetLoader.Open(banner);
        this.FindControl<Image>("Banner")!.Source = new Bitmap(stream);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm)
        {
            vm.PickFolder = PickFolderAsync;
            vm.CopyText = async text =>
            {
                if (Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(text);
                }
            };
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_stopped || DataContext is not MainViewModel vm)
        {
            return;
        }

        // Stopping halfway would leave a partial copy in the new folder, which a second try then refuses
        if (vm.Moving)
        {
            e.Cancel = true;
            vm.SettingsMessage = "Close Calldown again once the files are moved";
            return;
        }

        // Stops the server and the database first, the job object only catches what's left. Another close while
        // that runs would kill the database halfway through its shutdown, so it waits for the first one.
        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        Title = "Calldown - stopping the server";
        this.FindControl<Border>("Stopping")!.IsVisible = true;
        try
        {
            await vm.ShutdownAsync();
        }
        finally
        {
            _stopped = true;
            Close();
        }
    }

    private void OnFramePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
