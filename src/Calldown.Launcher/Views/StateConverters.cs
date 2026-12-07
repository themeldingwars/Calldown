using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Calldown.Launcher.Server;

namespace Calldown.Launcher.Views;

public static class StateConverters
{
    public static readonly IValueConverter Glyph = new FuncValueConverter<PartState, string>(state =>
        state switch
        {
            PartState.Ready => "✓",
            PartState.Starting => "◐",
            PartState.Failed => "✕",
            _ => "○",
        }
    );

    public static readonly IValueConverter Brush = new FuncValueConverter<PartState, IBrush>(state =>
        state switch
        {
            PartState.Ready => new SolidColorBrush(Color.Parse("#5FB878")),
            PartState.Starting => new SolidColorBrush(Color.Parse("#E0B04C")),
            PartState.Failed => new SolidColorBrush(Color.Parse("#E05A4C")),
            _ => new SolidColorBrush(Color.Parse("#6B7380")),
        }
    );

    public static readonly IValueConverter Upper = new FuncValueConverter<string, string>(text => text?.ToUpperInvariant() ?? "");

    public static readonly IValueConverter UnderTheHood =
        new FuncValueConverter<bool, string>(open => open ? "▾ Under the Hood" : "▸ Under the Hood");

    public static readonly IValueConverter ServerBrush = new FuncValueConverter<string, IBrush>(text =>
        text switch
        {
            "running" => new SolidColorBrush(Color.Parse("#5FB878")),
            "starting" or "setting up" => new SolidColorBrush(Color.Parse("#E0B04C")),
            _ when text?.StartsWith("updating", StringComparison.Ordinal) == true => new SolidColorBrush(Color.Parse("#E0B04C")),
            "failed" => new SolidColorBrush(Color.Parse("#E05A4C")),
            _ => new SolidColorBrush(Color.Parse("#6B7380")),
        }
    );
}
