using System.IO;
using System.Linq;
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
        var dangerous = new List<string>();
        if (!File.Exists(batPath))
            return dangerous;

        var content = File.ReadAllText(batPath);
        var patterns = new[]
        {
            "powershell", "curl", "wget", "certutil",
            "reg add", "schtasks", "net user",
            "http://", "https://", "ftp://"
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

            BackupService.CreateLightIfChanged("Перед применением hosts-модов");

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
                    currentLines.Add($"# [{mod.Name}]");
                    var listFile = ModScanner.FindListFile(mod);
                    if (listFile != null && File.Exists(listFile))
                    {
                        var lines = File.ReadAllLines(listFile);
                        foreach (var line in lines)
                        {
                            var trimmed = line.Trim();
                            if (trimmed.Length > 0)
                            {
                                currentLines.Add(trimmed);
                            }
                        }
                    }
                }

                currentLines.Add("# --- NETFIX HOSTS MODS END ---");
            }

            File.WriteAllLines(hostsPath, currentLines);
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

    private static void RemoveHostsModBlocks(List<string> lines)
    {
        while (true)
        {
            int start = lines.FindIndex(l => l.Contains(HostsModsStart));
            if (start < 0) break;
            int end = lines.FindIndex(start, l => l.Contains(HostsModsEnd));
            int stop = end >= 0 ? end : lines.Count - 1;
            lines.RemoveRange(start, stop - start + 1);
            while (start > 0 && start <= lines.Count && string.IsNullOrWhiteSpace(lines[start - 1])
                   && (start == lines.Count || string.IsNullOrWhiteSpace(lines[start])))
            {
                lines.RemoveAt(start - 1);
                start--;
            }
        }
        lines.RemoveAll(l => l.Contains(HostsModsEnd));
    }
}
