using System.IO;
using System.Text.Json;
using NetFix.Models;

namespace NetFix.Services;

public static class DnsCustomListService
{
    private const string FORMAT = "netfix-dns";
    private const int VERSION = 1;
    private const int MAX_FILE_BYTES = 65_536;
    private const int MAX_CUSTOM_SERVERS = 40;
    private const int MAX_NAME_LENGTH = 40;
    private const int MAX_DESCRIPTION_LENGTH = 140;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public sealed record ImportSummary(int Added, int Skipped, string? Error);

    public static void Export(string path, IReadOnlyList<CustomDnsEntry> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var document = new
        {
            format = FORMAT,
            version = VERSION,
            servers = servers.Select(s => new { name = s.Name, description = s.Description, primary = s.Primary, secondary = s.Secondary, doh = s.DohTemplate })
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document, WriteOptions));
    }

    public static ImportSummary Import(string path, List<CustomDnsEntry> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!File.Exists(path)) return new ImportSummary(0, 0, "Файл не найден");
        if (new FileInfo(path).Length > MAX_FILE_BYTES) return new ImportSummary(0, 0, "Файл слишком большой для списка DNS");

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.GetString() != FORMAT
                || !root.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Array)
                return new ImportSummary(0, 0, "Это не файл со списком DNS NetFix");

            int added = 0, skipped = 0;
            foreach (var item in servers.EnumerateArray())
            {
                var entry = ParseEntry(item);
                bool duplicate = entry is not null && target.Any(t =>
                    t.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) || t.Primary == entry.Primary);
                if (entry is null || duplicate || target.Count >= MAX_CUSTOM_SERVERS)
                {
                    skipped++;
                    continue;
                }
                target.Add(entry);
                added++;
            }
            return new ImportSummary(added, skipped, null);
        }
        catch (JsonException)
        {
            return new ImportSummary(0, 0, "Файл повреждён или не является JSON");
        }
        catch (IOException ex)
        {
            return new ImportSummary(0, 0, ex.Message);
        }
    }

    private static CustomDnsEntry? ParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var name = Text(item, "name");
        var description = Text(item, "description");
        var primary = Text(item, "primary");
        var secondary = Text(item, "secondary");
        var doh = Text(item, "doh");

        if (name.Length is 0 or > MAX_NAME_LENGTH || description.Length > MAX_DESCRIPTION_LENGTH) return null;
        if (!DnsCatalogService.IsSafeText(name) || !DnsCatalogService.IsSafeText(description)) return null;
        if (!DnsCatalogService.IsIpAddress(primary)) return null;
        if (secondary.Length > 0 && !DnsCatalogService.IsIpAddress(secondary)) return null;
        if (doh.Length > 0 && !DnsCatalogService.IsValidDohTemplate(doh)) return null;
        return new CustomDnsEntry { Name = name, Description = description, Primary = primary, Secondary = secondary, DohTemplate = doh };
    }

    private static string Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";
}
