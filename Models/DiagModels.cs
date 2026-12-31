namespace NetFix.Models;

public enum BlockType { None, Throttling, IpBlock, SniBlock, DnsSpoof, MediaThrottle }

public class DcResult
{
    public int DcId { get; set; }
    public string Ip { get; set; } = "";
    public int Port { get; set; }
    public bool Ok { get; set; }
    public double? LatencyMs { get; set; }
    public string Error { get; set; } = "";
    public string LatencyColor => !Ok || LatencyMs is null ? "red"
        : LatencyMs <= 100 ? "green" : LatencyMs <= 200 ? "yellow" : "red";
}

public class PingResult
{
    public string Host { get; set; } = "";
    public bool Ok { get; set; }
    public double? LatencyMs { get; set; }
    public double PacketLoss { get; set; } = 100;
    public string Error { get; set; } = "";
}

public class DnsResult
{
    public string Domain { get; set; } = "";
    public List<string> SystemIps { get; set; } = new();
    public List<string> DohIps { get; set; } = new();
    public bool Spoofed { get; set; }
    public string Error { get; set; } = "";
}

public class DpiResult
{
    public string SniTelegram { get; set; } = "unknown";
    public string SniNeutral { get; set; } = "unknown";
    public bool DpiDetected { get; set; }
    public string Error { get; set; } = "";
}

public class UdpResult
{
    public List<int> TestedPorts { get; set; } = new();
    public List<int> OpenPorts { get; set; } = new();
    public bool Blocked { get; set; } = true;
    public string Error { get; set; } = "";
}

public class MediaThrottleResult
{
    public double SpeedKbps { get; set; }
    public bool Throttled { get; set; }
    public string Error { get; set; } = "";
    public const double SlowThreshold = 200.0;
}

public class AppStatus
{
    public bool TelegramRunning { get; set; }
    public string TelegramProcName { get; set; } = "";
    public bool DiscordRunning { get; set; }
    public string DiscordProcName { get; set; } = "";
    public bool ZapretRunning { get; set; }
    public string ZapretProcName { get; set; } = "";
    public bool GoodbyeDpiRunning { get; set; }
    public string GoodbyeDpiProcName { get; set; } = "";
    public bool WarpRunning { get; set; }
    public string WarpProcName { get; set; } = "";
    public bool TgWsProxyRunning { get; set; }
    public string TgWsProxyProcName { get; set; } = "";
}

public class DiscordPingResult
{
    public string Label { get; set; } = "";
    public string Ip { get; set; } = "";
    public bool Ok { get; set; }
    public double? LatencyMs { get; set; }
    public string Error { get; set; } = "";
}

