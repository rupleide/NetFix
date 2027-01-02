using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace NetFix.Services;

public sealed record ZapretMatch(bool Handled, string Reason);

public static class ZapretTrafficMatcher
{
    private static readonly object Sync = new();
    private static readonly TimeSpan ReloadCheckInterval = TimeSpan.FromSeconds(20);
    private static readonly Regex WfTcpRegex = new(@"--wf-tcp=([^\s""]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex WfUdpRegex = new(@"--wf-udp=([^\s""]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static DateTime _lastCheck = DateTime.MinValue;
    private static string _signature = "";
    private static HashSet<string> _domains = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _excludedDomains = new(StringComparer.OrdinalIgnoreCase);
    private static IpRangeSet _ipset = new();
    private static IpRangeSet _excludedIps = new();
    private static PortSet _tcpPorts = PortSet.Parse("80,443");
    private static PortSet _udpPorts = PortSet.Parse("443,19294-19344,50000-50100");
    private static IPSetMode _ipsetMode = IPSetMode.None;

    public static void Invalidate()
    {
        lock (Sync)
        {
            _lastCheck = DateTime.MinValue;
            _signature = "";
        }
    }

    public static ZapretMatch Match(string protocol, string remoteIp, int remotePort, string domain, string zapretDir, string strategyFile)
    {
        EnsureLoaded(zapretDir, strategyFile);

        bool udp = protocol.StartsWith("UDP", StringComparison.OrdinalIgnoreCase);
        var ports = udp ? _udpPorts : _tcpPorts;
        if (!ports.Contains(remotePort))
            return new(false, $"порт {remotePort}/{(udp ? "UDP" : "TCP")} стратегия не перехватывает");

        bool hasDomain = !string.IsNullOrEmpty(domain);
        if (hasDomain && MatchesDomain(_excludedDomains, domain))
            return new(false, $"{domain} в списке исключений Zapret");

        IPAddress.TryParse(remoteIp, out var ip);
        if (ip is not null && _excludedIps.Contains(ip))
            return new(false, "адрес в исключениях IPSet");

        if (hasDomain && MatchesDomain(_domains, domain))
            return new(true, $"домен {domain} есть в списках Zapret");

        if (ip is not null && _ipsetMode == IPSetMode.Any)
            return new(true, "IPSet «все IP», обрабатываются все адреса");

        if (ip is not null && _ipsetMode == IPSetMode.Loaded && _ipset.Contains(ip))
            return new(true, "адрес есть в базе IPSet");

        return hasDomain
            ? new(false, $"{domain} нет в списках Zapret")
            : new(false, "домен неизвестен, адреса нет в IPSet");
    }

    private static bool MatchesDomain(HashSet<string> set, string domain)
    {
        string d = domain.TrimEnd('.').ToLowerInvariant();
        while (true)
        {
            if (set.Contains(d)) return true;
            int dot = d.IndexOf('.');
            if (dot < 0) return false;
            d = d[(dot + 1)..];
        }
    }

    private static void EnsureLoaded(string zapretDir, string strategyFile)
    {
        lock (Sync)
        {
            if (DateTime.UtcNow - _lastCheck < ReloadCheckInterval) return;
            _lastCheck = DateTime.UtcNow;

            string lists = Path.Combine(zapretDir, "lists");
            string strategyPath = string.IsNullOrEmpty(strategyFile) ? "" : Path.Combine(zapretDir, strategyFile);
            string[] files =
            [
                Path.Combine(lists, "list-general.txt"), Path.Combine(lists, "list-general-user.txt"),
                Path.Combine(lists, "list-google.txt"), Path.Combine(lists, "list-exclude.txt"),
                Path.Combine(lists, "list-exclude-user.txt"), Path.Combine(lists, "ipset-all.txt"),
                Path.Combine(lists, "ipset-all-user.txt"),
                Path.Combine(lists, "ipset-exclude.txt"), Path.Combine(lists, "ipset-exclude-user.txt"),
                strategyPath, Path.Combine(zapretDir, "utils", "game_filter.enabled")
            ];
            string signature = string.Join("|", files.Select(f => File.Exists(f) ? $"{f}:{File.GetLastWriteTimeUtc(f).Ticks}" : f));
            if (signature == _signature) return;
            _signature = signature;

            var domains = ReadDomains(files[0], files[1], files[2]);
            domains.Add("discord.media");
            _domains = domains;
            _excludedDomains = ReadDomains(files[3], files[4]);
            _ipsetMode = ZapretOptionsService.GetIPSetMode(zapretDir, out _);
            _ipset = IpRangeSet.Load(files[5], files[6]);
            _excludedIps = IpRangeSet.Load(files[7], files[8]);
            LoadPorts(strategyPath, zapretDir);
        }
    }

    private static HashSet<string> ReadDomains(params string[] paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            foreach (var raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                set.Add(line.TrimEnd('.').ToLowerInvariant());
            }
        }
        return set;
    }

    private static void LoadPorts(string strategyPath, string zapretDir)
    {
        if (!File.Exists(strategyPath)) return;
        string text = File.ReadAllText(strategyPath);
        var (gameTcp, gameUdp) = ZapretOptionsService.GetGameFilterPorts(zapretDir);
        string Expand(string value) => value
            .Replace("%GameFilterTCP%", gameTcp, StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterUDP%", gameUdp, StringComparison.OrdinalIgnoreCase);

        var tcp = WfTcpRegex.Match(text);
        var udp = WfUdpRegex.Match(text);
        if (tcp.Success) _tcpPorts = PortSet.Parse(Expand(tcp.Groups[1].Value));
        if (udp.Success) _udpPorts = PortSet.Parse(Expand(udp.Groups[1].Value));
    }

    private sealed class PortSet
    {
        private readonly List<(int From, int To)> _ranges = [];

        public static PortSet Parse(string spec)
        {
            var set = new PortSet();
            foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var bounds = part.Split('-');
                if (int.TryParse(bounds[0], out int from))
                    set._ranges.Add((from, bounds.Length > 1 && int.TryParse(bounds[1], out int to) ? to : from));
            }
            return set;
        }

        public bool Contains(int port) => _ranges.Any(r => port >= r.From && port <= r.To);
    }

    private sealed class IpRangeSet
    {
        private readonly Dictionary<int, HashSet<uint>> _v4 = [];
        private readonly Dictionary<int, HashSet<UInt128>> _v6 = [];

        public static IpRangeSet Load(params string[] paths)
        {
            var set = new IpRangeSet();
            foreach (var path in paths)
            {
                if (!File.Exists(path)) continue;
                foreach (var raw in File.ReadLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith('#')) continue;
                    set.Add(line);
                }
            }
            return set;
        }

        private void Add(string cidr)
        {
            var parts = cidr.Split('/');
            if (!IPAddress.TryParse(parts[0], out var ip)) return;
            bool v4 = ip.AddressFamily == AddressFamily.InterNetwork;
            int max = v4 ? 32 : 128;
            int length = parts.Length > 1 && int.TryParse(parts[1], out int l) ? Math.Clamp(l, 0, max) : max;
            if (v4)
            {
                if (!_v4.TryGetValue(length, out var bucket)) _v4[length] = bucket = [];
                bucket.Add(ToUInt32(ip) & Mask32(length));
            }
            else
            {
                if (!_v6.TryGetValue(length, out var bucket)) _v6[length] = bucket = [];
                bucket.Add(ToUInt128(ip) & Mask128(length));
            }
        }

        public bool Contains(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                uint value = ToUInt32(ip);
                foreach (var (length, bucket) in _v4)
                    if (bucket.Contains(value & Mask32(length))) return true;
                return false;
            }
            UInt128 v6 = ToUInt128(ip);
            foreach (var (length, bucket) in _v6)
                if (bucket.Contains(v6 & Mask128(length))) return true;
            return false;
        }

        private static uint ToUInt32(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        }

        private static UInt128 ToUInt128(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            UInt128 value = 0;
            foreach (var x in b) value = (value << 8) | x;
            return value;
        }

        private static uint Mask32(int length) => length == 0 ? 0 : uint.MaxValue << (32 - length);

        private static UInt128 Mask128(int length) => length == 0 ? UInt128.Zero : UInt128.MaxValue << (128 - length);
    }
}
