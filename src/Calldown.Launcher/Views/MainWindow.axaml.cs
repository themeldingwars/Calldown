using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Calldown.Launcher.ViewModels;

namespace Calldown.Launcher.Views;

public sealed partial class MainWindow : Window
{
    private bool _closing;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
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
        if (_closing || DataContext is not MainViewModel vm)
        {
            return;
        }

        // Stops the server and the database first, the job object only catches what's left
        e.Cancel = true;
        _closing = true;
        Title = "Calldown - stopping the server";
        await vm.ShutdownAsync();
        Close();
    }

    private async Task<string?> PickFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Pick the Firefall folder, the one with system\\ and firefall.ini" }
        );
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
