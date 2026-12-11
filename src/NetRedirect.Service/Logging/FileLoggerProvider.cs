
using System.Text;
using Microsoft.Extensions.Logging;

namespace NetRedirect.Service.Logging;

public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _logDirectory;
    private readonly object _lock = new();
    private bool _disposed;

    public FileLoggerProvider(string logDirectory)
    {
        _logDirectory = logDirectory;
        Directory.CreateDirectory(_logDirectory);
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(categoryName, this);
    }

    internal void Write(
        string category,
        LogLevel level,
        string message,
        Exception? exception)
    {
        if (_disposed)
            return;

        var fileName = $"netredirect-{DateTime.Now:yyyy-MM-dd}.log";
        var path = Path.Combine(_logDirectory, fileName);

        var entry =
            $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] " +
            $"[{level}] [{category}] {message}";

        if (exception is not null)
            entry += Environment.NewLine + exception;

        lock (_lock)
        {
            if (!_disposed)
            {
                File.AppendAllText(
                    path,
                    entry + Environment.NewLine,
                    new UTF8Encoding(false));
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }
    }

    private sealed class FileLogger(
        string category,
        FileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            provider.Write(
                category,
                logLevel,
                formatter(state, exception),
                exception);
        }
    }
}
