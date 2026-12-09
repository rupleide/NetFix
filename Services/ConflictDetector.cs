using System.Collections.Frozen;
using System.Diagnostics;
using System.IO;

namespace NetFix.Services;

public static class ConflictDetector
{
    private static readonly FrozenDictionary<string, string> KnownConflicts =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["goodbyedpi"] = "GoodbyeDPI",
            ["ciadpi"] = "ByeDPI",
            ["spoofdpi"] = "SpoofDPI",
            ["ExitLag"] = "ExitLag",
            ["NoPing"] = "NoPing",
            ["wtfast"] = "WTFast",
            ["v2rayN"] = "v2rayN",
            ["nekoray"] = "NekoRay",
            ["nekobox"] = "NekoBox",
            ["Throne"] = "Throne",
            ["Hiddify"] = "Hiddify",
            ["HiddifyCli"] = "Hiddify",
            ["Happ"] = "Happ",
            ["AmneziaVPN"] = "AmneziaVPN",
            ["Outline"] = "Outline",
            ["clash-verge"] = "Clash Verge",
            ["verge-mihomo"] = "Clash Verge",
            ["mihomo"] = "Mihomo (Clash)"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Find(string? zapretPath, string? tgWsPath)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        string?[] zapretFolders = [ZapretPaths.RootV1, Path.GetDirectoryName(zapretPath)];

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var name = process.ProcessName;
                if (KnownConflicts.TryGetValue(name, out var title)) found.Add(title);
                else if (name.Equals("winws", StringComparison.OrdinalIgnoreCase) || name.Equals("winws2", StringComparison.OrdinalIgnoreCase))
                {
                    if (ForeignFolder(process, zapretFolders) is { } folder) found.Add($"другой Zapret из папки {folder}");
                }
                else if (name.Equals("TgWsProxy", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(tgWsPath))
                {
                    if (ForeignFolder(process, [Path.GetDirectoryName(tgWsPath)]) is { } folder) found.Add($"другой TgWsProxy из папки {folder}");
                }
            }
        }

        if (DiagnosticsEngine.DetectVpn(out var adapter) && adapter.Contains("warp", StringComparison.OrdinalIgnoreCase))
            found.Add("Cloudflare WARP");

        return [.. found];
    }

    private static string? ForeignFolder(Process process, string?[] ownFolders)
    {
        try
        {
            var path = process.MainModule?.FileName;
            if (path is null) return null;
            bool own = ownFolders.Any(folder => !string.IsNullOrEmpty(folder)
                && path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            return own ? null : Path.GetDirectoryName(path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"ConflictDetector: путь процесса {process.Id} недоступен: {ex.Message}");
            return null;
        }
    }
}
