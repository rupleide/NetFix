using System.IO;
using System.Linq;
using System.Text;
using NetFix.Models;

namespace NetFix.Services.Mods;

public static class ModActivator
{
    private static string ZapretDir => ZapretPaths.ActiveRoot;

    public static (bool Success, string? Error) ApplyListModsToAll(List<ModEntry> allListMods)
    {
        string? firstError = null;
        foreach (int generation in new[] { ZapretPaths.GenerationV1, ZapretPaths.GenerationV2 })
        {
            if (!Directory.Exists(ZapretPaths.RootFor(generation))) continue;
            var (ok, error) = ApplyListMods(allListMods, generation);
            if (!ok) firstError ??= error;
        }
        return (firstError is null, firstError);
    }

    public static (bool Success, string? Error) ApplyListMods(List<ModEntry> allListMods, int? generation = null)
    {
        lock (ListsWriteLock) return ApplyListModsLocked(allListMods, generation);
    }

    private static (bool Success, string? Error) ApplyListModsLocked(List<ModEntry> allListMods, int? generation)
    {
        string root = ZapretPaths.RootFor(generation ?? ZapretPaths.Active);
        try
        {
            var byTarget = allListMods
                .Where(m => m.Type == ModType.List)
                .GroupBy(m => ResolveTargetFile(m.TargetFile, root))
                .ToList();

            if (byTarget.Count == 0)
                return (true, null);

            foreach (var group in byTarget)
            {
                var targetPath = group.Key;
                if (targetPath is null) continue;

                var known = new List<IReadOnlyList<string>>();
                var active = new List<IReadOnlyList<string>>();
                foreach (var mod in group)
                {
                    IReadOnlyList<string> domains = [.. ReadModDomains(mod).OrderBy(d => d)];
                    known.Add(domains);
                    if (mod.IsActive) active.Add(domains);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                var currentLines = File.Exists(targetPath)
                    ? File.ReadAllLines(targetPath)
                    : [];

                var placeholder = Path.GetFileName(targetPath).StartsWith("ipset", StringComparison.OrdinalIgnoreCase)
                    ? "203.0.113.113/32"
                    : "domain.example.abc";
                var result = ListModBlock.Compose(currentLines, known, active, placeholder);

                File.WriteAllLines(targetPath, result);
            }

            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка применения списков доменов: {ex.Message}");
        }
    }

    private static HashSet<string> ReadModDomains(ModEntry mod)
    {
        var listFile = ModScanner.FindListFile(mod);
        if (listFile is null)
            return [];

        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(listFile))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#'))
                domains.Add(trimmed);
        }

