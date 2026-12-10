using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Linq;
using NetFix.Models;
using NetFix.Services.Mods;

namespace NetFix.Services;

public static class AutoDownloadService
{
    private const string TgWsProxyRepo = "Flowseal/tg-ws-proxy";
    private const string WinDivert64Sha256 = "8da085332782708d8767bcace5327a6ec7283c17cfb85e40b03cd2323a90ddc2";
    private const string PinnedTgWsProxyTag = "v1.12.0";
    private const string PinnedTgWsProxySha256 = "859575ced24c65fadfa189bef8c75611f3f0a149633e553320434625fa84d67a";
    private static readonly string InstallDir = @"C:\Zapret";

    private static readonly string[] ProtectedListFiles =
    [
        "ipset-exclude-user.txt",
        "list-exclude-user.txt",
        "list-general-user.txt"
    ];

    public static Task<string?> GetLatestTgWsProxyVersionAsync() => ComponentVersionService.GetLatestTgWsProxyVersionAsync();

    public static async Task<ZapretReleaseList> GetTgWsProxyReleasesAsync()
    {
        string? warning = null;
        var releases = new List<ZapretRelease>();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");
            var json = await http.GetStringAsync($"https://api.github.com/repos/{TgWsProxyRepo}/releases?per_page=30");
            using var doc = JsonDocument.Parse(json);
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
                if (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) continue;
                var tag = release.GetProperty("tag_name").GetString();
                if (string.IsNullOrEmpty(tag) || !release.TryGetProperty("assets", out var assets)) continue;

                string? url = null;
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString()?.ToLowerInvariant() ?? "";
                    if (!name.Contains("tgwsproxy") || !name.EndsWith(".exe")) continue;
                    url = asset.GetProperty("browser_download_url").GetString();
                    if (name.Contains("windows")) break;
                }
                if (url is null) continue;

