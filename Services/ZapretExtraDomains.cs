using System.IO;

namespace NetFix.Services;

public static class ZapretExtraDomains
{
    private const string Marker = "# NetFix: telegram links";
    private static readonly string[] TelegramLinkDomains = ["t.me", "telegram.me"];

    public static void EnsureTelegramLinksForZapret2()
    {
        try
        {
            if (!ZapretPaths.IsInstalled(ZapretPaths.GenerationV2)) return;

            var path = Path.Combine(ZapretPaths.RootV2, "lists", "list-general-user.txt");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
            if (lines.Contains(Marker)) return;

            lines.Add(Marker);
            lines.AddRange(TelegramLinkDomains.Where(domain => !lines.Contains(domain, StringComparer.OrdinalIgnoreCase)));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines);
            ServiceDebugLog.Write("lists", "Домены ссылок Telegram добавлены в список Zapret 2");
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("lists", $"Домены Telegram не добавлены: {ex.Message}");
        }
    }
}
