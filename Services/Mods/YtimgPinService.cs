using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace NetFix.Services.Mods;

public static class YtimgPinService
{
    public const string ModFolderName = "YouTube превью";

    private const string Host = "i.ytimg.com";
    private const string ProbePath = "/vi/dQw4w9WgXcQ/default.jpg";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(4);
    private static readonly string[] KnownAddresses = ["142.251.154.13", "142.251.147.6", "142.251.14.136"];
    private static readonly string[] DohEndpoints =
    [
        "https://cloudflare-dns.com/dns-query?name=i.ytimg.com&type=A",
        "https://dns.google/resolve?name=i.ytimg.com&type=A"
    ];

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HttpClient Doh = CreateDohClient();

    public static string ListPath => Path.Combine(ModScanner.HostsRoot, ModFolderName, "list.txt");

    public static async Task<YtimgPinResult> EnsureWorkingAsync(CancellationToken ct = default)
    {
        if (!await Gate.WaitAsync(0, ct)) return YtimgPinResult.Skipped;
        try
        {
            if (!File.Exists(ListPath)) return YtimgPinResult.Skipped;
            string? current = ReadPinnedAddress();
            if (current is not null && await ProbeAsync(current, ct)) return new YtimgPinResult(YtimgPinState.Working, current);

            var candidates = KnownAddresses.Concat(await ResolveViaDohAsync(ct))
                .Where(ip => ip != current)
                .Distinct()
                .ToList();
            foreach (var ip in candidates)
            {
                if (!await ProbeAsync(ip, ct)) continue;
                WritePinnedAddress(ip);
                return new YtimgPinResult(YtimgPinState.Replaced, ip, current);
            }
            return new YtimgPinResult(YtimgPinState.NothingWorks, null, current);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"YouTube превью: проверка адреса не удалась: {ex.Message}");
            return YtimgPinResult.Skipped;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static string? ReadPinnedAddress()
    {
        foreach (var line in File.ReadAllLines(ListPath))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && !parts[0].StartsWith('#') && parts[1].Equals(Host, StringComparison.OrdinalIgnoreCase))
                return parts[0];
        }
        return null;
    }

    private static void WritePinnedAddress(string ip)
    {
        var lines = File.ReadAllLines(ListPath)
            .Where(line =>
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                return !(parts.Length >= 2 && !parts[0].StartsWith('#') && parts[1].Equals(Host, StringComparison.OrdinalIgnoreCase));
            })
            .Append($"{ip} {Host}");
        File.WriteAllLines(ListPath, lines, new UTF8Encoding(false));
    }

    private static async Task<IEnumerable<string>> ResolveViaDohAsync(CancellationToken ct)
    {
        var found = new List<string>();
        foreach (var url in DohEndpoints)
        {
            try
            {
                using var response = await Doh.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) continue;
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (!json.RootElement.TryGetProperty("Answer", out var answers)) continue;
                foreach (var answer in answers.EnumerateArray())
                {
                    if (answer.TryGetProperty("type", out var type) && type.GetInt32() == 1
                        && answer.TryGetProperty("data", out var data)
                        && IPAddress.TryParse(data.GetString(), out var address))
                        found.Add(address.ToString());
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Console.WriteLine($"YouTube превью: DoH {url} не ответил: {ex.Message}");
            }
        }
        return found;
    }

    private static async Task<bool> ProbeAsync(string ip, CancellationToken ct)
    {
        if (!IPAddress.TryParse(ip, out var address)) return false;
        try
        {
            using var tcp = new TcpClient(address.AddressFamily);
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connect.CancelAfter(ConnectTimeout);
                await tcp.ConnectAsync(address, 443, connect.Token);
            }

            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
            handshake.CancelAfter(HandshakeTimeout);
            await using var ssl = new SslStream(tcp.GetStream(), false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Host }, handshake.Token);

            var request = Encoding.ASCII.GetBytes($"GET {ProbePath} HTTP/1.1\r\nHost: {Host}\r\nConnection: close\r\n\r\n");
            await ssl.WriteAsync(request, handshake.Token);
            var buffer = new byte[16];
            int read = await ssl.ReadAsync(buffer, handshake.Token);
            return read >= 5 && Encoding.ASCII.GetString(buffer, 0, read).StartsWith("HTTP/", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private static HttpClient CreateDohClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");
        return client;
    }
}

public enum YtimgPinState { Skipped, Working, Replaced, NothingWorks }

public sealed record YtimgPinResult(YtimgPinState State, string? Address = null, string? Previous = null)
{
    public static YtimgPinResult Skipped { get; } = new(YtimgPinState.Skipped);
}
