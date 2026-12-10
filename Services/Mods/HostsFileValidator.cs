using System.Net;

namespace NetFix.Services.Mods;

internal static class HostsFileValidator
{
    public const string HostsModsStart = "# --- NETFIX HOSTS MODS START ---";
    public const string HostsModsEnd = "# --- NETFIX HOSTS MODS END ---";

    public static bool IsValidLine(string? line)
    {
        if (line is null) return false;
        string trimmed = line.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed.Contains('\0') || trimmed.Contains('\r') || trimmed.Contains('\n')) return false;
        if (trimmed == HostsModsStart || trimmed == HostsModsEnd) return false;
        if (trimmed.StartsWith('#') || trimmed.StartsWith("//")) return true;

        int comment = trimmed.IndexOf('#');
        if (comment >= 0) trimmed = trimmed[..comment].Trim();
        if (trimmed.Length == 0) return true;

        var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        if (!IPAddress.TryParse(parts[0], out _)) return false;

        foreach (var hostname in parts[1..])
        {
            if (!IsValidHostname(hostname)) return false;
        }
        return true;
    }

    public static bool IsValidHostname(string hostname)
    {
        if (hostname.Length is < 1 or > 253) return false;
        if (hostname.Contains(':') || hostname.Contains(';') || hostname.Contains(',') || hostname.Contains('/') || hostname.Contains('\\')) return false;
        if (hostname.StartsWith('*')) return false;
        if (hostname.Contains("..", StringComparison.Ordinal)) return false;

        string trimmed = hostname.TrimEnd('.');
        if (trimmed.Length == 0) return false;

        var labels = trimmed.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63) return false;
            if (label[0] == '-' || label[^1] == '-') return false;
            foreach (var c in label)
            {
                bool valid = c is >= 'a' and <= 'z'
                    or >= 'A' and <= 'Z'
                    or >= '0' and <= '9'
                    or '-';
                if (!valid) return false;
            }
        }
        return true;
    }
}
