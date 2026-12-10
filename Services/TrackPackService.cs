using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Path = System.IO.Path;

namespace NetFix.Services;

public static class TrackPackService
{
    public const string YandexPublicUrl = "https://disk.yandex.ru/d/VFOCOC3smuhzvw";
    public const string GoogleDriveUrl = "https://drive.google.com/file/d/1fyMqRNnSPj1Rz7xzSXi2S55LPh5OEzJN/view?usp=sharing";
    public const int PackVersion = 1;
    public const int PackTrackCount = 30;

    private const string ManifestName = "pack.json";
    private const long MaxPackBytes = 600L * 1024 * 1024;

    public static string PackDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix", "tracks_pack");

    public static string? BrowseUrl =>
        YandexPublicUrl.Length > 0 ? YandexPublicUrl : GoogleDriveUrl.Length > 0 ? GoogleDriveUrl : null;

    public static bool IsInstalled => InstalledVersion() >= PackVersion;

    public static IReadOnlyList<string> TrackFiles() =>
        Directory.Exists(PackDir) ? Directory.GetFiles(PackDir, "*.zip") : [];

    public static int InstalledVersion()
    {
        string manifest = Path.Combine(PackDir, ManifestName);
        if (!File.Exists(manifest)) return 0;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            return document.RootElement.TryGetProperty("version", out var version) && version.TryGetInt32(out int value) ? value : 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не удалось прочитать {manifest}: {ex.Message}");
            return 0;
        }
    }

    public static Task<int> InstallAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        CloudDiskDownloader.DownloadFirstWorkingAsync(YandexPublicUrl, GoogleDriveUrl, MaxPackBytes, progress, Install, cancellationToken);

    private static int Install(string archivePath)
    {
        string staging = PackDir + ".new";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);

        int count = 0;
        bool hasManifest = false;
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            ZipArchiveSafety.Validate(archive, maxUncompressedBytes: MaxPackBytes * 4, maxEntryBytes: MaxPackBytes);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.Contains('/') || entry.FullName.Contains('\\') || entry.Name.Length == 0) continue;

                if (entry.Name.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
                {
                    entry.ExtractToFile(Path.Combine(staging, ManifestName), true);
                    hasManifest = true;
                    continue;
                }
                if (!entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                string target = Path.Combine(staging, entry.Name);
                entry.ExtractToFile(target, true);
                if (IsTrackArchive(target)) count++;
                else File.Delete(target);
            }
        }

        if (!hasManifest || count == 0)
        {
            Directory.Delete(staging, true);
            throw new InvalidDataException("в архиве нет треков NetFix");
        }

        if (Directory.Exists(PackDir)) Directory.Delete(PackDir, true);
        Directory.Move(staging, PackDir);
        return count;
    }

    private static bool IsTrackArchive(string path)
    {
        try
        {
            using var track = ZipFile.OpenRead(path);
            return track.Entries.Any(e => e.Name.Equals("notes.json", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException ex)
        {
            Console.WriteLine($"{Path.GetFileName(path)} не похож на трек: {ex.Message}");
            return false;
        }
    }
}
