using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using NetFix.Models;

namespace NetFix.Services;

public static class DnsServiceCheckService
{
    private sealed record ServiceTarget(string Name, string Host);

    private static readonly ServiceTarget[] Targets =
    [
        new("YouTube", "www.youtube.com"),
        new("Discord", "discord.com"),
        new("ChatGPT", "chatgpt.com"),
        new("Gemini", "gemini.google.com")
    ];

    private const int MaxDnsResponseBytes = 65_536;
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(10);

    public static async Task<DnsCheckReport> CheckAsync(DnsServerInfo server, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        var probeTask = DnsProbeService.ProbeAsync(server.Primary, ct);
        var serviceTasks = Targets.Select(t => CheckServiceAsync(server, t, ct)).ToArray();
        var services = await Task.WhenAll(serviceTasks);
        return new DnsCheckReport(await probeTask, services);
    }

    private static async Task<DnsServiceResult> CheckServiceAsync(DnsServerInfo server, ServiceTarget target, CancellationToken ct)
    {
        using var overall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overall.CancelAfter(ServiceTimeout);
        try
        {
            var (rcode, addresses) = await ResolveAsync(server, target.Host, overall.Token);
            if (rcode == 3) return new DnsServiceResult(target.Name, DnsServiceLevel.Fails, "Сервер ответил, что домена нет");
            if (addresses.Count == 0) return new DnsServiceResult(target.Name, DnsServiceLevel.Fails, "Сервер не вернул адрес");
            if (addresses.All(IsUnusableAddress)) return new DnsServiceResult(target.Name, DnsServiceLevel.Fails, $"Сервер вернул заглушку {addresses[0]}");

            var address = addresses.First(a => !IsUnusableAddress(a));
            return await OpenAsync(target, address, overall.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new DnsServiceResult(target.Name, DnsServiceLevel.Fails, "Не успел ответить");
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException)
        {
            return new DnsServiceResult(target.Name, DnsServiceLevel.Fails, "Не удалось подключиться");
        }
    }

    internal static bool IsUnusableAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return true;
        if (address.IsIPv4MappedToIPv6) return IsUnusableAddress(address.MapToIPv4());

        var bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            byte b0 = bytes[0], b1 = bytes[1], b2 = bytes[2];
            return b0 == 0
                || b0 == 10
                || b0 == 127
                || b0 == 255
                || (b0 == 100 && b1 is >= 64 and <= 127)
                || (b0 == 169 && b1 == 254)
                || (b0 == 172 && b1 is >= 16 and <= 31)
                || (b0 == 192 && b1 == 168)
                || (b0 == 192 && b1 == 0 && b2 == 0)
                || (b0 == 192 && b1 == 0 && b2 == 2)
                || (b0 == 192 && b1 == 88 && b2 == 99)
                || (b0 == 198 && b1 is 18 or 19)
                || (b0 == 198 && b1 == 51 && b2 == 100)
                || (b0 == 203 && b1 == 0 && b2 == 113)
                || b0 >= 224;
        }

        if (bytes.Length == 16)
        {
            return address.IsIPv6LinkLocal
                || address.IsIPv6Multicast
                || address.IsIPv6SiteLocal
                || (bytes[0] & 0xFE) == 0xFC
                || (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80)
                || (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8);
        }

