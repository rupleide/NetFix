using System.IO;

namespace NetFix.Services;

internal static class ProcessSafety
{
    public static bool IsSameFilePath(string? actualPath, string expectedPath)
    {
        if (string.IsNullOrWhiteSpace(actualPath) || string.IsNullOrWhiteSpace(expectedPath)) return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(actualPath),
                Path.GetFullPath(expectedPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsProcessAtPath(System.Diagnostics.Process process, string expectedPath)
    {
        try
        {
            return IsSameFilePath(process.MainModule?.FileName, expectedPath);
        }
        catch
        {
            // AccessDenied / exited process / protected process: don't kill unknown processes.
            return false;
        }
    }

    public static string? TryGetProcessPath(System.Diagnostics.Process process)
    {
        try { return process.MainModule?.FileName; }
        catch { return null; }
    }
}
