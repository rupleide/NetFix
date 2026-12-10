using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Xml.Linq;
using NetFix.Models;

namespace NetFix.Services;

public static class ZapretVersionService
{
    private const string RELEASES_URL = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases?per_page=40";
    private const string RELEASES_FEED_URL = "https://github.com/Flowseal/zapret-discord-youtube/releases.atom";
    private const string RELEASE_ZIP_URL_FORMAT = "https://github.com/Flowseal/zapret-discord-youtube/releases/download/{0}/zapret-discord-youtube-{0}.zip";

    private static readonly TimeSpan ReleaseCacheTtl = TimeSpan.FromHours(6);

    private static string ReleaseCachePath(int generation) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix",
        generation == ZapretPaths.GenerationV2 ? "zapret_releases_v2.json" : "zapret_releases.json");

    private static readonly string[] PreservedRelativePaths =
    [
        @"lists\ipset-exclude-user.txt",
        @"lists\list-exclude-user.txt",
        @"lists\list-general-user.txt",
        @"lists\ipset-all.txt",
        @"utils\game_filter.enabled",
        @"utils\youtube_ws.enabled"
    ];

    private const string ReleaseManifestFile = "netfix_release_files.txt";

    private static readonly HashSet<string> KeptInPlaceFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "TgWsProxy.exe",
        "tgwsproxy_version.txt"
    };

    public static async Task<ZapretReleaseList> GetAvailableAsync(bool forceRefresh = false, int generation = ZapretPaths.GenerationV1, CancellationToken ct = default)
    {
        var cache = LoadReleaseCache(generation);
        if (!forceRefresh && cache is not null && DateTime.Now - cache.FetchedAt < ReleaseCacheTtl)
            return WithEmbedded(cache.Releases, null, generation);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");

        List<ZapretRelease>? fetched = null;
        for (int attempt = 0; attempt < 3 && !ct.IsCancellationRequested; attempt++)
        {
            fetched = await TryFetchFromApiAsync(http, ct);
            if (fetched is not null && fetched.Any(r => IsSupportedForGeneration(r.Version, generation))) break;

            var fromFeed = await TryFetchFromFeedAsync(http, ct);
            if (fromFeed is not null)
            {
                fetched = (fetched ?? []).Concat(fromFeed.Where(f => fetched is null || fetched.All(x => x.Version != f.Version))).ToList();
                if (fetched.Any(r => IsSupportedForGeneration(r.Version, generation))) break;
            }
            if (attempt < 2) await Task.Delay(1500, ct);
        }
        bool reachedGitHub = fetched is { Count: > 0 };
        if (reachedGitHub && fetched!.Any(r => IsSupportedForGeneration(r.Version, generation)))
        {
            SaveReleaseCache(new ZapretReleaseCache(DateTime.Now, fetched), generation);
            return WithEmbedded(fetched, null, generation);
        }

        if (cache is not null)
            return WithEmbedded(cache.Releases,
                $"GitHub сейчас не отвечает, показан список от {cache.FetchedAt:dd.MM HH:mm}.", generation);

        if (reachedGitHub && generation == ZapretPaths.GenerationV2)
            return WithEmbedded([], "GitHub ответил, но релиз Zapret 2 в списке не найден. Попробуйте позже.", generation);

        return WithEmbedded([], generation == ZapretPaths.GenerationV2
            ? "Список версий Zapret 2 с GitHub не загрузился (нет доступа к GitHub или исчерпан лимит запросов), доступна только встроенная версия. Попробуйте позже."
            : "Список версий с GitHub не загрузился (нет доступа к GitHub или исчерпан лимит запросов), доступна только встроенная версия. Попробуйте позже.", generation);
    }

    private static ZapretReleaseList WithEmbedded(List<ZapretRelease> releases, string? warning, int generation)
    {
        var result = releases.Where(r => IsSupportedForGeneration(r.Version, generation)).ToList();
        var embedded = ReserveComponentProvider.ZapretMetadataFor(generation);
        if (embedded is not null && result.All(r => r.Version != embedded.Version))
            result.Add(new ZapretRelease(embedded.Version, null, null, IsEmbedded: true));
        return new ZapretReleaseList(result, warning);
    }

    private const int MaxSupportedMajorVersion = 1;

    public static bool IsSupportedStableVersion(string version) => IsSupportedForGeneration(version, ZapretPaths.GenerationV1);

    public static bool IsSupportedForGeneration(string version, int generation)
    {
        var clean = version.Trim().TrimStart('v', 'V');
        if (clean.Contains('-') || clean.Contains("rc", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("beta", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("alpha", StringComparison.OrdinalIgnoreCase))
            return false;

        var majorText = clean.Split('.')[0];
        if (!int.TryParse(majorText, out int major)) return false;
        return generation == ZapretPaths.GenerationV2 ? major == 2 : major <= MaxSupportedMajorVersion;
    }

    private static async Task<List<ZapretRelease>?> TryFetchFromApiAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            var json = await http.GetStringAsync(RELEASES_URL, ct);
            using var doc = JsonDocument.Parse(json);
            var releases = new List<ZapretRelease>();

            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
                if (release.TryGetProperty("prerelease", out var prerelease) && prerelease.GetBoolean()) continue;
                var version = release.GetProperty("tag_name").GetString();
                if (string.IsNullOrEmpty(version)) continue;

                var zipUrl = release.GetProperty("assets").EnumerateArray()
                    .Select(a => (Name: a.GetProperty("name").GetString() ?? "", Url: a.GetProperty("browser_download_url").GetString()))
                    .FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).Url;
                if (zipUrl is null) continue;

                DateTime? published = release.TryGetProperty("published_at", out var p) && p.TryGetDateTime(out var d) ? d : null;
                releases.Add(new ZapretRelease(version, zipUrl, published, IsEmbedded: false));
            }
            Log($"С GitHub API получено версий: {releases.Count}");
            return releases;
        }
        catch (Exception ex)
        {
            Log($"GitHub API не дал список версий: {ex.GetType().Name}: {ex.Message}. Пробую ленту релизов");
            return null;
        }
    }

    private static async Task<List<ZapretRelease>?> TryFetchFromFeedAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            var xml = await http.GetStringAsync(RELEASES_FEED_URL, ct);
            var feed = XDocument.Parse(xml);
            XNamespace atom = "http://www.w3.org/2005/Atom";
            var releases = new List<ZapretRelease>();

            foreach (var entry in feed.Root?.Elements(atom + "entry") ?? [])
            {
                var link = entry.Element(atom + "link")?.Attribute("href")?.Value;
                var version = link is null ? null : link[(link.LastIndexOf('/') + 1)..];
                if (string.IsNullOrEmpty(version)) continue;

                DateTime? updated = DateTime.TryParse(entry.Element(atom + "updated")?.Value, out var d) ? d : null;
                releases.Add(new ZapretRelease(version, string.Format(RELEASE_ZIP_URL_FORMAT, version), updated, IsEmbedded: false));
            }
            Log($"Из ленты релизов получено версий: {releases.Count}");
            return releases;
        }
        catch (Exception ex)
        {
            Log($"Лента релизов не загрузилась: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static ZapretReleaseCache? LoadReleaseCache(int generation)
    {
        try
        {
            var path = ReleaseCachePath(generation);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<ZapretReleaseCache>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            Log($"Кэш списка версий не прочитан: {ex.Message}");
            return null;
        }
    }

    private static void SaveReleaseCache(ZapretReleaseCache cache, int generation)
    {
        try
        {
            var path = ReleaseCachePath(generation);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(cache));
        }
        catch (Exception ex)
        {
            Log($"Кэш списка версий не сохранён: {ex.Message}");
        }
    }

    public static async Task<string?> GetLatestVersionAsync(int generation, CancellationToken ct = default)
    {
        var releases = await GetAvailableAsync(false, generation, ct);
        return releases.Releases.FirstOrDefault(r => !r.IsEmbedded)?.Version;
    }

    public static async Task<bool> UpdateToLatestAsync(int generation, Action<string> onLog, CancellationToken ct = default)
    {
        var releases = await GetAvailableAsync(true, generation, ct);
        var latest = releases.Releases.FirstOrDefault(r => !r.IsEmbedded);
        if (latest is null)
        {
            onLog(releases.Warning ?? "Версии не найдены");
            return false;
        }

        var installed = ComponentVersionService.GetInstalledZapretVersion(ZapretPaths.ServiceBatFor(generation));
        if (!string.IsNullOrEmpty(installed) && !ComponentVersionService.IsNewerVersion(latest.Version, installed))
        {
            onLog($"Zapret {installed} уже последняя версия");
            return true;
        }

        return await InstallAsync(latest, pinVersion: false, onLog, generation, ct);
    }

    public static async Task<bool> InstallAsync(ZapretRelease release, bool pinVersion, Action<string> onLog,
        int generation = ZapretPaths.GenerationV1, CancellationToken ct = default)
    {
        string root = ZapretPaths.RootFor(generation);
        bool isActiveGeneration = generation == ZapretPaths.Active;
        void Step(string text)
        {
            onLog(text);
            Log($"Установка {release.Version}: {text}");
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), $"NetFix_ZapretVersion_{Guid.NewGuid():N}");
        try
        {
            Step("Делаю резервную копию текущего состояния");
            var backup = await BackupService.CreateAsync($"Перед установкой Zapret {(generation == ZapretPaths.GenerationV2 ? "2 " : "")}{release.Version}", isAuto: true, ct: ct);
            if (backup is null)
            {
                Step("Резервная копия не создана, установку отменяю");
                return false;
            }

            Directory.CreateDirectory(tempRoot);
            var fetched = await GetArchiveAsync(release, generation, tempRoot, Step, ct);
            if (fetched is not { } got) return false;
            var archive = got.Path;
            if (got.Version != release.Version) release = release with { Version = got.Version, IsEmbedded = true };

            Step("Распаковываю архив");
            var extracted = Path.Combine(tempRoot, "extracted");
            Directory.CreateDirectory(extracted);
            await AutoDownloadService.ExtractArchiveAsync(archive, extracted);

            bool wasRunning = isActiveGeneration && ZapretServiceController.IsWinwsRunning();
            if (isActiveGeneration)
            {
                Step("Останавливаю Zapret и драйвер WinDivert");
                if (!await ZapretServiceController.RemoveServiceAsync(ct))
                {
                    Step(ZapretServiceController.LastError ?? "Не удалось удалить службу zapret");
                    return false;
                }
                await ZapretServiceController.UnloadDriversAsync(delete: true, ct);
            }

            var preserved = Path.Combine(tempRoot, "preserved");
            SavePreserved(preserved, root, extracted);

            Step($"Заменяю файлы в {root}");
            string? stash = null;
            try
            {
                if (generation == ZapretPaths.GenerationV2 && Directory.Exists(root))
                {
                    string stashPath = root + ".old";
                    if (Directory.Exists(stashPath)) Directory.Delete(stashPath, recursive: true);
                    try
                    {
                        Directory.Move(root, stashPath);
                    }
                    catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
                    {
                        Step($"Папка {root} занята другой программой: {moveError.Message}. Закройте её в Проводнике или добавьте {ZapretPaths.RootFor(ZapretPaths.GenerationV1)} в исключения антивируса и повторите. Прежняя версия не тронута");
                        await RestartPreviousAsync(wasRunning, root, Step);
                        return false;
                    }
                    stash = stashPath;
                }
                ReplaceZapretFiles(extracted, root, generation);
                RestorePreserved(preserved, root);
                WriteReleaseManifest(root, extracted);
            }
            catch (Exception ex)
            {
                Step($"Файлы не заменились: {ex.Message}");
                if (stash is not null)
                {
                    try
                    {
                        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                        Directory.Move(stash, root);
                        Step("Прежняя версия возвращена");
                    }
                    catch (Exception restoreError)
                    {
                        Step($"Прежнюю версию вернуть не удалось: {restoreError.Message}. Файлы лежат в {stash}");
                    }
                }
                if (backup is not null)
                {
                    Step("Возвращаю прежнее состояние из резервной копии");
                    await BackupService.RestoreAsync(backup, onLog, makeBackupFirst: false, ct);
                }
                return false;
            }

            if (stash is not null)
            {
                try { Directory.Delete(stash, recursive: true); }
                catch (Exception ex) { Log($"Папка {stash} не удалена: {ex.Message}"); }
            }

            var currentSettings = SettingsService.Load();
            var installedMods = Mods.ModScanner.ScanAll(currentSettings.ActiveStrategyMods, currentSettings.ActiveListMods, currentSettings.ActiveHostsMods);
            var (modsOk, modsError) = Mods.ModActivator.ApplyListMods(installedMods.Where(m => m.Type == NetFix.Models.ModType.List).ToList(), generation);
            Step(modsOk ? "Списки доменов из модов применены" : modsError ?? "Списки модов не применились");

            ZapretExtraDomains.EnsureTelegramLinksForZapret2();

            var serviceBat = Path.Combine(root, "service.bat");
            await File.WriteAllTextAsync(Path.Combine(root, "version.txt"), release.Version, ct);
            var settings = SettingsService.Load();
            if (isActiveGeneration) settings.ZapretPath = serviceBat;
            if (pinVersion || generation == ZapretPaths.GenerationV1)
                settings.PinnedZapretVersion = pinVersion ? release.Version : null;
            SettingsService.Save(settings);
            Step(pinVersion
                ? $"Установлен Zapret {release.Version}. Напоминать об обновлении Zapret не буду, пока не нажмёте «Обновить»"
                : $"Установлен Zapret {release.Version}");

            if (!wasRunning) return true;

            var config = ZapretConfigService.LoadCache()?.CurrentConfig;
            if (string.IsNullOrEmpty(config) || !File.Exists(Path.Combine(root, config)))
            {
                Step($"Конфига «{config}» в версии {release.Version} нет, выберите конфиг заново");
                return true;
            }

            Step($"Запускаю Zapret с конфигом {config}");
            if (!await ZapretConfigService.ApplyConfigAsync(serviceBat, config))
                Step(ZapretConfigService.LastApplyError ?? "Zapret не запустился");
            return true;
        }
        catch (Exception ex)
        {
            Step($"Ошибка: {ex.Message}. Можно вернуть прежнее состояние из резервной копии.");
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
            catch (Exception ex) { Log($"Временная папка {tempRoot} не удалена: {ex.Message}"); }
        }
    }

    private static async Task RestartPreviousAsync(bool wasRunning, string root, Action<string> step)
    {
        if (!wasRunning) return;
        var config = ZapretConfigService.LoadCache()?.CurrentConfig;
        if (string.IsNullOrEmpty(config) || !File.Exists(Path.Combine(root, config))) return;
        step($"Запускаю прежний Zapret с конфигом {config}");
        if (!await ZapretConfigService.ApplyConfigAsync(Path.Combine(root, "service.bat"), config))
            step(ZapretConfigService.LastApplyError ?? "Zapret не запустился");
    }

    private static async Task<(string Path, string Version)?> GetArchiveAsync(ZapretRelease release, int generation, string tempRoot, Action<string> step, CancellationToken ct)
    {
        var archivePath = Path.Combine(tempRoot, "zapret.zip");

        if (!release.IsEmbedded && release.ZipUrl is not null)
        {
            step($"Скачиваю Zapret {release.Version} с GitHub");
            if (await AutoDownloadService.DownloadFileAsync(release.ZipUrl, archivePath, _ => { }) is not null)
            {
                await AutoDownloadService.VerifyReleaseAssetSha256IfAvailableAsync(
                    "Flowseal/zapret-discord-youtube", release.Version, release.ZipUrl, archivePath);
                if (AutoDownloadService.IsReadableZip(archivePath))
                    return (archivePath, release.Version);
            }
            if (ReserveComponentProvider.ZapretMetadataFor(generation) is not { } reserve)
            {
                step("Скачать не удалось");
                return null;
            }
            step($"Скачать не удалось, ставлю встроенную копию Zapret {reserve.Version}");
            try { if (File.Exists(archivePath)) File.Delete(archivePath); }
            catch (Exception ex) { Log($"Недокачанный архив не удалён: {ex.Message}"); }
        }

        var embedded = ReserveComponentProvider.ZapretMetadataFor(generation);
        using var stream = ReserveComponentProvider.GetZapretStream(generation);
        if (embedded is null || stream is null)
        {
            step("Встроенный архив Zapret не найден");
            return null;
        }

        step($"Беру встроенный архив Zapret {embedded.Version}");
        await using (var file = new FileStream(archivePath, FileMode.Create, FileAccess.Write))
            await stream.CopyToAsync(file, ct);

        if (!await ReserveComponentProvider.VerifyFileHashAsync(archivePath, embedded.Sha256, ct))
        {
            step("Встроенный архив повреждён (хэш не совпадает)");
            return null;
        }
        return (archivePath, embedded.Version);
    }

    private static void SavePreserved(string preservedDir, string root, string extractedDir)
    {
        if (!Directory.Exists(root)) return;

        foreach (var relative in PreservedRelativePaths)
            CopyRelative(root, preservedDir, relative);

        foreach (var modBat in Directory.GetFiles(root, "mod_*.bat"))
            CopyRelative(root, preservedDir, Path.GetFileName(modBat));

        var newRelease = RootBatNames(extractedDir);
        var installedByNetFix = ReadReleaseManifest(root);
        foreach (var bat in Directory.GetFiles(root, "*.bat"))
        {
            string name = Path.GetFileName(bat);
            if (newRelease.Contains(name) || installedByNetFix?.Contains(name) == true) continue;
            if (installedByNetFix is null && LooksLikeReleaseBat(name)) continue;
            CopyRelative(root, preservedDir, name);
            Log($"Свой файл сохранён при обновлении: {name}");
        }
    }

    private static bool LooksLikeReleaseBat(string name) =>
        name.StartsWith("general", StringComparison.OrdinalIgnoreCase)
        || name.Equals("service.bat", StringComparison.OrdinalIgnoreCase)
        || name.Equals("discord.bat", StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> RootBatNames(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.bat").Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string>? ReadReleaseManifest(string root)
    {
        var path = Path.Combine(root, ReleaseManifestFile);
        if (!File.Exists(path)) return null;
        try
        {
            return File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log($"Список файлов релиза не прочитан: {ex.Message}");
            return null;
        }
    }

    private static void WriteReleaseManifest(string root, string extractedDir)
    {
        try
        {
            File.WriteAllLines(Path.Combine(root, ReleaseManifestFile), RootBatNames(extractedDir).Order(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Log($"Список файлов релиза не сохранён: {ex.Message}");
        }
    }

    private static void RestorePreserved(string preservedDir, string root)
    {
        if (!Directory.Exists(preservedDir)) return;
        foreach (var file in Directory.GetFiles(preservedDir, "*", SearchOption.AllDirectories))
            CopyRelative(preservedDir, root, Path.GetRelativePath(preservedDir, file));
    }

    private static void ReplaceZapretFiles(string extractedDir, string root, int generation)
    {
        Directory.CreateDirectory(root);
        foreach (var file in Directory.GetFiles(root))
        {
            if (!KeptInPlaceFiles.Contains(Path.GetFileName(file)))
                File.Delete(file);
        }
        foreach (var sub in Directory.GetDirectories(root))
        {
            if (generation == ZapretPaths.GenerationV1 && ZapretPaths.IsInsideV2(sub)) continue;
            Directory.Delete(sub, recursive: true);
        }

        foreach (var file in Directory.GetFiles(extractedDir, "*", SearchOption.AllDirectories))
            CopyRelative(extractedDir, root, Path.GetRelativePath(extractedDir, file));
    }

    private static void CopyRelative(string fromRoot, string toRoot, string relative)
    {
        var source = Path.Combine(fromRoot, relative);
        if (!File.Exists(source)) return;
        var target = Path.Combine(toRoot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    private static void Log(string message) => ServiceDebugLog.Write("version", message);
}
