using KidsPc.Core;
using Microsoft.Extensions.Logging;

namespace KidsPc.Web;

/// <summary>
/// Sends the web server's warnings and errors to the service's log file. Neither it nor
/// <see cref="WebApp"/> puts a request's body or headers in them.
/// </summary>
internal sealed class PageLog(TimeProvider clock, LogFile log) : ILoggerProvider, ILogger
{
    private readonly RepeatLog _log = new(clock, log);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and not LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
            _log.Write($"Control page: {formatter(state, exception)}{(exception is null ? "" : $" {exception}")}");
    }

    public void Dispose()
    {
    }
}
