namespace NetFix.Models;

public enum DnsProbeVerdict
{
    Ok,
    Spoofed,
    NoAnswer,
    Error
}

public sealed record DnsProbeResult(DnsProbeVerdict Verdict, int LatencyMs, string Detail);

public sealed record DnsPreset(
    string Name,
    string Description,
    string Primary,
    string Secondary,
    string DohTemplate,
    IReadOnlyList<string> Tags,
    string Primary6 = "",
    string Secondary6 = "");

public sealed record DnsCatalogContent(int Revision, IReadOnlyList<DnsPreset> Presets);

public enum DnsCatalogRefreshResult
{
    Updated,
    Same,
    Failed
}

public enum DnsCatalogSource
{
    BuiltIn,
    Cached
}

public sealed record DnsApplyResult(bool Applied, bool Warning, string Message, DnsProbeResult? Probe = null, bool CanForce = false);

public enum DnsServiceLevel
{
    Works,
    Limited,
    Fails
}

public sealed record DnsServiceResult(string Name, DnsServiceLevel Level, string Detail);

public sealed record DnsCheckReport(DnsProbeResult Probe, IReadOnlyList<DnsServiceResult> Services);
