using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NetFix.Models;

namespace NetFix.Services;

public record DnsServerInfo(string Name, string Description, string Primary, string Secondary, string DohTemplate = "", bool IsCustom = false, IReadOnlyList<string>? Tags = null, string Primary6 = "", string Secondary6 = "");

public static class DnsManagerService
{
    public static readonly DnsServerInfo SystemDnsServer =
        new("Системный (DHCP)", "DNS от роутера или провайдера", "dhcp", "", "");

    private const string DnsCacheInterfacePath =
        @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\{0}";

    private const string TcpipStack  = "Tcpip";
    private const string Tcpip6Stack = "Tcpip6";

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern uint DnsFlushResolverCache();

    public static IReadOnlyList<DnsServerInfo> PredefinedDnsServers
    {
        get
        {
            var result = new List<DnsServerInfo> { SystemDnsServer };
            foreach (var preset in DnsCatalogService.Current.Presets)
                result.Add(new DnsServerInfo(preset.Name, preset.Description, preset.Primary, preset.Secondary, preset.DohTemplate, false, preset.Tags, preset.Primary6, preset.Secondary6));
            return result;
        }
    }

    public static List<DnsServerInfo> GetAllServers(AppSettings? settings = null)
    {
        var result = new List<DnsServerInfo>(PredefinedDnsServers);
        if (settings?.CustomDnsServers is { Count: > 0 } customList)
        {
            foreach (var c in customList)
            {
                result.Add(new DnsServerInfo(
                    c.Name,
                    string.IsNullOrWhiteSpace(c.Description) ? $"Свой DNS ({c.Primary})" : c.Description,
                    c.Primary,
                    c.Secondary,
                    c.DohTemplate,
                    IsCustom: true
                ));
            }
        }
        return result;
    }

