namespace NetFix.Models;

public class BackupDnsState
{
    public bool IsDhcp { get; set; } = true;
    public List<string> Addresses { get; set; } = [];
    public string DohTemplate { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

public class BackupManifest
{
    public DateTime CreatedAt { get; set; }
    public string Reason { get; set; } = "";
    public bool IsAuto { get; set; }
    public bool IsBaseline { get; set; }
    public bool IncludesZapret { get; set; }
    public bool ZapretInstalled { get; set; }
    public string? ZapretVersion { get; set; }
    public string? TgWsProxyVersion { get; set; }
    public bool ZapretWasRunning { get; set; }
    public bool TgWsProxyWasRunning { get; set; }
    public string? CurrentConfig { get; set; }
    public bool IncludesHosts { get; set; }
    public bool IncludesSettings { get; set; }
    public BackupDnsState? Dns { get; set; }
    public long SizeBytes { get; set; }
    public string? StateFingerprint { get; set; }
    public string? ZapretFingerprint { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public int ActiveGeneration { get; set; } = 1;
    public bool V2Installed { get; set; }
    public string? V2Version { get; set; }
    public string? V2CurrentConfig { get; set; }
    public string? V2Fingerprint { get; set; }
}

public record BackupEntry(string Directory, BackupManifest Manifest, bool Reused = false);

public record ZapretRelease(string Version, string? ZipUrl, DateTime? PublishedAt, bool IsEmbedded);

public record ZapretReleaseList(IReadOnlyList<ZapretRelease> Releases, string? Warning);

public record ZapretReleaseCache(DateTime FetchedAt, List<ZapretRelease> Releases);

public record BackupChange(string Name, string Saved, string Current, bool Changed);

public record BackupComparison(bool ZapretChanged, bool HostsChanged, bool DnsChanged, bool SettingsChanged,
    IReadOnlyList<BackupChange> Items, bool V2Changed = false)
{
    public bool AnyZapretChanged => ZapretChanged || V2Changed;
    public bool HasChanges => ZapretChanged || V2Changed || HostsChanged || DnsChanged || SettingsChanged;
}

public record ZapretVersionOption(ZapretRelease Release, string Version, string Caption, string Badge, string BadgeKind, bool IsLatest);
