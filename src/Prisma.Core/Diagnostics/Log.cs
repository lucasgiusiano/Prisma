using System.Collections.Concurrent;

namespace Prisma.Core.Diagnostics;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>Logger mínimo a archivo con rotación y buffer en memoria (para adjuntar a reportes).</summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private const int TailSize = 300;

    private static readonly object Gate = new();
    private static readonly ConcurrentQueue<string> Tail = new();
    private static string? _path;

    public static LogLevel MinLevel { get; set; } = LogLevel.Info;
    public static string? FilePath => _path;

    public static void Initialize(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "prisma.log");
    }

    public static void Debug(string msg) => Write(LogLevel.Debug, msg);
    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Warn(string msg) => Write(LogLevel.Warn, msg);
    public static void Error(string msg, Exception? ex = null) =>
        Write(LogLevel.Error, ex is null ? msg : $"{msg}: {ex}");

    public static IReadOnlyList<string> GetTail(int lines = 80) => Tail.TakeLast(lines).ToList();

    private static void Write(LogLevel level, string msg)
    {
        if (level < MinLevel) return;
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level.ToString().ToUpperInvariant(),-5}] {msg}";

        Tail.Enqueue(line);
        while (Tail.Count > TailSize && Tail.TryDequeue(out _)) { }

        if (_path is null) return;
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(_path, _path + ".1", overwrite: true);
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch (IOException) { /* el log nunca debe tirar la app */ }
        }
    }
}
