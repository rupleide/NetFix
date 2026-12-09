using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetFix.Models;

namespace NetFix.Services;

public static class DnsCatalogService
{
    public const int SCHEMA_VERSION = 1;
    public const string PUBLIC_KEY = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE7Svi6r+f641Vxy90bbwg5+lseukwB0SmFXJ21UOFT0lhyc+3NaWXn6GBRYOLYe+Sq/XstSAxA0wYkeCYe3YMTQ==";

    private const int MAX_BYTES = 65_536;
    private const int MAX_PRESETS = 40;
    private const int MAX_NAME_LENGTH = 40;
    private const int MAX_DESCRIPTION_LENGTH = 140;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly string[] Sources =
    [
        "https://cdn.jsdelivr.net/gh/rupleide/NetFix@main/dns-presets.json",
        "https://raw.githubusercontent.com/rupleide/NetFix/main/dns-presets.json"
    ];

    private static readonly Regex DohTemplatePattern = new(@"^https://[A-Za-z0-9.-]{3,200}(:\d{2,5})?(/[A-Za-z0-9._~/-]{0,100})?$", RegexOptions.Compiled);
    private static readonly string[] AllowedTags = ["ai", "family", "adblock", "fast", "private", "doh", "unstable"];

    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix", "dns_catalog.json");

    private static readonly SemaphoreSlim RefreshGate = new(1, 1);
    private static DnsCatalogContent? _remote;
    private static bool _loaded;

    public static readonly DnsCatalogContent BuiltIn = new(0,
    [
        new DnsPreset("Quad9", "Без фильтрации рекламы, шифрование DoH, обычно не подменяется", "9.9.9.9", "149.112.112.112", "https://dns.quad9.net/dns-query", ["private", "doh"], "2620:fe::fe", "2620:fe::9"),
        new DnsPreset("AdGuard DNS", "Блокирует рекламу, трекеры и фишинг", "94.140.14.14", "94.140.15.15", "https://dns.adguard-dns.com/dns-query", ["adblock", "doh"], "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"),
        new DnsPreset("Яндекс DNS", "Быстрый отклик в России, без шифрования", "77.88.8.8", "77.88.8.1", "", ["fast"], "2a02:6b8::feed:0ff", "2a02:6b8:0:1::feed:0ff"),
        new DnsPreset("Cloudflare", "Быстрый, но у части провайдеров ответы подменяются", "1.1.1.1", "1.0.0.1", "https://cloudflare-dns.com/dns-query", ["fast", "doh", "unstable"], "2606:4700:4700::1111", "2606:4700:4700::1001"),
        new DnsPreset("Google", "Надёжный, но у части провайдеров ответы подменяются", "8.8.8.8", "8.8.4.4", "https://dns.google/dns-query", ["doh", "unstable"], "2001:4860:4860::8888", "2001:4860:4860::8844")
    ]);

    public static DnsCatalogContent Current
    {
        get
        {
            EnsureLoaded();
            return _remote ?? BuiltIn;
        }
    }

    public static DnsCatalogSource Source
    {
        get
        {
            EnsureLoaded();
            return _remote is null ? DnsCatalogSource.BuiltIn : DnsCatalogSource.Cached;
        }
    }

