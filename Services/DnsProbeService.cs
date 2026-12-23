using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NetFix.Models;

namespace NetFix.Services;

public static class DnsProbeService
{
    private const string PROBE_DOMAIN = "www.youtube.com";
    private const int PORT = 53;
    private const int ATTEMPTS = 2;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(2);

    public static async Task<DnsProbeResult> ProbeAsync(string serverIp, CancellationToken ct = default)
    {
        if (!IPAddress.TryParse(serverIp, out var address))
            return new DnsProbeResult(DnsProbeVerdict.Error, 0, "Некорректный адрес");

        bool anyNoAnswer = false;
        int bestLatency = 0;
        for (int attempt = 0; attempt < ATTEMPTS; attempt++)
        {
            var (verdict, latency) = await QueryOnceAsync(address, ct);
            if (verdict == DnsProbeVerdict.Spoofed)
                return new DnsProbeResult(DnsProbeVerdict.Spoofed, latency, "Провайдер подменяет ответы этого DNS");
            if (verdict == DnsProbeVerdict.NoAnswer) anyNoAnswer = true;
            if (verdict == DnsProbeVerdict.Ok && (bestLatency == 0 || latency < bestLatency)) bestLatency = latency;
        }

        if (bestLatency > 0)
            return new DnsProbeResult(DnsProbeVerdict.Ok, bestLatency, $"Отвечает за {bestLatency} мс");
        return anyNoAnswer
            ? new DnsProbeResult(DnsProbeVerdict.NoAnswer, 0, "Не отвечает на обычные запросы")
            : new DnsProbeResult(DnsProbeVerdict.Error, 0, "Неожиданный ответ");
    }

    private static async Task<(DnsProbeVerdict Verdict, int LatencyMs)> QueryOnceAsync(IPAddress server, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient(server.AddressFamily);
            var txId = (ushort)Random.Shared.Next(1, ushort.MaxValue);
            var query = BuildQuery(PROBE_DOMAIN, txId);
            var clock = Stopwatch.StartNew();
            await udp.SendAsync(query, new IPEndPoint(server, PORT), ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(AttemptTimeout);

            // Читаем из сокета до истечения таймаута: посторонние UDP-пакеты
            // (несовпадающий txId или чужой отправитель) пропускаются, попытка
            // не считается провальной до получения нужного ответа или таймаута.
            while (true)
            {
                UdpReceiveResult received;
                try
                {
                    received = await udp.ReceiveAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return (DnsProbeVerdict.NoAnswer, 0);
                }
                catch (SocketException)
                {
                    return (DnsProbeVerdict.NoAnswer, 0);
                }

                if (!IsFromServer(received.RemoteEndPoint, server)) continue;
                if (!TxIdMatches(received.Buffer, txId)) continue;

                clock.Stop();
                return (Classify(received.Buffer, txId), (int)Math.Max(1, clock.ElapsedMilliseconds));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (DnsProbeVerdict.NoAnswer, 0);
        }
        catch (SocketException)
        {
            return (DnsProbeVerdict.NoAnswer, 0);
        }
    }

    private static bool IsFromServer(EndPoint remoteEndPoint, IPAddress server)
    {
        return remoteEndPoint is IPEndPoint ipEndPoint && ipEndPoint.Address.Equals(server);
    }

    private static bool TxIdMatches(byte[] response, ushort txId)
    {
        if (response.Length < 2) return false;
        return ((response[0] << 8) | response[1]) == txId;
    }

    public static DnsProbeVerdict Classify(byte[] response, ushort txId)
    {
        if (response.Length < 12) return DnsProbeVerdict.Error;
        if (((response[0] << 8) | response[1]) != txId) return DnsProbeVerdict.Error;
        int flags = (response[2] << 8) | response[3];
        bool isResponse = (flags & 0x8000) != 0;
        bool authoritative = (flags & 0x0400) != 0;
        int rcode = flags & 0x000F;
        int answers = (response[6] << 8) | response[7];
        int authority = (response[8] << 8) | response[9];
        if (!isResponse) return DnsProbeVerdict.Error;
        if (rcode == 3 && (authoritative || authority == 0)) return DnsProbeVerdict.Spoofed;
        if (rcode == 0 && answers > 0) return DnsProbeVerdict.Ok;
        return DnsProbeVerdict.Error;
    }

    internal static byte[] BuildQuery(string domain, ushort txId)
    {
        using var ms = new MemoryStream();
        ms.WriteByte((byte)(txId >> 8));
        ms.WriteByte((byte)txId);
        ms.Write([0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        foreach (var label in domain.Split('.'))
        {
            ms.WriteByte((byte)label.Length);
            foreach (char c in label) ms.WriteByte((byte)c);
        }
        ms.WriteByte(0);
        ms.Write([0x00, 0x01, 0x00, 0x01]);
        return ms.ToArray();
    }
}