using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Path = System.IO.Path;

namespace NetFix.Services.Mods;

public static class StandardModsService
{
    public const string YandexPublicUrl = "https://disk.yandex.ru/d/HNWG8rNE4dQCcw";
    public const string GoogleDriveUrl = "https://drive.google.com/file/d/1zCax67QPGbrz2-vuR9c9FbPt5arcgUjc/view?usp=sharing";
    public const string ArchiveFileName = "NetFix_Mods_v1.zip";

    private const string ManifestName = "pack.json";
    private const string ModManifestName = "mod.json";
    private const long MaxPackBytes = 20L * 1024 * 1024;
    private static readonly string[] ModTypeDirs = ["strategies", "lists", "hosts", "builds"];

    public static bool HasSources => YandexPublicUrl.Length > 0 || GoogleDriveUrl.Length > 0;

    public static Task<int> RestoreAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        CloudDiskDownloader.DownloadFirstWorkingAsync(YandexPublicUrl, GoogleDriveUrl, MaxPackBytes, progress, Install, cancellationToken);

    public static int Install(string archivePath)
    {
        string staging = Path.Combine(Path.GetTempPath(), $"NetFix_Mods_{Guid.NewGuid():N}");
        try
        {
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                if (archive.GetEntry(ManifestName) is null) throw new InvalidDataException("в архиве нет pack.json, это не набор модов NetFix");
                ZipArchiveSafety.Validate(archive, maxUncompressedBytes: MaxPackBytes * 4, maxEntryBytes: MaxPackBytes);
                foreach (var entry in archive.Entries)
                {
                    if (entry.Name.Length == 0 || entry.FullName == ManifestName) continue;
                    string name = entry.FullName.Replace('\\', '/');
                    var segments = name.Split('/');
                    if (segments.Length < 3 || !ModTypeDirs.Contains(segments[0]) || segments.Any(s => s is "" or "." or "..")) continue;

                    string target = Path.Combine(staging, Path.Combine(segments));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
            }

            var mods = FindValidMods(staging);
            if (mods.Count == 0) throw new InvalidDataException("в архиве нет модов");

            ModScanner.EnsureDirectories();
            foreach (var (type, folder) in mods)
            {
                string source = Path.Combine(staging, type, folder);
                string target = Path.Combine(ModScanner.ModsRoot, type, folder);
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(source, target);
            }
            return mods.Count;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (IOException ex) { Console.WriteLine($"Временная папка модов не удалена: {ex.Message}"); }
        }
    }

    private static List<(string Type, string Folder)> FindValidMods(string staging)
    {
        var result = new List<(string, string)>();
        foreach (var type in ModTypeDirs)
        {
            string typeDir = Path.Combine(staging, type);
            if (!Directory.Exists(typeDir)) continue;
            foreach (var dir in Directory.GetDirectories(typeDir))
            {
                if (!IsValidMod(dir)) continue;
                result.Add((type, Path.GetFileName(dir)));
            }
        }
        return result;
    }

    private static bool IsValidMod(string dir)
    {
        string manifest = Path.Combine(dir, ModManifestName);
        if (!File.Exists(manifest)) return false;
        try
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(manifest));
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"Мод {Path.GetFileName(dir)} пропущен, mod.json повреждён: {ex.Message}");
            return false;
        }

        foreach (var bat in Directory.GetFiles(dir, "*.bat", SearchOption.AllDirectories))
        {
            var dangerous = ModActivator.AnalyzeBatFile(bat);
            if (dangerous.Count == 0) continue;
            Console.WriteLine($"Мод {Path.GetFileName(dir)} пропущен, в {Path.GetFileName(bat)} есть {string.Join(", ", dangerous)}");
            return false;
        }
        return true;
    }
}
