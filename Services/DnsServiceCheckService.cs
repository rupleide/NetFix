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

    private static bool IsUnusableAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4) return false;
        return bytes[0] is 0 or 10 or 127
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 169 && bytes[1] == 254);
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
        try
        {
            ushort txId = 0;
            var query = Convert.ToBase64String(DnsProbeService.BuildQuery(host, txId)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            using var http = new HttpClient { Timeout = ResolveTimeout + TimeSpan.FromSeconds(2) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{template}?dns={query}");
            request.Headers.Accept.ParseAdd("application/dns-message");
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return ParseAnswer(bytes, txId);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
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
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, 443), token);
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
