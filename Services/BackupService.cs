using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NetFix.Models;

namespace NetFix.Services;

public static class BackupService
{
    private const int MAX_AUTO_BACKUPS = 5;
    private const string MANIFEST_FILE = "backup.json";
    private const string ZAPRET_ARCHIVE = "zapret.zip";
    private const string HOSTS_FILE = "hosts";
    private const string SETTINGS_FILE = "settings.json";
    private const string CONFIG_CACHE_FILE = "zapret_configs.json";
    private const string ZAPRET_V2_ARCHIVE = "zapret_v2.zip";
    private const string CONFIG_CACHE_V2_FILE = "zapret_configs_v2.json";
    private const int SCHEMA_VERSION = 2;
    private const string ZAPRET_DIR = @"C:\Zapret";
    private const string ZAPRET_FINGERPRINT_PREFIX = "v2:";

    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix");

    public static string BackupsRoot { get; } = Path.Combine(AppDataDir, "backups");

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly AsyncLocal<bool> HoldsGate = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IReadOnlyList<BackupEntry> List()
    {
        if (!Directory.Exists(BackupsRoot)) return [];

        var entries = new List<BackupEntry>();
        foreach (var dir in Directory.GetDirectories(BackupsRoot))
        {
            var manifestPath = Path.Combine(dir, MANIFEST_FILE);
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath), JsonOpts);
                if (manifest is not null)
                {
                    manifest.Reason ??= "";
                    if (manifest.Dns is not null)
                    {
                        manifest.Dns.Addresses ??= [];
                        manifest.Dns.DisplayName ??= "";
                        manifest.Dns.DohTemplate ??= "";
                    }
                    entries.Add(new BackupEntry(dir, manifest));
                }
            }
            catch (Exception ex)
            {
                Log($"Не прочитана копия {Path.GetFileName(dir)}: {ex.Message}");
            }
        }
        return entries.OrderByDescending(e => e.Manifest.CreatedAt).ToList();
    }

    public static bool HasBaseline() => List().Any(e => e.Manifest.IsBaseline);

    public static async Task EnsureBaselineAsync(string reason, CancellationToken ct = default)
    {
        if (HasBaseline()) return;
        await CreateAsync(reason, isAuto: true, includeZapret: true, isBaseline: true, ct);
    }

    public static Task<BackupEntry?> CreateAsync(string reason, bool isAuto, bool includeZapret = true,
        bool isBaseline = false, CancellationToken ct = default)
        => Task.Run(() => Create(reason, isAuto, includeZapret, isBaseline), ct);

    public static BackupEntry? CreateLightIfChanged(string reason)
        => Create(reason, isAuto: true, includeZapret: false, isBaseline: false);

    public static BackupEntry? Create(string reason, bool isAuto, bool includeZapret = true, bool isBaseline = false)
    {
        bool reentrant = HoldsGate.Value;
        if (!reentrant && !Gate.Wait(TimeSpan.FromSeconds(2)))
        {
            Log($"Копия «{reason}» не создана: другая операция с копиями ещё идёт");
            return null;
        }
        try
        {
            var sw = Stopwatch.StartNew();
            var hostsPath = ZapretOptionsService.GetSystemHostsPath();
            var dnsState = DnsManagerService.GetPhysicalDnsSettings();
            var stateFingerprint = ComputeStateFingerprint(hostsPath, dnsState);
            var zapretFingerprint = includeZapret ? ComputeZapretFingerprint() : null;
            var v2Installed = ZapretPaths.IsInstalled(ZapretPaths.GenerationV2);
            var v2Fingerprint = includeZapret && v2Installed ? ComputeZapretFingerprint(ZapretPaths.GenerationV2) : null;

            if (!isBaseline && FindUnchangedCopy(stateFingerprint, zapretFingerprint, v2Fingerprint) is { } unchanged)
                return ReuseUnchangedCopy(unchanged, reason, isAuto);

            if (includeZapret && !HasSpaceForBackup())
            {
                Log($"Копия «{reason}» не создана: на диске не хватает места");
                return null;
            }

            var dir = Path.Combine(BackupsRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(dir);

            var status = DiagnosticsEngine.CheckAppStatus();
            var settings = SettingsService.Load();
            var zapretInstalled = File.Exists(Path.Combine(ZAPRET_DIR, "service.bat"));

            var manifest = new BackupManifest
            {
                CreatedAt = DateTime.Now,
                Reason = reason,
                IsAuto = isAuto,
                IsBaseline = isBaseline,
                IncludesZapret = includeZapret,
                ZapretInstalled = zapretInstalled,
                ZapretVersion = zapretInstalled ? ComponentVersionService.GetInstalledZapretVersion(Path.Combine(ZAPRET_DIR, "service.bat")) : null,
                TgWsProxyVersion = File.Exists(Path.Combine(ZAPRET_DIR, "TgWsProxy.exe"))
                    ? ComponentVersionService.GetInstalledTgWsProxyVersion(Path.Combine(ZAPRET_DIR, "TgWsProxy.exe"))
                    : null,
                ZapretWasRunning = status.ZapretRunning,
                TgWsProxyWasRunning = status.TgWsProxyRunning,
                CurrentConfig = ZapretConfigService.LoadCache()?.CurrentConfig,
                Dns = CaptureDns(settings, dnsState),
                StateFingerprint = stateFingerprint,
                ZapretFingerprint = zapretFingerprint,
                SchemaVersion = SCHEMA_VERSION,
                ActiveGeneration = ZapretPaths.Active,
                V2Installed = v2Installed,
                V2Version = v2Installed ? ComponentVersionService.GetInstalledZapretVersion(ZapretPaths.ServiceBatFor(ZapretPaths.GenerationV2)) : null,
                V2CurrentConfig = ReadCurrentConfig(ZapretPaths.GenerationV2),
                V2Fingerprint = v2Fingerprint
            };

            if (includeZapret && Directory.Exists(ZAPRET_DIR))
                ZipDirectory(ZAPRET_DIR, Path.Combine(dir, ZAPRET_ARCHIVE), skipV2: true);

            if (includeZapret && v2Installed)
                ZipDirectory(ZapretPaths.RootV2, Path.Combine(dir, ZAPRET_V2_ARCHIVE), skipV2: false);

            if (File.Exists(hostsPath))
            {
                File.Copy(hostsPath, Path.Combine(dir, HOSTS_FILE), overwrite: true);
                manifest.IncludesHosts = true;
            }

            manifest.IncludesSettings = CopyIfExists(Path.Combine(AppDataDir, SETTINGS_FILE), Path.Combine(dir, SETTINGS_FILE));
            CopyIfExists(Path.Combine(AppDataDir, CONFIG_CACHE_FILE), Path.Combine(dir, CONFIG_CACHE_FILE));
            CopyIfExists(Path.Combine(AppDataDir, CONFIG_CACHE_V2_FILE), Path.Combine(dir, CONFIG_CACHE_V2_FILE));

            manifest.SizeBytes = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            WriteManifest(dir, manifest);

            Log($"Создана копия «{reason}» ({(isAuto ? "авто" : "вручную")}{(isBaseline ? ", исходная" : "")}): Zapret={(includeZapret ? manifest.ZapretVersion ?? "нет" : "не включён")}, DNS={manifest.Dns?.DisplayName}, {manifest.SizeBytes / 1024} КБ за {sw.ElapsedMilliseconds} мс");

            if (isAuto && !isBaseline)
                PruneAutoBackups();

            return new BackupEntry(dir, manifest);
        }
        catch (Exception ex)
        {
            Log($"Ошибка создания копии «{reason}»: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally
        {
            if (!reentrant) Gate.Release();
        }
    }

    private static bool HasSpaceForBackup()
    {
        try
        {
            long required = 32L * 1024 * 1024;
            if (Directory.Exists(ZAPRET_DIR))
                foreach (var file in Directory.EnumerateFiles(ZAPRET_DIR, "*", SearchOption.AllDirectories))
                    required += new FileInfo(file).Length;

            Directory.CreateDirectory(BackupsRoot);
            var root = Path.GetPathRoot(BackupsRoot);
            return string.IsNullOrEmpty(root) || new DriveInfo(root).AvailableFreeSpace >= required;
        }
        catch (Exception ex)
        {
            Log($"Свободное место не проверено: {ex.Message}");
            return true;
        }
    }

    private static BackupEntry? FindUnchangedCopy(string stateFingerprint, string? zapretFingerprint, string? v2Fingerprint)
    {
        var latest = List().FirstOrDefault();
        if (latest is null || !BackupIntegrityService.Verify(latest.Directory)) return null;
        if (latest.Manifest.StateFingerprint != stateFingerprint) return null;
        if (zapretFingerprint is not null && latest.Manifest.ZapretFingerprint != zapretFingerprint) return null;
        if (zapretFingerprint is not null && latest.Manifest.V2Installed != (v2Fingerprint is not null)) return null;
        if (v2Fingerprint is not null && latest.Manifest.V2Fingerprint != v2Fingerprint) return null;
        return latest;
    }

    private static string? ReadCurrentConfig(int generation)
    {
        try
        {
            var file = Path.Combine(AppDataDir, ZapretPaths.ConfigCacheFileName(generation));
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var property in doc.RootElement.EnumerateObject())
                if (property.NameEquals("currentConfig") || string.Equals(property.Name, "CurrentConfig", StringComparison.OrdinalIgnoreCase))
                    return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
            return null;
        }
        catch (Exception ex)
        {
            Log($"Кеш конфигов поколения {generation} не прочитан: {ex.Message}");
            return null;
        }
    }

    private static BackupEntry ReuseUnchangedCopy(BackupEntry existing, string reason, bool isAuto)
    {
        var m = existing.Manifest;
        Log($"Копия «{reason}» не нужна: ничего не изменилось с копии от {m.CreatedAt:dd.MM.yyyy HH:mm:ss} («{m.Reason}»)");

        if (!isAuto && m.IsAuto)
        {
            m.IsAuto = false;
            WriteManifest(existing.Directory, m);
            Log($"Копия от {m.CreatedAt:dd.MM.yyyy HH:mm:ss} закреплена как ручная, автоочистка её не удалит");
        }
        return existing with { Reused = true };
    }

    private static void WriteManifest(string dir, BackupManifest manifest)
    {
        File.WriteAllText(Path.Combine(dir, MANIFEST_FILE), JsonSerializer.Serialize(manifest, JsonOpts));
        BackupIntegrityService.Sign(dir);
    }

    private static string ComputeStateFingerprint(string hostsPath, (bool IsDhcp, List<string> Addresses) dns)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendFile(hash, hostsPath);
        AppendFile(hash, Path.Combine(AppDataDir, SETTINGS_FILE));
        AppendFile(hash, Path.Combine(AppDataDir, CONFIG_CACHE_FILE));
        AppendFile(hash, Path.Combine(AppDataDir, CONFIG_CACHE_V2_FILE));
        AppendText(hash, dns.IsDhcp ? "dhcp" : string.Join(",", dns.Addresses));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ComputeZapretFingerprint(int generation = ZapretPaths.GenerationV1)
    {
        var root = ZapretPaths.RootFor(generation);
        bool skipV2 = generation == ZapretPaths.GenerationV1;
        var files = Directory.Exists(root)
            ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => !skipV2 || !ZapretPaths.IsInsideV2(f))
                .Select(f => (Path.GetRelativePath(root, f), (Func<Stream>)(() =>
                    new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))))
            : [];
        return ComputeFilesFingerprint(files);
    }

    private static string ComputeArchiveFingerprint(string archivePath)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        return ComputeFilesFingerprint(zip.Entries
            .Where(e => !e.FullName.EndsWith('/'))
            .Select(e => (e.FullName, (Func<Stream>)e.Open)));
    }

    private static string ComputeFilesFingerprint(IEnumerable<(string Relative, Func<Stream> Open)> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (relative, open) in files.OrderBy(f => f.Relative.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase))
        {
            using var stream = open();
            AppendText(hash, $"{relative.Replace('\\', '/').ToLowerInvariant()}|{Convert.ToHexString(SHA256.HashData(stream))}");
        }
        return ZAPRET_FINGERPRINT_PREFIX + Convert.ToHexString(hash.GetHashAndReset());
    }

    private static int GetSavedGeneration(BackupEntry entry)
    {
        if (entry.Manifest.SchemaVersion >= 2)
            return entry.Manifest.ActiveGeneration == ZapretPaths.GenerationV2 ? ZapretPaths.GenerationV2 : ZapretPaths.GenerationV1;
        try
        {
            var file = Path.Combine(entry.Directory, SETTINGS_FILE);
            if (!File.Exists(file)) return ZapretPaths.GenerationV1;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.TryGetProperty("zapretGeneration", out var g) && g.TryGetInt32(out int value) && value == ZapretPaths.GenerationV2
                ? ZapretPaths.GenerationV2
                : ZapretPaths.GenerationV1;
        }
        catch
        {
            return ZapretPaths.GenerationV1;
        }
    }

    public static BackupComparison Compare(BackupEntry entry)
    {
        var m = entry.Manifest;
        var items = new List<BackupChange>();
        bool zapretChanged = false, v2Changed = false, hostsChanged = false, dnsChanged = false, settingsChanged = false;

        if (m.IncludesZapret)
        {
            var currentInstalled = File.Exists(Path.Combine(ZAPRET_DIR, "service.bat"));
            var currentVersion = currentInstalled
                ? ComponentVersionService.GetInstalledZapretVersion(Path.Combine(ZAPRET_DIR, "service.bat")) ?? "?"
                : null;
            zapretChanged = m.ZapretInstalled != currentInstalled
                || (m.ZapretInstalled && GetSavedZapretFingerprint(entry) != ComputeZapretFingerprint())
                || (m.ZapretInstalled && GetSavedGeneration(entry) != ZapretPaths.Active);
            items.Add(new BackupChange("Zapret 1",
                m.ZapretInstalled ? m.ZapretVersion ?? "?" : "не установлен",
                currentVersion ?? "не установлен",
                zapretChanged));

            if (!string.IsNullOrEmpty(m.TgWsProxyVersion))
            {
                var tgPath = Path.Combine(ZAPRET_DIR, "TgWsProxy.exe");
                var tgCurrent = File.Exists(tgPath)
                    ? ComponentVersionService.GetInstalledTgWsProxyVersion(tgPath)?.TrimStart('v') ?? "?"
                    : null;
                var tgSaved = m.TgWsProxyVersion.TrimStart('v');
                items.Add(new BackupChange("TgWsProxy", tgSaved, tgCurrent ?? "не установлен", tgSaved != tgCurrent));
            }

            if (m.SchemaVersion >= 2)
            {
                var v2Current = ZapretPaths.IsInstalled(ZapretPaths.GenerationV2);
                var v2CurrentVersion = v2Current
                    ? ComponentVersionService.GetInstalledZapretVersion(ZapretPaths.ServiceBatFor(ZapretPaths.GenerationV2)) ?? "?"
                    : null;
                v2Changed = m.V2Installed != v2Current
                    || (m.V2Installed && m.V2Fingerprint != ComputeZapretFingerprint(ZapretPaths.GenerationV2));
                items.Add(new BackupChange("Zapret 2",
                    m.V2Installed ? m.V2Version ?? "?" : "не установлен",
                    v2CurrentVersion ?? "не установлен",
                    v2Changed));
            }
        }

        if (m.IncludesHosts)
        {
            hostsChanged = !SameFileBytes(Path.Combine(entry.Directory, HOSTS_FILE), ZapretOptionsService.GetSystemHostsPath());
            items.Add(new BackupChange("hosts", "из копии", "текущий", hostsChanged));
        }

        if (m.Dns is not null)
        {
            var current = DnsManagerService.GetPhysicalDnsSettings();
            dnsChanged = m.Dns.IsDhcp != current.IsDhcp
                || (!m.Dns.IsDhcp && !m.Dns.Addresses.SequenceEqual(current.ConfiguredDns));
            items.Add(new BackupChange("DNS", DescribeDns(m.Dns),
                DescribeDns(CaptureDns(SettingsService.Load(), current)), dnsChanged));
        }

        if (m.IncludesSettings)
        {
            settingsChanged = !SameFileBytes(Path.Combine(entry.Directory, SETTINGS_FILE), Path.Combine(AppDataDir, SETTINGS_FILE))
                || !SameFileBytes(Path.Combine(entry.Directory, CONFIG_CACHE_FILE), Path.Combine(AppDataDir, CONFIG_CACHE_FILE))
                || (m.SchemaVersion >= 2 && !SameFileBytes(Path.Combine(entry.Directory, CONFIG_CACHE_V2_FILE), Path.Combine(AppDataDir, CONFIG_CACHE_V2_FILE)));
            items.Add(new BackupChange("настройки NetFix", "из копии", "текущие", settingsChanged));
        }

        return new BackupComparison(zapretChanged, hostsChanged, dnsChanged, settingsChanged, items, v2Changed);
    }

    private static string DescribeDns(BackupDnsState dns) => dns.IsDhcp ? "DHCP" : dns.DisplayName;

    private static string? GetSavedZapretFingerprint(BackupEntry entry)
    {
        if (entry.Manifest.ZapretFingerprint?.StartsWith(ZAPRET_FINGERPRINT_PREFIX) == true)
            return entry.Manifest.ZapretFingerprint;

        var archive = Path.Combine(entry.Directory, ZAPRET_ARCHIVE);
        if (!File.Exists(archive)) return null;
        try
        {
            return ComputeArchiveFingerprint(archive);
        }
        catch (Exception ex)
        {
            Log($"Архив копии {Path.GetFileName(entry.Directory)} не прочитан: {ex.Message}");
            return null;
        }
    }

    private static bool SameFileBytes(string first, string second)
    {
        bool firstExists = File.Exists(first), secondExists = File.Exists(second);
        if (!firstExists || !secondExists) return firstExists == secondExists;
        return File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(second));
    }

    private static void AppendFile(IncrementalHash hash, string path)
    {
        AppendText(hash, Path.GetFileName(path));
        if (File.Exists(path))
            hash.AppendData(File.ReadAllBytes(path));
        else
            AppendText(hash, "<нет файла>");
    }

    private static void AppendText(IncrementalHash hash, string text) =>
        hash.AppendData(System.Text.Encoding.UTF8.GetBytes(text + "\n"));

    public static async Task<bool> RestoreAsync(BackupEntry entry, Action<string> onLog, bool makeBackupFirst = true,
        CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        HoldsGate.Value = true;
        try
        {
            if (!BackupIntegrityService.Verify(entry.Directory))
            {
                onLog("Резервная копия не прошла проверку целостности; восстановление отменено.");
                Log("Резервная копия отклонена: backup.hmac отсутствует или не совпадает.");
                return false;
            }
            return await RestoreInnerAsync(entry, onLog, makeBackupFirst, ct);
        }
        finally
        {
            HoldsGate.Value = false;
            Gate.Release();
        }
    }

    private static async Task<bool> RestoreInnerAsync(BackupEntry entry, Action<string> onLog, bool makeBackupFirst,
        CancellationToken ct)
    {
        var m = entry.Manifest;
        void Step(string text)
        {
            onLog(text);
            Log($"Восстановление: {text}");
        }

        Step($"Восстанавливаю копию от {m.CreatedAt:dd.MM.yyyy HH:mm} («{m.Reason}»)");
        var diff = await Task.Run(() => Compare(entry), ct);
        if (!diff.HasChanges)
        {
            Step("Текущее состояние совпадает с копией, менять нечего");
            return true;
        }

        BackupEntry? safety = null;
        if (makeBackupFirst)
        {
            safety = await CreateAsync($"Перед восстановлением копии от {m.CreatedAt:dd.MM.yyyy HH:mm}", isAuto: true, includeZapret: diff.AnyZapretChanged, ct: ct);
            if (safety is null)
            {
                Step("Не удалось сохранить текущее состояние перед восстановлением, ничего не менял");
                return false;
            }
        }

        string? stagedV1 = null, stagedV2 = null;
        if (diff.ZapretChanged && m.ZapretInstalled)
        {
            var archive = Path.Combine(entry.Directory, ZAPRET_ARCHIVE);
            if (!File.Exists(archive))
            {
                Step("В копии нет архива Zapret, ничего не менял");
                return false;
            }
            Step($"Проверяю архив Zapret {m.ZapretVersion ?? "?"}");
            stagedV1 = await StageArchiveAsync(archive, ZAPRET_DIR + ".restore", Step, ct);
            if (stagedV1 is null) return false;
        }
        if (diff.V2Changed && m.V2Installed)
        {
            var archive = Path.Combine(entry.Directory, ZAPRET_V2_ARCHIVE);
            if (!File.Exists(archive))
            {
                Step("В копии нет архива Zapret 2, ничего не менял");
                DiscardStaging(stagedV1);
                return false;
            }
            Step($"Проверяю архив Zapret 2 {m.V2Version ?? "?"}");
            stagedV2 = await StageArchiveAsync(archive, ZAPRET_DIR + ".restore2", Step, ct);
            if (stagedV2 is null)
            {
                DiscardStaging(stagedV1);
                return false;
            }
        }

        var statusBefore = DiagnosticsEngine.CheckAppStatus();
        bool tgWsWasRunningBeforeRestore = statusBefore.TgWsProxyRunning;
        bool zapretWasRunningBeforeRestore = statusBefore.ZapretRunning;
        bool ok = true;

        async Task<bool> RollbackFilesFromSafetyAsync()
        {
            if (safety is null) return true;
            bool rollbackOk = true;
            Step("Возвращаю прежние файлы из страховочной копии");
            if (diff.V2Changed && safety.Manifest.V2Installed)
            {
                var archive = Path.Combine(safety.Directory, ZAPRET_V2_ARCHIVE);
                var staged = File.Exists(archive) ? await StageArchiveAsync(archive, ZAPRET_DIR + ".rollback2", Step, CancellationToken.None) : null;
                if (staged is null)
                    rollbackOk = false;
                else if (!ApplyStaged(staged, ZapretPaths.RootV2, keepV2: false, Step))
                    rollbackOk = false;
            }
            if (diff.ZapretChanged && safety.Manifest.ZapretInstalled)
            {
                var archive = Path.Combine(safety.Directory, ZAPRET_ARCHIVE);
                var staged = File.Exists(archive) ? await StageArchiveAsync(archive, ZAPRET_DIR + ".rollback", Step, CancellationToken.None) : null;
                if (staged is null)
                    rollbackOk = false;
                else if (!ApplyStaged(staged, ZAPRET_DIR, keepV2: true, Step))
                    rollbackOk = false;
            }
            if (!rollbackOk) Step("Rollback verify failed: прежние файлы восстановлены не полностью");
            return rollbackOk;
        }

        async Task<bool> FailAndRecoverAsync(bool rollbackFiles = false)
        {
            if (rollbackFiles)
                await RollbackFilesFromSafetyAsync();
            if (zapretWasRunningBeforeRestore && ZapretPaths.IsInstalled(ZapretPaths.Active))
            {
                var previousConfig = ZapretConfigService.LoadCache()?.CurrentConfig
                    ?? (ZapretPaths.Active == ZapretPaths.GenerationV2 ? m.V2CurrentConfig : m.CurrentConfig);
                if (!string.IsNullOrEmpty(previousConfig))
                {
                    Step("Пробую вернуть прежний запуск Zapret");
                    if (!await ZapretConfigService.ApplyConfigAsync(ZapretPaths.ActiveServiceBat, previousConfig))
                        Step(ZapretConfigService.LastApplyError ?? "Zapret не запустился");
                }
            }
            if (tgWsWasRunningBeforeRestore && !DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning)
            {
                var configured = SettingsService.Load().TgWsProxyPath;
                var tgWsExe = !string.IsNullOrEmpty(configured) && File.Exists(configured) ? configured : Path.Combine(ZAPRET_DIR, "TgWsProxy.exe");
                if (File.Exists(tgWsExe))
                {
                    Step("Возвращаю запуск TgWsProxy");
                    try
                    {
                        UserLauncher.Open(tgWsExe);
                    }
                    catch (Exception ex)
                    {
                        Step($"TgWsProxy не запустился: {ex.Message}");
                    }
                }
            }
            return false;
        }

        if (diff.AnyZapretChanged)
        {
            Step("Останавливаю Zapret и драйвер WinDivert");
            try
            {
                if (!await ZapretServiceController.RemoveServiceAsync(ct))
                {
                    Step(ZapretServiceController.LastError ?? "Не удалось удалить службу zapret");
                    DiscardStaging(stagedV1);
                    DiscardStaging(stagedV2);
                    return await FailAndRecoverAsync();
                }
                await ZapretServiceController.UnloadDriversAsync(delete: true, ct);
            }
            catch (OperationCanceledException)
            {
                Step("Восстановление отменено");
                DiscardStaging(stagedV1);
                DiscardStaging(stagedV2);
                return await FailAndRecoverAsync();
            }
            StopTgWsProxy();
        }

        if (diff.V2Changed)
        {
            if (m.V2Installed)
            {
                Step($"Возвращаю файлы Zapret 2 {m.V2Version ?? "?"}");
                if (!ApplyStaged(stagedV2!, ZapretPaths.RootV2, keepV2: false, Step))
                {
                    DiscardStaging(stagedV1);
                    return await FailAndRecoverAsync(rollbackFiles: true);
                }
            }
            else if (Directory.Exists(ZapretPaths.RootV2))
            {
                Step("В этой копии Zapret 2 не был установлен, удаляю папку C:\\Zapret\\v2");
                if (!ClearDirectory(ZapretPaths.RootV2, Step, keepV2: false))
                {
                    DiscardStaging(stagedV1);
                    return await FailAndRecoverAsync(rollbackFiles: true);
                }
                if (!TryDeleteDirectory(ZapretPaths.RootV2, Step)) ok = false;
            }
        }

        if (diff.ZapretChanged)
        {
            if (m.ZapretInstalled)
            {
                Step($"Возвращаю файлы Zapret {m.ZapretVersion ?? "?"}");
                if (!ApplyStaged(stagedV1!, ZAPRET_DIR, keepV2: true, Step))
                    return await FailAndRecoverAsync(rollbackFiles: true);
            }
            else if (Directory.Exists(ZAPRET_DIR))
            {
                Step("В этой копии Zapret не был установлен, удаляю папку C:\\Zapret");
                if (!ClearDirectory(ZAPRET_DIR, Step))
                    return await FailAndRecoverAsync(rollbackFiles: true);
                if (!TryDeleteDirectory(ZAPRET_DIR, Step)) ok = false;
            }
        }
        else if (m.IncludesZapret)
        {
            Step("Файлы Zapret совпадают с копией, не трогаю");
        }

        if (diff.HostsChanged)
        {
            Step("Возвращаю файл hosts");
            try
            {
                File.Copy(Path.Combine(entry.Directory, HOSTS_FILE), ZapretOptionsService.GetSystemHostsPath(), overwrite: true);
                ZapretOptionsService.FlushDnsCache();
            }
            catch (Exception ex)
            {
                Step($"hosts не восстановлен: {ex.Message}");
                ok = false;
            }
        }
        else if (m.IncludesHosts)
        {
            Step("hosts совпадает с копией, не трогаю");
        }

        if (diff.DnsChanged && m.Dns is not null)
        {
            Step($"Возвращаю DNS: {DescribeDns(m.Dns)}");
            bool dnsOk = m.Dns.IsDhcp || m.Dns.Addresses.Count == 0 || string.IsNullOrWhiteSpace(m.Dns.Addresses[0])
                ? await DnsManagerService.SetDnsServerAsync("dhcp", "")
                : await DnsManagerService.SetDnsServersAsync(m.Dns.Addresses, m.Dns.DohTemplate);
            if (!dnsOk)
            {
                Step("DNS не восстановлен");
                ok = false;
            }
        }
        else if (m.Dns is not null)
        {
            Step("DNS совпадает с копией, не трогаю");
        }

        if (diff.SettingsChanged)
        {
            Step("Возвращаю настройки NetFix");
            try
            {
                CopyIfExists(Path.Combine(entry.Directory, SETTINGS_FILE), Path.Combine(AppDataDir, SETTINGS_FILE));
                CopyIfExists(Path.Combine(entry.Directory, CONFIG_CACHE_FILE), Path.Combine(AppDataDir, CONFIG_CACHE_FILE));
                if (m.SchemaVersion >= 2)
                    CopyIfExists(Path.Combine(entry.Directory, CONFIG_CACHE_V2_FILE), Path.Combine(AppDataDir, CONFIG_CACHE_V2_FILE));
                SettingsService.Load();
            }
            catch (Exception ex)
            {
                Step($"Настройки NetFix не восстановлены: {ex.Message}");
                ok = false;
            }
        }

        int restoredGeneration = m.SchemaVersion >= 2 ? GetSavedGeneration(entry) : ZapretPaths.Active;
        bool activeRestored = restoredGeneration == ZapretPaths.GenerationV2
            ? diff.V2Changed && m.V2Installed
            : diff.ZapretChanged && m.ZapretInstalled;
        string? restoredVersion = restoredGeneration == ZapretPaths.GenerationV2 ? m.V2Version : m.ZapretVersion;

        if (activeRestored)
            PinRestoredZapretVersion(restoredVersion);

        bool shouldStartZapret = activeRestored
            ? m.ZapretWasRunning
            : diff.AnyZapretChanged && zapretWasRunningBeforeRestore;
        if (shouldStartZapret)
        {
            var config = ZapretConfigService.LoadCache()?.CurrentConfig
                ?? (restoredGeneration == ZapretPaths.GenerationV2 ? m.V2CurrentConfig : m.CurrentConfig);
            if (string.IsNullOrEmpty(config))
            {
                Step("Не удалось определить конфиг Zapret, запустите его вручную");
                ok = false;
            }
            else
            {
                Step($"Запускаю Zapret с конфигом {config}");
                if (!await ZapretConfigService.ApplyConfigAsync(ZapretPaths.ActiveServiceBat, config))
                {
                    Step(ZapretConfigService.LastApplyError ?? "Zapret не запустился");
                    ok = false;
                }
            }
        }

        if (diff.AnyZapretChanged && (m.TgWsProxyWasRunning || tgWsWasRunningBeforeRestore))
        {
            var configuredTgWs = SettingsService.Load().TgWsProxyPath;
            var tgWs = !string.IsNullOrEmpty(configuredTgWs) && File.Exists(configuredTgWs)
                ? configuredTgWs
                : Path.Combine(ZAPRET_DIR, "TgWsProxy.exe");
            if (File.Exists(tgWs))
            {
                Step("Запускаю TgWsProxy");
                try
                {
                    UserLauncher.Open(tgWs);
                }
                catch (Exception ex)
                {
                    Step($"TgWsProxy не запустился: {ex.Message}");
                    ok = false;
                }
            }
        }

        Step(ok ? "Восстановление завершено" : "Восстановление завершено с ошибками");
        return ok;
    }

    private static void PinRestoredZapretVersion(string? version)
    {
        if (string.IsNullOrEmpty(version)) return;
        var settings = SettingsService.Load();
        settings.PinnedZapretVersion = version;
        SettingsService.Save(settings);
        Log($"Версия Zapret {version} закреплена: напоминаний об обновлении не будет до ручного обновления");
    }

    public static bool Delete(BackupEntry entry)
    {
        try
        {
            Directory.Delete(entry.Directory, recursive: true);
            Log($"Удалена копия от {entry.Manifest.CreatedAt:dd.MM.yyyy HH:mm} («{entry.Manifest.Reason}»)");
            return true;
        }
        catch (Exception ex)
        {
            Log($"Не удалось удалить копию {entry.Directory}: {ex.Message}");
            return false;
        }
    }

    private static BackupDnsState CaptureDns(AppSettings settings, (bool IsDhcp, List<string> Addresses) dns)
    {
        var (isDhcp, addresses) = dns;
        var name = isDhcp ? "DHCP" : DnsManagerService.DetectActiveDnsName(settings);
        var known = isDhcp ? null : DnsManagerService.GetAllServers(settings)
            .FirstOrDefault(s => addresses.Contains(s.Primary));
        return new BackupDnsState
        {
            IsDhcp = isDhcp,
            Addresses = addresses,
            DohTemplate = known?.DohTemplate ?? "",
            DisplayName = string.IsNullOrWhiteSpace(name) ? string.Join(", ", addresses) : name
        };
    }

    private static void ZipDirectory(string sourceDir, string zipPath, bool skipV2)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            if (skipV2 && ZapretPaths.IsInsideV2(file)) continue;
            var relative = Path.GetRelativePath(sourceDir, file);
            try
            {
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var zipEntry = zip.CreateEntry(relative.Replace('\\', '/'), CompressionLevel.Optimal);
                using var output = zipEntry.Open();
                input.CopyTo(output);
            }
            catch (Exception ex)
            {
                Log($"Файл {relative} не попал в копию: {ex.Message}");
            }
        }
    }

    private static bool ClearDirectory(string dir, Action<string> step, bool keepV2 = true)
    {
        if (!Directory.Exists(dir)) return true;
        try
        {
            foreach (var file in Directory.GetFiles(dir))
                File.Delete(file);
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (keepV2 && ZapretPaths.IsInsideV2(sub)) continue;
                Directory.Delete(sub, recursive: true);
            }
            return true;
        }
        catch (Exception ex)
        {
            step($"Не удалось очистить {dir}: {ex.Message}. Закройте программы, которые используют эту папку, и повторите.");
            return false;
        }
    }

    private static bool TryDeleteDirectory(string dir, Action<string> step)
    {
        try
        {
            if (Directory.Exists(Path.Combine(dir, ZapretPaths.V2FolderName)) && string.Equals(dir.TrimEnd('\\'), ZapretPaths.RootV1, StringComparison.OrdinalIgnoreCase))
                return true;
            Directory.Delete(dir, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            step($"Папка {dir} не удалена: {ex.Message}");
            return false;
        }
    }

    private static async Task<string?> StageArchiveAsync(string archive, string stagingDir, Action<string> step, CancellationToken ct)
    {
        try
        {
            DiscardStaging(stagingDir);
            long required = 0;
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var e in zip.Entries) required += e.Length;
            }
            var root = Path.GetPathRoot(stagingDir);
            if (!string.IsNullOrEmpty(root))
            {
                var free = new DriveInfo(root).AvailableFreeSpace;
                if (free < required + 64L * 1024 * 1024)
                {
                    step($"Не хватает места на диске: нужно {required / 1024 / 1024 + 64} МБ, свободно {free / 1024 / 1024} МБ. Ничего не менял");
                    return null;
                }
            }
            await Task.Run(() => ZipFile.ExtractToDirectory(archive, stagingDir, overwriteFiles: true), ct);
            return stagingDir;
        }
        catch (Exception ex)
        {
            step($"Архив копии повреждён или не читается: {ex.Message}. Ничего не менял");
            DiscardStaging(stagingDir);
            return null;
        }
    }

    private static void DiscardStaging(string? stagingDir)
    {
        if (string.IsNullOrEmpty(stagingDir)) return;
        try
        {
            if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true);
        }
        catch (Exception ex)
        {
            Log($"Временная папка {stagingDir} не удалена: {ex.Message}");
        }
    }

    private static bool ApplyStaged(string stagingDir, string root, bool keepV2, Action<string> step)
    {
        if (!ClearDirectory(root, step, keepV2))
        {
            DiscardStaging(stagingDir);
            return false;
        }
        try
        {
            Directory.CreateDirectory(root);
            foreach (var entry in Directory.GetFileSystemEntries(stagingDir))
            {
                var target = Path.Combine(root, Path.GetFileName(entry));
                if (Directory.Exists(entry))
                {
                    if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                    Directory.Move(entry, target);
                }
                else
                {
                    File.Move(entry, target, overwrite: true);
                }
            }
            DiscardStaging(stagingDir);
            return true;
        }
        catch (Exception ex)
        {
            step($"Файлы не удалось вернуть: {ex.Message}. Подготовленные файлы остались в {stagingDir}");
            return false;
        }
    }

    private static void StopTgWsProxy()
    {
        foreach (var p in Process.GetProcessesByName("TgWsProxy"))
        {
            try { p.Kill(true); p.WaitForExit(3000); }
            catch (Exception ex) { Log($"TgWsProxy PID {p.Id} не завершён: {ex.Message}"); }
            finally { p.Dispose(); }
        }
    }

    private static bool CopyIfExists(string source, string target)
    {
        if (!File.Exists(source)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        return true;
    }

    private static void PruneAutoBackups()
    {
        var stale = List()
            .Where(e => e.Manifest.IsAuto && !e.Manifest.IsBaseline)
            .Skip(MAX_AUTO_BACKUPS)
            .ToList();
        foreach (var entry in stale)
            Delete(entry);
    }

    private static void Log(string message) => ServiceDebugLog.Write("backup", message);
}