    public static DateTime? UpdatedAtUtc
    {
        get
        {
            EnsureLoaded();
            return _remote is not null && File.Exists(CachePath) ? File.GetLastWriteTimeUtc(CachePath) : null;
        }
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(CachePath)) return;
            _remote = Open(File.ReadAllText(CachePath, Encoding.UTF8), PUBLIC_KEY);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Каталог DNS: не удалось прочитать сохранённый список: {ex.Message}");
        }
    }

    public static bool IsDue(AppSettings settings) =>
        DateTime.UtcNow - settings.DnsCatalogCheckedAtUtc > CheckInterval;

    public static async Task<DnsCatalogRefreshResult> RefreshAsync(AppSettings settings, CancellationToken ct = default)
    {
        await RefreshGate.WaitAsync(ct);
        try
        {
            EnsureLoaded();
            int known = _remote?.Revision ?? 0;
            (string Envelope, DnsCatalogContent Content)? best = null;

            using var http = new HttpClient { Timeout = RequestTimeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix");
            foreach (var source in Sources)
            {
                var envelope = await DownloadAsync(http, source, ct);
                if (envelope is null) continue;
                var content = Open(envelope, PUBLIC_KEY);
                if (content is null)
                {
                    Console.WriteLine($"Каталог DNS: список с {source} не прошёл проверку подписи");
                    continue;
                }
                if (best is null || content.Revision > best.Value.Content.Revision)
                    best = (envelope, content);
            }

            if (best is null) return DnsCatalogRefreshResult.Failed;

            settings.DnsCatalogCheckedAtUtc = DateTime.UtcNow;
            SettingsService.Save(settings);

            if (best.Value.Content.Revision < known) return DnsCatalogRefreshResult.Same;
            bool changed = best.Value.Content.Revision > known;

            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(CachePath, best.Value.Envelope, new UTF8Encoding(false), ct);
            _remote = best.Value.Content;
            return changed ? DnsCatalogRefreshResult.Updated : DnsCatalogRefreshResult.Same;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Каталог DNS: ошибка обновления: {ex.Message}");
            return DnsCatalogRefreshResult.Failed;
        }
        finally
        {
            RefreshGate.Release();
        }
    }

    private static async Task<string?> DownloadAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength > MAX_BYTES * 2) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MAX_BYTES * 2) return null;
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Console.WriteLine($"Каталог DNS: {url}: {ex.Message}");
            return null;
        }
    }

    public static DnsCatalogContent? Open(string envelopeJson, string publicKeyBase64)
    {
        try
        {
            if (envelopeJson.Length > MAX_BYTES * 2) return null;
            using var doc = JsonDocument.Parse(envelopeJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var payloadB64 = root.TryGetProperty("payload", out var p) ? p.GetString() : null;
            var signatureB64 = root.TryGetProperty("signature", out var s) ? s.GetString() : null;
            if (string.IsNullOrEmpty(payloadB64) || string.IsNullOrEmpty(signatureB64)) return null;

            var payload = Convert.FromBase64String(payloadB64);
            var signature = Convert.FromBase64String(signatureB64);
            if (payload.Length is 0 or > MAX_BYTES || signature.Length is < 8 or > 72) return null;
            if (!Verify(payload, signature, publicKeyBase64)) return null;
            return Parse(Encoding.UTF8.GetString(payload));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException)
        {
            return null;
        }
    }

    public static bool Verify(byte[] payload, byte[] signature, string publicKeyBase64)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }

    public static DnsCatalogContent? Parse(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != SCHEMA_VERSION) return null;
        if (!root.TryGetProperty("revision", out var rev) || rev.ValueKind != JsonValueKind.Number || rev.GetInt32() <= 0) return null;
        if (!root.TryGetProperty("presets", out var items) || items.ValueKind != JsonValueKind.Array) return null;

        var presets = new List<DnsPreset>();
        foreach (var item in items.EnumerateArray())
        {
            var preset = ParsePreset(item);
            if (preset is null) continue;
            if (presets.Any(x => x.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase))) continue;
            presets.Add(preset);
            if (presets.Count >= MAX_PRESETS) break;
        }
        return presets.Count == 0 ? null : new DnsCatalogContent(rev.GetInt32(), presets);
    }

    private static DnsPreset? ParsePreset(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        string name = Text(item, "name");
        string description = Text(item, "description");
        string primary = Text(item, "primary");
        string secondary = Text(item, "secondary");
        string doh = Text(item, "doh");

        if (name.Length is 0 or > MAX_NAME_LENGTH || description.Length > MAX_DESCRIPTION_LENGTH) return null;
        if (!IsPlainText(name) || !IsPlainText(description)) return null;
        if (!IsIpAddress(primary)) return null;
        if (secondary.Length > 0 && !IsIpAddress(secondary)) return null;
        var primary6 = Text(item, "primary6");
        var secondary6 = Text(item, "secondary6");
        if (primary6.Length > 0 && !IsIpv6Address(primary6)) return null;
        if (secondary6.Length > 0 && (primary6.Length == 0 || !IsIpv6Address(secondary6))) return null;
        if (doh.Length > 0 && !IsValidDohTemplate(doh)) return null;

        var tags = new List<string>();
        if (item.TryGetProperty("tags", out var tagArray) && tagArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in tagArray.EnumerateArray())
            {
                var value = tag.GetString()?.Trim().ToLowerInvariant();
                if (value is not null && AllowedTags.Contains(value) && !tags.Contains(value)) tags.Add(value);
            }
        }
        return new DnsPreset(name, description, primary, secondary, doh, tags, primary6, secondary6);
    }

    private static string Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";

    private static bool IsPlainText(string value) => value.All(c => !char.IsControl(c) && c is not ('"' or '\'' or '`' or '$' or '<' or '>' or '&' or ';'));

    public static bool IsIpAddress(string value)
    {
        if (value.Length is 0 or > 45 || !value.All(c => char.IsAsciiHexDigit(c) || c is '.' or ':')) return false;
        if (!IPAddress.TryParse(value, out var ip) || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any)) return false;
        return ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || value.Count(c => c == '.') == 3;
    }

    public static bool IsSafeText(string value) => IsPlainText(value);

    public static bool IsIpv6Address(string value) =>
        IsIpAddress(value) && IPAddress.TryParse(value, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    public static bool IsValidDohTemplate(string value) => value.Length <= 300 && DohTemplatePattern.IsMatch(value);
}
