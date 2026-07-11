using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Spectre.Console;

namespace Accellware.ApiLoadTest.Infrastructure;

public static class TestLogger
{
    // 0 = Default (WARNING or ERROR), 1 = -v (INFO), 2 = -vv (DEBUG), 3 = -vvv (TRACE)
    public static int VerbosityLevel { get; private set; } = 0;
    public static string? LogFilePath { get; private set; }
    public static string? AppLogFilePath { get; private set; }
    public static bool IsDashboardActive { get; set; } = false;

    private static Channel<string>? _rawChannel;
    private static Channel<string>? _appChannel;
    private static Task? _rawWriterTask;
    private static Task? _appWriterTask;

    public static void Initialize(string logFilePath, int verbosityLevel, string? appLogFilePath = null)
    {
        VerbosityLevel = Math.Clamp(verbosityLevel, 0, 3);
        LogFilePath = logFilePath;
        AppLogFilePath = string.IsNullOrWhiteSpace(appLogFilePath)
            ? Path.Combine(Path.GetTempPath(), $"app-log-{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.log")
            : appLogFilePath;

        var rawDir = Path.GetDirectoryName(LogFilePath);
        if (!string.IsNullOrEmpty(rawDir) && !Directory.Exists(rawDir))
        {
            Directory.CreateDirectory(rawDir);
        }

        var appDir = Path.GetDirectoryName(AppLogFilePath);
        if (!string.IsNullOrEmpty(appDir) && !Directory.Exists(appDir))
        {
            Directory.CreateDirectory(appDir);
        }

        // High-capacity bounded channel for raw logs that drops oldest if overwhelmed by extreme TRACE rps
        _rawChannel = Channel.CreateBounded<string>(new BoundedChannelOptions(100_000)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });

        // Bounded channel for app logs specifically for finding and fixing issues besides raw request traces
        _appChannel = Channel.CreateBounded<string>(new BoundedChannelOptions(50_000)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });

        _rawWriterTask = Task.Run(() => ProcessLogQueueAsync(_rawChannel, LogFilePath));
        _appWriterTask = Task.Run(() => ProcessLogQueueAsync(_appChannel, AppLogFilePath));
    }

    public static string GetVerbosityName(int level) => level switch
    {
        1 => "Verbose (-v | INFO)",
        2 => "Very Verbose (-vv | DEBUG)",
        3 => "Insanely Verbose (-vvv | TRACE)",
        _ => "Default ((none) | WARNING/ERROR)"
    };

    public static void LogTrace(string message) => Log(3, "TRACE", message, "dim white");
    public static void LogDebug(string message) => Log(2, "DEBUG", message, "bold cyan");
    public static void LogInfo(string message) => Log(1, "INFO", message, "bold green");
    public static void LogWarning(string message) => Log(0, "WARNING", message, "bold yellow");
    public static void LogError(string message) => Log(0, "ERROR", message, "bold red");

    public static void LogAppTrace(string message)
    {
        string timestamp = DateTimeOffset.UtcNow.ToString("O");
        string formattedMessage = $"[{timestamp}] [APP-TRACE] {message}";
        _appChannel?.Writer.TryWrite(formattedMessage);
        if (VerbosityLevel >= 3)
        {
            _rawChannel?.Writer.TryWrite(formattedMessage);
        }
    }

    public static void LogAppException(string context, Exception ex)
    {
        string timestamp = DateTimeOffset.UtcNow.ToString("O");
        string formattedMessage = $"[{timestamp}] [APP-EXCEPTION] {context}\n[{ex.GetType().FullName}] {ex.Message}\nStackTrace:\n{ex.StackTrace}";

        // Always write rich exception diagnostics to app.log
        _appChannel?.Writer.TryWrite(formattedMessage);

        // Also route summary to normal LogError for console / raw log
        LogError($"{context}: {ex.Message} (See app.log for full stack trace)");
    }

    private static void Log(int minVerbosity, string levelName, string message, string ansiStyle)
    {
        string timestamp = DateTimeOffset.UtcNow.ToString("O");
        string formattedMessage = $"[{timestamp}] [{levelName}] {message}";

        // 1. Always write non-TRACE application diagnostic logs (INFO, DEBUG, WARNING, ERROR) to app.log
        if (levelName != "TRACE")
        {
            _appChannel?.Writer.TryWrite(formattedMessage);
        }

        // 2. Check if message meets console / raw log verbosity requirements
        if (VerbosityLevel < minVerbosity) return;

        // 3. Queue for raw log disk write
        if (_rawChannel != null)
        {
            _rawChannel.Writer.TryWrite(formattedMessage);
        }

        // 4. Write to console if live dashboard is not active
        if (!IsDashboardActive)
        {
            try
            {
                if (AnsiConsole.Profile.Capabilities.Ansi)
                {
                    AnsiConsole.MarkupLine($"[{ansiStyle}][[{levelName}]][/] {Markup.Escape(message)}");
                }
                else
                {
                    Console.WriteLine($"[{levelName}] {message}");
                }
            }
            catch
            {
                Console.WriteLine($"[{levelName}] {message}");
            }
        }
    }

    private static async Task ProcessLogQueueAsync(Channel<string>? channel, string path)
    {
        if (channel == null || string.IsNullOrEmpty(path)) return;

        try
        {
            await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 65536, FileOptions.Asynchronous);
            await using var writer = new StreamWriter(stream, Encoding.UTF8);

            int unflushCount = 0;
            long lastFlush = Stopwatch.GetTimestamp();

            await foreach (var msg in channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await writer.WriteLineAsync(msg).ConfigureAwait(false);
                unflushCount++;

                long now = Stopwatch.GetTimestamp();
                if (unflushCount >= 500 || Stopwatch.GetElapsedTime(lastFlush, now).TotalSeconds >= 2.0)
                {
                    await writer.FlushAsync().ConfigureAwait(false);
                    unflushCount = 0;
                    lastFlush = now;
                }
            }

            await writer.FlushAsync().ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                Console.Error.WriteLine($"[LOG-ERROR] Background writer failed for {path}: {ex.Message}");
            }
            catch { }
        }
    }

    public static async Task CompleteAndDrainAsync()
    {
        if (_rawChannel != null)
        {
            _rawChannel.Writer.TryComplete();
        }
        if (_appChannel != null)
        {
            _appChannel.Writer.TryComplete();
        }

        var tasks = new List<Task>();
        if (_rawWriterTask != null) tasks.Add(_rawWriterTask);
        if (_appWriterTask != null) tasks.Add(_appWriterTask);

        if (tasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore timeout on final log drain
            }
        }
    }
}
