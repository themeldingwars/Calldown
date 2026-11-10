using Microsoft.Extensions.Logging;

namespace Calldown.Launcher;

// Logs what Calldown.Core does to the client into logs\launcher.log
public sealed class FileLogger : ILogger
{
    private static readonly Lock Gate = new();

    public static FileLogger Instance { get; } = new();

    public static string File => Path.Combine(Paths.LogsDir, "launcher.log");

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {logLevel,-11} {formatter(state, exception)}";
        if (exception is not null)
        {
            line += Environment.NewLine + exception;
        }

        lock (Gate)
        {
            Directory.CreateDirectory(Paths.LogsDir);
            System.IO.File.AppendAllText(File, line + Environment.NewLine);
        }
    }
}
