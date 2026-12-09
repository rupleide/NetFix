using System.IO;
using System.IO.Compression;
using System.Text.Json;
using NetFix.Models;
using NetFix.Services.Mods;

namespace NetFix.Services;

public enum ExportPart
{
    Settings,
    Strategies,
    Mods,
    ZapretFiles,
    TgWsProxy,
    Tracks
}

public sealed class ExportManifest
{
    public int Schema { get; set; } = 1;
    public string AppVersion { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public List<ExportPart> Parts { get; set; } = [];
}

public sealed record ImportResult(int Files, int ModsAdded, int ModsKept, IReadOnlyList<ExportPart> Parts, string? Warning);

public static class AppDataExportService
{
    public const string FileExtension = ".netfix";
    private const string ManifestEntry = "netfix-export.json";
    private const string AppDataPrefix = "appdata/";
    private const string ModsPrefix = "mods/";
    private const string ZapretPrefix = "zapret/";
    private const string TgWsPrefix = "tgwsproxy/";
    private const string GameFilterFile = "utils/game_filter.enabled";

    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix");

    private static readonly string TgWsConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TgWsProxy");

    private static readonly string[] SettingsFiles = ["settings.json", ".onboarded", "dns_catalog.json"];
    private static readonly string[] StrategyFiles = ["zapret_configs.json", "zapret_configs_v2.json"];
    private static readonly string[] TrackDirs = ["levels", "osu_levels"];
    private static readonly string[] ModTypeDirs = ["strategies", "lists", "hosts", "builds"];
    private static readonly string[] ZapretUserFiles =
    [
        "lists/list-general-user.txt",
        "lists/list-exclude-user.txt",
        "lists/ipset-exclude-user.txt",
        "lists/ipset-all.txt",
        GameFilterFile
    ];

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static long MeasurePart(ExportPart part) => CollectFiles(part).Sum(f => SafeLength(f.Source));

    public static int CountTrackFiles() => TrackDirs
        .Select(d => Path.Combine(AppDataDir, d))
        .Where(Directory.Exists)
        .Sum(d => Directory.GetDirectories(d).Length + Directory.GetFiles(d, "*.zip").Length);

