using System.IO;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetFix.Models;
using NetFix.Services;

namespace NetFix.Services.Mods;

public static class ModPackager
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task<string> ExportAsync(ModEntry mod, string outputDir)
    {
        EnsureDirectory(outputDir);

        var zipName = SanitizeFileName(mod.Name) + ".netfix-mod";
        var zipPath = Path.Combine(outputDir, zipName);

        var payloadName = mod.Type switch
        {
            ModType.Strategy => "strategy.bat",
            ModType.List or ModType.Hosts => "list.txt",
            _ => null,
        };
        if (payloadName is not null && !File.Exists(Path.Combine(mod.FolderPath, payloadName)))
            throw new FileNotFoundException($"В папке мода нет файла {payloadName}, экспортировать нечего.");

        using var stream = File.Create(zipPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        var meta = new ModMeta(
            Name: mod.Name,
            Author: mod.Author,
            Version: mod.Version,
            Description: mod.Description,
            Type: mod.Type.ToString().ToLowerInvariant(),
            RequiredBuild: mod.RequiredBuild ?? "",
            SourceFileName: mod.SourceFileName,
            TargetFile: mod.TargetFile,
            Icon: mod.Icon
        );

        var metaJson = JsonSerializer.Serialize(meta, JsonOpts);
        var metaEntry = archive.CreateEntry("mod.json");
        using (var writer = new StreamWriter(metaEntry.Open()))
            await writer.WriteAsync(metaJson);

        if (payloadName is not null)
            archive.CreateEntryFromFile(Path.Combine(mod.FolderPath, payloadName), payloadName);

        return zipPath;
    }

    public static async Task<(ModMeta? Meta, string? Error)> ReadModMetaFromArchive(string zipPath)
    {
        try
        {
            using var stream = File.OpenRead(zipPath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            var metaEntry = archive.GetEntry("mod.json");
            if (metaEntry is null)
                return (null, "Архив не содержит mod.json");

            using var reader = new StreamReader(metaEntry.Open());
            var json = await reader.ReadToEndAsync();

            var meta = JsonSerializer.Deserialize<ModMeta>(json, JsonOpts);
            if (meta is null || string.IsNullOrEmpty(meta.Name))
                return (null, "Не удалось прочитать метаданные мода");

            return (meta, null);
        }
        catch (Exception ex)
        {
            return (null, $"Ошибка чтения архива: {ex.Message}");
        }
    }

    public static async Task<(ModEntry? Entry, string? Error)> ImportAsync(
        string zipPath, List<string> activeStrategyMods, List<string> activeListMods, List<string> activeHostsMods)
    {
        var (meta, error) = await ReadModMetaFromArchive(zipPath);
        if (meta is null || error is not null)
            return (null, error);

        var modType = meta.Type switch
        {
            "strategy" => ModType.Strategy,
            "list" => ModType.List,
            "hosts" => ModType.Hosts,
            "build" => ModType.Build,
            _ => ModType.Strategy,
        };

        var targetDir = modType switch
        {
            ModType.Strategy => ModScanner.StrategiesRoot,
            ModType.List => ModScanner.ListsRoot,
            ModType.Hosts => ModScanner.HostsRoot,
            _ => ModScanner.StrategiesRoot,
        };

        var dirName = SanitizeFileName(meta.Name);
        var modDir = Path.Combine(targetDir, dirName);

        if (Directory.Exists(modDir))
            return (null, $"Мод «{meta.Name}» уже установлен");

        try
        {
            Directory.CreateDirectory(modDir);
            using var stream = File.OpenRead(zipPath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            ZipArchiveSafety.Validate(archive, maxUncompressedBytes: 16 * 1024 * 1024, maxEntryBytes: 8 * 1024 * 1024, maxEntries: 32);

            foreach (var entry in archive.Entries)
            {
                if (entry.Name == "mod.json" || entry.Name == "strategy.bat" || entry.Name == "list.txt")
                {
                    if (entry.Name.Equals("strategy.bat", StringComparison.OrdinalIgnoreCase))
                    {
                        using var reader = new StreamReader(entry.Open());
                        string strategy = reader.ReadToEnd();
                        var dangerous = ModActivator.AnalyzeBatContents(strategy);
                        if (dangerous.Count > 0)
                            throw new InvalidDataException($"Небезопасный strategy.bat: {string.Join(", ", dangerous)}");
                    }

                    var destPath = Path.Combine(modDir, entry.Name);
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }
        }
        catch (Exception ex)
        {
            DeletePartialMod(modDir);
            return (null, $"Ошибка распаковки: {ex.Message}");
        }

        if (modType == ModType.Hosts)
        {
            var listFile = Path.Combine(modDir, "list.txt");
            if (File.Exists(listFile))
            {
                int invalidLineNumber = 1;
                bool invalid = false;
                foreach (var line in File.ReadLines(listFile))
                {
                    if (!HostsFileValidator.IsValidLine(line))
                    {
                        invalid = true;
                        break;
                    }
                    invalidLineNumber++;
                }

                if (invalid)
                {
                    DeletePartialMod(modDir);
                    return (null, $"Некорректная строка hosts в list.txt: {invalidLineNumber}");
                }
            }
        }

        var activeNames = modType switch
        {
            ModType.Strategy => activeStrategyMods,
            ModType.List => activeListMods,
            ModType.Hosts => activeHostsMods,
            _ => new List<string>(),
        };

        var entry_ = new ModEntry(
            Name: meta.Name,
            Author: meta.Author,
            Version: meta.Version,
            Description: meta.Description,
            Type: modType,
            FolderPath: modDir,
            RequiredBuild: string.IsNullOrEmpty(meta.RequiredBuild) ? null : meta.RequiredBuild,
            SourceFileName: meta.SourceFileName,
            TargetFile: meta.TargetFile
        )
        {
            Icon = meta.Icon,
            IsActive = activeNames.Contains(dirName),
        };

        return (entry_, null);
    }

    public static ModEntry CreateNewMod(
        string name, string author, string version, string description, ModType type,
        string? batSourcePath, string? listSourcePath, string? listContent,
        List<string> activeStrategyMods, List<string> activeListMods, List<string> activeHostsMods,
        string? targetFile = null, string? icon = null)
    {
        var dirName = SanitizeFileName(name);
        var targetDir = type switch
        {
            ModType.Strategy => ModScanner.StrategiesRoot,
            ModType.List => ModScanner.ListsRoot,
            ModType.Hosts => ModScanner.HostsRoot,
            _ => ModScanner.StrategiesRoot,
        };

        var modDir = Path.Combine(targetDir, dirName);
        if (Directory.Exists(modDir))
            throw new InvalidOperationException($"Мод «{name}» уже есть. Задайте другое название.");

        if (type == ModType.Strategy && !File.Exists(batSourcePath))
            throw new FileNotFoundException("Выбранный .bat файл не найден. Выберите его заново.");

        var sourceFileName = type switch
        {
            ModType.Strategy when batSourcePath is not null => Path.GetFileName(batSourcePath),
            ModType.List when listSourcePath is not null => Path.GetFileName(listSourcePath),
            ModType.Hosts when listSourcePath is not null => Path.GetFileName(listSourcePath),
            _ => null,
        };

        var meta = new ModMeta(
            Name: name,
            Author: author,
            Version: version,
            Description: description,
            Type: type.ToString().ToLowerInvariant(),
            RequiredBuild: "",
            SourceFileName: sourceFileName,
            TargetFile: targetFile,
            Icon: icon
        );

        var metaJson = JsonSerializer.Serialize(meta, JsonOpts);
        try
        {
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.json"), metaJson);

            if (type == ModType.Strategy && batSourcePath is not null)
                File.Copy(batSourcePath, Path.Combine(modDir, "strategy.bat"), overwrite: true);

            if ((type == ModType.List || type == ModType.Hosts) && !string.IsNullOrEmpty(listContent))
                File.WriteAllText(Path.Combine(modDir, "list.txt"), listContent);
        }
        catch
        {
            DeletePartialMod(modDir);
            throw;
        }

        var activeNames = type switch
        {
            ModType.Strategy => activeStrategyMods,
            ModType.List => activeListMods,
            ModType.Hosts => activeHostsMods,
            _ => new List<string>(),
        };

        return new ModEntry(
            Name: name,
            Author: author,
            Version: version,
            Description: description,
            Type: type,
            FolderPath: modDir,
            RequiredBuild: null,
            SourceFileName: sourceFileName,
            TargetFile: targetFile
        )
        {
            Icon = icon,
            IsActive = activeNames.Contains(dirName),
        };
    }

    private static void DeletePartialMod(string modDir)
    {
        try
        {
            if (Directory.Exists(modDir)) Directory.Delete(modDir, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не удалось убрать недописанный мод {modDir}: {ex.Message}");
        }
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Where(c => !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "mod" : sanitized.Trim();
    }

    private static void EnsureDirectory(string dir)
    {
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
    }
}
