using System.IO;
using System.IO.Compression;

namespace NetFix.Services;

public static class ZipArchiveSafety
{
    public const int DefaultMaxEntries = 10_000;

    public static void Validate(ZipArchive archive, long maxUncompressedBytes, long maxEntryBytes, int maxEntries = DefaultMaxEntries)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (archive.Entries.Count > maxEntries) throw new InvalidDataException("В архиве слишком много файлов.");

        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            if (IsDirectory(entry)) continue;
            if (IsSymlink(entry)) throw new InvalidDataException("Symlinks в архиве запрещены.");
            if (entry.Length > maxEntryBytes) throw new InvalidDataException("Файл внутри архива слишком большой.");
            if (entry.Length > maxUncompressedBytes - totalBytes) throw new InvalidDataException("Архив слишком большой после распаковки.");
            totalBytes += entry.Length;
        }
    }

    internal static bool IsDirectory(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Name.Length == 0;

    internal static bool IsSymlink(ZipArchiveEntry entry)
    {
        int unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
        return unixFileType == 0xA000;
    }
}
