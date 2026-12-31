using System.Collections.Generic;
using System.Linq;

namespace NetFix.Models;

/// <summary>Одна особь генетического алгоритма — стратегия Zapret 2 (winws2.exe).</summary>
public class GeneticStrategy
{
    /// <summary>Глобальные флаги до первого профиля (--wf-tcp/udp, --lua-init, %YoutubeWSOptions%, %GameFilterTCP%/UDP).</summary>
    public string Skeleton { get; set; } = "";

    /// <summary>Профили (секции, разделённые --new). Индекс 0 — первая секция после скелета.</summary>
    public List<GeneticProfile> Profiles { get; set; } = new();

    /// <summary>Исходный .bat (для Поколения 0).</summary>
    public string SourceBat { get; set; } = "";

    /// <summary>Имя файла-победителя (заполняется при сохранении).</summary>
    public string BatName { get; set; } = "";

    // Фитнес (заполняет EvaluateAsync).
    public int PassedTests { get; set; }
    public int TotalTargets { get; set; }
    public int AvgPing { get; set; }
    public Dictionary<string, ServiceTestResult> TestResults { get; set; } = new();

    // Вес пройденного теста: реально заблокированные (Discord/YouTube/ChatGPT/GoogleVideo) — 100000,
    // а Google в РФ часто открывается вообще без обхода — всего 10000. Иначе особь, пробившая только
    // Google (1/5), получает те же баллы, что и пробившая YouTube, и алгоритм оптимизирует пинг до Google.
    // Пустышка с 0/5 уходит в глубокий минус: любая 1/5 (~99000) на голову выше 0/5 (-1000000).
    private static readonly Dictionary<string, int> s_targetWeights = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Discord"] = 100_000, ["DiscordGG"] = 100_000, ["YouTube"] = 100_000,
        ["ChatGPT"] = 100_000, ["GoogleVideo"] = 100_000, ["Google"] = 10_000,
    };

    public double Score
    {
        get
        {
            if (TestResults.Count > 0)
            {
                double weighted = 0;
                foreach (var kv in TestResults)
                    if (string.Equals(kv.Value?.HttpStatus, "OK", StringComparison.OrdinalIgnoreCase))
                        weighted += s_targetWeights.TryGetValue(kv.Key, out var w) ? w : 100_000;
                if (weighted > 0) return weighted - AvgPing;
                return -1_000_000;
            }
            return PassedTests == 0 ? -1_000_000 : (PassedTests * 100_000.0) - AvgPing;
        }
    }
    public bool IsPerfect => TotalTargets > 0 && PassedTests >= TotalTargets;

    /// <summary>Наивное разбиение строки аргументов по пробелам (без кавычек внутри значений флагов). Для сбора блобов.</summary>
    private static string[] SplitFlags(string args)
        => args.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Собирает все --blob= из скелета и профилей, дедуплицирует по имени блоба и кладёт в скелет.</summary>
    public void CollectBlobsToSkeleton()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blobs = new List<string>();
        void Collect(string flag)
        {
            if (!flag.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase)) return;
            var body = flag["--blob=".Length..];
            var nameEnd = body.IndexOf(':');
            var name = nameEnd > 0 ? body[..nameEnd] : body;
            if (name.Length == 0) return;
            if (seen.Add(name)) blobs.Add(flag);
        }
        foreach (var f in SplitFlags(Skeleton)) Collect(f);
        foreach (var p in Profiles) foreach (var f in p.Flags) Collect(f);

        // Убираем --blob= из профилей/скелета и кладём дедуплицированные глобально в конец скелета,
        // чтобы ни один профиль не ссылался на блоб, которого нет в конфиге (winws2 падает "blob 'X' not found").
        Skeleton = string.Join(" ", SplitFlags(Skeleton).Where(f => !f.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase))).Trim();
        foreach (var p in Profiles)
            p.Flags = p.Flags.Where(f => !f.StartsWith("--blob=", StringComparison.OrdinalIgnoreCase)).ToList();
        if (blobs.Count > 0)
            Skeleton = (Skeleton + " " + string.Join(" ", blobs)).Trim();
    }

    /// <summary>Собирает строку аргументов winws2 (с сохранёнными плейсхолдерами %BIN%/%LISTS%/...). Без --chdir.</summary>
    public string ReconstructArgs()
    {
        CollectBlobsToSkeleton();
        var segments = new List<string>();
        var seg0 = (Skeleton + " " + (Profiles.Count > 0 ? string.Join(" ", Profiles[0].Flags) : "")).Trim();
        if (seg0.Length > 0) segments.Add(seg0);
        for (int i = 1; i < Profiles.Count; i++)
        {
            var s = string.Join(" ", Profiles[i].Flags).Trim();
            if (s.Length > 0) segments.Add(s);
        }
        return string.Join(" --new ", segments).Trim();
    }

    public GeneticStrategy Clone()
        => new()
        {
            Skeleton = Skeleton,
            SourceBat = SourceBat,
            BatName = BatName,
            PassedTests = PassedTests,
            TotalTargets = TotalTargets,
            AvgPing = AvgPing,
            Profiles = Profiles.Select(p => p.Clone()).ToList(),
            TestResults = new Dictionary<string, ServiceTestResult>(TestResults)
        };
}

/// <summary>Один профиль (ген) — секция конфига между разделителями --new.</summary>
public class GeneticProfile
{
    public List<string> Flags { get; set; } = new();
    public string Kind { get; set; } = "general";

    /// <summary>Секция --template=i/--template=h: неприкосновенная, всегда в начале, не мутирует/не скрещивается.</summary>
    public bool Protected { get; set; }

    public bool IsTemplateSection => Flags.Any(f => f.StartsWith("--template=", StringComparison.OrdinalIgnoreCase));

    public List<string> DesyncChain =>
        Flags.Where(f => f.StartsWith("--lua-desync=", StringComparison.OrdinalIgnoreCase)).ToList();

    public bool IsUdp => Flags.Any(f => f.Contains("--filter-udp", StringComparison.OrdinalIgnoreCase));
    public bool IsTcp => Flags.Any(f => f.Contains("--filter-tcp", StringComparison.OrdinalIgnoreCase)) && !IsUdp;

    public GeneticProfile Clone() => new() { Flags = new List<string>(Flags), Kind = Kind, Protected = Protected };
}