                DateTime? published = release.TryGetProperty("published_at", out var date) && date.TryGetDateTime(out var parsed) ? parsed : null;
                releases.Add(new ZapretRelease(tag.TrimStart('v'), url, published, IsEmbedded: false));
            }
            if (releases.Count == 0)
                warning = "GitHub ответил, но релизов TgWsProxy для Windows в списке нет.";
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("download", $"Список релизов TgWsProxy через API не получен: {ex.Message}");
        }

        if (releases.Count == 0)
        {
            releases = await GetTgWsProxyReleasesFromFeedAsync();
            warning = releases.Count == 0
                ? "Не удалось получить список релизов TgWsProxy. Проверьте доступ к GitHub и повторите."
                : null;
        }
        return new ZapretReleaseList(releases, warning);
    }

    private static string TgWsProxyDownloadUrl(string tag) =>
        $"https://github.com/{TgWsProxyRepo}/releases/download/{tag}/TgWsProxy_windows.exe";

    private static async Task<List<ZapretRelease>> GetTgWsProxyReleasesFromFeedAsync()
    {
        var releases = new List<ZapretRelease>();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");
            var xml = await http.GetStringAsync($"https://github.com/{TgWsProxyRepo}/releases.atom");
            var feed = System.Xml.Linq.XDocument.Parse(xml);
            System.Xml.Linq.XNamespace atom = "http://www.w3.org/2005/Atom";
            foreach (var entry in feed.Descendants(atom + "entry"))
            {
                var href = entry.Elements(atom + "link").FirstOrDefault(l => (string?)l.Attribute("rel") == "alternate")?.Attribute("href")?.Value;
                var tag = href?[(href.LastIndexOf('/') + 1)..];
                if (string.IsNullOrEmpty(tag)) continue;
                DateTime? published = DateTime.TryParse((string?)entry.Element(atom + "updated"), out var parsed) ? parsed : null;
                releases.Add(new ZapretRelease(tag.TrimStart('v'), TgWsProxyDownloadUrl(tag), published, IsEmbedded: false));
            }
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("download", $"Лента релизов TgWsProxy не получена: {ex.Message}");
        }
        return releases;
    }

    public static async Task<bool> UpdateTgWsProxyAsync(Action<string> onLog, ZapretRelease? chosen = null)
    {
        try
        {
            onLog("Делаю резервную копию текущего состояния");
            if (await BackupService.CreateAsync(chosen is null ? "Перед обновлением TgWsProxy" : $"Перед установкой TgWsProxy {chosen.Version}", isAuto: true) is null)
            {
                onLog("Резервная копия не создана, обновление отменяю");
                return false;
            }

            ReleaseInfo? info;
            if (chosen?.ZipUrl is { } chosenUrl)
            {
                info = new ReleaseInfo { Version = chosen.Version, DownloadUrl = chosenUrl };
            }
            else
            {
                onLog("Проверяю последнюю версию TgWsProxy");
                info = await GetLatestTgWsProxyInfoAsync();
            }
            if (info is null)
            {
                onLog("Не удалось получить версию TgWsProxy с GitHub");
                return false;
            }

            var settings = SettingsService.Load();
            var exePath = GetTgWsProxyUpdateTarget();
            var dir = Path.GetDirectoryName(exePath) ?? ZapretPaths.RootV1;
            Directory.CreateDirectory(dir);

            onLog($"Скачиваю TgWsProxy {info.Version}");
            var temp = exePath + ".new";
            var downloaded = await DownloadFileAsync(info.DownloadUrl, temp, _ => { });
            if (downloaded is not null && File.Exists(temp))
                await VerifyReleaseAssetSha256IfAvailableAsync(TgWsProxyRepo, info.Version, info.DownloadUrl, temp);
            if (chosen is null && File.Exists(temp))
            {
                string actualSha256 = await UpdateService.ComputeSha256Async(temp);
                if (!string.Equals(actualSha256, PinnedTgWsProxySha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 checksum pinned TgWsProxy не совпадает.");
            }
            if (downloaded is null || !File.Exists(temp) || new FileInfo(temp).Length < 100 * 1024 || !HasExecutableHeader(temp))
            {
                onLog("Не удалось скачать TgWsProxy или файл повреждён");
                TryDeleteFile(temp, onLog);
                return false;
            }

            bool wasRunning = false;
            var targetFullPath = Path.GetFullPath(exePath);
            foreach (var process in System.Diagnostics.Process.GetProcessesByName("TgWsProxy"))
            {
                if (!ProcessSafety.IsProcessAtPath(process, targetFullPath))
                {
                    process.Dispose();
                    continue;
                }

                wasRunning = true;
                try
                {
                    process.Kill(true);
                    if (!process.WaitForExit(3000)) onLog($"TgWsProxy (PID {process.Id}) не завершился за 3 секунды");
                }
                catch (Exception ex) { onLog($"TgWsProxy не завершён: {ex.Message}"); }
                finally { process.Dispose(); }
            }

            var versionFile = Path.Combine(dir, "tgwsproxy_version.txt");
            var backupExe = exePath + ".bak";
            var previousVersion = File.Exists(versionFile) ? File.ReadAllText(versionFile) : null;
            bool hadPrevious = File.Exists(exePath);
            bool installed = false;
            try
            {
                if (hadPrevious) File.Copy(exePath, backupExe, overwrite: true);
                File.Move(temp, exePath, overwrite: true);
                File.WriteAllText(versionFile, info.Version);
                settings.TgWsProxyPath = exePath;
                SettingsService.Save(settings);
                installed = true;

                var actual = ComponentVersionService.GetInstalledTgWsProxyVersion(exePath)?.TrimStart('v');
                if (actual is not null && actual != info.Version.TrimStart('v'))
                    onLog($"Установлена версия {actual}, ожидалась {info.Version.TrimStart('v')}");
                else
                    onLog($"TgWsProxy {info.Version.TrimStart('v')} установлен");
            }
            catch (Exception ex)
            {
                onLog($"Файл не заменился: {ex.Message}");
                if (hadPrevious && File.Exists(backupExe))
                {
                    try
                    {
                        File.Copy(backupExe, exePath, overwrite: true);
                        if (previousVersion is not null) File.WriteAllText(versionFile, previousVersion);
                        onLog("Прежняя версия TgWsProxy возвращена");
                    }
                    catch (Exception restoreError)
                    {
                        onLog($"Прежнюю версию вернуть не удалось: {restoreError.Message}. Копия лежит в {backupExe}");
                        backupExe = "";
                    }
                }
            }
            finally
            {
                TryDeleteFile(temp, onLog);
                if (!string.IsNullOrEmpty(backupExe)) TryDeleteFile(backupExe, onLog);
            }

            if (wasRunning && File.Exists(exePath))
            {
                onLog("Запускаю TgWsProxy");
                UserLauncher.Open(exePath, dir);
            }
            return installed;
        }
        catch (Exception ex)
        {
            onLog($"Ошибка обновления TgWsProxy: {ex.Message}");
            return false;
        }
    }

    internal static string GetTgWsProxyUpdateTarget() =>
        Path.Combine(ZapretPaths.RootV1, "TgWsProxy.exe");

    private static bool HasExecutableHeader(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path, Action<string> onLog)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            onLog($"Временный файл {path} не удалён: {ex.Message}");
        }
    }

    public static async Task<bool> AutoInstallAllAsync(
        Action<string> onLog,
        Action<double> onProgress,
        Action<string> onError,
        bool preserveLists = true,
        bool forceReserve = false)
    {
        try
        {
            onLog("=== Запуск автоматической установки ===");
            onLog("Делаю резервную копию текущего состояния...");
            if (await BackupService.CreateAsync("Перед установкой или обновлением компонентов", isAuto: true) is null)
                onLog("⚠️ Резервная копия не создана, продолжаю установку");
            onLog("Подготовка папки установки...");

            onLog("Проверяю запущенные процессы...");
            bool zapretWasRunning = false;
            bool tgWsProxyWasRunning = false;

            bool v2Active = ZapretPaths.Active == ZapretPaths.GenerationV2;
            zapretWasRunning = !v2Active && ZapretServiceController.IsWinwsRunning();
            if (!v2Active && (zapretWasRunning || ZapretServiceController.ServiceExists()))
            {
                onLog("Останавливаю Zapret и выгружаю драйвер WinDivert...");
                if (!await ZapretServiceController.RemoveServiceAsync())
                    onLog($"⚠️ {ZapretServiceController.LastError}");
                await ZapretServiceController.UnloadDriversAsync(delete: true);
                onLog("✅ Zapret остановлен");
            }

            var tgWsProxyProcesses = System.Diagnostics.Process.GetProcessesByName("TgWsProxy");
            if (tgWsProxyProcesses.Length > 0)
            {
                tgWsProxyWasRunning = true;
                onLog($"⚠️ Обнаружено {tgWsProxyProcesses.Length} процессов TgWsProxy.exe");
                onLog("Останавливаю TgWsProxy...");

                foreach (var proc in tgWsProxyProcesses)
                {
                    try
                    {
                        proc.Kill(true);
                        proc.WaitForExit(3000);
                        proc.Dispose();
                    }
                    catch (Exception ex)
                    {
                        onLog($"⚠️ Не удалось остановить процесс TgWsProxy.exe (PID {proc.Id}): {ex.Message}");
                    }
                }

                await Task.Delay(1000);
                onLog("✅ TgWsProxy остановлен");
            }

            if (!zapretWasRunning && !tgWsProxyWasRunning)
            {
                onLog("✅ Процессы не запущены, продолжаю установку");
            }


            string mainInstallDir = @"C:\Zapret";
            string tempInstallDir = Path.Combine(Path.GetTempPath(), $"NetFix_Zapret_Temp_{Guid.NewGuid()}");

            try
            {
                bool hasExistingZapret = false;
                bool hasExistingTgWsProxy = false;
                string? existingServiceBat = null;
                string? existingTgWsProxy = null;

                if (Directory.Exists(mainInstallDir))
                {
                    existingServiceBat = FindFile(mainInstallDir, "service.bat");
                    existingTgWsProxy = FindFile(mainInstallDir, "TgWsProxy.exe");

                    hasExistingZapret = !string.IsNullOrEmpty(existingServiceBat);
                    hasExistingTgWsProxy = !string.IsNullOrEmpty(existingTgWsProxy);

                    if (hasExistingZapret || hasExistingTgWsProxy)
                    {
                        onLog("⚠️ Найдена существующая установка:");
                        if (hasExistingZapret)
                            onLog($"   • Zapret 1 (service.bat)");
                        if (hasExistingTgWsProxy)
                            onLog($"   • TgWsProxy (TgWsProxy.exe)");

                        onLog("🔄 Обновляю файлы (с заменой существующих)...");
                    }
                    else
                    {
                        onLog("📌 Обнаружена папка C:\\Zapret, обновляю файлы...");
                    }
                }
                else
                {
                    onLog("📂 Создаю папку C:\\Zapret...");
                }

                onLog("Создаю временную папку для установки...");
                Directory.CreateDirectory(tempInstallDir);

                ReleaseInfo? zapretInfo = null;
                string? zapretArchive = null;

                bool useLocalZapret = forceReserve;

                if (!useLocalZapret)
                {
                    try
                    {
                        onLog("Получаю информацию о последней версии Zapret 1...");
                        zapretInfo = await GetLatestSupportedZapretAsync();
                        if (zapretInfo != null)
                        {
                            onProgress(0.10);
                            onLog($"✅ Найдена версия Zapret 1: {zapretInfo.Version}");
                            onLog($"Загружаю архив по ссылке: {zapretInfo.DownloadUrl}");

                            zapretArchive = await DownloadFileAsync(
                                zapretInfo.DownloadUrl,
                                Path.Combine(Path.GetTempPath(), "zapret_autoinstall.zip"),
                                p => onProgress(0.10 + p * 0.30));

                            if (zapretArchive == null)
                            {
                                onLog("⚠️ Ошибка при скачивании архива Zapret 1 с GitHub.");
                                useLocalZapret = true;
                            }
                            else if (!IsReadableZip(zapretArchive))
                            {
                                onLog("⚠️ Скачанный архив Zapret 1 повреждён или недокачан, беру встроенную копию.");
                                zapretArchive = null;
                                useLocalZapret = true;
                            }
                        }
                        else
                        {
                            onLog("⚠️ Не удалось получить информацию о последней версии Zapret 1 с GitHub.");
                            useLocalZapret = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        onLog($"⚠️ Ошибка работы с GitHub для Zapret 1: {ex.Message}");
                        useLocalZapret = true;
                    }
                }

                bool skipZapretExtraction = false;
                if (useLocalZapret && hasExistingZapret && !ZapretPaths.IsInstalled(ZapretPaths.GenerationV1))
                {
                    onLog("⚠️ winws.exe не найден (возможно, его удалил антивирус), восстанавливаю Zapret 1 из встроенной копии.");
                }
                else if (useLocalZapret && hasExistingZapret)
                {
                    var manifest = ReserveComponentProvider.GetManifest();
                    string? installedVer = ComponentVersionService.GetInstalledZapretVersion(existingServiceBat);
                    if (manifest != null && !string.IsNullOrEmpty(installedVer))
                    {
                        if (installedVer == manifest.Zapret.Version || ComponentVersionService.IsNewerVersion(installedVer, manifest.Zapret.Version))
                        {
                            onLog($"⚠️ Связь с GitHub отсутствует. Установленная версия Zapret 1 ({installedVer}) новее или равна резервной ({manifest.Zapret.Version}), оставляю текущие файлы без изменений.");
                            skipZapretExtraction = true;
                            zapretInfo = new ReleaseInfo { Version = installedVer, DownloadUrl = "local://zapret" };
                        }
                    }
                }

                if (useLocalZapret && !skipZapretExtraction)
                {
                    onLog("ℹ️ Переключаюсь на встроенный архив Zapret 1...");
                    var manifest = ReserveComponentProvider.GetManifest();
                    if (manifest is null)
                    {
                        onError("❌ Не удалось загрузить манифест встроенных резервных копий.");
                        return false;
                    }

                    zapretInfo = new ReleaseInfo { Version = manifest.Zapret.Version, DownloadUrl = "embedded://zapret" };
                    onProgress(0.10);

                    onLog("ℹ️ Атрибуция компонентов резервной копии:");
                    onLog($"   • Zapret: bol-van/Flowseal (лицензия MIT, версия: {manifest.Zapret.Version} от {manifest.Zapret.ReleaseDate})");

                    onLog($"Копирую встроенный архив Zapret 1 (версия: {zapretInfo.Version})...");
                    string zapretDest = Path.Combine(Path.GetTempPath(), "zapret_autoinstall.zip");
                    using (var srcStream = ReserveComponentProvider.GetZapretStream())
                    {
                        if (srcStream is null)
                        {
                            onError("❌ Встроенный ресурс Zapret 1 не найден.");
                            return false;
                        }
                        using (var destStream = new FileStream(zapretDest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            await srcStream.CopyToAsync(destStream);
                        }
                    }

                    onLog("Проверяю контрольную сумму архива Zapret 1...");
                    if (!await ReserveComponentProvider.VerifyFileHashAsync(zapretDest, manifest.Zapret.Sha256))
                    {
                        onError("❌ Ошибка проверки целостности резервной копии Zapret 1 (хэш не совпадает).\n\nВозможные причины:\n• Файл резервной копии поврежден в процессе сборки\n• Резервный архив был модифицирован сторонней программой\n\nРекомендуется выполнить ручную установку или перекачать NetFix.");
                        return false;
                    }

                    zapretArchive = zapretDest;
                    onProgress(0.40);
                }

                if (!skipZapretExtraction)
                {
                    onLog("✅ Zapret 1 успешно скопирован/скачан");
                    onLog("Распаковываю Zapret 1 в TEMP папку...");

                    var zapretPath = await ExtractArchiveAsync(zapretArchive, tempInstallDir);
                    onProgress(0.50);

                    var preservedFiles = new List<(string Source, string Backup)>();
                    if (preserveLists)
                    {
                        string listsDir = Path.Combine(mainInstallDir, "lists");
                        if (Directory.Exists(listsDir))
                        {
                            onLog("📋 Сохраняю пользовательские файлы lists...");
                            foreach (var fileName in ProtectedListFiles)
                            {
                                var src = Path.Combine(listsDir, fileName);
                                if (File.Exists(src))
                                {
                                    var backup = Path.Combine(Path.GetTempPath(), $"NetFix_Preserve_{Guid.NewGuid()}_{fileName}");
                                    File.Copy(src, backup, true);
                                    preservedFiles.Add((src, backup));
                                    onLog($"  → {fileName} сохранён");
                                }
                            }
                            if (preservedFiles.Count > 0)
                                onLog($"✅ Сохранено {preservedFiles.Count} файлов");
                            else
                                onLog("⚠️ Ни один из защищаемых файлов не найден");
                        }
                    }

                    Directory.CreateDirectory(mainInstallDir);
                    SecurityGuards.RestrictDirectoryToAdministrators(mainInstallDir);
                    onLog("Копирую файлы в C:\\Zapret (с заменой существующих)...");
                    if (!MoveDirectoryContents(tempInstallDir, mainInstallDir))
                    {
                        onError("❌ Не все файлы скопировались в C:\\Zapret. Установка прервана, чтобы не оставить смесь старых и новых бинарников.");
                        return false;
                    }
                    await VerifyWinDivert64DriverAsync(mainInstallDir);

                    if (preservedFiles.Count > 0)
                    {
                        onLog("📋 Восстанавливаю пользовательские файлы...");
                        foreach (var (source, backup) in preservedFiles)
                        {
                            try
                            {
                                var dir = Path.GetDirectoryName(source);
                                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                                File.Copy(backup, source, true);
                                File.Delete(backup);
                                onLog($"  → {Path.GetFileName(source)} восстановлен");
                            }
                            catch (Exception ex)
                            {
                                onLog($"  ⚠️ {Path.GetFileName(source)}: {ex.Message}");
                            }
                        }
                        onLog("✅ Пользовательские файлы восстановлены");
                    }

                    if (!preserveLists)
                    {
                        string listsDir = Path.Combine(mainInstallDir, "lists");
                        if (Directory.Exists(listsDir))
                        {
                            foreach (var fileName in ProtectedListFiles)
                            {
                                var filePath = Path.Combine(listsDir, fileName);
                                try
                                {
                                    if (File.Exists(filePath))
                                    {
                                        File.Delete(filePath);
                                        onLog($"  → {fileName} удалён (будут использованы стандартные)");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    onLog($"  ⚠️ {fileName}: {ex.Message}");
                                }
                            }
                        }
                    }
                }

                onLog("Проверяю результат установки...");
                if (!IsInstallationSuccessful(mainInstallDir))
                {
                    onError($"❌ Установка завершена, но не найдены необходимые файлы в {mainInstallDir}\n\nВозможные причины:\n• Архив поврежден\n• Неправильная структура архива\n• Защита системы от перезаписи важных файлов");
                    return false;
                }

                onLog("Ищу файл service.bat...");
                var serviceBat = FindFile(mainInstallDir, "service.bat");

                onLog($"✅ service.bat найден: {serviceBat}");
                onProgress(0.60);

                ReleaseInfo? tgWsInfo = null;
                string? tgWsExe = null;
                Directory.CreateDirectory(tempInstallDir);

                bool useLocalTgWs = forceReserve;

                if (!useLocalTgWs)
                {
                    try
                    {
                        onLog("Получаю информацию о последней версии TgWsProxy...");
                        tgWsInfo = await GetLatestTgWsProxyInfoAsync();
                        if (tgWsInfo != null)
                        {
                            onProgress(0.65);
                            onLog($"✅ Найдена версия TgWsProxy: {tgWsInfo.Version}");
                            onLog("Скачиваю TgWsProxy...");

                            tgWsExe = await DownloadFileAsync(
                                tgWsInfo.DownloadUrl,
                                Path.Combine(tempInstallDir, "TgWsProxy.download"),
                                p => onProgress(0.65 + p * 0.30));

                            if (tgWsExe is not null && !IsWindowsExecutable(tgWsExe))
                            {
                                onLog("⚠️ Скачанный TgWsProxy повреждён или недокачан.");
                                tgWsExe = null;
                            }
                            if (tgWsExe is not null)
                                tgWsExe = MoveIntoPlace(tgWsExe, Path.Combine(mainInstallDir, "TgWsProxy.exe"), onLog);

                            if (tgWsExe == null)
                            {
                                onLog("⚠️ Не удалось скачать новую версию TgWsProxy с GitHub.");
                                useLocalTgWs = true;
                            }
                            else
                            {
                                onLog($"✅ TgWsProxy успешно скачан: {tgWsExe}");
                                onProgress(0.95);
                            }
                        }
                        else
                        {
                            onLog("⚠️ Не удалось получить информацию о TgWsProxy с GitHub.");
                            useLocalTgWs = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        onLog($"⚠️ Ошибка работы с GitHub для TgWsProxy: {ex.Message}");
                        useLocalTgWs = true;
                    }
                }

                bool skipTgWsExtraction = false;
                if (useLocalTgWs && hasExistingTgWsProxy && File.Exists(existingTgWsProxy))
                {
                    var manifest = ReserveComponentProvider.GetManifest();
                    string? installedVer = ComponentVersionService.GetInstalledTgWsProxyVersion(existingTgWsProxy);
                    if (manifest != null && !string.IsNullOrEmpty(installedVer))
                    {
                        if (installedVer == manifest.TgWsProxy.Version || ComponentVersionService.IsNewerVersion(installedVer, manifest.TgWsProxy.Version))
                        {
                            onLog($"⚠️ Связь с GitHub отсутствует. Установленная версия TgWsProxy ({installedVer}) новее или равна резервной ({manifest.TgWsProxy.Version}), оставляю текущий файл без изменений.");
                            skipTgWsExtraction = true;
                            tgWsExe = existingTgWsProxy;
                            tgWsInfo = new ReleaseInfo { Version = installedVer, DownloadUrl = "local://tgwsproxy" };
                        }
                    }
                }

                if (useLocalTgWs && !skipTgWsExtraction)
                {
                    onLog("ℹ️ Переключаюсь на встроенный файл TgWsProxy...");
                    var manifest = ReserveComponentProvider.GetManifest();
                    if (manifest is null)
                    {
                        onError("❌ Не удалось загрузить манифест встроенных резервных копий.");
                        return false;
                    }

                    tgWsInfo = new ReleaseInfo { Version = manifest.TgWsProxy.Version, DownloadUrl = "embedded://tgwsproxy" };
                    onLog($"   • TgWsProxy: Flowseal (лицензия MIT, версия: {manifest.TgWsProxy.Version} от {manifest.TgWsProxy.ReleaseDate})");
                    onLog("spacer");

                    onLog($"Копирую встроенный файл TgWsProxy (версия: {tgWsInfo.Version})...");
                    string tgWsDest = Path.Combine(tempInstallDir, "TgWsProxy.reserve");

                    using (var srcStream = ReserveComponentProvider.GetTgWsProxyStream())
                    {
                        if (srcStream is null)
                        {
                            onError("❌ Встроенный ресурс TgWsProxy не найден.");
                            return false;
                        }
                        using (var destStream = new FileStream(tgWsDest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            await srcStream.CopyToAsync(destStream);
                        }
                    }

                    onLog("Проверяю контрольную сумму файла TgWsProxy...");
                    if (!await ReserveComponentProvider.VerifyFileHashAsync(tgWsDest, manifest.TgWsProxy.Sha256))
                    {
                        onError("❌ Ошибка проверки целостности резервной копии TgWsProxy (хэш не совпадает).\n\nВозможные причины:\n• Файл резервной копии поврежден в процессе сборки\n• Исполняемый файл был модифицирован сторонней программой\n\nРекомендуется выполнить ручную установку или перекачать NetFix.");
                        return false;
                    }

                    tgWsExe = MoveIntoPlace(tgWsDest, Path.Combine(mainInstallDir, "TgWsProxy.exe"), onLog);
                    if (tgWsExe is null)
                    {
                        onError("❌ Не удалось заменить TgWsProxy.exe: файл занят. Закройте TgWsProxy и повторите.");
                        return false;
                    }
                    onProgress(0.95);
                }

                onLog("Сохраняю настройки в приложении...");
                var settings = SettingsService.Load();
                if (!v2Active) settings.ZapretPath = serviceBat;
                settings.TgWsProxyPath = tgWsExe;
                settings.PinnedZapretVersion = null;
                SettingsService.Save(settings);

                try
                {
                    if (zapretInfo != null && !string.IsNullOrEmpty(serviceBat))
                    {
                        var zapretDir = Path.GetDirectoryName(serviceBat);
                        if (!string.IsNullOrEmpty(zapretDir))
                        {
                            var versionFile = Path.Combine(zapretDir, "version.txt");
                            File.WriteAllText(versionFile, zapretInfo.Version);
                            onLog($"✓ Сохранена версия Zapret 1: {zapretInfo.Version}");
                        }
                    }

                    if (tgWsInfo != null && !string.IsNullOrEmpty(tgWsExe))
                    {
                        var tgWsDir = Path.GetDirectoryName(tgWsExe);
                        if (!string.IsNullOrEmpty(tgWsDir))
                        {
                            var versionFile = Path.Combine(tgWsDir, "tgwsproxy_version.txt");
                            File.WriteAllText(versionFile, tgWsInfo.Version);
                            onLog($"✓ Сохранена версия TgWsProxy: {tgWsInfo.Version}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    onLog($"⚠️ Не удалось сохранить версии: {ex.Message}");
                }

                onLog("");
                onLog("Проверяю необходимость перезапуска процессов...");

                if (zapretWasRunning)
                {
                    var currentConfig = ZapretConfigService.LoadCache()?.CurrentConfig;
                    if (!string.IsNullOrEmpty(serviceBat) && !string.IsNullOrEmpty(currentConfig))
                    {
                        onLog($"Перезапускаю Zapret с конфигом {currentConfig}...");
                        if (await ZapretConfigService.ApplyConfigAsync(serviceBat, currentConfig))
                            onLog("✅ Zapret перезапущен");
                        else
                            onLog($"⚠️ Zapret не запустился: {ZapretConfigService.LastApplyError}");
                    }
                    else
                    {
                        onLog("ℹ️ Zapret был остановлен для обновления");
                        onLog("Запустите его через панель сервисов");
                    }
                }

                if (tgWsProxyWasRunning && !string.IsNullOrEmpty(tgWsExe))
                {
                    onLog("Перезапускаю TgWsProxy...");
                    try
                    {
                        UserLauncher.Open(tgWsExe);
                        onLog("✅ TgWsProxy перезапущен");
                    }
                    catch (Exception ex)
                    {
                        onLog($"⚠️ Не удалось перезапустить TgWsProxy: {ex.Message}");
                        onLog("Вы можете запустить его вручную через панель сервисов");
                    }
                }

                if (!zapretWasRunning && !tgWsProxyWasRunning)
                {
                    onLog("ℹ️ Процессы не были запущены, перезапуск не требуется");
                }

                onProgress(1.0);

                onLog("");
                onLog("✓ Установка завершена успешно!");
                onLog("Можно закрыть окно и начать использовать приложение.");
                return true;
            }
            finally
            {
                if (Directory.Exists(tempInstallDir))
                {
                    try { Directory.Delete(tempInstallDir, true); }
                    catch { }
                }
            }
        }
        catch (NotSupportedException ex)
        {
            onError($"❌ Ошибка формата архива: {ex.Message}");
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            onError($"❌ Ошибка доступа: {ex.Message}\n\nПопробуйте запустить приложение от имени администратора.");
            return false;
        }
        catch (Exception ex)
        {
            onError($"❌ Неизвестная ошибка: {ex.Message}");
            return false;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private static async Task VerifyWinDivert64DriverAsync(string root)
    {
        string driverPath = Path.Combine(root, "bin", "WinDivert64.sys");
        if (!File.Exists(driverPath)) return;

        string actualSha256 = await UpdateService.ComputeSha256Async(driverPath);
        if (!string.Equals(actualSha256, WinDivert64Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 checksum WinDivert64.sys не совпадает; установка отменена.");
    }

    private static bool MoveDirectoryContents(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        bool allOk = true;

        foreach (var filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourceDir, filePath);
            var targetFilePath = Path.Combine(targetDir, relativePath);

            var targetDirPath = Path.GetDirectoryName(targetFilePath);
            if (!string.IsNullOrEmpty(targetDirPath))
            {
                Directory.CreateDirectory(targetDirPath);
            }

            try
            {
                File.Copy(filePath, targetFilePath, true);
            }
            catch
            {
                // раньше ошибка копирования просто проглатывалась
                allOk = false;
            }
        }

        return allOk;
    }

    private static bool IsInstallationSuccessful(string targetDir)
    {
        var serviceBat = FindFile(targetDir, "service.bat");
        var winws = FindFile(targetDir, "winws.exe") ?? FindFile(targetDir, "winws2.exe");

        // для Zapret нужны оба маркера, одного TgWsProxy недостаточно
        return !string.IsNullOrEmpty(serviceBat) && !string.IsNullOrEmpty(winws);
    }

    private static async Task<ReleaseInfo?> GetLatestSupportedZapretAsync()
    {
        var available = await ZapretVersionService.GetAvailableAsync();
        var release = available.Releases.FirstOrDefault(r => !r.IsEmbedded && !string.IsNullOrEmpty(r.ZipUrl));
        return release is null ? null : new ReleaseInfo { Version = release.Version, DownloadUrl = release.ZipUrl! };
    }

    private static Task<ReleaseInfo?> GetLatestTgWsProxyInfoAsync()
    {
        var pinned = new ReleaseInfo
        {
            Version = PinnedTgWsProxyTag,
            DownloadUrl = TgWsProxyDownloadUrl(PinnedTgWsProxyTag)
        };
        return Task.FromResult<ReleaseInfo?>(pinned);
    }

    private static async Task<ReleaseInfo?> GetTgWsProxyInfoFromApiAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");

            var json = await http.GetStringAsync($"https://api.github.com/repos/{TgWsProxyRepo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var version = root.GetProperty("tag_name").GetString() ?? "unknown";
            if (!root.TryGetProperty("assets", out var assets)) return null;

            var executables = assets.EnumerateArray()
                .Select(a => (Name: a.GetProperty("name").GetString()?.ToLowerInvariant() ?? "", Url: a.GetProperty("browser_download_url").GetString() ?? ""))
                .Where(a => a.Name.Contains("tgwsproxy") && a.Name.EndsWith(".exe"))
                .OrderByDescending(a => a.Name.Contains("windows"))
                .ToList();
            return executables.Count == 0 ? null : new ReleaseInfo { Version = version, DownloadUrl = executables[0].Url };
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("download", $"Релиз TgWsProxy через API не получен: {ex.Message}");
            return null;
        }
    }

    public static event Action<long, long>? DownloadBytesChanged;

    internal const long MaxComponentDownloadBytes = 512L * 1024 * 1024;

    internal static async Task VerifyReleaseAssetSha256IfAvailableAsync(string repo, string tag, string downloadUrl, string localPath)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri))
            throw new InvalidDataException($"Некорректный URL загрузки для {repo} {tag}.");
        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 checksum можно проверить только для GitHub release: {repo} {tag}.");

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) throw new InvalidDataException($"Не найден asset для {repo} {tag}.");
        var assetName = Uri.UnescapeDataString(segments[^1].TrimEnd('/'));
        if (assetName.Length == 0) throw new InvalidDataException($"Не найден asset для {repo} {tag}.");

        string? expectedSha256 = await UpdateService.TryResolveReleaseAssetSha256Async(repo, tag, assetName);
        if (string.IsNullOrEmpty(expectedSha256))
            throw new InvalidDataException($"GitHub не вернул SHA-256 checksum для {repo} {tag} {assetName}; установка отменена.");

        string actualSha256 = await UpdateService.ComputeSha256Async(localPath);
        if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 checksum не совпадает для {repo} {tag} {assetName}.");
    }

    internal static async Task<string?> DownloadFileAsync(
        string url,
        string destinationPath,
        Action<double> onProgress)
    {
        bool createdByThisCall = false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");

            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;
            if (totalBytes > MaxComponentDownloadBytes)
                throw new InvalidDataException("Файл слишком большой.");
            using var stream = await response.Content.ReadAsStreamAsync();
            if (File.Exists(destinationPath)) File.Delete(destinationPath);
            using var fileStream = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            createdByThisCall = true;

            var buffer = new byte[81920];
            long downloaded = 0;
            int bytesRead;

            while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                if (downloaded + bytesRead > MaxComponentDownloadBytes)
                    throw new InvalidDataException("Файл слишком большой.");
                await fileStream.WriteAsync(buffer, 0, bytesRead);
                downloaded += bytesRead;
                DownloadBytesChanged?.Invoke(downloaded, totalBytes);

                if (totalBytes > 0)
                {
                    onProgress((double)downloaded / totalBytes);
                }
            }

            if (totalBytes > 0 && downloaded != totalBytes)
                throw new IOException($"Скачано {downloaded} из {totalBytes} байт");

            return destinationPath;
        }
        catch
        {
            try { if (createdByThisCall && File.Exists(destinationPath)) File.Delete(destinationPath); } catch (IOException) { }
            return null;
        }
    }

    internal static bool IsReadableZip(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Count > 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Архив {path} не открывается: {ex.Message}");
            return false;
        }
    }

    private static bool IsWindowsExecutable(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return file.Length > 64 * 1024 && file.ReadByte() == 'M' && file.ReadByte() == 'Z';
        }
        catch (IOException ex)
        {
            Console.WriteLine($"Файл {path} не прочитан: {ex.Message}");
            return false;
        }
    }

    private static string? MoveIntoPlace(string source, string target, Action<string> onLog)
    {
        try
        {
            File.Move(source, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onLog($"⚠️ Не удалось заменить {Path.GetFileName(target)}: {ex.Message}");
            return null;
        }
    }

    internal static async Task<string> ExtractArchiveAsync(string archivePath, string destinationDir)
    {
        try
        {
            await Task.Run(() =>
            {
                if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using (var checkArchive = ZipFile.OpenRead(archivePath))
                        ZipArchiveSafety.Validate(checkArchive, maxUncompressedBytes: MaxComponentDownloadBytes * 4, maxEntryBytes: MaxComponentDownloadBytes);
                    ZipFile.ExtractToDirectory(archivePath, destinationDir, overwriteFiles: true);
                }
                else
                {
                    throw new NotSupportedException(
                        "RAR архивы не поддерживаются автоматической установкой.\n" +
                        "Пожалуйста, скачайте ZIP версию Zapret с GitHub или установите вручную.");
                }

                var serviceBatPath = FindFile(destinationDir, "service.bat");
                if (string.IsNullOrEmpty(serviceBatPath))
                {
                    throw new FileNotFoundException("Файл service.bat не найден в распакованном архиве.");
                }

                var batDir = Path.GetDirectoryName(serviceBatPath);
                if (!string.IsNullOrEmpty(batDir) && !batDir.Equals(destinationDir, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var dir in Directory.GetDirectories(batDir))
                    {
                        var destDir = Path.Combine(destinationDir, Path.GetFileName(dir));
                        if (Directory.Exists(destDir))
                        {
                            Directory.Delete(destDir, true);
                        }
                        Directory.Move(dir, destDir);
                    }

                    foreach (var file in Directory.GetFiles(batDir))
                    {
                        var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
                        File.Move(file, destFile, overwrite: true);
                    }

                    string relative = Path.GetRelativePath(destinationDir, batDir);
                    string firstSegment = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    if (!string.IsNullOrEmpty(firstSegment))
                    {
                        string topLevelDirToDelete = Path.Combine(destinationDir, firstSegment);
                        if (Directory.Exists(topLevelDirToDelete))
                        {
                            Directory.Delete(topLevelDirToDelete, true);
                        }
                    }
                }
            });
        }
        catch (NotSupportedException)
        {
            throw;
        }
        catch (FileNotFoundException ex)
        {
            throw new Exception(ex.Message);
        }
        catch (Exception ex) when (ex.Message.Contains("Central Directory") || ex.Message.Contains("ZIP") || ex.Message.Contains("archive"))
        {
            throw new NotSupportedException(
                "RAR архивы не поддерживаются автоматической установкой.\n" +
                "Пожалуйста, скачайте ZIP версию Zapret с GitHub или установите вручную.");
        }
        catch (Exception ex)
        {
            throw new Exception($"Ошибка распаковки архива: {ex.Message}");
        }

        return destinationDir;
    }

    internal static string? FindFile(string directory, string fileName)
    {
        try
        {
            var files = Directory.GetFiles(directory, fileName, SearchOption.AllDirectories);
            return files.FirstOrDefault(f => !ZapretPaths.IsInsideV2(f) || ZapretPaths.IsInsideV2(directory));
        }
        catch
        {
            return null;
        }
    }

    private class ReleaseInfo
    {
        public string Version { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
    }
}
