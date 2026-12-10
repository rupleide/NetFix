using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NetFix.Models;

namespace NetFix.Services;

public record DnsServerInfo(string Name, string Description, string Primary, string Secondary, string DohTemplate = "", bool IsCustom = false, IReadOnlyList<string>? Tags = null, string Primary6 = "", string Secondary6 = "");

public static class DnsManagerService
{
    public static readonly DnsServerInfo SystemDnsServer =
        new("Системный (DHCP)", "DNS от роутера или провайдера", "dhcp", "", "");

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

            var addresses = ReadNameServers("Tcpip", activeInterface.Id);
            addresses.AddRange(ReadNameServers("Tcpip6", activeInterface.Id));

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

    public static List<string> GetCurrentDnsAddresses()
    {
        var (isDhcp, configured) = GetPhysicalDnsSettings();
        return isDhcp ? [] : configured;
    }

    public static string DetectActiveDnsName(AppSettings? settings = null)
    {
        var (isDhcp, configured) = GetPhysicalDnsSettings();
        if (isDhcp || configured.Count == 0)
        {
            return "Системный (DHCP)";
        }

        var allServers = GetAllServers(settings);
        foreach (var server in allServers)
        {
            if (server.Primary != "dhcp" && configured.Contains(server.Primary))
            {
                return server.Name;
            }
        }

        return configured[0];
    }

    public static string DetectActiveDnsName(List<string> currentDns, AppSettings? settings = null)
    {
        return DetectActiveDnsName(settings);
    }

    public static Task<bool> SetDnsServerAsync(string primary, string secondary, string dohTemplate = "") =>
        SetDnsServersAsync(primary == "dhcp" ? ["dhcp"] : new[] { primary, secondary }.Where(a => a.Length > 0).ToList(), dohTemplate);

