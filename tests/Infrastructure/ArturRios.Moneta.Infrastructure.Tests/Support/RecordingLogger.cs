using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Tests.Support;

/// <summary>A logger that keeps every rendered message, so a test can show what was, and was not, written.</summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public string All => string.Join(Environment.NewLine, Entries.Select(entry => entry.Message));

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception) + (exception is null ? string.Empty : " " + exception)));
}