    public static NetworkInterface? GetActivePhysicalInterface()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) &&
                    ni.GetIPProperties().GatewayAddresses.Any(g =>
                        g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                        !g.Address.ToString().StartsWith("0.0.0.0") &&
                        !g.Address.ToString().StartsWith("127.")))
                .ToList();

            static bool IsVirtual(NetworkInterface ni)
            {
                string desc = ni.Description;
                string name = ni.Name;
                return desc.Contains("VPN", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Radmin", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("TAP", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Tun", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("sing-tun", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase) ||
                       desc.Contains("Wsl", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("VPN", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Radmin", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("tun", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("tap", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Loopback", StringComparison.OrdinalIgnoreCase);
            }

            var physical = interfaces.FirstOrDefault(ni => !IsVirtual(ni));
            return physical ?? interfaces.FirstOrDefault();
        }
        catch { }
        return null;
    }

    public static (bool IsDhcp, List<string> ConfiguredDns) GetPhysicalDnsSettings()
    {
        try
        {
            var activeInterface = GetActivePhysicalInterface();
            if (activeInterface is null) return (true, []);

            var addresses = ReadNameServers(TcpipStack, activeInterface.Id);
            addresses.AddRange(ReadNameServers(Tcpip6Stack, activeInterface.Id));

            if (addresses.Count == 0)
            {
                return (true, []);
            }

            return (false, addresses);
        }
        catch
        {
            return (true, []);
        }
    }

    private static List<string> ReadNameServers(string stack, string interfaceId)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{interfaceId}");
            var nameServer = key?.GetValue("NameServer") as string;
            if (string.IsNullOrWhiteSpace(nameServer)) return [];
            return nameServer.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Where(ip => System.Net.IPAddress.TryParse(ip, out _))
                             .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static void WriteNameServer(string stack, string interfaceId, string value)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{interfaceId}", true);
            if (key is null) return;
            if (string.IsNullOrWhiteSpace(value))
                key.DeleteValue("NameServer", false);
            else
                key.SetValue("NameServer", value, Microsoft.Win32.RegistryValueKind.String);
        }
        catch { }
    }

    private static void ClearNameServer(string stack, string interfaceId) => WriteNameServer(stack, interfaceId, "");

    private static bool IsIPv4(string address) =>
        System.Net.IPAddress.TryParse(address, out var addr) && addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    private static bool IsIPv6(string address) =>
        System.Net.IPAddress.TryParse(address, out var addr) && addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    private static void ApplyDohSettings(string interfaceId, IReadOnlyList<string> addressList, string dohTemplate)
    {
        if (string.IsNullOrWhiteSpace(dohTemplate) || addressList.Count == 0) return;
        try
        {
            string basePath = string.Format(DnsCacheInterfacePath, interfaceId);
            using var dohKey = Microsoft.Win32.Registry.LocalMachine.CreateSubKey($@"{basePath}\DohInterfaceSettings\Doh");
            foreach (var address in addressList)
            {
                if (!System.Net.IPAddress.TryParse(address, out _)) continue;
                using var addrKey = dohKey.CreateSubKey(address);
                addrKey.SetValue("DohFlags", 1, Microsoft.Win32.RegistryValueKind.QWord);
                RegisterDohWellKnownServer(address, dohTemplate);
            }
        }
        catch { }
    }

    private static void RegisterDohWellKnownServer(string address, string dohTemplate)
    {
        // Без регистрации шаблона в глобальной таблице известных DoH-серверов Windows
        // (Dnscache\Parameters\DohWellKnownServers) служба Dnscache не знает, куда слать
        // HTTPS-запрос, и DoH не работает (а при AllowFallbackToUdp=false может отвалиться и интернет).
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(
                $@"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DohWellKnownServers\{address}");
            key.SetValue("Template", dohTemplate, Microsoft.Win32.RegistryValueKind.String);
        }
        catch { }
    }

    private static void ClearDohInterfaceSettings(string interfaceId)
    {
        try
        {
            string path = $@"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\{interfaceId}\DohInterfaceSettings";
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path, true);
            if (key is not null)
                Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(path, false);
        }
        catch { }
    }

    private static async Task<bool> RunNetshAsync(string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(ct);
            await stdout; await stderr;
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private static async Task FlushDnsCacheAsync(CancellationToken ct)
    {
        try
        {
            DnsFlushResolverCache();
            await Task.CompletedTask;
        }
        catch
        {
            await RunNetshAsync("dns flush", ct);
        }
    }

    public static Task<bool> SetDnsServerAsync(string primary, string secondary, string dohTemplate = "", CancellationToken ct = default) =>
        SetDnsServersAsync(primary == "dhcp" ? ["dhcp"] : new[] { primary, secondary }.Where(a => a.Length > 0).ToList(), dohTemplate, ct);

    public static async Task<bool> SetDnsServersAsync(IReadOnlyList<string> addressList, string dohTemplate = "", CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(addressList);
        if (addressList.Count == 0) return false;
        string primary = addressList[0];
        try
        {
            var activeInterface = GetActivePhysicalInterface();
            if (activeInterface is null) return false;

            string interfaceName = activeInterface.Name;
            string interfaceId = activeInterface.Id;

            if (primary == "dhcp")
            {
                // Явно очищаем NameServer в обеих ветках реестра (Tcpip и Tcpip6),
                // иначе GetPhysicalDnsSettings() продолжает видеть ручной IPv6 DNS.
                ClearNameServer(TcpipStack, interfaceId);
                ClearNameServer(Tcpip6Stack, interfaceId);
                ClearDohInterfaceSettings(interfaceId);

                bool ok4 = await RunNetshAsync($"interface ip set dns name=\"{EscapeNetsh(interfaceName)}\" dhcp", ct);
                bool ok6 = await RunNetshAsync($"interface ipv6 set dns name=\"{EscapeNetsh(interfaceName)}\" dhcp", ct);
                await FlushDnsCacheAsync(ct);
                // Сброс IPv6 не должен блокировать успех: если на интерфейсе/системе IPv6 отключён,
                // netsh interface ipv6 set dns вернёт false, хотя IPv4 (основной) успешно сброшен.
                return ok4;
            }

            var ipv4 = addressList.Where(IsIPv4).ToList();
            var ipv6 = addressList.Where(IsIPv6).ToList();

            // netsh сам пишет NameServer в реестр (Tcpip/Tcpip6); ручная запись WriteNameServer
            // перед ним была лишней и перезаписывалась — оставляем только применение через netsh.
            ApplyDohSettings(interfaceId, addressList, dohTemplate);

            bool ipv4Ok = true;
            if (ipv4.Count > 0)
            {
                ipv4Ok = await RunNetshAsync($"interface ip set dns name=\"{EscapeNetsh(interfaceName)}\" static {ipv4[0]}", ct);
                for (int i = 1; i < ipv4.Count && ipv4Ok; i++)
                    ipv4Ok &= await RunNetshAsync($"interface ip add dns name=\"{EscapeNetsh(interfaceName)}\" {ipv4[i]} index={i + 1}", ct);
            }
            bool ipv6Ok = true;
            if (ipv6.Count > 0)
            {
                ipv6Ok = await RunNetshAsync($"interface ipv6 set dns name=\"{EscapeNetsh(interfaceName)}\" static {ipv6[0]}", ct);
                for (int i = 1; i < ipv6.Count && ipv6Ok; i++)
                    ipv6Ok &= await RunNetshAsync($"interface ipv6 add dns name=\"{EscapeNetsh(interfaceName)}\" {ipv6[i]} index={i + 1}", ct);
            }
            if (ipv4.Count == 0 && ipv6.Count == 0)
            {
                await FlushDnsCacheAsync(ct);
                return false;
            }
            await FlushDnsCacheAsync(ct);
            // IPv6 применяем best-effort: его сбой (например, отключённый в системе IPv6) не должен
            // откатывать успешно применённый IPv4 DNS.
            return ipv4.Count > 0 ? ipv4Ok : ipv6Ok;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private static string EscapeNetsh(string value) => (value ?? "").Replace("\"", "");

    private static readonly TimeSpan ResolveCheckTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RestoreTimeout = TimeSpan.FromSeconds(15);

    public static async Task<DnsApplyResult> ApplyCheckedAsync(DnsServerInfo server, bool force = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (server.Primary == "dhcp")
        {
            bool reset = await SetDnsServerAsync("dhcp", "", ct: ct);
            return reset
                ? new DnsApplyResult(true, false, "Включён DNS от роутера или провайдера")
                : new DnsApplyResult(false, false, "Не удалось сбросить DNS");
        }

        if (!DnsCatalogService.IsIpAddress(server.Primary) || (server.Secondary.Length > 0 && !DnsCatalogService.IsIpAddress(server.Secondary)))
            return new DnsApplyResult(false, false, "Адрес DNS указан неверно");
        if (server.Primary6.Length > 0 && !DnsCatalogService.IsIpv6Address(server.Primary6)
            || server.Secondary6.Length > 0 && !DnsCatalogService.IsIpv6Address(server.Secondary6))
            return new DnsApplyResult(false, false, "Адрес IPv6 указан неверно");
        if (server.DohTemplate.Length > 0 && !DnsCatalogService.IsValidDohTemplate(server.DohTemplate))
            return new DnsApplyResult(false, false, "Адрес DoH указан неверно");

        var probe = await DnsProbeService.ProbeAsync(server.Primary, ct);
        bool hasDoh = server.DohTemplate.Length > 0;
        bool probeBad = probe.Verdict is DnsProbeVerdict.Spoofed or DnsProbeVerdict.NoAnswer;
        if (probeBad && !hasDoh && !force)
            return new DnsApplyResult(false, false, $"{probe.Detail}. Текущий DNS не менялся.", probe, CanForce: true);

        var (wasDhcp, previous) = GetPhysicalDnsSettings();
        var addressList = new[] { server.Primary, server.Secondary, server.Primary6, server.Secondary6 }.Where(a => a.Length > 0).ToList();

        bool applied = false;
        try
        {
            applied = await SetDnsServersAsync(addressList, server.DohTemplate, ct);
            if (!applied)
            {
                await RestoreWithTimeoutAsync(wasDhcp, previous);
                return new DnsApplyResult(false, false, "Windows не приняла настройку DNS. Прежний DNS возвращён.", probe);
            }

            bool resolves = await CanResolveAsync("www.youtube.com", ct) && await CanResolveAsync("ya.ru", ct);
            if (!resolves)
            {
                await RestoreWithTimeoutAsync(wasDhcp, previous);
                return new DnsApplyResult(false, false, "С этим DNS сайты не открываются, поэтому оставлен прежний DNS.", probe);
            }

            if (probeBad && !hasDoh)
                return new DnsApplyResult(true, true, $"Включён без проверки: {LowerFirst(probe.Detail)}. Если сайты перестанут открываться, верните DNS по умолчанию.", probe);

            return probeBad
                ? new DnsApplyResult(true, true, $"Применён по DoH. {probe.Detail} по обычному запросу, если DoH не сработает, сайты могут не открыться.", probe)
                : new DnsApplyResult(true, false, "DNS применён. Перезапустите браузер.", probe);
        }
        catch (OperationCanceledException)
        {
            if (applied)
                await RestoreWithTimeoutAsync(wasDhcp, previous);
            return new DnsApplyResult(false, false, "Операция отменена. Прежний DNS возвращён.", probe);
        }
    }

    private static string LowerFirst(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static async Task RestoreWithTimeoutAsync(bool wasDhcp, List<string> previous)
    {
        // Откат не должен зависеть от пользовательского CancellationToken: он обязан
        // завершиться даже при отмене, но не висеть вечно (отдельный таймаут).
        using var cts = new CancellationTokenSource(RestoreTimeout);
        try
        {
            if (wasDhcp || previous.Count == 0)
                await SetDnsServerAsync("dhcp", "", ct: cts.Token);
            else
                await SetDnsServersAsync(previous, ct: cts.Token);
        }
        catch { }
    }

    private static async Task<bool> CanResolveAsync(string host, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ResolveCheckTimeout);
            var addresses = await System.Net.Dns.GetHostAddressesAsync(host, timeout.Token);
            return addresses.Length > 0;
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.Sockets.SocketException)
        {
            return false;
        }
    }
}