    public static async Task<bool> SetDnsServersAsync(IReadOnlyList<string> addressList, string dohTemplate = "")
    {
        ArgumentNullException.ThrowIfNull(addressList);
        if (!ValidateDnsConfiguration(addressList, dohTemplate, out _)) return false;
        string primary = addressList[0];
        try
        {
            var activeInterface = GetActivePhysicalInterface();
            if (activeInterface is null)
            {
                return false;
            }

            // в одинарных кавычках PS апостроф экранируется удвоением
            string Q(string v) => (v ?? "").Replace("'", "''");

            string interfaceName = Q(activeInterface.Name);
            string interfaceId = Q(activeInterface.Id);
            string dohQ = Q(dohTemplate);
            string psCommand;

            if (primary == "dhcp")
            {
                psCommand = $"Set-DnsClientServerAddress -InterfaceAlias '{interfaceName}' -ResetServerAddresses";
                string regPath = $"HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Dnscache\\InterfaceSpecificParameters\\{interfaceId}";
                psCommand += $"; if (Test-Path '{regPath}\\DohInterfaceSettings') {{ Remove-Item -Path '{regPath}\\DohInterfaceSettings' -Recurse -Force }}";
            }
            else
            {
                string addresses = string.Join(", ", addressList.Select(a => $"'{Q(a)}'"));
                psCommand = $"Set-DnsClientServerAddress -InterfaceAlias '{interfaceName}' -ServerAddresses ({addresses})";

                if (!string.IsNullOrEmpty(dohTemplate))
                {
                    string regPath = $"HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Dnscache\\InterfaceSpecificParameters\\{interfaceId}";
                    psCommand += $"; if (Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue) {{";
                    foreach (var address in addressList)
                    {
                        string addressQ = Q(address);
                        psCommand += $" Add-DnsClientDohServerAddress -ServerAddress '{addressQ}' -DohTemplate '{dohQ}' -AllowFallbackToUdp $False -AutoUpgrade $True -ErrorAction SilentlyContinue;";
                        psCommand += $" if (!(Test-Path '{regPath}\\DohInterfaceSettings\\Doh\\{addressQ}')) {{ New-Item -Path '{regPath}\\DohInterfaceSettings\\Doh\\{addressQ}' -Force | Out-Null }};";
                        psCommand += $" New-ItemProperty -Path '{regPath}\\DohInterfaceSettings\\Doh\\{addressQ}' -Name 'DohFlags' -Value 1 -PropertyType QWord -Force | Out-Null;";
                    }
                    psCommand += " }";
                }
            }

            psCommand = "$ErrorActionPreference = 'Stop'; " + psCommand;

            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(psCommand);

            using var process = Process.Start(psi);
            if (process is not null)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string errors = await stderr;
                await stdout;
                if (process.ExitCode != 0 && errors.Length > 0)
                    Console.WriteLine($"Смена DNS: {errors.Trim()}");
                bool succeeded = process.ExitCode == 0;
                if (succeeded) FlushDnsCache();
                return succeeded;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    internal static bool FlushDnsCache()
    {
        try { return DnsFlushResolverCache(); }
        catch { return false; }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DnsFlushResolverCache();

    internal static bool ValidateDnsConfiguration(IReadOnlyList<string> addressList, string? dohTemplate, out string error)
    {
        error = "";
        if (addressList.Count == 0)
        {
            error = "Не указан ни один DNS-сервер.";
            return false;
        }

        if (addressList.Count == 1 && string.Equals(addressList[0], "dhcp", StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(dohTemplate))
            {
                error = "Для DHCP нельзя задавать DoH-шаблон.";
                return false;
            }
            return true;
        }

        if (addressList.Count > 8)
        {
            error = "Слишком много DNS-адресов.";
            return false;
        }

        if (addressList.Any(string.IsNullOrWhiteSpace))
        {
            error = "Адрес DNS не может быть пустым.";
            return false;
        }

        if (addressList.Any(address => string.Equals(address, "dhcp", StringComparison.OrdinalIgnoreCase)))
        {
            error = "DHCP нельзя смешивать с другими DNS-адресами.";
            return false;
        }

        if (addressList.Any(address => !DnsCatalogService.IsIpAddress(address)))
        {
            error = "Адрес DNS должен быть корректным IP-адресом.";
            return false;
        }

        if (!string.IsNullOrEmpty(dohTemplate) && !DnsCatalogService.IsValidDohTemplate(dohTemplate))
        {
            error = "DoH-адрес указан неверно.";
            return false;
        }

        return true;
    }

    private static readonly TimeSpan ResolveCheckTimeout = TimeSpan.FromSeconds(5);

    public static async Task<DnsApplyResult> ApplyCheckedAsync(DnsServerInfo server, bool force = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (server.Primary == "dhcp")
        {
            bool reset = await SetDnsServerAsync("dhcp", "");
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
        bool applied = await SetDnsServersAsync(addressList, server.DohTemplate);
        if (!applied)
        {
            await RestoreAsync(wasDhcp, previous);
            return new DnsApplyResult(false, false, "Windows не приняла настройку DNS. Прежний DNS возвращён.", probe);
        }

        bool resolves = await CanResolveAsync("www.youtube.com", ct) && await CanResolveAsync("ya.ru", ct);
        if (!resolves)
        {
            await RestoreAsync(wasDhcp, previous);
            return new DnsApplyResult(false, false, "С этим DNS сайты не открываются, поэтому оставлен прежний DNS.", probe);
        }

        if (probeBad && !hasDoh)
            return new DnsApplyResult(true, true, $"Включён без проверки: {LowerFirst(probe.Detail)}. Если сайты перестанут открываться, верните DNS по умолчанию.", probe);

        return probeBad
            ? new DnsApplyResult(true, true, $"Применён по DoH. {probe.Detail} по обычному запросу, если DoH не сработает, сайты могут не открыться.", probe)
            : new DnsApplyResult(true, false, "DNS применён. Перезапустите браузер.", probe);
    }

    private static string LowerFirst(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static async Task RestoreAsync(bool wasDhcp, List<string> previous)
    {
        if (wasDhcp || previous.Count == 0)
            await SetDnsServerAsync("dhcp", "");
        else
            await SetDnsServersAsync(previous);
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
