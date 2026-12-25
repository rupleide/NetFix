using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NetFix.Services;

public static class ZapretServiceController
{
    public const string SERVICE_NAME = "zapret";
    public const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    public const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    private static readonly string[] WinwsProcessNames = ["winws", "winws2"];
    private static readonly string[] DriverServiceNames = ["WinDivert", "WinDivert14"];
    private static readonly string[] WinDivertProcessNames = ["winws", "winws2", "goodbyedpi", "zapret"];
    private static readonly Regex ScStateRegex = new(@"\b(\d)\s+(RUNNING|STOPPED|START_PENDING|STOP_PENDING|PAUSED)\b", RegexOptions.Compiled);

    public static string? LastError { get; private set; }

    static ZapretServiceController() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Process[] GetWinwsProcesses() =>
        WinwsProcessNames.SelectMany(Process.GetProcessesByName).ToArray();

    public static bool IsWinwsRunning()
    {
        foreach (var name in WinwsProcessNames)
        {
            var procs = Process.GetProcessesByName(name);
            bool found = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (found) return true;
        }
        return false;
    }

    public static bool ServiceExists(string serviceName = SERVICE_NAME)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            return key is not null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ServiceExists({serviceName}) failed: {ex.Message}");
            return false;
        }
    }

    public static async Task<string?> QueryStateAsync(string serviceName = SERVICE_NAME, CancellationToken ct = default, bool quiet = false)
    {
        var (_, output) = await RunScAsync($"query {serviceName}", ct, quiet);
        var m = ScStateRegex.Match(output);
        return m.Success ? m.Groups[2].Value : null;
    }

    public static async Task<bool> StopAsync(bool unloadDriver = false, bool keepAutostart = false, CancellationToken ct = default)
    {
        LastError = null;
        Log($"StopAsync: начало (unloadDriver={unloadDriver}, keepAutostart={keepAutostart}, serviceExists={ServiceExists()}, winws={IsWinwsRunning()})");

        await StopServiceAndWinwsAsync(keepAutostart, ct);

        if (unloadDriver)
            await UnloadDriversAsync(delete: false, ct);
        else
            await UnloadDriversIfUnusedAsync(ct);

        bool stopped = await WaitUntilAsync("winws отсутствует", () => !IsWinwsRunning(), TimeSpan.FromSeconds(3), ct);
        if (!stopped)
            LastError = "Процесс winws не завершился. Возможно, его держит другая программа обхода.";
        Log($"StopAsync: итог stopped={stopped}{(LastError is null ? "" : $", ошибка: {LastError}")}");
        return stopped;
    }

    public static async Task StopServiceAndWinwsAsync(bool keepAutostart = true, CancellationToken ct = default)
    {
        if (ServiceExists())
        {
            if (!keepAutostart)
                await RunScAsync($"config {SERVICE_NAME} start= demand", ct);

            await RunScAsync($"stop {SERVICE_NAME}", ct);
            await WaitUntilAsync("winws завершился после sc stop", () => !IsWinwsRunning(), TimeSpan.FromSeconds(5), ct);
        }
        KillWinws();
    }

    public static async Task<bool> RemoveServiceAsync(CancellationToken ct = default)
    {
        LastError = null;
        Log($"RemoveServiceAsync: начало (serviceExists={ServiceExists()}, winws={IsWinwsRunning()})");
        if (!ServiceExists())
        {
            KillWinws();
            Log("RemoveServiceAsync: службы нет, удалять нечего");
            return true;
        }

        await RunScAsync($"stop {SERVICE_NAME}", ct);
        await WaitUntilAsync("winws завершился после sc stop", () => !IsWinwsRunning(), TimeSpan.FromSeconds(5), ct);
        KillWinws();

        await RunScAsync($"delete {SERVICE_NAME}", ct);

        bool removed = await WaitUntilAsync("служба исчезла из реестра", () => !ServiceExists(), TimeSpan.FromSeconds(10), ct);
        if (!removed)
            LastError = "Служба zapret помечена на удаление, но Windows её ещё держит. Закройте окно «Службы» (services.msc) или перезагрузите ПК.";
        Log($"RemoveServiceAsync: итог removed={removed}");
        return removed;
    }

    public static async Task UnloadDriversAsync(bool delete, CancellationToken ct = default)
    {
        Log($"UnloadDriversAsync: delete={delete}");
        foreach (var driver in DriverServiceNames)
        {
            if (!ServiceExists(driver))
            {
                Log($"UnloadDriversAsync: драйвера {driver} нет");
                continue;
            }
            await RunScAsync($"stop {driver}", ct);
            if (delete)
                await RunScAsync($"delete {driver}", ct);
        }
        await Task.Delay(500, ct);
    }

    private static async Task UnloadDriversIfUnusedAsync(CancellationToken ct)
    {
        if (IsWinwsRunning()) return;

        var ownDrivers = DriverServiceNames.Where(IsDriverFromZapretFolder).ToArray();
        if (ownDrivers.Length == 0) return;

        var otherUser = await Task.Run(FindProcessUsingWinDivert, ct);
        if (otherUser is not null)
        {
            Log($"UnloadDriversIfUnusedAsync: драйвер занят процессом {otherUser}, оставляю");
            return;
        }

        foreach (var driver in ownDrivers)
            await RunScAsync($"stop {driver}", ct);
    }

    private static bool IsDriverFromZapretFolder(string driver)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{driver}");
            if (key?.GetValue("ImagePath") is not string imagePath) return false;

            var driverFile = imagePath.Trim('"').Replace(@"\??\", "");
            string?[] zapretFolders = [ZapretPaths.RootV1, Path.GetDirectoryName(SettingsService.Load().ZapretPath)];
            return zapretFolders.Any(folder => !string.IsNullOrEmpty(folder)
                && driverFile.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Log($"IsDriverFromZapretFolder({driver}) failed: {ex.Message}");
            return false;
        }
    }

    private static string? FindProcessUsingWinDivert()
    {
        foreach (var name in WinDivertProcessNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (HasWinDivertModule(process))
                        return $"{process.ProcessName} (PID {process.Id})";
                }
            }
        }
        return null;
    }

    private static bool HasWinDivertModule(Process process)
    {
        try
        {
            foreach (ProcessModule module in process.Modules)
            {
                if (module.ModuleName.StartsWith("WinDivert", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static string BootStartMode() => SettingsService.Load().SkipZapretOnBoot ? "demand" : "auto";

    public static async Task<List<string>> DescribeAsync(CancellationToken ct = default)
    {
        var lines = new List<string>();
        if (ServiceExists())
        {
            var state = await QueryStateAsync(ct: ct, quiet: true);
            lines.Add($"Служба zapret: {state ?? "состояние неизвестно"}, запуск: {ReadStartType(SERVICE_NAME)}");
        }
        else
        {
            lines.Add("Служба zapret: не создана");
        }

        var processes = GetWinwsProcesses();
        lines.Add(processes.Length == 0
            ? "Процесс winws: не запущен"
            : "Процесс winws: " + string.Join(", ", processes.Select(p => $"{p.ProcessName}.exe (PID {p.Id})")));
        foreach (var p in processes) p.Dispose();

        foreach (var driver in DriverServiceNames)
        {
            if (!ServiceExists(driver)) continue;
            var state = await QueryStateAsync(driver, ct, quiet: true);
            lines.Add($"Драйвер {driver}: {state ?? "состояние неизвестно"}");
        }
        if (!DriverServiceNames.Any(d => ServiceExists(d)))
            lines.Add("Драйвер WinDivert: не загружен");
        return lines;
    }

    private static string ReadStartType(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            return key?.GetValue("Start") switch
            {
                2 => "вместе с Windows",
                3 => "вручную",
                4 => "отключена",
                null => "неизвестно",
                var other => other.ToString() ?? "неизвестно"
            };
        }
        catch (Exception ex)
        {
            Log($"ReadStartType({serviceName}) failed: {ex.Message}");
            return "неизвестно";
        }
    }

    public static async Task ApplyBootStartAsync(CancellationToken ct = default)
    {
        if (!ServiceExists()) return;
        if (SettingsService.Load().SkipZapretOnBoot)
            await RunScAsync($"config {SERVICE_NAME} start= demand", ct);
        else if (IsWinwsRunning())
            await RunScAsync($"config {SERVICE_NAME} start= auto", ct);
        Log($"ApplyBootStartAsync: start={BootStartMode()}, winws={IsWinwsRunning()}");
    }

    public static async Task<bool> StartAsync(CancellationToken ct = default)
    {
        LastError = null;
        Log($"StartAsync: начало (serviceExists={ServiceExists()}, winws={IsWinwsRunning()})");
        if (!ServiceExists())
        {
            LastError = "Служба zapret не создана.";
            Log("StartAsync: службы нет");
            return false;
        }

        await RunScAsync($"config {SERVICE_NAME} start= {BootStartMode()}", ct);
        var (code, output) = await RunScAsync($"start {SERVICE_NAME}", ct);

        bool started = await WaitUntilAsync("winws появился после sc start", IsWinwsRunning, TimeSpan.FromSeconds(8), ct);
        if (!started)
        {
            var state = await QueryStateAsync(ct: ct);
            LastError = code is 0 or ERROR_SERVICE_ALREADY_RUNNING
                ? $"Служба zapret не поднялась (состояние: {state ?? "неизвестно"}). Часто это антивирус, блокирующий WinDivert."
                : $"sc start zapret завершился с кодом {code}. {FirstMeaningfulLine(output)}";
        }
        Log($"StartAsync: итог started={started}{(LastError is null ? "" : $", ошибка: {LastError}")}");
        return started;
    }

    private static void KillWinws()
    {
        foreach (var name in WinwsProcessNames)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    Log($"KillWinws: завершаю {name}.exe PID {p.Id}");
                    p.Kill(true);
                    p.WaitForExit(3000);
                }
                catch (Exception ex) { Log($"KillWinws: {name}.exe PID {p.Id} не завершён: {ex.Message}"); }
                finally { p.Dispose(); }
            }
        }
    }

    private static async Task<bool> WaitUntilAsync(string what, Func<bool> condition, TimeSpan timeout, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var deadline = DateTime.UtcNow + timeout;
        bool ok = false;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) { ok = true; break; }
            await Task.Delay(40, ct);
        }
        ok = ok || condition();
        Log($"Ожидание «{what}»: {(ok ? "да" : "НЕТ")} за {sw.ElapsedMilliseconds} мс (лимит {timeout.TotalSeconds} с)");
        return ok;
    }

    private static async Task<(int ExitCode, string Output)> RunScAsync(string args, CancellationToken ct, bool quiet = false)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding = oem
            });
            if (proc is null)
            {
                if (!quiet) Log($"sc {args} → не удалось запустить sc.exe");
                return (-1, "");
            }

            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            var output = await stdout + await stderr;
            if (!quiet) Log($"sc {args} → код {proc.ExitCode} за {sw.ElapsedMilliseconds} мс: {ServiceDebugLog.Compact(output)}");
            return (proc.ExitCode, output);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log($"sc {args} → исключение: {ex.Message}");
            return (-1, ex.Message);
        }
    }

    private static void Log(string message) => ServiceDebugLog.Write("zapret", message);

    private static string FirstMeaningfulLine(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length > 0) return t;
        }
        return "";
    }
}