        return domains;
    }

    private static string? ResolveTargetFile(string? targetFile, string root)
    {
        var listsDir = Path.GetFullPath(Path.Combine(root, "lists"));
        var name = Path.GetFileName(targetFile ?? "");
        if (string.IsNullOrEmpty(name) || !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            name = "list-general.txt";

        var fullPath = Path.GetFullPath(Path.Combine(listsDir, name));
        return fullPath.StartsWith(listsDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : Path.Combine(listsDir, "list-general.txt");
    }

    public static List<string> AnalyzeBatFile(string batPath)
    {
        if (!File.Exists(batPath)) return [];
        return AnalyzeBatContents(File.ReadAllText(batPath));
    }

    public static List<string> AnalyzeBatContents(string content)
    {
        var dangerous = new List<string>();
        var patterns = new[]
        {
            "powershell", "pwsh", "curl", "wget", "certutil",
            "reg", "schtasks", "sc", "net", "regsvr32", "rundll32", "mshta",
            "wmic", "bitsadmin", "taskkill", "takeown", "icacls",
            "del", "erase", "rd", "rmdir", "xcopy", "robocopy", "copy", "move",
            "format", "diskpart", "bcdedit", "shutdown", "Invoke",
            "http://", "https://", "ftp://", @"\\", @"C:\"
        };

        foreach (var pattern in patterns)
        {
            if (content.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                dangerous.Add(pattern);
        }

        return dangerous;
    }

    public static string GetSystemHostsPath()
    {
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
        {
            var windir = Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows";
            return Path.Combine(windir, @"Sysnative\drivers\etc\hosts");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
    }

    private static readonly object HostsWriteLock = new();
    private static readonly object ListsWriteLock = new();

    public static (bool Success, string? Error) ApplyHostsMods(List<ModEntry> allHostsMods)
    {
        lock (HostsWriteLock) return ApplyHostsModsLocked(allHostsMods);
    }

    private static (bool Success, string? Error) ApplyHostsModsLocked(List<ModEntry> allHostsMods)
    {
        try
        {
            var hostsPath = GetSystemHostsPath();
            if (!File.Exists(hostsPath))
            {
                return (false, "Системный файл hosts не найден.");
            }

            if (BackupService.CreateLightIfChanged("Перед применением hosts-модов") is null)
                return (false, "Не удалось создать резервную копию hosts; изменения не применены.");

            var currentLines = File.ReadAllLines(hostsPath).ToList();

            RemoveHostsModBlocks(currentLines);

            var activeHosts = allHostsMods.Where(m => m.Type == ModType.Hosts && m.IsActive).ToList();

            if (activeHosts.Count > 0)
            {
                while (currentLines.Count > 0 && string.IsNullOrWhiteSpace(currentLines[^1]))
                {
                    currentLines.RemoveAt(currentLines.Count - 1);
                }

                currentLines.Add("");
                currentLines.Add("# --- NETFIX HOSTS MODS START ---");

                foreach (var mod in activeHosts)
                {
                    currentLines.Add($"# [{SingleLine(mod.Name)}]");
                    var listFile = ModScanner.FindListFile(mod);
                    if (listFile != null && File.Exists(listFile))
                    {
                        var lines = File.ReadAllLines(listFile);
                        foreach (var line in lines)
                        {
                            var trimmed = line.Trim();
                            if (trimmed.Length > 0 && HostsFileValidator.IsValidLine(trimmed))
                                currentLines.Add(trimmed);
                        }
                    }
                }

                currentLines.Add("# --- NETFIX HOSTS MODS END ---");
            }

            WriteAllLinesAtomic(hostsPath, currentLines);
            ZapretOptionsService.FlushDnsCache();
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка применения hosts модов: {ex.Message}");
        }
    }

    private const string HostsModsStart = "# --- NETFIX HOSTS MODS START ---";
    private const string HostsModsEnd = "# --- NETFIX HOSTS MODS END ---";

    internal static void RemoveHostsModBlocks(List<string> lines)
    {
        while (true)
        {
            int start = lines.FindIndex(l => IsMarkerLine(l, HostsModsStart));
            if (start < 0) break;
            int end = lines.FindIndex(start, l => IsMarkerLine(l, HostsModsEnd));
            if (end < 0) break;
            lines.RemoveRange(start, end - start + 1);
            while (start > 0 && start <= lines.Count && string.IsNullOrWhiteSpace(lines[start - 1])
                   && (start == lines.Count || string.IsNullOrWhiteSpace(lines[start])))
            {
                lines.RemoveAt(start - 1);
                start--;
            }
        }
    }

    private static bool IsMarkerLine(string line, string marker) =>
        line.Trim().Equals(marker, StringComparison.Ordinal);

    internal static string SingleLine(string value) =>
        value.Replace("\r", " ").Replace("\n", " ").Replace("\0", "");

    internal static void WriteAllLinesAtomic(string path, List<string> lines)
    {
        var directory = Path.GetDirectoryName(path);
        var temp = Path.Combine(directory ?? ".", Path.GetFileName(path) + ".netfix-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var originalBytes = File.ReadAllBytes(path);
            bool utf8Bom = originalBytes.Length >= 3 && originalBytes[0] == 0xEF && originalBytes[1] == 0xBB && originalBytes[2] == 0xBF;
            string original = Encoding.UTF8.GetString(originalBytes);
            string newline = original.Contains("\r\n", StringComparison.Ordinal)
                ? "\r\n"
                : original.Contains('\n') ? "\n" : Environment.NewLine;

            var outputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: utf8Bom);
            File.WriteAllText(temp, string.Join(newline, lines), outputEncoding);
            File.Replace(temp, path, null, ignoreMetadataErrors: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}
