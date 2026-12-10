using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NetFix.Services;

internal static class BackupIntegrityService
{
    public const string IntegrityFileName = "backup.hmac";

    private static readonly string[] SignedFileNames =
    [
        "backup.json",
        "zapret.zip",
        "zapret_v2.zip",
        "hosts",
        "settings.json",
        "zapret_configs.json",
        "zapret_configs_v2.json"
    ];

    private static readonly string KeyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NetFix", "backup.key");

    public static void Sign(string directory)
    {
        var signature = ComputeSignature(directory, GetOrCreateKey());
        File.WriteAllText(Path.Combine(directory, IntegrityFileName), signature, Encoding.ASCII);
    }

    public static bool Verify(string directory)
    {
        try
        {
            var integrityPath = Path.Combine(directory, IntegrityFileName);
            if (!File.Exists(integrityPath)) return false;

            var expected = File.ReadAllText(integrityPath, Encoding.ASCII).Trim();
            if (expected.Length != 64 || !expected.All(Uri.IsHexDigit)) return false;

            var actual = ComputeSignature(directory, GetOrCreateKey());
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expected.ToLowerInvariant()));
        }
        catch
        {
            return false;
        }
    }

    internal static string ComputeSignature(string directory, byte[] key)
    {
        var lines = new List<string>();
        foreach (var name in SignedFileNames.Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(directory, name);
            string digest = "-";
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                digest = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }
            lines.Add($"{name}:{digest}");
        }

        var payload = Encoding.UTF8.GetBytes(string.Join('\n', lines));
        return Convert.ToHexString(HMACSHA256.HashData(key, payload)).ToLowerInvariant();
    }

    private static byte[] GetOrCreateKey()
    {
        try
        {
            if (File.Exists(KeyPath))
            {
                var existing = Convert.FromBase64String(File.ReadAllText(KeyPath, Encoding.ASCII).Trim());
                if (existing.Length == 32) return existing;
            }
        }
        catch
        {
            // Replace unreadable / malformed key with a fresh local key.
        }

        var key = RandomNumberGenerator.GetBytes(32);
        var keyDirectory = Path.GetDirectoryName(KeyPath);
        if (!string.IsNullOrEmpty(keyDirectory)) Directory.CreateDirectory(keyDirectory);
        File.WriteAllText(KeyPath, Convert.ToBase64String(key), Encoding.ASCII);
        return key;
    }
}
