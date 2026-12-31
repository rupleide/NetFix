using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NetFix.Models;

namespace NetFix.Services;

/// <summary>
/// Генетический подбор стратегии Zapret 2 (winws2.exe).
/// Поколение 0 берётся из существующих .bat-стратегий Flowseal (C:\Zapret\v2),
/// скрещивание комбинирует профили (секции --new) родителей, мутации работают на уровне
/// цепочки --lua-desync= внутри профиля. Фитнес — быстрый нативный HttpClient-пробник
/// (без test zapret.ps1), служба не пересоздаётся: winws2.exe запускается напрямую как процесс.
/// </summary>
public static class GeneticStrategyService
{
    public const int DefaultGenerations = 10;
    public const int DefaultPopulation = 12;

    private static readonly string[] Techniques = { "fake", "multisplit", "multidisorder", "fakedsplit" };
    private static readonly string[] PosPatterns = { "1", "2", "midsld", "midsld-1", "sld+2", "endhost-3", "1,midsld" };
    private static readonly (string Name, string Url)[] AllTargets =
    {
        ("Discord", "https://discord.com"),
        ("DiscordMedia", "https://discordapp.com"),
        ("YouTube", "https://youtube.com"),
        ("GoogleVideo", "https://googlevideo.com"),
    };

    private static readonly Regex DesyncRegex = new(@"--lua-desync=([A-Za-z0-9_]+)", RegexOptions.Compiled);
    // Домены, которые никогда не должны попадать в цели фитнеса: стандартный пример Flowseal,
    // служебные TLD (.example/.invalid/.localhost/.test) и ссылки Telegram (они работают через TgWsProxy,
    // их добавляет в list-general-user.txt сам NetFix через EnsureTelegramLinksForZapret2).
    private static readonly HashSet<string> s_ignoredUserDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "domain.example.abc", "example.com", "example.org", "example.net",
        "t.me", "telegram.me"
    };
    private static readonly Regex PosRegex = new(@"pos=([^:\s]+)", RegexOptions.Compiled);
    private static readonly Regex RepeatsRegex = new(@"repeats=(\d+)", RegexOptions.Compiled);
    private static readonly Regex TcpSeqRegex = new(@"tcp_seq=(-?\d+)", RegexOptions.Compiled);
    private static readonly Regex IpTtlRegex = new(@"ip_ttl=(\d+)", RegexOptions.Compiled);
    private static readonly Regex BlobRegex = new(@"--blob=([^:\s]+(:[^:\s]*)?)", RegexOptions.Compiled);
    // Реальные параметры Zapret 2 / Flowseal: tcp_ts (сдвиг TCP timestamp), ip_id (режим IP ID),
    // seqovl (перекрытие sequence). Именно их используют батники Flowseal (tcp_ts=-600000, ip_id=zero),
    // а не tcp_seq/ip_ttl — поэтому мутации обязаны их трогать.
    private static readonly Regex TcpTsRegex = new(@"tcp_ts=(-?\d+)", RegexOptions.Compiled);
    private static readonly Regex IpIdRegex = new(@"ip_id=([A-Za-z0-9_]+)", RegexOptions.Compiled);
    private static readonly Regex SeqovlRegex = new(@"seqovl=(\d+)", RegexOptions.Compiled);
    // Имя блоба внутри токена --lua-desync=fake:blob=stun2:tcp_ts=... (НЕ отдельный флаг --blob=).
    private static readonly Regex DesyncBlobRegex = new(@":blob=([A-Za-z0-9_]+)", RegexOptions.Compiled);
    // Встроенные блобы blobs.lua, которые можно подставлять в :blob= внутри --lua-desync=fake:...
    private static readonly string[] DesyncBlobNames =
    {
        "quic_google", "tls_google2", "stun2", "fake_default_tls", "tls_sferum", "tls_clienthello", "quic_initial",
    };

    private static readonly HttpClient FitnessClient = CreateFitnessClient();

    // Пул значений --blob= (формат Zapret 2: "gz:0x..." или "имя:@..\bin\файл.bin"),
    // собирается из реальных .bat Поколения 0 при парсинге, чтобы подставлять корректный синтаксис.
    private static readonly HashSet<string> s_blobPool = new(StringComparer.OrdinalIgnoreCase);

    private static HttpClient CreateFitnessClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.Zero,
            PooledConnectionIdleTimeout = TimeSpan.Zero,
            MaxConnectionsPerServer = 16,
            UseCookies = false,
            UseProxy = false,
            Proxy = null,
            // Не следовать за 302-редиректами на заглушки провайдера (warning.rt.ru и т.п.) —
            // иначе заблокированный сайт выглядел бы "рабочим".
            AllowAutoRedirect = false
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
    }

    // ---------- Поколение 0 ----------

    public static IReadOnlyList<GeneticStrategy> SeedGeneration(string zapretRootV2, int population)
    {
        var dir = zapretRootV2;
        var bats = new List<string>();
        if (!Directory.Exists(dir)) return Array.Empty<GeneticStrategy>();

        foreach (var file in Directory.GetFiles(dir, "*.bat", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, "service.bat", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith("geneva_", StringComparison.OrdinalIgnoreCase)) continue;
            bats.Add(file);
        }

        var seeded = new List<GeneticStrategy>();
        foreach (var bat in bats)
        {
            var raw = ExtractRawArgs(bat);
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var chr = ParseChromosome(bat, raw);
            if (chr != null && chr.Profiles.Count > 0) seeded.Add(chr);
        }

        if (seeded.Count == 0) return Array.Empty<GeneticStrategy>();

        var rng = new Random();
        while (seeded.Count < population)
        {
            var src = seeded[rng.Next(seeded.Count)].Clone();
            Mutate(src, rng, zapretRootV2, rng.Next(1, 3));
            seeded.Add(src);
        }

        return seeded.Count > population ? seeded.Take(population).ToList() : seeded;
    }

    internal static string? ExtractRawArgs(string batPath)
    {
        try
        {
            var lines = File.ReadAllLines(batPath);
            int startIdx = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (ContainsWinwsAnchor(lines[i])) { startIdx = i; break; }
            }
            if (startIdx < 0) return null;

            var anchor = lines[startIdx].IndexOf("winws2.exe\"", StringComparison.OrdinalIgnoreCase) >= 0
                ? "winws2.exe\""
                : "winws.exe\"";
            var idx = lines[startIdx].IndexOf(anchor, StringComparison.OrdinalIgnoreCase);
            var rest = idx >= 0 ? lines[startIdx].Substring(idx + anchor.Length) : "";
            rest = rest.Trim().TrimEnd(' ', '^').TrimStart();

            var sb = new StringBuilder(rest);
            for (int i = startIdx + 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                if (line.EndsWith('^'))
                {
                    sb.Append(line[..^1].TrimEnd());
                }
                else
                {
                    sb.Append(line.TrimEnd(' ', '^'));
                    break;
                }
            }
            return sb.ToString().Trim();
        }
        catch { return null; }
    }

    private static bool ContainsWinwsAnchor(string line)
        => line.IndexOf("winws2.exe\"", StringComparison.OrdinalIgnoreCase) >= 0
           || line.IndexOf("winws.exe\"", StringComparison.OrdinalIgnoreCase) >= 0;

    internal static List<string> Tokenize(string args)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;
        foreach (var c in args)
        {
            if (c == '"') { inQuotes = !inQuotes; current.Append(c); }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
            }
            else current.Append(c);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    internal static GeneticStrategy? ParseChromosome(string batPath, string rawArgs)
    {
        var tokens = Tokenize(rawArgs);

        // Собираем реальные значения --blob= из Поколения 0 (формат Zapret 2: "gz:0x..." / "имя:@путь"),
        // чтобы мутации подставляли корректный синтаксис, а не голый путь.
        foreach (var t in tokens)
        {
            if (t.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase))
            {
                var v = t["--blob=".Length..];
                if (v.Length > 0) lock (s_blobPool) { s_blobPool.Add(v); }
            }
        }

        var segments = new List<List<string>>();
        var current = new List<string>();
        foreach (var t in tokens)
        {
            if (string.Equals(t, "--new", StringComparison.OrdinalIgnoreCase)) { segments.Add(current); current = new List<string>(); }
            else current.Add(t);
        }
        segments.Add(current);
        if (segments.Count == 0) return null;

        var seg0 = segments[0];
        string skeleton;
        List<string> profile0;
        int marker = -1;
        for (int i = 0; i < seg0.Count; i++)
        {
            var t = seg0[i];
            // Конец скелета: первый --new (уже отрезан как разделитель сегментов), --template= (секция шаблона),
            // --name= / --filter-tcp|udp= / --hostlist=|--hostlist-domains= (начало профиля).
            // --hostlist-exclude НЕ является началом профиля (это флаг секции) — не режем по нему.
            if (t.StartsWith("--template=", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--name=", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--filter-tcp=", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--filter-udp=", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--filter-", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--hostlist=", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("--hostlist-domains=", StringComparison.OrdinalIgnoreCase))
            { marker = i; break; }
        }

        if (marker >= 0) { skeleton = string.Join(" ", seg0.Take(marker)).Trim(); profile0 = seg0.Skip(marker).ToList(); }
        else if (seg0.Any(t => t.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase) || t.StartsWith("--filter-", StringComparison.OrdinalIgnoreCase)))
        { skeleton = ""; profile0 = seg0; }
        else { skeleton = string.Join(" ", seg0).Trim(); profile0 = new List<string>(); }

        var profiles = new List<GeneticProfile>();
        if (profile0.Count > 0) profiles.Add(MakeProfile(profile0));
        for (int i = 1; i < segments.Count; i++)
            if (segments[i].Count > 0) profiles.Add(MakeProfile(segments[i]));

        return new GeneticStrategy { Skeleton = skeleton, Profiles = profiles, SourceBat = Path.GetFileName(batPath), BatName = Path.GetFileName(batPath) };
    }

    private static GeneticProfile MakeProfile(List<string> flags)
        => new()
        {
            Flags = flags,
            Kind = flags.Any(f => f.Contains("--filter-udp", StringComparison.OrdinalIgnoreCase))
                ? "udp"
                : flags.Any(f => f.Contains("--filter-tcp", StringComparison.OrdinalIgnoreCase)) ? "tcp" : "general",
            // Секции --template=i/--template=h неприкосновенны: всегда в начале, не мутируют и не скрещиваются.
            Protected = flags.Any(f => f.StartsWith("--template=", StringComparison.OrdinalIgnoreCase))
        };

    // ---------- Запуск особи (без службы) ----------

    internal static string ExpandForLaunch(string rawArgs, string zapretDir)
    {
        var (gameTcp, gameUdp) = ZapretOptionsService.GetGameFilterPorts(zapretDir);
        var (wsOptions, wsProfile) = ZapretYoutubeWs.BuildArguments(zapretDir);

        var args = rawArgs
            .Replace("%BIN%", ".\\", StringComparison.OrdinalIgnoreCase)
            .Replace("%LISTS%", "..\\lists\\", StringComparison.OrdinalIgnoreCase)
            .Replace("%LUA%", "..\\lua\\", StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterTCP%", gameTcp, StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterUDP%", gameUdp, StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilter%", gameTcp, StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSOptions%", wsOptions, StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSProfile%", wsProfile, StringComparison.OrdinalIgnoreCase);

        return "--chdir " + Regex.Replace(args, @"\s+", " ").Trim();
    }

    private static string WinwsExe(string zapretDir)
    {
        var bin = Path.Combine(zapretDir, "bin");
        var v2 = Path.Combine(bin, "winws2.exe");
        return File.Exists(v2) ? v2 : Path.Combine(bin, "winws.exe");
    }

    private static string[] GetAvailableBlobs(string zapretDir)
    {
        // Сначала реальные значения из Поколения 0 (уже в формате Zapret 2: "gz:0x..." / "имя:@..\bin\файл.bin").
        lock (s_blobPool)
        {
            if (s_blobPool.Count > 0) return s_blobPool.ToArray();
        }

        // Запасной вариант, если в .bat не было ни одного --blob=: собираем "имя:@..\bin\файл.bin".
        var fallback = new List<string> { "gz:0x00000000" };
        var bin = Path.Combine(zapretDir, "bin");
        if (Directory.Exists(bin))
        {
            foreach (var f in Directory.GetFiles(bin, "*.bin", SearchOption.TopDirectoryOnly))
            {
                var fn = Path.GetFileName(f);
                var name = Path.GetFileNameWithoutExtension(fn);
                fallback.Add($"{name}:@..\\bin\\{fn}");
            }
        }
        if (fallback.Count == 1)
        {
            fallback.Add("quic_google:@..\\bin\\quic_initial_www_google_com.bin");
            fallback.Add("tls_clienthello:@..\\bin\\tls_clienthello_www_google_com.bin");
        }
        return fallback.ToArray();
    }

    private static void KillAllWinws()
    {
        foreach (var name in new[] { "winws2", "winws" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(true); p.WaitForExit(1500); } catch { }
                try { p.Dispose(); } catch { }
            }
        }
    }

    public static void StopAllWinws() => KillAllWinws();

    // ---------- Фитнес ----------

    public static async Task EvaluateAsync(GeneticStrategy s, string zapretDir, Action<string>? log = null, CancellationToken ct = default)
    {
        s.PassedTests = 0;
        s.TotalTargets = 0;
        s.AvgPing = 0;
        s.TestResults.Clear();

        // Цели проверки = база (Discord/YouTube/GoogleVideo) + первые домены из lists\list-general-user.txt
        // (пользователь мог добавить steamrip.com/producthunt.com — Geneva обязана подбирать стратегию
        // и под них, а не только под YouTube/Discord). Вес у пользовательских доменов такой же (100000).
        var probeTargets = BuildProbeTargets(zapretDir);

        var exe = WinwsExe(zapretDir);
        if (!File.Exists(exe))
        {
            s.TotalTargets = probeTargets.Count;
            return;
        }

        KillAllWinws();
        await Task.Delay(250, ct);

        var binPath = Path.Combine(zapretDir, "bin");
        var args = ExpandForLaunch(s.ReconstructArgs(), zapretDir);
        Process? proc = null;
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = binPath,
                RedirectStandardError = true
            };
            proc = Process.Start(psi);

            if (proc is not null)
            {
                for (int w = 0; w < 7; w++)
                {
                    if (proc.HasExited) break;
                    await Task.Delay(50, ct);
                }

                if (proc.HasExited)
                {
                    var err = (await proc.StandardError.ReadToEndAsync()).Trim();
                    var shortErr = err.Length > 140 ? err[..140] + "…" : err;
                    log?.Invoke($"    ⚠️ winws2 упал при старте (код {proc.ExitCode}): {shortErr}");
                    s.TotalTargets = probeTargets.Count;
                    return;
                }
            }

            var results = await ProbeEndpointsAsync(zapretDir, probeTargets, ct);
            foreach (var (name, ok, ping, detail) in results)
                s.TestResults[name] = new ServiceTestResult { ServiceName = name, HttpStatus = ok ? "OK" : "ERROR", Tls12Status = "N/A", Tls13Status = "N/A", Ping = ping };

            s.PassedTests = results.Count(r => r.ok);
            s.TotalTargets = results.Count;
            var pings = results.Where(r => r.ok && r.ping > 0).Select(r => r.ping).DefaultIfEmpty(0).ToList();
            s.AvgPing = pings.Count > 0 ? (int)pings.Average() : 0;

            var summary = string.Join(", ", results.Select(r => r.ok ? $"{r.name}:OK({r.ping}ms)" : $"{r.name}:FAIL({r.detail})"));
            log?.Invoke($"    🔎 {summary}");
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        finally
        {
            try { if (proc != null && !proc.HasExited) proc.Kill(true); } catch { }
            try { proc?.Dispose(); } catch { }
            KillAllWinws();
        }
    }

    private static async Task<List<(string name, bool ok, int ping, string detail)>> ProbeEndpointsAsync(string zapretDir, List<(string Name, string Url)> targets, CancellationToken ct)
    {
        var youtubeWsActive = ZapretYoutubeWs.IsActive(zapretDir);
        var tasks = new List<Task<(string name, bool ok, int ping, string detail)>>();
        foreach (var (name, url) in targets)
        {
            if (name == "GoogleVideo" && youtubeWsActive) continue;
            tasks.Add(ProbeOneAsync(name, url, ct));
        }
        var results = await Task.WhenAll(tasks);
        return results.ToList();
    }

    // База (Discord/YouTube/GoogleVideo) + до 4 первых валидных доменов из lists\list-general-user.txt.
    // Пустые строки и комментарии '#' пропускаются; домены уже в базе не дублируются; примеры/служебные
    // TLD и ссылки Telegram отбрасываются; несуществующие в DNS домены (опечатки) не вешают эволюцию.
    private static List<(string Name, string Url)> BuildProbeTargets(string zapretDir)
    {
        var targets = AllTargets.Select(t => (t.Name, t.Url)).ToList();
        var existingHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, url) in targets)
            existingHosts.Add(new Uri(url).Host);

        var userDomains = ReadUserListDomains(zapretDir, 4);
        int i = 0;
        foreach (var dom in userDomains)
        {
            if (existingHosts.Contains(dom)) continue;
            existingHosts.Add(dom);
            targets.Add(($"User_{dom}", $"https://{dom}"));
            if (++i >= 4) break;
        }
        return targets;
    }

    private static List<string> ReadUserListDomains(string zapretDir, int limit)
    {
        var result = new List<string>();
        var listPath = Path.Combine(zapretDir, "lists", "list-general-user.txt");
        if (!File.Exists(listPath)) return result;
        try
        {
            foreach (var raw in File.ReadLines(listPath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.OrdinalIgnoreCase)) continue;
                var dom = line.Split(new[] { ' ', '\t', '#' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (dom.Length == 0) continue;

                // Пропускаем стандартный пример Flowseal, служебные TLD и домены Telegram (они для TgWsProxy)
                if (s_ignoredUserDomains.Contains(dom)
                    || dom.EndsWith(".abc", StringComparison.OrdinalIgnoreCase)
                    || dom.EndsWith(".example", StringComparison.OrdinalIgnoreCase)
                    || dom.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)
                    || dom.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                    || dom.EndsWith(".test", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Проверяем, что домен вообще существует в DNS, чтобы опечатки не ломали 100% порог
                try
                {
                    if (System.Net.Dns.GetHostAddresses(dom).Length == 0) continue;
                }
                catch { continue; }

                result.Add(dom);
                if (result.Count >= limit) break;
            }
        }
        catch { }
        return result;
    }

    private static async Task<(string name, bool ok, int ping, string detail)> ProbeOneAsync(string name, string url, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(3500);
            using var msg = new HttpRequestMessage(HttpMethod.Get, url);
            msg.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
            using var resp = await FitnessClient.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var ms = (int)Math.Max(1, sw.ElapsedMilliseconds);

            var code = (int)resp.StatusCode;
            var location = resp.Headers.Location?.ToString() ?? "";
            bool isProviderStub = location.Contains("warning", StringComparison.OrdinalIgnoreCase)
                               || location.Contains("block", StringComparison.OrdinalIgnoreCase)
                               || location.Contains("rkn", StringComparison.OrdinalIgnoreCase)
                               || location.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

            var ok = !isProviderStub && code >= 200 && code < 500;
            return (name, ok, ok ? ms : 0, isProviderStub ? $"Stub->{location}" : $"HTTP {code}");
        }
        catch (TaskCanceledException)
        {
            return (name, false, 0, "Timeout");
        }
        catch (Exception ex)
        {
            var msg = ex.InnerException?.Message ?? ex.Message;
            if (msg.Length > 35) msg = msg[..35] + "…";
            return (name, false, 0, msg);
        }
    }

    // Контрольный список сторожевого таймера: база (Discord/YouTube/GoogleVideo) + первые домены
    // из lists\list-general-user.txt (steamrip/producthunt и т.п.). Возвращает (имя, доступен ли).
    public static async Task<List<(string Name, bool Ok)>> ProbeControlTargetsAsync(string zapretDir, CancellationToken ct = default)
    {
        var youtubeWsActive = ZapretYoutubeWs.IsActive(zapretDir);
        var targets = BuildProbeTargets(zapretDir)
            .Where(t => !(t.Name == "GoogleVideo" && youtubeWsActive))
            .ToList();
        var tasks = targets.Select(t => ProbeOneAsync(t.Name, t.Url, ct)).ToList();
        var results = await Task.WhenAll(tasks);
        return results.Select(r => (r.name, r.ok)).ToList();
    }

    // ---------- Эволюция ----------

    public static async Task<GeneticStrategy?> RunEvolutionAsync(
        string zapretRootV2,
        int generations,
        int population,
        Action<string> log,
        CancellationToken ct = default,
        IProgress<(int gen, int individual, int total, double bestScore)>? progress = null)
    {
        log("Подготовка: останавливаю активный Zapret/WinDivert…");
        try { await ZapretServiceController.StopServiceAndWinwsAsync(); } catch { }
        await Task.Delay(400, ct);

        var exe = WinwsExe(zapretRootV2);
        if (!File.Exists(exe))
        {
            log("❌ Не найден winws2.exe в C:\\Zapret\\v2\\bin. Установите Zapret 2.");
            return null;
        }

        var rng = new Random();
        var pop = SeedGeneration(zapretRootV2, population).ToList();
        if (pop.Count == 0)
        {
            log("❌ В C:\\Zapret\\v2 не нашлось ни одной .bat-стратегии для Поколения 0.");
            return null;
        }

        int eliteCount = Math.Max(1, population / 10);

        await EvaluateGenerationAsync(pop, zapretRootV2, 0, log, ct, progress);
        pop = pop.OrderByDescending(s => s.Score).ToList();
        LogGeneration(pop, 0, log);

        GeneticStrategy? bestOverall = pop[0];
        int perfectStreak = 0; // сколько поколений подряд держим 100% — даём 1–2 поколения «дошлифовать» пинг

        for (int gen = 1; gen <= generations; gen++)
        {
            ct.ThrowIfCancellationRequested();

            var elites = pop.Take(eliteCount).Select(s => s.Clone()).ToList();
            var children = new List<GeneticStrategy>();
            var pool = pop.Take(Math.Max(2, pop.Count / 2)).ToList();

            while (children.Count < population - elites.Count)
            {
                var a = Tournament(pool, rng);
                var b = Tournament(pool, rng);
                while (ReferenceEquals(a, b) && pool.Count > 1) b = Tournament(pool, rng);

                var child = Crossover(a, b, rng);
                Mutate(child, rng, zapretRootV2, rng.Next(1, 3));
                children.Add(child);
            }

            await EvaluateGenerationAsync(children, zapretRootV2, gen, log, ct, progress);
            pop = elites.Concat(children).OrderByDescending(s => s.Score).Take(population).ToList();
            LogGeneration(pop, gen, log);

            if (pop[0].Score > bestOverall!.Score) bestOverall = pop[0];
            progress?.Report((gen, pop.Count, population, pop[0].Score));

            if (pop[0].IsPerfect)
            {
                perfectStreak++;
                // Пинг уже низкий — шлифовать нечего, выходим сразу. Иначе даём 1–2 поколения
                // на доводку пинга (алгоритм не застревал бы на 100% с пингом 1240 мс).
                if (pop[0].AvgPing < 350 || perfectStreak >= 2)
                {
                    log($"🧬 Поколение {gen}: стратегия со 100% прохождением тестов (пинг {pop[0].AvgPing} мс). Останавливаюсь.");
                    break;
                }
                log($"🧬 Поколение {gen}: 100% прохождение (пинг {pop[0].AvgPing} мс) — дошлифовываем пинг, ещё {2 - perfectStreak} поколение(й).");
            }
            else
            {
                perfectStreak = 0;
            }
        }

        return bestOverall;
    }

    private static async Task EvaluateGenerationAsync(
        List<GeneticStrategy> population, string zapretDir, int gen, Action<string> log, CancellationToken ct,
        IProgress<(int gen, int individual, int total, double bestScore)>? progress)
    {
        int i = 0;
        foreach (var s in population)
        {
            ct.ThrowIfCancellationRequested();
            i++;
            await EvaluateAsync(s, zapretDir, log, ct);
            log($"  Поколение {gen} · особь {i}/{population.Count}: {s.PassedTests}/{s.TotalTargets} · {s.AvgPing} мс · score {s.Score:0}");
            progress?.Report((gen, i, population.Count, s.Score));
        }
    }

    private static void LogGeneration(List<GeneticStrategy> pop, int gen, Action<string> log)
    {
        var best = pop[0];
        log($"Поколение {gen}: идеальных {pop.Count(s => s.IsPerfect)} · лучшая score {best.Score:0} ({best.PassedTests}/{best.TotalTargets}, {best.AvgPing} мс)");
    }

    private static GeneticStrategy Tournament(List<GeneticStrategy> pool, Random rng)
    {
        var a = pool[rng.Next(pool.Count)];
        var b = pool[rng.Next(pool.Count)];
        return a.Score >= b.Score ? a : b;
    }

    // ---------- Скрещивание ----------

    private static GeneticStrategy Crossover(GeneticStrategy a, GeneticStrategy b, Random rng)
    {
        // Скелет = глобальные флаги A, но ВСЕ --lua-init= обоих родителей объединяются и дедуплицируются
        // (иначе профиль Domain Quic от B с --lua-desync=quic_upgrade останется без своего
        // --lua-init=@"%LUA%quic-upgrade.lua" из скелета B, и winws2 упадёт "desync function 'quic_upgrade' does not exist").
        var child = new GeneticStrategy { Skeleton = MergeSkeletons(a.Skeleton, b.Skeleton) };

        // Неприкосновенные секции --template=i/--template=h всегда в начале ребёнка (объединяем обоих родителей, дедуп).
        var protectedProfiles = new List<GeneticProfile>();
        var seenProtected = new HashSet<string>();
        foreach (var p in a.Profiles.Concat(b.Profiles).Where(p => p.Protected))
        {
            var sig = string.Join(" ", p.Flags.Take(8));
            if (seenProtected.Add(sig)) protectedProfiles.Add(p.Clone());
        }

        // Обычные профили: скрещиваем ПОПАРНО по --name= (Youtube от A только с Youtube от B,
        // Domain TLS с Domain TLS, Discord Media с Discord Media). Объединение имён обоих родителей
        // гарантирует, что ни один сервис (YouTube/Discord/ipset/hostlist) не выпадет из ребёнка,
        // а дедуп по первым 6 флагам + genA.Take(2) больше не выкидывает "лишний" профиль трафика.
        var childProfiles = new List<GeneticProfile>();
        childProfiles.AddRange(protectedProfiles);

        var chosen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Place(GeneticProfile p)
        {
            var key = ProfileNameKey(p);
            if (key is null) { childProfiles.Add(p); return; }
            if (chosen.TryGetValue(key, out var existing))
            {
                // Имя уже пришло от другого родителя: 50/50 оставляем прежний или заменяем на этот.
                if (rng.Next(2) == 0) childProfiles[existing] = p;
            }
            else
            {
                chosen[key] = childProfiles.Count;
                childProfiles.Add(p);
            }
        }

        // Первыми идут профили A, затем B (попарное совпадение по имени разрешается в Place).
        foreach (var p in a.Profiles.Where(p => !p.Protected).Select(p => p.Clone())) Place(p);
        foreach (var p in b.Profiles.Where(p => !p.Protected).Select(p => p.Clone())) Place(p);

        // Безымянные профили (нет --name=) всё ещё могут дублироваться — дедуп по сигнатуре первых 8 флагов.
        var seen = new HashSet<string>();
        childProfiles.RemoveAll(p =>
        {
            if (p.Protected) return false;
            var sig = string.Join(" ", p.Flags.Take(8));
            return !seen.Add(sig);
        });

        if (childProfiles.Count(p => !p.Protected) == 0)
        {
            var fallback = a.Profiles.Where(p => !p.Protected).Select(p => p.Clone()).ToList();
            if (fallback.Count == 0) fallback = b.Profiles.Where(p => !p.Protected).Select(p => p.Clone()).ToList();
            if (fallback.Count == 0) fallback = a.Profiles.Select(p => p.Clone()).ToList();
            childProfiles.AddRange(fallback);
        }

        if (childProfiles.Count > 0 && !childProfiles.Any(p => !p.Protected && p.DesyncChain.Count > 0))
        {
            var src = a.Profiles.FirstOrDefault(p => !p.Protected && p.DesyncChain.Count > 0)?.Clone()
                      ?? b.Profiles.FirstOrDefault(p => !p.Protected && p.DesyncChain.Count > 0)?.Clone();
            if (src != null)
            {
                var idx = childProfiles.FindIndex(p => !p.Protected);
                if (idx >= 0) childProfiles[idx] = src;
                else childProfiles.Add(src);
            }
        }

        // Порядок профилей в winws2 важен: частные правила (discord.media, googlevideo — --hostlist=...)
        // должны идти ДО общих (ipset-all.txt — --ipset= без --hostlist), иначе общий профиль перехватит
        // пакет раньше. После Place уникальные профили B (Discord Media и т.п.) попадают в конец — сортируем
        // так, чтобы --ipset=-профили (без --hostlist) оказались после --hostlist-/--hostlist-domains-профилей.
        var protectedOnes = childProfiles.Where(p => p.Protected).ToList();
        var rest = childProfiles.Where(p => !p.Protected)
            .OrderBy(p => IsIpsetOnlyProfile(p) ? 1 : 0)
            .ToList();
        childProfiles = protectedOnes.Concat(rest).ToList();

        child.Profiles = childProfiles;
        child.SourceBat = $"{a.SourceBat} × {b.SourceBat}";
        return child;
    }

    // ---------- Мутации ----------

    // Выбирает СЛУЧАЙНЫЙ индекс среди всех флагов, подходящих под предикат.
    // FindIndex всегда возвращает ПЕРВОЕ вхождение --lua-desync=, из-за чего в цепочке из
    // нескольких --lua-desync= (fake + fakedsplit) мутировал только первый токен, а до pos=/tcp_ts=
    // второго дело не доходило. Берём случайный из всех подходящих — каждый токен цепочки мутирует.
    private static int PickRandomFlagIndex(List<string> flags, Random rng, Func<string, bool> predicate)
    {
        var indices = new List<int>();
        for (int i = 0; i < flags.Count; i++)
            if (predicate(flags[i])) indices.Add(i);
        if (indices.Count == 0) return -1;
        return indices[rng.Next(indices.Count)];
    }

    // Ключ профиля по --name= для попарного скрещивания (Youtube скрещиваем только с Youtube).
    private static string? ProfileNameKey(GeneticProfile p)
    {
        var nameFlag = p.Flags.FirstOrDefault(f => f.StartsWith("--name=", StringComparison.OrdinalIgnoreCase));
        if (nameFlag is null) return null;
        var v = nameFlag["--name=".Length..].Trim();
        return v.Length == 0 ? null : v.ToLowerInvariant();
    }

    // Профиль "только ipset" (--ipset= без --hostlist/--hostlist-domains) — общее правило, должно идти последним.
    private static bool IsIpsetOnlyProfile(GeneticProfile p)
        => p.Flags.Any(f => f.StartsWith("--ipset=", StringComparison.OrdinalIgnoreCase))
           && !p.Flags.Any(f => f.StartsWith("--hostlist=", StringComparison.OrdinalIgnoreCase)
                             || f.StartsWith("--hostlist-domains=", StringComparison.OrdinalIgnoreCase));

    // Скелет ребёнка = глобальные флаги родителя A, но все --lua-init= И --blob= из скелетов A и B
    // объединяются и дедуплицируются. Профиль от B (например Domain Quic с --lua-desync=quic_upgrade)
    // может требовать свой --lua-init=@"%LUA%quic-upgrade.lua" из скелета B — без него winws2 падает
    // "desync function 'quic_upgrade' does not exist" (код 87). То же для --blob=: если ребёнок получил
    // профиль от B с кастомным :blob=..., а определение --blob=имя:... осталось в скелете B, winws2 падает
    // "blob 'имя' not found". Дедуп --blob= по имени блоба (часть до первого двоеточия).
    private static string MergeSkeletons(string a, string b)
    {
        var baseTokens = Tokenize(a.Length > 0 ? a : b).ToList();
        var seenInit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBlob = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in baseTokens)
        {
            if (t.StartsWith("--lua-init=", StringComparison.OrdinalIgnoreCase)) seenInit.Add(t);
            if (t.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase)) seenBlob.Add(BlobNameOf(t));
        }

        var extra = new List<string>();
        foreach (var t in Tokenize(b))
        {
            if (t.StartsWith("--lua-init=", StringComparison.OrdinalIgnoreCase))
            {
                if (seenInit.Add(t)) extra.Add(t);
                continue;
            }
            if (t.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase))
            {
                if (seenBlob.Add(BlobNameOf(t))) extra.Add(t);
                continue;
            }
        }
        if (extra.Count == 0) return string.Join(" ", baseTokens).Trim();
        return (string.Join(" ", baseTokens) + " " + string.Join(" ", extra)).Trim();
    }

    private static string BlobNameOf(string flag)
    {
        var body = flag["--blob=".Length..];
        var nameEnd = body.IndexOf(':');
        return nameEnd > 0 ? body[..nameEnd] : body;
    }

    private static void Mutate(GeneticStrategy s, Random rng, string zapretDir, int count)
    {
        var blobs = GetAvailableBlobs(zapretDir);
        var desyncProfiles = s.Profiles.Where(p => !p.Protected && p.DesyncChain.Count > 0).ToList();
        var blobNames = blobs.Select(b => b.Split(':')[0]).Concat(DesyncBlobNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        for (int m = 0; m < count; m++)
        {
            int op = rng.Next(7);
            switch (op)
            {
                case 0: if (desyncProfiles.Count > 0) MutateTechnique(desyncProfiles[rng.Next(desyncProfiles.Count)], rng, blobNames); break;
                case 1: if (desyncProfiles.Count > 0) MutatePos(desyncProfiles[rng.Next(desyncProfiles.Count)], rng); break;
                // Реальные параметры Flowseal (tcp_ts/ip_id/seqovl/:blob=/repeats) мутируют в двух слотах,
                // чтобы не простаивать, когда в токене нет tcp_seq/ip_ttl.
                case 2: if (desyncProfiles.Count > 0) MutateFlowsealParams(desyncProfiles[rng.Next(desyncProfiles.Count)], rng, blobNames); break;
                case 3: if (desyncProfiles.Count > 0) MutateBlob(desyncProfiles[rng.Next(desyncProfiles.Count)], rng, blobs, blobNames); break;
                case 4: if (desyncProfiles.Count > 0) ReorderDesyncChain(desyncProfiles[rng.Next(desyncProfiles.Count)], rng); break;
                case 5: if (desyncProfiles.Count > 0) MutateFlowsealParams(desyncProfiles[rng.Next(desyncProfiles.Count)], rng, blobNames); break;
                case 6: if (desyncProfiles.Count > 0) MutateRepeats(desyncProfiles[rng.Next(desyncProfiles.Count)], rng); break;
            }
        }
    }

    private static void MutateTechnique(GeneticProfile profile, Random rng, string[] blobNames)
    {
        // UDP-профили (Domain Quic, Discord Voice) в winws2.exe держат только fake — multisplit/multidisorder/
        // fakedsplit на UDP не работают. UDP-токен мутируют только MutateBlob (:blob=) и MutateRepeats (repeats=).
        if (profile.IsUdp) return;
        var idx = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;
        var current = profile.Flags[idx];
        var m = DesyncRegex.Match(current);
        if (!m.Success) return;
        var curTech = m.Groups[1].Value.ToLowerInvariant();
        var candidates = Techniques.Where(t => t != curTech).ToList();
        if (candidates.Count == 0) return;
        var newTech = candidates[rng.Next(candidates.Count)];

        // fake/fakedsplit держат blob=/tcp_ts=/ip_id=/repeats=; multisplit/multidisorder держат
        // pos=/seqovl=/tcp_ts=/ip_id=. При смене группы просто подменить имя нельзя — у multisplit
        // нет :blob=, а у fake нет pos= (winws2 молча уронит/проигнорирует токен). Сбрасываем токен
        // на валидный шаблон новой техники; в пределах группы имя техники меняется, параметры целы.
        profile.Flags[idx] = (IsFakeTechnique(curTech) == IsFakeTechnique(newTech))
            ? DesyncRegex.Replace(current, $"--lua-desync={newTech}")
            : DesyncTemplateFor(newTech, rng, blobNames);
    }

    // fake/fakedsplit: blob=, tcp_ts=, ip_id=, repeats= (pos= недопустим для fake в zapret2).
    private static bool IsFakeTechnique(string t) => t == "fake" || t == "fakedsplit";
    // multisplit/multidisorder/fakedsplit: pos=, seqovl=, tcp_ts=, ip_id=.
    private static bool IsSplitTechnique(string t) => t == "multisplit" || t == "multidisorder" || t == "fakedsplit";

    private static string DesyncTemplateFor(string tech, Random rng, string[] blobNames)
        => IsFakeTechnique(tech)
            ? $"--lua-desync={tech}:blob={blobNames[rng.Next(blobNames.Length)]}:tcp_ts={TcpTsValue(rng)}:repeats={rng.Next(1, 9)}"
            : $"--lua-desync={tech}:pos={PosPatterns[rng.Next(PosPatterns.Length)]}:tcp_ts={TcpTsValue(rng)}:seqovl={rng.Next(80, 2000)}";

    private static void MutatePos(GeneticProfile profile, Random rng)
    {
        var idx = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase) && PosRegex.IsMatch(f));
        if (idx < 0) return;
        var token = profile.Flags[idx];
        string NewValue()
        {
            if (rng.Next(3) == 0)
            {
                var m = PosRegex.Match(token);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var num))
                    return Math.Max(1, num + rng.Next(-2, 3)).ToString();
            }
            return PosPatterns[rng.Next(PosPatterns.Length)];
        }
        profile.Flags[idx] = PosRegex.Replace(token, $"pos={NewValue()}");
    }

    // Реальные параметры Zapret 2 / Flowseal: tcp_ts (сдвиг TCP timestamp), ip_id (режим IP ID),
    // seqovl (перекрытие seq), :blob=имя внутри --lua-desync=fake:... и repeats.
    // tcp_seq/ip_ttl в батниках Flowseal почти не встречаются — их тоже трогаем, если вдруг есть.
    private static void MutateFlowsealParams(GeneticProfile profile, Random rng, string[] blobNames)
    {
        var idx = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;
        var token = profile.Flags[idx];
        // В батниках Flowseal tcp_ts=-600000 стоит почти в каждом --lua-desync=, поэтому ранний
        // if с return навсегда заглушал ip_id/seqovl/:blob=. Собираем ВСЕ сматчившиеся модификаторы
        // и выбираем один случайный — каждый параметр реально мутирует.
        var matchers = new List<(Regex re, string val)>();
        if (TcpTsRegex.IsMatch(token)) matchers.Add((TcpTsRegex, $"tcp_ts={TcpTsValue(rng)}"));
        if (IpIdRegex.IsMatch(token)) matchers.Add((IpIdRegex, $"ip_id={IpIdValue(rng)}"));
        if (SeqovlRegex.IsMatch(token)) matchers.Add((SeqovlRegex, $"seqovl={rng.Next(80, 2000)}"));
        if (DesyncBlobRegex.IsMatch(token)) matchers.Add((DesyncBlobRegex, $":blob={blobNames[rng.Next(blobNames.Length)]}"));
        if (RepeatsRegex.IsMatch(token)) matchers.Add((RepeatsRegex, $"repeats={rng.Next(1, 9)}"));
        if (TcpSeqRegex.IsMatch(token)) matchers.Add((TcpSeqRegex, $"tcp_seq={TcpSeqValue(rng)}"));
        if (IpTtlRegex.IsMatch(token)) matchers.Add((IpTtlRegex, $"ip_ttl={IpTtlValue(rng)}"));
        if (matchers.Count == 0) return;
        var pick = matchers[rng.Next(matchers.Count)];
        profile.Flags[idx] = pick.re.Replace(token, pick.val);
    }

    private static void MutateRepeats(GeneticProfile profile, Random rng)
    {
        var idx = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase) && RepeatsRegex.IsMatch(f));
        if (idx < 0) return;
        profile.Flags[idx] = RepeatsRegex.Replace(profile.Flags[idx], $"repeats={rng.Next(1, 9)}");
    }

    private static string TcpSeqValue(Random rng)
        => rng.Next(3) == 0 ? rng.Next(-90000, -1000).ToString() : (rng.Next(2) == 0 ? "-10000" : "-66000");

    private static string TcpTsValue(Random rng)
        => rng.Next(4) == 0 ? "0" : (rng.Next(2) == 0 ? "-100000" : "-600000");

    private static string IpIdValue(Random rng)
    {
        var vals = new[] { "zero", "rnd", "seq", "none" };
        return vals[rng.Next(vals.Length)];
    }

    private static string IpTtlValue(Random rng) => rng.Next(4) == 0 ? "autottl" : rng.Next(3, 9).ToString();

    // --blob= в профилях к моменту мутаций уже вычищен CollectBlobsToSkeleton в скелет, поэтому
    // замена имени блоба идёт через :blob= внутри --lua-desync=fake:... (иначе слот 3 простаивает).
    private static void MutateBlob(GeneticProfile profile, Random rng, string[] blobs, string[] blobNames)
    {
        var idx = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase) && DesyncBlobRegex.IsMatch(f));
        if (idx >= 0) { profile.Flags[idx] = DesyncBlobRegex.Replace(profile.Flags[idx], $":blob={blobNames[rng.Next(blobNames.Length)]}"); return; }
        // Если у fake изначально не было :blob=, Regex.Replace вернул бы строку без изменений.
        // Добавляем :blob= явно, когда его нет, иначе слот мутации блоба простаивает.
        var di = PickRandomFlagIndex(profile.Flags, rng, f => f.StartsWith("--lua-desync=fake", StringComparison.OrdinalIgnoreCase));
        if (di >= 0)
        {
            profile.Flags[di] = DesyncBlobRegex.IsMatch(profile.Flags[di])
                ? DesyncBlobRegex.Replace(profile.Flags[di], $":blob={blobNames[rng.Next(blobNames.Length)]}")
                : profile.Flags[di] + $":blob={blobNames[rng.Next(blobNames.Length)]}";
            return;
        }
        var bi = profile.Flags.FindIndex(f => f.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase));
        if (bi >= 0) profile.Flags[bi] = $"--blob={blobs[rng.Next(blobs.Length)]}";
    }

    private static void ReorderDesyncChain(GeneticProfile profile, Random rng)
    {
        // Перемешиваем --lua-desync= только ВНУТРИ одного блока --payload=...,
        // не перекидывая цепочку через границу следующего --payload=
        // (иначе правила http_req попадают в блок tls_client_hello, где seqovl/tls_sferum невалидны для HTTP).
        var flags = profile.Flags;
        var blockStart = 0;
        var blocks = new List<(int Start, int End)>();
        for (int i = 0; i <= flags.Count; i++)
        {
            if (i == flags.Count || flags[i].StartsWith("--payload=", StringComparison.OrdinalIgnoreCase))
            {
                if (i > blockStart) blocks.Add((blockStart, i));
                blockStart = i; // сам --payload= начинает следующий блок (включаем в него)
            }
        }

        foreach (var (start, end) in blocks)
        {
            var indices = new List<int>();
            for (int i = start; i < end; i++)
                if (flags[i].StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase)) indices.Add(i);
            if (indices.Count < 2) continue;
            var values = indices.Select(i => flags[i]).OrderBy(_ => rng.Next()).ToList();
            for (int k = 0; k < indices.Count; k++) flags[indices[k]] = values[k];
        }
    }

    // ---------- Сохранение победителя ----------

    public static async Task<string?> SaveWinnerAsync(GeneticStrategy winner, string zapretRootV2)
    {
        try
        {
            Directory.CreateDirectory(zapretRootV2);
            string batName;
            string batPath;
            int n = 1;
            do { batName = $"geneva_auto_{n}.bat"; batPath = Path.Combine(zapretRootV2, batName); n++; } while (File.Exists(batPath));

            var args = winner.ReconstructArgs();

            // %GameFilterTCP%/%GameFilterUDP%/%GameFilter% и %YoutubeWSOptions%/%YoutubeWSProfile% — значения
            // времени выполнения (порты игры из настроек и YouTube WS из utils\youtube_ws.enabled).
            // Их нельзя выразить простым set в шапке, поэтому раскрываем в литералы при сохранении,
            // иначе .bat у пользователя останется с нераскрытыми плейсхолдерами. %BIN%/%LISTS%/%LUA%
            // оставляем плейсхолдерами — их раскрывает set в шапке ниже при запуске .bat.
            try
            {
                var (gameTcp, gameUdp) = ZapretOptionsService.GetGameFilterPorts(zapretRootV2);
                var (wsOptions, wsProfile) = ZapretYoutubeWs.BuildArguments(zapretRootV2);
                args = args
                    .Replace("%GameFilterTCP%", gameTcp, StringComparison.OrdinalIgnoreCase)
                    .Replace("%GameFilterUDP%", gameUdp, StringComparison.OrdinalIgnoreCase)
                    .Replace("%GameFilter%", gameTcp, StringComparison.OrdinalIgnoreCase)
                    .Replace("%YoutubeWSOptions%", wsOptions, StringComparison.OrdinalIgnoreCase)
                    .Replace("%YoutubeWSProfile%", wsProfile, StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            // Шапка как в оригинальных .bat Flowseal: cd /d "%~dp0" + set BIN/LISTS/LUA.
            // До этой правки в файле был только `start "" "%BIN%winws2.exe" --chdir …` без единого set —
            // %BIN% нигде не задавался, и Windows не находил winws2.exe ни при запуске напрямую, ни через службу.
            var content = new StringBuilder();
            content.AppendLine("@echo off");
            content.AppendLine("cd /d \"%~dp0\"");
            content.AppendLine("set \"BIN=%~dp0bin\\\"");
            content.AppendLine("set \"LISTS=%~dp0lists\\\"");
            content.AppendLine("set \"LUA=%~dp0lua\\\"");
            content.Append("start \"\" \"%BIN%winws2.exe\" --chdir");
            if (args.Length > 0) content.Append(' ').Append(args);
            content.AppendLine();
            await File.WriteAllTextAsync(batPath, content.ToString(), Encoding.UTF8);

            var cache = ZapretConfigService.LoadCacheFor(ZapretPaths.GenerationV2)
                ?? new ZapretConfigCache { ValidConfigs = new List<ZapretConfig>(), PartialConfigs = new List<ZapretConfig>() };
            var result = new ZapretConfig
            {
                Name = batName,
                IsValid = winner.IsPerfect,
                SuccessCount = winner.PassedTests,
                AveragePing = winner.AvgPing,
                Tests = new Dictionary<string, ServiceTestResult>(winner.TestResults)
            };
            // Красивое имя в списке стратегий: «🧬 Geneva #1 (6/6)» (файл geneva_auto_1.bat — подсказка внизу).
            result.CustomName = $"🧬 Geneva #{n - 1} ({winner.PassedTests}/{winner.TotalTargets})";
            ZapretConfigService.StoreTestResult(cache, result);
            ZapretConfigService.SaveCacheFor(ZapretPaths.GenerationV2, cache);

            winner.BatName = batName;
            return batPath;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"SaveWinnerAsync: {ex.Message}");
            return null;
        }
    }
}