        return true;
    }

    private static async Task<(int Rcode, List<IPAddress> Addresses)> ResolveAsync(DnsServerInfo server, string host, CancellationToken ct)
    {
        var udp = await QueryUdpAsync(server.Primary, host, ct);
        if (udp is not null) return udp.Value;
        if (server.Secondary.Length > 0)
        {
            var second = await QueryUdpAsync(server.Secondary, host, ct);
            if (second is not null) return second.Value;
        }
        if (server.DohTemplate.Length > 0)
        {
            var doh = await QueryDohAsync(server.DohTemplate, host, ct);
            if (doh is not null) return doh.Value;
        }
        return (-1, []);
    }

    private static async Task<(int, List<IPAddress>)?> QueryUdpAsync(string serverIp, string host, CancellationToken ct)
    {
        if (!IPAddress.TryParse(serverIp, out var address)) return null;
        try
        {
            using var udp = new UdpClient(address.AddressFamily);
            ushort txId = (ushort)Random.Shared.Next(1, ushort.MaxValue);
            await udp.SendAsync(DnsProbeService.BuildQuery(host, txId), new IPEndPoint(address, 53), ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ResolveTimeout);
            var received = await udp.ReceiveAsync(timeout.Token);
            return ParseAnswer(received.Buffer, txId);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static async Task<(int, List<IPAddress>)?> QueryDohAsync(string template, string host, CancellationToken ct)
    {
        if (!IsAllowedDohTarget(template)) return null;
        try
        {
            ushort txId = 0;
            var query = Convert.ToBase64String(DnsProbeService.BuildQuery(host, txId)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            using var handler = new SocketsHttpHandler { ConnectCallback = ConnectPublicAsync, AllowAutoRedirect = false };
            using var http = new HttpClient(handler, disposeHandler: true) { Timeout = ResolveTimeout + TimeSpan.FromSeconds(2) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{template}?dns={query}");
            request.Headers.Accept.ParseAdd("application/dns-message");
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return null;
            if (response.Content.Headers.ContentLength > MaxDnsResponseBytes) return null;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            using var output = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await source.ReadAsync(chunk, ct)) > 0)
            {
                if (output.Length + read > MaxDnsResponseBytes) return null;
                output.Write(chunk, 0, read);
            }
            return ParseAnswer(output.ToArray(), txId);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    internal static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || addresses.Any(IsUnusableAddress))
            throw new HttpRequestException("DNS target resolved to private / reserved or no address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(addresses[0], context.DnsEndPoint.Port), cancellationToken);
            if (socket.RemoteEndPoint is not IPEndPoint remoteEndPoint || IsUnusableAddress(remoteEndPoint.Address))
                throw new HttpRequestException("Соединение установлено с private / reserved address.");
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsAllowedDohTarget(string template)
    {
        if (!DnsCatalogService.IsValidDohTemplate(template)) return false;
        if (!Uri.TryCreate(template, UriKind.Absolute, out var uri)) return false;

        string host = uri.Host.TrimEnd('.').ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return false;
        if (host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.EndsWith(".lan", StringComparison.Ordinal)
            || host.EndsWith(".home", StringComparison.Ordinal)
            || host.EndsWith(".corp", StringComparison.Ordinal)
            || host.EndsWith(".test", StringComparison.Ordinal)
            || host.EndsWith(".example", StringComparison.Ordinal)
            || host.EndsWith(".invalid", StringComparison.Ordinal)
            || host.EndsWith(".onion", StringComparison.Ordinal))
            return false;

        if (IPAddress.TryParse(host, out var address)) return !IsUnusableAddress(address);
        return true;
    }

    internal static (int Rcode, List<IPAddress> Addresses)? ParseAnswer(byte[] data, ushort txId)
    {
        if (data.Length < 12 || ((data[0] << 8) | data[1]) != txId) return null;
        int rcode = data[3] & 0x0F;
        int questions = (data[4] << 8) | data[5];
        int answers = (data[6] << 8) | data[7];
        int pos = 12;
        for (int i = 0; i < questions; i++)
        {
            pos = SkipName(data, pos);
            if (pos < 0) return null;
            pos += 4;
        }

        var result = new List<IPAddress>();
        for (int i = 0; i < answers; i++)
        {
            pos = SkipName(data, pos);
            if (pos < 0 || pos + 10 > data.Length) return (rcode, result);
            int type = (data[pos] << 8) | data[pos + 1];
            int length = (data[pos + 8] << 8) | data[pos + 9];
            pos += 10;
            if (pos + length > data.Length) return (rcode, result);
            if (type == 1 && length == 4) result.Add(new IPAddress(data.AsSpan(pos, 4)));
            pos += length;
        }
        return (rcode, result);
    }

    private static int SkipName(byte[] data, int pos)
    {
        while (pos < data.Length)
        {
            byte length = data[pos];
            if (length == 0) return pos + 1;
            if ((length & 0xC0) == 0xC0) return pos + 2;
            pos += length + 1;
        }
        return -1;
    }

    private static async Task<DnsServiceResult> OpenAsync(ServiceTarget target, IPAddress address, CancellationToken ct)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            ConnectCallback = async (_, token) =>
            {
                if (IsUnusableAddress(address)) throw new HttpRequestException("Адрес DNS указал на private / reserved IP.");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, 443), token);
                    if (socket.RemoteEndPoint is not IPEndPoint remoteEndPoint || IsUnusableAddress(remoteEndPoint.Address))
                        throw new HttpRequestException("Соединение установлено с private / reserved address.");
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        using var http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NetFix");
        using var response = await http.GetAsync($"https://{target.Host}/", HttpCompletionOption.ResponseHeadersRead, ct);
        int status = (int)response.StatusCode;
        return status switch
        {
            < 400 => new DnsServiceResult(target.Name, DnsServiceLevel.Works, "Открывается"),
            403 or 429 or 451 => new DnsServiceResult(target.Name, DnsServiceLevel.Limited, "Отвечает, но доступ ограничен"),
            _ => new DnsServiceResult(target.Name, DnsServiceLevel.Fails, $"Ошибка {status}")
        };
    }
}
