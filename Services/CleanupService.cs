using System.Diagnostics;
using System.IO;

namespace NetFix.Services;

public static class CleanupService
{
    public const string BasicArgument = "--cleanup";
    public const string FullArgument = "--cleanup-all";
    private const string TaskName = "NetFix";
    private const string LogCategory = "cleanup";

    private static readonly (string Start, string End)[] HostsBlocks =
    [
        ("# --- NETFIX HOSTS MODS START ---", "# --- NETFIX HOSTS MODS END ---"),
        ("# --- NETFIX / ZAPRET HOSTS BLOCK START ---", "# --- NETFIX / ZAPRET HOSTS BLOCK END ---"),
    ];

    public static async Task RunAsync(bool full, CancellationToken cancel = default)
    {
        await TryStepAsync("задача автозапуска", () => RemoveAutostartAsync(cancel));
        if (!full) return;

        await TryStepAsync("служба Zapret", async () =>
        {
            await ZapretServiceController.RemoveServiceAsync(cancel);
            await ZapretServiceController.UnloadDriversAsync(delete: true, cancel);
        });
        await TryStepAsync("DNS", ResetDnsFromListAsync);
        await TryStepAsync("hosts", () => RemoveHostsBlocksAsync(cancel));
        await TryStepAsync("автозапуск TgWsProxy", () => Task.FromResult(TgWsProxySettingsService.RemoveOwnAutostart()));
        DeleteUserData();
        await TryStepAsync("папка Zapret", () => DeleteZapretFolderAsync(cancel));
    }

    private static async Task DeleteZapretFolderAsync(CancellationToken cancel)
    {
        foreach (string name in (string[])["winws", "winws2", "TgWsProxy"])
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(cancel).WaitAsync(TimeSpan.FromSeconds(5), cancel);
                }
            }
        }
        if (Directory.Exists(ZapretPaths.RootV1)) Directory.Delete(ZapretPaths.RootV1, recursive: true);
    }

    private static async Task TryStepAsync(string step, Func<Task> action)
    {
        try
        {
            await action();
            ServiceDebugLog.Write(LogCategory, $"Готово: {step}");
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write(LogCategory, $"Не удалось убрать «{step}»: {ex.Message}");
        }
    }

    private static async Task RemoveAutostartAsync(CancellationToken cancel)
    {
        using var process = Process.Start(new ProcessStartInfo("schtasks.exe", $"/delete /tn \"{TaskName}\" /f")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (process is not null) await process.WaitForExitAsync(cancel);

        using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
        runKey?.DeleteValue(TaskName, false);
    }

    private static async Task ResetDnsFromListAsync()
    {
        var (isDhcp, current) = DnsManagerService.GetPhysicalDnsSettings();
        if (isDhcp) return;

        var known = DnsManagerService.GetAllServers(SettingsService.Load()).Select(s => s.Primary).Where(a => a.Length > 0 && a != "dhcp").ToHashSet();
        if (current.Any(known.Contains)) await DnsManagerService.SetDnsServerAsync("dhcp", "");
    }

    private static async Task RemoveHostsBlocksAsync(CancellationToken cancel)
    {
        string path = ZapretOptionsService.GetSystemHostsPath();
        if (!File.Exists(path)) return;

        var lines = (await File.ReadAllLinesAsync(path, cancel)).ToList();
        int before = lines.Count;
        foreach (var (start, end) in HostsBlocks)
        {
            while (true)
            {
                int from = lines.FindIndex(l => l.Contains(start, StringComparison.Ordinal));
                if (from < 0) break;
                int to = lines.FindIndex(from, l => l.Contains(end, StringComparison.Ordinal));
                if (to < 0) break;
                lines.RemoveRange(from, to - from + 1);
            }
        }
        if (lines.Count == before) return;

        await File.WriteAllLinesAsync(path, lines, cancel);
        ZapretOptionsService.FlushDnsCache();
    }

    private static void DeleteUserData()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix");
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write(LogCategory, $"Не удалось удалить данные NetFix: {ex.Message}");
        }
    }
}
