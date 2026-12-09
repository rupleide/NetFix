using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NetFix.Services;

public sealed record YoutubeWsMode(string Name, string Actions, string Extra);

public static class ZapretYoutubeWs
{
    public const string Disabled = "disabled";
    public const string DefaultMode = "ws-disorder";
    private const string ActionsPlaceholder = "%YoutubeWSActions%";

    private const string BuiltInOptions =
        @"--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@..\lua\wssize-compensate.lua --lua-init=@..\lua\wssize-retry.lua";

    private const string BuiltInProfile =
        "--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello "
        + ActionsPlaceholder + " --new";

    private static readonly YoutubeWsMode[] BuiltInModes =
    [
        new(Disabled, "", ""),
        new("ws-fake", "--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 --lua-desync=multidisorder:pos=1,midsld:ip_id=zero", "--blob=gz:0x00000000"),
        new(DefaultMode, "--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero", ""),
        new("ws-disorder2", "--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero", "")
    ];

    private static readonly Regex ModeRegex = new(
        @"^\s*call :youtube_ws_mode ([a-z][a-z0-9-]*)(?:\s+""([^""]*)"")?(?:\s+""([^""]*)"")?\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex OptionsRegex = new(
        @"^\s*set ""YoutubeWSOptions=(--.*)""\s*$", RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex ProfileRegex = new(
        @"^\s*set ""YoutubeWSProfile=(--.*)""\s*$", RegexOptions.Compiled | RegexOptions.Multiline);

    public static bool IsSupported(string zapretDir) =>
        ReadServiceScript(zapretDir).Contains(":youtube_ws_status", StringComparison.Ordinal);

    public static IReadOnlyList<YoutubeWsMode> GetModes(string zapretDir) =>
        ParseModes(ReadServiceScript(zapretDir));

    public static string GetMode(string zapretDir)
    {
        var requested = DefaultMode;
        try
        {
            var file = FlagFile(zapretDir);
            if (File.Exists(file))
            {
                requested = "";
                foreach (var line in File.ReadAllLines(file))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("mode=", StringComparison.OrdinalIgnoreCase))
                        requested = trimmed[5..].Trim().ToLowerInvariant();
                }
            }
        }
        catch (IOException ex)
        {
            ServiceDebugLog.Write("apply", $"YouTube WS: настройка не прочитана: {ex.Message}");
        }

        return GetModes(zapretDir).Any(m => m.Name == requested) ? requested : Disabled;
    }

    public static bool SetMode(string zapretDir, string mode)
    {
        try
        {
            var file = FlagFile(zapretDir);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $"mode={mode}\r\n", Encoding.ASCII);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ServiceDebugLog.Write("apply", $"YouTube WS: настройка не сохранена: {ex.Message}");
            return false;
        }
    }

    public static bool IsActive(string zapretDir) =>
        IsSupported(zapretDir) && GetMode(zapretDir) != Disabled;

    public static (string Options, string Profile) BuildArguments(string zapretDir)
    {
        var script = ReadServiceScript(zapretDir);
        var name = GetMode(zapretDir);
        var mode = ParseModes(script).FirstOrDefault(m => m.Name == name);
        if (mode is null || mode.Name == Disabled) return ("", "");

        var optionsMatch = OptionsRegex.Match(script);
        var options = optionsMatch.Success ? optionsMatch.Groups[1].Value.Replace("\"", "") : BuiltInOptions;
        if (mode.Extra.Length > 0) options += " " + mode.Extra;

        var profileMatch = ProfileRegex.Match(script);
        var profile = profileMatch.Success ? profileMatch.Groups[1].Value : BuiltInProfile;
        return (options, profile.Replace(ActionsPlaceholder, mode.Actions));
    }

    private static IReadOnlyList<YoutubeWsMode> ParseModes(string script)
    {
        var modes = ModeRegex.Matches(script)
            .Select(m => new YoutubeWsMode(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value))
            .ToList();
        return modes.Count > 0 ? modes : BuiltInModes;
    }

    private static string FlagFile(string zapretDir) => Path.Combine(zapretDir, "utils", "youtube_ws.enabled");

    private static string ReadServiceScript(string zapretDir)
    {
        try
        {
            var path = Path.Combine(zapretDir, "service.bat");
            return File.Exists(path) ? File.ReadAllText(path).Replace("\r", "") : "";
        }
        catch (IOException ex)
        {
            ServiceDebugLog.Write("apply", $"YouTube WS: service.bat не прочитан: {ex.Message}");
            return "";
        }
    }
}
