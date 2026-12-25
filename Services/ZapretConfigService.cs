using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NetFix.Models;

namespace NetFix.Services;

public class ZapretConfigService
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Process> RunningTestProcesses = new();

    public static void StopRunningTests()
    {
        foreach (var (pid, proc) in RunningTestProcesses)
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"StopRunningTests {pid}: {ex.Message}");
            }
            RunningTestProcesses.TryRemove(pid, out _);
        }
    }

    private static string CacheFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NetFix", ZapretPaths.ConfigCacheFileName(ZapretPaths.Active));

    private static readonly Regex ConfigRegex = new Regex(@"\[(\d+)/(\d+)\]\s+(.+\.bat)", RegexOptions.Compiled);
    private static readonly Regex TestLineRegex = new Regex(
        @"^\s*(\w+)\s+HTTP:(\w+)\s+TLS1\.2:(\w+)\s+TLS1\.3:(\w+)\s+\|\s+Ping:\s*(?:(\d+)\s*ms|Timeout|n/a)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PingOnlyRegex = new Regex(
        @"^\s*(\w+)\s+Ping:\s*(?:(\d+)\s*ms|Timeout)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private const string CurrentDirectoryLookupVariable = "NoDefaultCurrentDirectoryInExePath";
    private const string FailedToStartMarker = "Strategy failed to start";
    private const string YoutubeWsTestNote =
        "Включён режим YouTube WS: проверка YouTubeVideoRedirect не учитывается, загрузку видео проверьте в самом YouTube.";

    private static bool IsDistortedByYoutubeWs(string serviceName) =>
        serviceName.Equals("YouTubeVideoRedirect", StringComparison.OrdinalIgnoreCase);

    public static ZapretConfig? LastSingleTestResult { get; private set; }

    public static void StoreTestResult(ZapretConfigCache cache, ZapretConfig result)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(result);
        cache.ValidConfigs ??= [];
        cache.PartialConfigs ??= [];

        var previous = cache.ValidConfigs.FirstOrDefault(c => c.Name == result.Name)
                    ?? cache.PartialConfigs.FirstOrDefault(c => c.Name == result.Name);
        if (previous is not null)
        {
            result.IsFromMod = previous.IsFromMod;
            result.ModName = previous.ModName;
        }

        cache.ValidConfigs.RemoveAll(c => c.Name == result.Name);
        cache.PartialConfigs.RemoveAll(c => c.Name == result.Name);
        if (result.IsValid) cache.ValidConfigs.Add(result);
        else if (result.IsPartiallyUsable) cache.PartialConfigs.Add(result);

        SaveCache(cache);
    }

    public static ZapretConfigCache? LoadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return null;
            var json = File.ReadAllText(CacheFile);
            return JsonSerializer.Deserialize<ZapretConfigCache>(json);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveCache(ZapretConfigCache cache)
    {
        try
        {
            var dir = Path.GetDirectoryName(CacheFile);
            if (dir != null && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(cache, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(CacheFile, json);
        }
        catch { }
    }

    public static async Task<(List<ZapretConfig> configs, Process? process)> TestAllConfigsAsync(
        string zapretPath,
        Action<string>? onProgress = null,
        Action<int, int>? onConfigTested = null)
    {
        var configs = new List<ZapretConfig>();
        Process? process = null;

        var zapretDir = Path.GetDirectoryName(zapretPath);
        if (string.IsNullOrEmpty(zapretDir) || !Directory.Exists(zapretDir))
        {
            onProgress?.Invoke("❌ Ошибка: директория Zapret не найдена");
            return (configs, null);
        }

        var testScript = Path.Combine(zapretDir, "utils", "test zapret.ps1");
        if (!File.Exists(testScript))
        {
            onProgress?.Invoke("❌ Ошибка: скрипт test zapret.ps1 не найден");
            return (configs, null);
        }

        onProgress?.Invoke("🚀 Начинаем полное тестирование конфигов...");
        bool youtubeWsActive = ZapretYoutubeWs.IsActive(zapretDir);
        if (youtubeWsActive) onProgress?.Invoke(YoutubeWsTestNote);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{testScript}\"",
            WorkingDirectory = zapretDir,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        psi.Environment.Remove(CurrentDirectoryLookupVariable);

        process = new Process { StartInfo = psi };

        ZapretConfig? currentConfig = null;
        int totalConfigs = 0;
        int testedConfigs = 0;

        process.OutputDataReceived += (sender, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;

            var line = e.Data;

            var configMatch = ConfigRegex.Match(line);
            if (configMatch.Success)
            {
                if (currentConfig != null)
                {
                    var successCount = currentConfig.SuccessCount;
                    var totalCount = currentConfig.Tests.Count;
                    var failedTests = totalCount - successCount;

                    currentConfig.IsValid = currentConfig.ErrorCount == 0 && currentConfig.SuccessCount == totalCount && totalCount > 0;

                    if (currentConfig.IsValid)
                    {
                        configs.Add(currentConfig);
                        onProgress?.Invoke($"[HEADER]✅ {currentConfig.Name} - ИДЕАЛЬНЫЙ[/HEADER]");
                        onProgress?.Invoke($"   🔹 Протестировано: {successCount}/{totalCount}, Пинг: {currentConfig.AveragePing}мс");
                        onProgress?.Invoke("");
                    }
                    else if (currentConfig.IsPartiallyUsable)
                    {
                        configs.Add(currentConfig);
                        onProgress?.Invoke($"[HEADER]⚠️ {currentConfig.Name} - ЧАСТИЧНО РАБОЧИЙ[/HEADER]");
                        onProgress?.Invoke($"   🔹 Протестировано: {successCount}/{totalCount}, Пинг: {currentConfig.AveragePing}мс");
                        onProgress?.Invoke("");
                    }
                    else
                    {
                        onProgress?.Invoke($"[HEADER]❌ {currentConfig.Name} - НЕРАБОЧИЙ[/HEADER]");
                        onProgress?.Invoke($"   🔹 Протестировано: {successCount}/{totalCount}, Не работает: {failedTests} сайтов");
                        onProgress?.Invoke("");
                    }

                    testedConfigs++;
                    onConfigTested?.Invoke(testedConfigs, totalConfigs);
                }

                var current = int.Parse(configMatch.Groups[1].Value);
                totalConfigs = int.Parse(configMatch.Groups[2].Value);
                var configName = configMatch.Groups[3].Value;

                currentConfig = new ZapretConfig
                {
                    Name = configName,
                    Tests = new Dictionary<string, ServiceTestResult>()
                };

                onProgress?.Invoke("");
                onProgress?.Invoke($"[HEADER]🔄 Тестирую конфиг [{current}/{totalConfigs}]: {configName}[/HEADER]");
                return;
            }

            if (currentConfig != null && line.Contains(FailedToStartMarker, StringComparison.Ordinal))
            {
                onProgress?.Invoke("   ❌ Конфиг не запустился");
                return;
            }

            var testMatch = TestLineRegex.Match(line);
            if (testMatch.Success && currentConfig != null)
            {
                if (youtubeWsActive && IsDistortedByYoutubeWs(testMatch.Groups[1].Value)) return;

                var serviceName = testMatch.Groups[1].Value;
                var httpStatus = testMatch.Groups[2].Value;
                var tls12Status = testMatch.Groups[3].Value;
                var tls13Status = testMatch.Groups[4].Value;
                var pingStr = testMatch.Groups[5].Value;
                var ping = string.IsNullOrEmpty(pingStr) ? 0 : int.Parse(pingStr);

                var testResult = new ServiceTestResult
                {
                    ServiceName = serviceName,
                    HttpStatus = httpStatus,
                    Tls12Status = tls12Status,
                    Tls13Status = tls13Status,
                    Ping = ping
                };

                currentConfig.Tests[serviceName] = testResult;

                if (serviceName.StartsWith("Discord") || serviceName.StartsWith("YouTube") || serviceName.StartsWith("Google"))
                {
                    var statusText = httpStatus == "OK" && (tls12Status == "OK" || tls13Status == "OK")
                        ? "РАБОТАЕТ"
                        : (httpStatus == "ERROR" || tls12Status == "ERROR" || tls13Status == "ERROR"
                            ? "НЕ РАБОТАЕТ"
                            : "ЧАСТИЧНО");

                    onProgress?.Invoke($"   🟢 {serviceName}: {statusText} | {ping}мс");
                }

                if (testResult.IsSuccess)
                    currentConfig.SuccessCount++;

                if (httpStatus == "ERROR" || tls12Status == "ERROR" || tls13Status == "ERROR")
                    currentConfig.ErrorCount++;

                if (currentConfig.Tests.Count > 0)
                    currentConfig.AveragePing = AverageAnsweredPing(currentConfig);

                return;
            }

            var pingOnlyMatch = PingOnlyRegex.Match(line);
            if (pingOnlyMatch.Success && currentConfig != null)
            {
                var serviceName = pingOnlyMatch.Groups[1].Value;
                var pingStr = pingOnlyMatch.Groups[2].Value;
                var ping = string.IsNullOrEmpty(pingStr) ? 0 : int.Parse(pingStr);

                var testResult = new ServiceTestResult
                {
                    ServiceName = serviceName,
                    HttpStatus = ping > 0 ? "OK" : "ERROR",
                    Tls12Status = "N/A",
                    Tls13Status = "N/A",
                    Ping = ping
                };

                currentConfig.Tests[serviceName] = testResult;

                if (ping > 0)
                    currentConfig.SuccessCount++;

                if (currentConfig.Tests.Count > 0)
                    currentConfig.AveragePing = AverageAnsweredPing(currentConfig);
            }
        };

        using var watchdog = new ConfigTestWatchdog(process, ConfigRegex);
        process.Start();
        RunningTestProcesses[process.Id] = process;
        process.BeginOutputReadLine();

        try
        {
            await Task.Delay(1000);
            await process.StandardInput.WriteLineAsync("1");
            await Task.Delay(500);
            await process.StandardInput.WriteLineAsync("1");
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        try
        {
            await watchdog.WaitForExitAsync();
        }
        finally
        {
            RunningTestProcesses.TryRemove(process.Id, out _);
        }

        if (currentConfig != null)
        {
            var totalCountEnd = currentConfig.Tests.Count;
            currentConfig.IsValid = currentConfig.ErrorCount == 0 && currentConfig.SuccessCount == totalCountEnd && totalCountEnd > 0;
            if (currentConfig.IsValid || currentConfig.IsPartiallyUsable)
                configs.Add(currentConfig);
        }

        foreach (var cfg in configs)
        {
        }

        configs = configs
            .OrderByDescending(c => c.IsValid)
            .ThenBy(c => c.AveragePing)
            .ToList();

        var idealCount = configs.Count(c => c.IsValid);
        var partialCount = configs.Count(c => c.IsPartiallyUsable);
        onProgress?.Invoke($"Тестирование завершено. Найдено {idealCount} идеальных и {partialCount} частично рабочих конфигов");

        return (configs, process);
    }

    public static async Task<(bool isWorking, string message)> TestSingleConfigAsync(
        string zapretPath,
        string configName,
        Action<string>? onProgress = null)
    {
        var zapretDir = Path.GetDirectoryName(zapretPath);
        if (string.IsNullOrEmpty(zapretDir) || !Directory.Exists(zapretDir))
        {
            onProgress?.Invoke("❌ Ошибка: директория Zapret не найдена");
            return (false, "Ошибка: директория Zapret не найдена");
        }

        var testScript = Path.Combine(zapretDir, "utils", "test zapret.ps1");
        if (!File.Exists(testScript))
        {
            onProgress?.Invoke("❌ Ошибка: скрипт test zapret.ps1 не найден");
            return (false, "Ошибка: скрипт test zapret.ps1 не найден");
        }

        onProgress?.Invoke("🚀 Начинаем тестирование конфига...");
        bool youtubeWsActive = ZapretYoutubeWs.IsActive(zapretDir);
        if (youtubeWsActive) onProgress?.Invoke(YoutubeWsTestNote);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{testScript}\"",
            WorkingDirectory = zapretDir,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        psi.Environment.Remove(CurrentDirectoryLookupVariable);

        var process = new Process { StartInfo = psi };

        ZapretConfig? currentConfig = null;
        bool foundTargetConfig = false;
        bool configTestComplete = false;
        LastSingleTestResult = null;

        process.OutputDataReceived += (sender, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;

            var line = e.Data;

            var configMatch = ConfigRegex.Match(line);
            if (configMatch.Success)
            {
                var configNameFromTest = configMatch.Groups[3].Value;

                if (configNameFromTest == configName)
                {
                    foundTargetConfig = true;
                    currentConfig = new ZapretConfig
                    {
                        Name = configNameFromTest,
                        Tests = new Dictionary<string, ServiceTestResult>()
                    };

                    onProgress?.Invoke("");
                    onProgress?.Invoke($"[HEADER]🔄 Тестирую конфиг: {configName}[/HEADER]");
                }
                else if (foundTargetConfig)
                {
                    configTestComplete = true;
                }

                return;
            }

            if (foundTargetConfig && !configTestComplete && currentConfig != null)
            {
                if (line.Contains(FailedToStartMarker, StringComparison.Ordinal))
                {
                    onProgress?.Invoke("   ❌ Конфиг не запустился");
                    return;
                }

                var testMatch = TestLineRegex.Match(line);
                if (testMatch.Success)
                {
                    if (youtubeWsActive && IsDistortedByYoutubeWs(testMatch.Groups[1].Value)) return;

                    var serviceName = testMatch.Groups[1].Value;
                    var httpStatus = testMatch.Groups[2].Value;
                    var tls12Status = testMatch.Groups[3].Value;
                    var tls13Status = testMatch.Groups[4].Value;
                    var pingStr = testMatch.Groups[5].Value;
                    var ping = string.IsNullOrEmpty(pingStr) ? 0 : int.Parse(pingStr);

                    var testResult = new ServiceTestResult
                    {
                        ServiceName = serviceName,
                        HttpStatus = httpStatus,
                        Tls12Status = tls12Status,
                        Tls13Status = tls13Status,
                        Ping = ping
                    };

                    currentConfig.Tests[serviceName] = testResult;

                    var statusText = httpStatus == "OK" && (tls12Status == "OK" || tls13Status == "OK")
                        ? "РАБОТАЕТ"
                        : (httpStatus == "ERROR" || tls12Status == "ERROR" || tls13Status == "ERROR"
                            ? "НЕ РАБОТАЕТ"
                            : "ЧАСТИЧНО");

                    onProgress?.Invoke($"   🟢 {serviceName}: {statusText} | {ping}мс");

                    if (testResult.IsSuccess)
                        currentConfig.SuccessCount++;

                    if (httpStatus == "ERROR" || tls12Status == "ERROR" || tls13Status == "ERROR")
                        currentConfig.ErrorCount++;

                    if (currentConfig.Tests.Count > 0)
                        currentConfig.AveragePing = AverageAnsweredPing(currentConfig);
                    return;
                }

                var pingOnlyMatch = PingOnlyRegex.Match(line);
                if (pingOnlyMatch.Success)
                {
                    var serviceName = pingOnlyMatch.Groups[1].Value;
                    var pingStr = pingOnlyMatch.Groups[2].Value;
                    var ping = string.IsNullOrEmpty(pingStr) ? 0 : int.Parse(pingStr);

                    var testResult = new ServiceTestResult
                    {
                        ServiceName = serviceName,
                        HttpStatus = ping > 0 ? "OK" : "ERROR",
                        Tls12Status = "N/A",
                        Tls13Status = "N/A",
                        Ping = ping
                    };

                    currentConfig.Tests[serviceName] = testResult;

                    if (ping > 0)
                        currentConfig.SuccessCount++;

                    if (currentConfig.Tests.Count > 0)
                        currentConfig.AveragePing = AverageAnsweredPing(currentConfig);
                }
            }
        };

        using var watchdog = new ConfigTestWatchdog(process, ConfigRegex);
        process.Start();
        RunningTestProcesses[process.Id] = process;
        process.BeginOutputReadLine();

        try
        {
            try
            {
                await Task.Delay(2000);
                await process.StandardInput.WriteLineAsync("1");
                await Task.Delay(1000);
                await process.StandardInput.WriteLineAsync("2");
                await Task.Delay(1000);

                var configFiles = Directory.GetFiles(zapretDir, "*.bat")
                    .Where(f => !Path.GetFileName(f).StartsWith("service", StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFileName)
                    .OrderBy(f => f, new NaturalStringComparer())
                    .ToList();

                int configIndex = configFiles.IndexOf(configName) + 1;

                for (int i = 0; i < configFiles.Count; i++)
                {
                }

                if (configIndex > 0)
                {
                    await process.StandardInput.WriteLineAsync(configIndex.ToString());
                    await Task.Delay(1000);
                }
                else
                {
                    onProgress?.Invoke($"❌ Ошибка: не удалось найти конфиг {configName} в списке");
                    // иначе powershell остаётся висеть и держит файлы
                    try { process.StandardInput.Close(); } catch { }
                    return (false, $"Не удалось найти конфиг {configName} в списке");
                }

                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }

            await watchdog.WaitForExitAsync();

            if (currentConfig != null && foundTargetConfig)
            {
                currentConfig.IsValid = currentConfig.ErrorCount == 0 && currentConfig.SuccessCount == currentConfig.Tests.Count && currentConfig.Tests.Count > 0;
                LastSingleTestResult = currentConfig;

                var successCount = currentConfig.SuccessCount;
                var totalCount = currentConfig.Tests.Count;
                var failedTests = totalCount - successCount;

                if (currentConfig.IsValid)
                {
                    onProgress?.Invoke($"[HEADER]✅ {currentConfig.Name} - РАБОЧИЙ[/HEADER]");
                    onProgress?.Invoke($"   🔹 Протестировано: {successCount}/{totalCount}, Пинг: {currentConfig.AveragePing}мс");
                    return (true, $"Конфиг работает! Пройдено {successCount}/{totalCount} тестов");
                }
                else
                {
                    onProgress?.Invoke($"[HEADER]❌ {currentConfig.Name} - НЕРАБОЧИЙ[/HEADER]");
                    onProgress?.Invoke($"   🔹 Протестировано: {successCount}/{totalCount}, Не работает: {failedTests} сайтов");
                    return (false, $"Конфиг не проходит все тесты. Пройдено {successCount}/{totalCount}");
                }
            }
            else
            {
                onProgress?.Invoke($"❌ Ошибка: конфиг {configName} не был протестирован");
                string advice = DiagnosticsEngine.DetectVpn(out string vpnAdapter)
                    ? $"Сейчас трафик идёт через VPN-адаптер «{vpnAdapter}». Выключите VPN и проверьте ещё раз."
                    : "VPN не обнаружен. Проверьте ещё раз; если повторится, перезагрузите компьютер и посмотрите, не блокирует ли антивирус Zapret.";
                onProgress?.Invoke($"⚠️ {advice}");
                return (false, $"Конфиг {configName} не был протестирован. {advice}");
            }
        }
        finally
        {
            // на любом выходе — не оставляем orphan powershell
            try { if (!process.HasExited) process.Kill(true); } catch { }
            try { RunningTestProcesses.TryRemove(process.Id, out _); } catch (InvalidOperationException) { }
            process.Dispose();
        }
    }

    private static async Task<bool> TestDiscordConnection()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            var response = await client.GetAsync("https://discord.com");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static string GetStatusEmojis(string http, string tls12, string tls13)
    {
        var httpEmoji = http switch
        {
            "OK" => "✅",
            "ERROR" => "❌",
            "UNSUP" => "⚠️",
            _ => "❓"
        };

        var tls12Emoji = tls12 switch
        {
            "OK" => "✅",
            "ERROR" => "❌",
            "UNSUP" => "⚠️",
            _ => "❓"
        };

        var tls13Emoji = tls13 switch
        {
            "OK" => "✅",
            "ERROR" => "❌",
            "UNSUP" => "⚠️",
            _ => "❓"
        };

        return $"{httpEmoji} {http} | {tls12Emoji} {tls12} | {tls13Emoji} {tls13}";
    }

    private static int AverageAnsweredPing(ZapretConfig config) =>
        (int)config.Tests.Values.Where(t => t.Ping > 0).Select(t => t.Ping).DefaultIfEmpty(0).Average();

    public static string? LastApplyError { get; private set; }

    public static async Task<bool> ApplyConfigAsync(string zapretPath, string configName)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        ServiceDebugLog.Write("apply", $"ApplyConfigAsync: начало, путь «{zapretPath}», конфиг «{configName}»");
        bool ok = await ApplyConfigCoreAsync(zapretPath, configName);
        ServiceDebugLog.Write("apply", $"ApplyConfigAsync: итог {(ok ? "УСПЕХ" : "ОШИБКА")} за {sw.ElapsedMilliseconds} мс{(LastApplyError is null ? "" : $", причина: {LastApplyError}")}");
        return ok;
    }

    private static async Task<bool> ApplyConfigCoreAsync(string zapretPath, string configName)
    {
        LastApplyError = null;
        try
        {
            var zapretDir = Path.GetDirectoryName(zapretPath);
            if (string.IsNullOrEmpty(zapretDir))
            {
                LastApplyError = "Не задан путь к Zapret.";
                return false;
            }

            if (string.IsNullOrEmpty(configName))
            {
                LastApplyError = "Стратегия Zapret не выбрана. Выберите её: «Сервисы» → «Стратегия».";
                return false;
            }

            var configPath = Path.Combine(zapretDir, configName);
            if (!File.Exists(configPath))
            {
                LastApplyError = $"Конфиг {configName} не найден в {zapretDir}. Возможно, после обновления он переименован, выберите конфиг заново.";
                return false;
            }

            var binPath = Path.Combine(zapretDir, "bin");
            int generation = ZapretPaths.DetectGeneration(zapretPath);
            var winwsExe = Path.Combine(binPath, ZapretPaths.BinaryNameFor(generation));
            if (!File.Exists(winwsExe))
            {
                LastApplyError = $"Не найден {winwsExe}. Переустановите компоненты или проверьте антивирус.";
                return false;
            }

            var args = generation == ZapretPaths.GenerationV2
                ? await ParseConfigArgsV2Async(configPath, zapretDir)
                : await ParseConfigArgsAsync(configPath, zapretDir, binPath);
            if (string.IsNullOrEmpty(args))
            {
                LastApplyError = $"Не удалось разобрать параметры из {configName}.";
                return false;
            }
            ServiceDebugLog.Write("apply", $"Аргументы winws ({args.Length} симв.): {ServiceDebugLog.Compact(args, 500)}");

            string configLabel = configName.Replace(".bat", "");
            string binPathValue = $"\"{winwsExe}\" {args}";
            bool serviceExists = ZapretServiceController.ServiceExists();
            string? existingImagePath = null;
            string? existingConfigLabel = null;
            if (serviceExists)
                ReadServiceConfig(out existingImagePath, out existingConfigLabel);

            // TCP timestamps поднимаем в фоне — netsh не должен блокировать запуск winws
            _ = Task.Run(EnableTcpTimestamps);

            // sc create/sc config может нормализовать кавычки (в т.ч. \" внутри args Zapret 2) и
            // пробелы в ImagePath. Сравниваем нормализованные пути, чтобы не уходить в sc config
            // на пустом месте. Плюс требуем совпадение метки конфига и реальное наличие winws.exe.
            bool imagePathMatches = string.Equals(
                NormalizeServicePath(existingImagePath), NormalizeServicePath(binPathValue), StringComparison.OrdinalIgnoreCase);
            bool configUnchanged = serviceExists
                && string.Equals(existingConfigLabel, configLabel, StringComparison.OrdinalIgnoreCase)
                && File.Exists(winwsExe)
                && imagePathMatches;

            if (configUnchanged)
            {
                // Служба уже создана с нужным конфигом, но winws может ещё висеть со старыми
                // списками доменов/настройками (повторный запуск той же стратегии, «Перезапустить Zapret»).
                // Останавливаем перед стартом, иначе sc start вернёт 1056 и старый процесс останется.
                if (ZapretServiceController.IsWinwsRunning())
                    await ZapretServiceController.StopServiceAndWinwsAsync();
                ServiceDebugLog.Write("apply", "Служба zapret уже создана с нужным конфигом, пересоздание пропущено");
            }
            else if (serviceExists)
            {
                // Конфиг сменился — обновляем binPath на месте (sc config) вместо delete + create
                await ZapretServiceController.StopServiceAndWinwsAsync();
                if (!await UpdateServiceBinPathAsync("zapret", binPathValue))
                {
                    LastApplyError ??= "Не удалось обновить путь службы zapret.";
                    return false;
                }
                WriteServiceConfigLabel("zapret", configLabel);
                ServiceDebugLog.Write("apply", "binPath службы zapret обновлён через sc config (без пересоздания)");
            }
            else
            {
                if (!await CreateServiceAsync("zapret", winwsExe, args, configName))
                {
                    LastApplyError ??= "Не удалось создать службу zapret.";
                    return false;
                }
            }

            if (!await ZapretServiceController.StartAsync())
            {
                LastApplyError = ZapretServiceController.LastError;
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            LastApplyError = $"Ошибка запуска Zapret: {ex.Message}";
            return false;
        }
    }

    private static async Task<string> ParseConfigArgsV2Async(string configPath, string zapretDir)
    {
        try
        {
            var lines = await File.ReadAllLinesAsync(configPath);
            var (gameTcp, gameUdp) = ZapretOptionsService.GetGameFilterPorts(zapretDir);
            var (wsOptions, wsProfile) = ZapretYoutubeWs.BuildArguments(zapretDir);
            var args = new System.Text.StringBuilder("--chdir");
            int state = 0;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (state == 0)
                {
                    if (!line.StartsWith("start ", StringComparison.OrdinalIgnoreCase)) continue;
                    int idx = line.IndexOf("winws2.exe\"", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;
                    line = line[(idx + "winws2.exe\"".Length)..];
                    state = 1;
                }

                if (state != 1) break;
                if (line.Length == 0) continue;

                if (line.EndsWith('^')) line = line[..^1];
                else state = 2;
                line = line.Trim();

                line = line.Replace("%BIN%", ".\\")
                    .Replace("%LISTS%", @"..\lists\")
                    .Replace("%LUA%", @"..\lua\")
                    .Replace("%GameFilterTCP%", gameTcp)
                    .Replace("%GameFilterUDP%", gameUdp)
                    .Replace("%GameFilter%", gameTcp)
                    .Replace("%YoutubeWSOptions%", wsOptions)
                    .Replace("%YoutubeWSProfile%", wsProfile);
                args.Append(' ').Append(line);
            }

            if (state != 2) return "";
            var result = System.Text.RegularExpressions.Regex.Replace(args.ToString(), "\"([^\"]*)\"", m => QuoteForServiceCommandLine(m.Groups[1].Value));
            return System.Text.RegularExpressions.Regex.Replace(result, @"\s+", " ").Trim();
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("apply", $"Разбор конфига Zapret 2 не удался: {ex.Message}");
            return "";
        }
    }

    private static string QuoteForServiceCommandLine(string value) =>
        value.Contains(' ') ? $"\\\"{value}\\\"" : value;

    private static async Task<string> ParseConfigArgsAsync(string configPath, string zapretDir, string binPath)
    {
        try
        {
            var lines = await File.ReadAllLinesAsync(configPath);

            var listsPath = Path.Combine(zapretDir, "lists");
            var fullText = "";
            bool capture = false;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();

                if (trimmed.Contains("winws.exe"))
                {
                    capture = true;
                    var idx = trimmed.IndexOf("winws.exe");
                    if (idx >= 0)
                    {
                        trimmed = trimmed.Substring(idx + "winws.exe".Length).Trim();
                    }
                }

                if (!capture) continue;

                if (trimmed.EndsWith("^"))
                {
                    trimmed = trimmed.Substring(0, trimmed.Length - 1).Trim();
                }

                fullText += " " + trimmed;
            }

            fullText = fullText.Replace("%BIN%", binPath + "\\");
            fullText = fullText.Replace("%LISTS%", listsPath + "\\");
            var (gameTcp, gameUdp) = ZapretOptionsService.GetGameFilterPorts(zapretDir);
            fullText = fullText.Replace("%GameFilter%", gameTcp);
            fullText = fullText.Replace("%GameFilterTCP%", gameTcp);
            fullText = fullText.Replace("%GameFilterUDP%", gameUdp);

            fullText = fullText.Replace("\"", "");
            fullText = fullText.Replace("^!", "!");

            fullText = System.Text.RegularExpressions.Regex.Replace(fullText, @"\s+", " ").Trim();

            return fullText;
        }
        catch
        {
            return "";
        }
    }

    private static List<string> SplitArgs(string line)
    {
        var result = new List<string>();
        var current = "";
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '"')
            {
                inQuotes = !inQuotes;
                current += c;
            }
            else if (c == ' ' && !inQuotes)
            {
                if (!string.IsNullOrWhiteSpace(current))
                {
                    result.Add(current);
                    current = "";
                }
            }
            else
            {
                current += c;
            }
        }

        if (!string.IsNullOrWhiteSpace(current))
        {
            result.Add(current);
        }

        return result;
    }

    private static void EnableTcpTimestamps()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = "interface tcp set global timestamps=enabled",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc is not null && !proc.WaitForExit(10000))
                proc.Kill();
        }
        catch { }
    }

    private static void ReadServiceConfig(out string? imagePath, out string? configLabel)
    {
        imagePath = null;
        configLabel = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret");
            if (key is null) return;
            imagePath = key.GetValue("ImagePath") as string;
            configLabel = key.GetValue("zapret-discord-youtube") as string;
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("apply", $"ReadServiceConfig: {ex.Message}");
        }
    }

    // sc create/sc config нормализуют ImagePath (схлопывают пробелы, по-разному экранируют
    // внутренние кавычки в args Zapret 2). Нормализуем обе стороны перед сравнением, чтобы
    // оптимизация «конфиг не менялся — службу не пересоздаём» не срабатывала вхолостую.
    private static string NormalizeServicePath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var s = path.Replace("\\\"", "\"");
        var sb = new System.Text.StringBuilder(s.Length);
        bool prevSpace = true;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!prevSpace) sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }
        return sb.ToString().Trim();
    }

    private static void WriteServiceConfigLabel(string serviceName, string configLabel)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: true);
            key?.SetValue("zapret-discord-youtube", configLabel);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("apply", $"WriteServiceConfigLabel: {ex.Message}");
        }
    }

    private static async Task<bool> UpdateServiceBinPathAsync(string serviceName, string binPathValue)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc",
                Arguments = $"config {serviceName} binPath= \"{binPathValue}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };

            using var proc = Process.Start(psi);
            if (proc is null) return false;
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            var output = await stdout + await stderr;
            ServiceDebugLog.Write("apply", $"sc config {serviceName} binPath → код {proc.ExitCode}: {ServiceDebugLog.Compact(output, 500)}");
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("apply", $"UpdateServiceBinPathAsync: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static async Task<bool> CreateServiceAsync(string serviceName, string exePath, string args, string configName)
    {
        try
        {
            var binPathValue = $"\"{exePath}\" {args}";

            var createPsi = new ProcessStartInfo
            {
                FileName = "sc",
                Arguments = $"create {serviceName} binPath= \"{binPathValue}\" DisplayName= \"zapret\" start= auto",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };

            using (var createProc = Process.Start(createPsi))
            {
                if (createProc != null)
                {
                    var output = await createProc.StandardOutput.ReadToEndAsync();
                    var error = await createProc.StandardError.ReadToEndAsync();
                    await createProc.WaitForExitAsync();
                    ServiceDebugLog.Write("apply", $"sc create {serviceName} → код {createProc.ExitCode}: {ServiceDebugLog.Compact(output + error)}");

                    if (createProc.ExitCode != 0)
                    {
                        LastApplyError = createProc.ExitCode == ZapretServiceController.ERROR_SERVICE_MARKED_FOR_DELETE
                            ? "Служба zapret ещё удаляется Windows. Закройте окно «Службы» или перезагрузите ПК."
                            : $"sc create завершился с кодом {createProc.ExitCode}. {(output + error).Trim()}";
                        return false;
                    }
                }
            }

            var descPsi = new ProcessStartInfo
            {
                FileName = "sc",
                Arguments = $"description {serviceName} \"Zapret DPI bypass software\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (var descProc = Process.Start(descPsi))
            {
                if (descProc != null)
                {
                    await descProc.WaitForExitAsync();
                }
            }

            WriteServiceConfigLabel(serviceName, configName.Replace(".bat", ""));

            return true;
        }
        catch (Exception ex)
        {
            LastApplyError = $"Ошибка создания службы: {ex.Message}";
            ServiceDebugLog.Write("apply", $"CreateServiceAsync: исключение {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public static string GetModBatName(string modFolderName)
        => $"mod_{modFolderName}.bat";

    public static void InstallModBat(string zapretServicePath, string modFolderPath, string modFolderName)
    {
        var zapretDir = Path.GetDirectoryName(zapretServicePath) ?? ZapretPaths.ActiveRoot;
        var src = Path.Combine(modFolderPath, "strategy.bat");
        var dst = Path.Combine(zapretDir, GetModBatName(modFolderName));
        if (File.Exists(src))
            File.Copy(src, dst, overwrite: true);
    }

    public static void UninstallModBat(string zapretServicePath, string modFolderName)
    {
        var zapretDir = Path.GetDirectoryName(zapretServicePath) ?? ZapretPaths.ActiveRoot;
        var dst = Path.Combine(zapretDir, GetModBatName(modFolderName));
        if (File.Exists(dst))
            File.Delete(dst);
    }

    public static void InjectModConfig(string zapretServicePath, string modName, string modFolderName)
    {
        var cache = LoadCache() ?? new ZapretConfigCache
        {
            ValidConfigs = [],
            PartialConfigs = [],
        };

        cache.ValidConfigs ??= [];
        cache.PartialConfigs ??= [];

        var batName = GetModBatName(modFolderName);
        cache.ValidConfigs.RemoveAll(c => c.Name == batName);
        cache.PartialConfigs.RemoveAll(c => c.Name == batName);

        cache.ValidConfigs.Insert(0, new ZapretConfig
        {
            Name = batName,
            IsValid = true,
            IsFromMod = true,
            ModName = modName
        });

        SaveCache(cache);
    }

    public static void RemoveAllModConfigs()
    {
        var cache = LoadCache();
        if (cache is null) return;

        cache.ValidConfigs?.RemoveAll(c => c.IsFromMod);
        cache.PartialConfigs?.RemoveAll(c => c.IsFromMod);

        SaveCache(cache);
    }

    public static void RemoveModConfig(string zapretServicePath, string modFolderName)
    {
        var cache = LoadCache();
        if (cache is null) return;

        var batName = GetModBatName(modFolderName);
        cache.ValidConfigs?.RemoveAll(c => c.Name == batName);
        cache.PartialConfigs?.RemoveAll(c => c.Name == batName);

        if (cache.CurrentConfig == batName)
            cache.CurrentConfig = null;

        SaveCache(cache);
    }
}

public class NaturalStringComparer : IComparer<string>
{
    public int Compare(string? x, string? y)
    {
        if (x == null && y == null) return 0;
        if (x == null) return -1;
        if (y == null) return 1;

        int ix = 0, iy = 0;
        while (ix < x.Length && iy < y.Length)
        {
            if (char.IsDigit(x[ix]) && char.IsDigit(y[iy]))
            {
                var numX = GetNumber(x, ref ix);
                var numY = GetNumber(y, ref iy);

                var result = numX.CompareTo(numY);
                if (result != 0) return result;
            }
            else
            {
                var result = string.Compare(x, ix, y, iy, 1, StringComparison.OrdinalIgnoreCase);
                if (result != 0) return result;
                ix++;
                iy++;
            }
        }

        return x.Length.CompareTo(y.Length);
    }

    private static int GetNumber(string s, ref int index)
    {
        int start = index;
        while (index < s.Length && char.IsDigit(s[index]))
            index++;

        return int.Parse(s.Substring(start, index - start));
    }
}
