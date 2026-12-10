using System.IO;

namespace NetFix.Services;

public static class FfmpegBinaryVerifier
{
    public static bool IsValidPortableExecutable(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length < 64) return false;

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') return false;

            stream.Position = 0x3C;
            int b0 = stream.ReadByte();
            int b1 = stream.ReadByte();
            int b2 = stream.ReadByte();
            int b3 = stream.ReadByte();
            if (b0 < 0 || b1 < 0 || b2 < 0 || b3 < 0) return false;

            int peOffset = b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
            if (peOffset < 0x40 || peOffset > stream.Length - 4) return false;
            stream.Position = peOffset;
            return stream.ReadByte() == 'P'
                && stream.ReadByte() == 'E'
                && stream.ReadByte() == 0
                && stream.ReadByte() == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