    public static async Task<int> ExportAsync(string targetPath, IReadOnlyCollection<ExportPart> parts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return await Task.Run(() =>
        {
            string tempPath = targetPath + ".tmp";
            int written = 0;
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    var manifest = new ExportManifest { AppVersion = AppVersion.Current, CreatedAt = DateTime.Now, Parts = [.. parts] };
                    var entry = zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(entry.Open()))
                        writer.Write(JsonSerializer.Serialize(manifest, JsonOpts));

                    foreach (var part in parts)
                    {
                        foreach (var (source, name) in CollectFiles(part))
                        {
                            ct.ThrowIfCancellationRequested();
                            if (!TryAddFile(zip, source, name)) continue;
                            written++;
                        }
                    }
                }
                File.Move(tempPath, targetPath, overwrite: true);
                return written;
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (IOException ex) { System.Diagnostics.Debug.WriteLine($"Export temp cleanup failed: {ex.Message}"); }
            }
        }, ct);
    }

    public static ExportManifest? ReadManifest(string archivePath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var entry = zip.GetEntry(ManifestEntry);
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open());
            return JsonSerializer.Deserialize<ExportManifest>(reader.ReadToEnd(), JsonOpts);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Export manifest read failed: {ex.Message}");
            return null;
        }
    }

    public static async Task<ImportResult> ImportAsync(string archivePath, ExportManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return await Task.Run(() =>
        {
            int files = 0, modsAdded = 0, modsKept = 0;
            var keptMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var addedMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var gameFilterSeen = new HashSet<int>();
            var currentDns = SettingsService.Load();

            using var zip = ZipFile.OpenRead(archivePath);
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.FullName == ManifestEntry || entry.FullName.EndsWith('/')) continue;

                string? target = ResolveTarget(entry.FullName, manifest.Parts, out string? modKey, out int? generation);
                if (target is null) continue;

                if (modKey is not null)
                {
                    if (!addedMods.Contains(modKey) && (keptMods.Contains(modKey) || Directory.Exists(ModFolderPath(modKey))))
                    {
                        keptMods.Add(modKey);
                        continue;
                    }
                    addedMods.Add(modKey);
                }

                if (generation is { } gen && entry.FullName.EndsWith(GameFilterFile, StringComparison.Ordinal))
                    gameFilterSeen.Add(gen);

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string temp = target + ".import";
                entry.ExtractToFile(temp, overwrite: true);
                File.Move(temp, target, overwrite: true);
                files++;
            }

            modsAdded = addedMods.Count;
            modsKept = keptMods.Count;

            if (manifest.Parts.Contains(ExportPart.ZapretFiles))
            {
                foreach (int gen in new[] { ZapretPaths.GenerationV1, ZapretPaths.GenerationV2 })
                {
                    if (gameFilterSeen.Contains(gen) || !ArchiveHasGeneration(zip, gen)) continue;
                    var flag = Path.Combine(ZapretPaths.RootFor(gen), GameFilterFile.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(flag)) File.Delete(flag);
                }
            }

            if (manifest.Parts.Contains(ExportPart.Settings)) KeepMachineSpecificSettings(currentDns);

            string? warning = manifest.Parts.Contains(ExportPart.Settings) || manifest.Parts.Contains(ExportPart.Mods)
                ? ReapplyMods()
                : null;
            return new ImportResult(files, modsAdded, modsKept, manifest.Parts, warning);
        }, ct);
    }

    private static IEnumerable<(string Source, string Name)> CollectFiles(ExportPart part)
    {
        switch (part)
        {
            case ExportPart.Settings:
                foreach (var file in SettingsFiles)
                {
                    var path = Path.Combine(AppDataDir, file);
                    if (File.Exists(path)) yield return (path, AppDataPrefix + file);
                }
                break;
            case ExportPart.Strategies:
                foreach (var file in StrategyFiles)
                {
                    var path = Path.Combine(AppDataDir, file);
                    if (File.Exists(path)) yield return (path, AppDataPrefix + file);
                }
                break;
            case ExportPart.Tracks:
                foreach (var dir in TrackDirs)
                    foreach (var item in EnumerateTree(Path.Combine(AppDataDir, dir), AppDataPrefix + dir + "/"))
                        yield return item;
                break;
            case ExportPart.Mods:
                foreach (var type in ModTypeDirs)
                    foreach (var item in EnumerateTree(Path.Combine(ModScanner.ModsRoot, type), ModsPrefix + type + "/"))
                        yield return item;
                break;
            case ExportPart.ZapretFiles:
                foreach (int gen in new[] { ZapretPaths.GenerationV1, ZapretPaths.GenerationV2 })
                {
                    string root = ZapretPaths.RootFor(gen);
                    if (!Directory.Exists(root)) continue;
                    foreach (var file in ZapretUserFiles)
                    {
                        var path = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(path)) yield return (path, $"{ZapretPrefix}v{gen}/{file}");
                    }
                }
                break;
            case ExportPart.TgWsProxy:
                var config = Path.Combine(TgWsConfigDir, "config.json");
                if (File.Exists(config)) yield return (config, TgWsPrefix + "config.json");
                break;
        }
    }

    private static IEnumerable<(string Source, string Name)> EnumerateTree(string root, string prefix)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            yield return (file, prefix + relative);
        }
    }

    private static bool TryAddFile(ZipArchive zip, string source, string name)
    {
        try
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            entry.LastWriteTime = File.GetLastWriteTime(source);
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = entry.Open();
            input.CopyTo(output);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Export skipped {source}: {ex.Message}");
            return false;
        }
    }

    private static string? ResolveTarget(string name, IReadOnlyCollection<ExportPart> parts, out string? modKey, out int? generation)
    {
        modKey = null;
        generation = null;
        if (name.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(name)) return null;

        if (name.StartsWith(AppDataPrefix, StringComparison.Ordinal))
        {
            string relative = name[AppDataPrefix.Length..];
            string first = relative.Split('/')[0];
            bool allowed = (SettingsFiles.Contains(relative) && parts.Contains(ExportPart.Settings))
                || (StrategyFiles.Contains(relative) && parts.Contains(ExportPart.Strategies))
                || (TrackDirs.Contains(first) && relative.Contains('/') && parts.Contains(ExportPart.Tracks));
            return allowed ? Combine(AppDataDir, relative) : null;
        }

        if (name.StartsWith(ModsPrefix, StringComparison.Ordinal) && parts.Contains(ExportPart.Mods))
        {
            var segments = name[ModsPrefix.Length..].Split('/');
            if (segments.Length < 3 || !ModTypeDirs.Contains(segments[0])) return null;
            modKey = segments[0] + "/" + segments[1];
            return Combine(ModScanner.ModsRoot, name[ModsPrefix.Length..]);
        }

        if (name.StartsWith(ZapretPrefix, StringComparison.Ordinal) && parts.Contains(ExportPart.ZapretFiles))
        {
            string rest = name[ZapretPrefix.Length..];
            int slash = rest.IndexOf('/');
            if (slash < 0 || !int.TryParse(rest[1..slash], out int gen) || rest[0] != 'v') return null;
            string relative = rest[(slash + 1)..];
            if (!ZapretUserFiles.Contains(relative)) return null;
            string root = ZapretPaths.RootFor(gen);
            if (!Directory.Exists(root)) return null;
            generation = gen;
            return Combine(root, relative);
        }

        if (name == TgWsPrefix + "config.json" && parts.Contains(ExportPart.TgWsProxy))
            return Path.Combine(TgWsConfigDir, "config.json");

        return null;
    }

    private static bool ArchiveHasGeneration(ZipArchive zip, int generation) =>
        zip.Entries.Any(e => e.FullName.StartsWith($"{ZapretPrefix}v{generation}/", StringComparison.Ordinal))
        && Directory.Exists(ZapretPaths.RootFor(generation));

    private static string Combine(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string ModFolderPath(string modKey) => Combine(ModScanner.ModsRoot, modKey);

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (IOException) { return 0; }
    }

    private static void KeepMachineSpecificSettings(AppSettings before)
    {
        var imported = SettingsService.Load();
        imported.PreviousDnsAddresses = before.PreviousDnsAddresses;
        imported.PreviousDnsWasDhcp = before.PreviousDnsWasDhcp;
        imported.WindowLeft = before.WindowLeft;
        imported.WindowTop = before.WindowTop;
        SettingsService.Save(imported);
    }

    private static string? ReapplyMods()
    {
        var settings = SettingsService.Load();
        var mods = ModScanner.ScanAll(settings.ActiveStrategyMods ?? [], settings.ActiveListMods ?? [], settings.ActiveHostsMods ?? []);
        var (hostsOk, hostsError) = ModActivator.ApplyHostsMods(mods.Where(m => m.Type == ModType.Hosts).ToList());
        var (listsOk, listsError) = ModActivator.ApplyListModsToAll(mods.Where(m => m.Type == ModType.List).ToList());
        if (hostsOk && listsOk) return null;
        return !hostsOk ? $"Hosts-моды не применились: {hostsError}" : $"Списки модов не применились: {listsError}";
    }
}
