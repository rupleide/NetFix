using System.Diagnostics;
using System.Net.Http;

namespace NetFix.Services;

public record SiteTarget(string Name, string Url);

public record SiteProbeResult(SiteTarget Site, bool Ok, int Milliseconds, string Error);

public static class SiteProbe
{
    public static readonly SiteTarget Discord = new("Discord", "https://discord.com");
    public static readonly SiteTarget Telegram = new("Telegram", "https://web.telegram.org");
    public static readonly SiteTarget YouTube = new("YouTube", "https://www.youtube.com");

    public static readonly IReadOnlyList<SiteTarget> Core = [Discord, Telegram, YouTube];

    public static readonly IReadOnlyList<SiteTarget> All =
    [
        YouTube,
        Discord,
        Telegram,
        new("WhatsApp", "https://web.whatsapp.com"),
        new("Instagram", "https://www.instagram.com"),
        new("X (Twitter)", "https://x.com"),
        new("Facebook", "https://www.facebook.com")
    ];

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromSeconds(30)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NetFix");
        return client;
    }

    public static async Task<SiteProbeResult> ProbeAsync(SiteTarget site, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var response = await Client.GetAsync(site.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
            return new SiteProbeResult(site, true, (int)clock.ElapsedMilliseconds, "");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SiteProbeResult(site, false, (int)clock.ElapsedMilliseconds, ex.InnerException?.Message ?? ex.Message);
        }
    }

    public static async Task<IReadOnlyList<SiteProbeResult>> ProbeAllAsync(IEnumerable<SiteTarget> sites, CancellationToken cancel = default) =>
        await Task.WhenAll(sites.Select(site => ProbeAsync(site, cancel)));
}
