using System.Text;

namespace Kaarigar.Services;

/// <summary>
/// Minimal dependency-free file logger. Writes Warning+ (configurable) entries, including full
/// exception stack traces, to {logDirectory}/app-yyyyMMdd.log. Intended for hosts such as Plesk
/// where console/stdout output is not easily accessible. Never throws — if the log folder is not
/// writable the app keeps running and simply skips file logging.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly LogLevel _minLevel;
    private readonly object _lock = new();

    public FileLoggerProvider(string directory, LogLevel minLevel = LogLevel.Warning)
    {
        _directory = directory;
        _minLevel = minLevel;
        try { Directory.CreateDirectory(_directory); } catch { /* ignore */ }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose() { }

    private void Write(string category, LogLevel level, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("Z [").Append(level).Append("] ")
              .Append(category).Append(" — ").AppendLine(message);
            if (ex != null) sb.AppendLine(ex.ToString());
            sb.AppendLine();

            var file = Path.Combine(_directory, $"app-{DateTime.UtcNow:yyyyMMdd}.log");
            lock (_lock) File.AppendAllText(file, sb.ToString());
        }
        catch { /* logging must never break the request */ }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;
        public FileLogger(FileLoggerProvider provider, string category) { _provider = provider; _category = category; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _provider._minLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            _provider.Write(_category, logLevel, formatter(state, exception), exception);
        }
    }
}
