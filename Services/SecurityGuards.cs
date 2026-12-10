using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NetFix.Services;

internal static class SecurityGuards
{
    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Memory Compression", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "svchost", "dwm", "explorer", "NetFix", "winws", "winws2",
        "TgWsProxy", "Zapret", "WinDivert", "systemd", "init"
    };

    public static bool IsSafeHttpUrl(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        return !string.IsNullOrEmpty(uri.Host);
    }

    public static bool IsAllowedProgramTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;

        try
        {
            var fullPath = Path.GetFullPath(target);
            if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            var extension = Path.GetExtension(fullPath);
            return extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static bool IsSafeProcessName(string? target)
    {
        if (!HasValidProcessNameSyntax(target)) return false;
        return !ProtectedProcessNames.Contains(target!.Trim());
    }

    public static bool CanQueryProcessName(string? target) => HasValidProcessNameSyntax(target);

    public static void RestrictDirectoryToAdministrators(string directory)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));

        new DirectoryInfo(directory).SetAccessControl(security);
    }

    private static bool HasValidProcessNameSyntax(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        var name = target.Trim();
        if (name.Length > 260 || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains(@"\") || name.Contains("/") || name.Contains(':') || name.Contains(';')
            || name.Contains(',') || name.Contains('\0') || name.Contains("..", StringComparison.Ordinal))
            return false;
        return true;
    }
}