public class DiagReport
{
    public List<DcResult> DcResults { get; set; } = new();
    public List<PingResult> PingResults { get; set; } = new();
    public DnsResult? DnsResult { get; set; }
    public DpiResult? DpiResult { get; set; }
    public UdpResult? UdpResult { get; set; }
    public MediaThrottleResult? MediaResult { get; set; }
    public AppStatus? AppStatus { get; set; }
    public List<BlockType> BlockTypes { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();
    public List<DiscordPingResult> DiscordPing { get; set; } = new();
}

public enum FixMode { Full, Fast }

public class AppSettings
{
    public string ZapretPath { get; set; } = "";
    public string TgWsProxyPath { get; set; } = "";
    public bool AutostartZapret { get; set; } = false;
    public bool SkipZapretOnBoot { get; set; } = false;
    public bool AutostartTgWsProxy { get; set; } = false;
    public bool TgWsProxySilentStart { get; set; } = false;
    public bool AutostartApp { get; set; } = false;
    public bool AutoUpdates { get; set; } = true;
    public bool ShowLongCheckDialog { get; set; }
    public bool ShowGameOfferDialog { get; set; } = false;
    public bool ShowDnsBrowserHint { get; set; } = true;
    public bool ShowHostsInfoDialog { get; set; } = true;
    public string AcknowledgedConflicts { get; set; } = "";
    public bool ShowConflictWarning { get; set; } = true;
    public bool PerformanceMode { get; set; }
    public bool MaxPerformance { get; set; }
    public bool DiscordRpcEnabled { get; set; } = true;
    public double GameVolume { get; set; } = 0.5;
    public bool UiSoundsEnabled { get; set; } = true;
    public double UiSoundsVolume { get; set; } = 0.1;
    public string UiSoundPack { get; set; } = "SndSine";
    public Dictionary<string, string> UiSoundChoices { get; set; } = [];
    public bool UiPanelsSwoosh { get; set; } = false;
    public string FfmpegPath { get; set; } = "";
    public bool DisableComboEffect { get; set; } = false;
    public bool ExtremeMode { get; set; } = false;
    public FixMode Mode { get; set; } = FixMode.Fast;
    public bool FullModeConfirmed { get; set; } = false;
    public string KeyLane0 { get; set; } = "S";
    public string KeyLane1 { get; set; } = "D";
    public string KeyLane2 { get; set; } = "K";
    public string KeyLane3 { get; set; } = "L";
    public List<GameTrackStats> TrackHistory { get; set; } = [];
    public string StatsSortMode { get; set; } = "LastPlayedDesc";
    public string UserSortMode { get; set; } = "DateAddedDesc";
    public string OsuSortMode { get; set; } = "DateAddedDesc";
    public bool TgWsProxyCheckUpdates { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool EnableZapret { get; set; } = true;
    public bool EnableTgWsProxy { get; set; } = true;
    public bool BigButtonMenuHintShown { get; set; } = false;
    public List<PostStartAction> PostStartActions { get; set; } = [];
    public List<PostStartAction> PostStopActions { get; set; } = [];
    public List<PostStartAction> AutoStartPrograms { get; set; } = [];
    public bool AutoRepair { get; set; } = false;
    // Watchdog: фоновый мониторинг доступности сайтов через запущенный winws2 (раз в ~2.5 мин).
    public bool WatchdogEnabled { get; set; } = true;
    // При срабатывании сторожевого таймера: true — переподбор Geneva запускается автоматически в фоне,
    // false — показывается уведомление «Запустить переподбор Geneva?».
    public bool AutoReselectStrategyOnFailure { get; set; } = false;
    public bool EditorRandomMode { get; set; } = false;
    public string Theme { get; set; } = NetFix.Services.ThemeService.FollowSystem;
    public string HomeBackground { get; set; } = "Globe";
    public bool MouseTrail { get; set; }
    public bool NewYearAtmosphere { get; set; }
    public int NewYearSeasonStarted { get; set; }
    public int NewYearSeasonEnded { get; set; }
    public int ZapretV2SuccessfulStarts { get; set; }
    public bool YoutubeWsModeTouched { get; set; }
    public List<string> ActiveStrategyMods { get; set; } = [];
    public List<string> ActiveListMods { get; set; } = [];
    public List<string> ActiveHostsMods { get; set; } = [];
    public bool RecommendedModsOffered { get; set; }
    public bool Zapret2OfferShown { get; set; }
    public bool AutostartTaskUpgraded { get; set; }
    public bool RememberWindowSize { get; set; } = false;
    public bool ShowActivityFeed { get; set; } = true;
    public string QuickLaunchTitle { get; set; } = "YouTube";
    public string QuickLaunchTarget { get; set; } = "https://www.youtube.com";
    public bool ForceNetworkOk { get; set; } = false;
    public double WindowWidth { get; set; } = 880;
    public double WindowHeight { get; set; } = 680;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public List<string> PreviousDnsAddresses { get; set; } = [];
    public bool PreviousDnsWasDhcp { get; set; } = true;
    public bool AutoEacBypass { get; set; } = false;
    public bool ShowAdvancedSettings { get; set; } = false;
    public bool AlwaysGrayscaleServiceIcons { get; set; } = false;
    public string? PinnedZapretVersion { get; set; }
    public int ZapretGeneration { get; set; } = 1;
    public bool QuickDnsInTray { get; set; } = false;
    public List<CustomDnsEntry> CustomDnsServers { get; set; } = [];
    public DateTime DnsCatalogCheckedAtUtc { get; set; } = DateTime.MinValue;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EffectiveAlwaysGrayscaleIcons => ShowAdvancedSettings && AlwaysGrayscaleServiceIcons;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EffectiveQuickDnsInTray => QuickDnsInTray;
}

public enum ScenarioStepKind
{
    OpenSite,
    OpenProgram,
    StartTgWsProxy,
    StopTgWsProxy,
    StopZapret,
    CloseProcess,
    WatchProcess
}

public class PostStartAction
{
    public ScenarioStepKind Kind { get; set; } = ScenarioStepKind.OpenSite;
    public string Title { get; set; } = "";
    public string Target { get; set; } = "";
}

public class CustomDnsEntry
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Primary { get; set; } = "";
    public string Secondary { get; set; } = "";
    public string DohTemplate { get; set; } = "";
}

public record GameTrackStats
{
    public string TrackTitle { get; init; } = "";
    public int TimesPlayed { get; set; }
    public int BestScore { get; set; }
    public int MinScore { get; set; } = int.MaxValue;
    public double BestAccuracy { get; set; }
    public double WorstAccuracy { get; set; } = 100;
    public int BestCombo { get; set; }
    public string BestRank { get; set; } = "F";
    public int TotalKeyPresses { get; set; }
    public int TotalHits { get; set; }
    public int TotalMisses { get; set; }
    public int TotalNotes { get; set; }
    public DateTime LastPlayed { get; set; }
    public DateTime FirstPlayed { get; set; } = DateTime.Now;
}
