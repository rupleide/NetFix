using System.Diagnostics;
using System.IO;
using System.Text;

namespace NetFix.Services;

public static class ServiceDebugLog
{
    private const long MAX_LOG_BYTES = 2 * 1024 * 1024;
    private static readonly object WriteLock = new();
    private static bool _sessionHeaderWritten;

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NetFix", "logs", "services-debug.log");

    public static void Write(string category, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [T{Environment.CurrentManagedThreadId,2}] [{category,-8}] {message}";
        Debug.WriteLine(line);

        lock (WriteLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                RotateIfTooBig();

                var sb = new StringBuilder();
                if (!_sessionHeaderWritten)
                {
                    sb.AppendLine();
                    sb.AppendLine($"===== {DateTime.Now:dd.MM.yyyy HH:mm:ss} NetFix {AppVersion.Current} | {Environment.OSVersion} | PID {Environment.ProcessId} =====");
                    _sessionHeaderWritten = true;
                }
                sb.AppendLine(line);
                File.AppendAllText(LogPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ServiceDebugLog write failed: {ex.Message}");
            }
        }
    }

    private static void RotateIfTooBig()
    {
        if (!File.Exists(LogPath) || new FileInfo(LogPath).Length < MAX_LOG_BYTES) return;
        var oldPath = LogPath + ".old";
        File.Copy(LogPath, oldPath, overwrite: true);
        File.Delete(LogPath);
    }

    public static string Compact(string? text, int maxLength = 300)
    {
        if (string.IsNullOrWhiteSpace(text)) return "<пусто>";
        var oneLine = string.Join(" | ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return oneLine.Length <= maxLength ? oneLine : oneLine[..maxLength] + "…";
    }
}
