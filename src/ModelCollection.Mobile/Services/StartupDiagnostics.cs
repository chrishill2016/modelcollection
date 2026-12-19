using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace ModelCollection.Mobile.Services;

/// <summary>
/// Records what happens while the app starts, and any errors, so that if the first screen never appears
/// the app can show what went wrong instead of an endless loading circle.
/// </summary>
public static class StartupDiagnostics
{
    private static readonly DateTimeOffset Started = DateTimeOffset.Now;
    private static readonly ConcurrentQueue<string> Lines = new();

    public static event Action? ErrorRecorded;

    public static bool HasErrors { get; private set; }

    public static void Note(string message) => Lines.Enqueue($"+{(DateTimeOffset.Now - Started).TotalSeconds:0.0}s {message}");

    public static void Error(string source, Exception? ex, string? message = null)
    {
        HasErrors = true;
        var detail = ex is null ? message : $"{message} {ex.GetType().Name}: {ex.Message}\n{Shorten(ex.StackTrace)}{Inner(ex)}";
        Note($"ERROR [{source}] {detail}");
        ErrorRecorded?.Invoke();
    }

    public static string Report() => string.Join("\n", Lines.TakeLast(60));

    public static void HookUnhandledErrors()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Error("unhandled", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Error("task", e.Exception);
    }

    private static string Inner(Exception ex) =>
        ex.InnerException is { } inner ? $"\n  inner {inner.GetType().Name}: {inner.Message}" : "";

    private static string Shorten(string? stack) =>
        stack is null ? "" : string.Join("\n", stack.Split('\n').Take(6));
}

/// <summary>Sends warnings and errors from Blazor and the app's services to <see cref="StartupDiagnostics"/>.</summary>
public sealed class DiagnosticsLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var name = category[(category.LastIndexOf('.') + 1)..];
            if (logLevel >= LogLevel.Error)
            {
                StartupDiagnostics.Error(name, exception, formatter(state, exception));
            }
            else
            {
                StartupDiagnostics.Note($"warn [{name}] {formatter(state, exception)}{(exception is null ? "" : $" ({exception.Message})")}");
            }
        }
    }
}
