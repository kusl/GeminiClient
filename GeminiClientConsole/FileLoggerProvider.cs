using System.Globalization;
using System.Text;
using GeminiClient;
using Microsoft.Extensions.Logging;

namespace GeminiClientConsole;

public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly StreamWriter? _writer;
    private readonly Lock _gate = new();
    private readonly LogLevel _minLevel;
    private bool _disposed;

    public string? FilePath { get; }

    public FileLoggerProvider(string? directory = null, LogLevel minLevel = LogLevel.Information)
    {
        _minLevel = minLevel;

        try
        {
            string target = directory ?? AppPaths.LogDirectory();
            Directory.CreateDirectory(target);
            FilePath = Path.Combine(
                target,
                string.Create(CultureInfo.InvariantCulture, $"diagnostics_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log"));
            _writer = new StreamWriter(FilePath, append: true, Encoding.UTF8) { AutoFlush = true };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Warning: could not initialise diagnostics log: {ex.Message}");
            _writer = null;
            FilePath = null;
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal bool IsEnabled(LogLevel level) => _writer is not null && level >= _minLevel && level != LogLevel.None;

    internal void Write(string line)
    {
        if (_writer is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _writer.WriteLine(line);
            }
            catch (Exception)
            {
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                _writer?.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!provider.IsEnabled(logLevel))
            {
                return;
            }

            StringBuilder builder = new();
            builder.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append("] ");
            builder.Append(logLevel.ToString().ToUpperInvariant()).Append(' ');
            builder.Append(category).Append(" — ").Append(formatter(state, exception));

            if (exception is not null)
            {
                builder.AppendLine();
                builder.Append(exception);
            }

            provider.Write(builder.ToString());
        }
    }
}
