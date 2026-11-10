namespace Calldown.Launcher;

// The window sets this to its dispatcher, headless runs change state on whatever thread they're on
public static class Ui
{
    public static Action<Action> Post { get; set; } = action => action();

    public static void Run(Action action) => Post(action);
}
