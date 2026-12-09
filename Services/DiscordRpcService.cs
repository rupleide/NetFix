using DiscordRPC;
using DiscordRPC.Logging;

namespace NetFix.Services;

public class DiscordRpcService : IDisposable
{
    private DiscordRpcClient? _client;
    private readonly DateTime _startTime = DateTime.UtcNow;
    private int _ping;
    private bool _enabled = true;

    private const int GoodPingLimit = 80;
    private const int BadPingLimit = 1000;

    private static readonly (string Details, string State, Func<int, bool>? When)[] IdleMemes =
    [
        ("Ничего не делает", "Профессионально", null),
        ("На перекуре", "Пакеты курят вместе с ним", null),
        ("Ушёл за чаем", "Интернет обещал не падать", null),
        ("Ничего не сломалось", "Подозрительно", null),
        ("Всё работает", "Никто не знает почему", null),
        ("Отошёл на минутку", "Минутка идёт уже {0}", null),
        ("Делает вид, что так и было", "YouTube грузится", null),
        ("Пакеты доставлены", "Курьер не опоздал", null),
        ("Пинг {1}", "Можно хвастаться", ping => ping is > 0 and <= GoodPingLimit),
        ("Пинг {1}", "Можно не хвастаться", ping => ping >= BadPingLimit),
    ];

    private (string Details, string State, Timestamps? Time) _calm = ("Чилит в NetFix", "", null);
    private bool _idle;
    private int _memeIndex = Random.Shared.Next(IdleMemes.Length);

    public bool IsIdle => _idle;
    public bool IsPriorityMode { get; set; } = false;
    public bool IsScanning { get; set; } = false;
    private const string APP_ID = "1503332623546716240";

    public void Initialize()
    {
        if (!_enabled) return;
        _client = new DiscordRpcClient(APP_ID);
        _client.Logger = new ConsoleLogger { Level = LogLevel.Warning };
        _client.OnReady += (sender, e) => { };
        _client.Initialize();
        SetMainMenu();
    }

    public void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        Initialize();
    }

    public void Disable()
    {
        if (!_enabled) return;
        _enabled = false;
        _client?.ClearPresence();
        _client?.Dispose();
        _client = null;
    }

    public void UpdatePing(int ping) => _ping = ping;

    private string P => _ping > 0 ? $"{_ping}мс" : "-";

    private string Up()
    {
        var t = DateTime.UtcNow - _startTime;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}ч {t.Minutes}м";
        if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes}м";
        return "только запущен";
    }

    private static Assets Logo() => new()
    {
        LargeImageKey  = "netfix_logo_v2",
        LargeImageText = "NetFix by rupleide"
    };

    private static DiscordRPC.Button[] Btns() =>
    [
        new DiscordRPC.Button { Label = "Открыть GitHub", Url = "https://github.com/rupleide/NetFix" },
        new DiscordRPC.Button { Label = "Telegram канал", Url = "https://t.me/NetFixRuBi" }
    ];

    private void Set(string details, string state, Timestamps? ts = null, bool priority = false)
    {
        if (!_enabled) return;
        if (!priority) _calm = (details, state, ts);
        if (IsPriorityMode && !priority)
        {
            return;
        }
        if (_idle && !priority) return;

        _client?.SetPresence(new RichPresence
        {
            Details    = details,
            State      = state,
            Timestamps = ts ?? new Timestamps(_startTime),
            Assets     = Logo(),
            Buttons    = Btns()
        });
    }

    public void SetSection(string details, string? state = null)
        => Set(details, state ?? $"Пинг: {P} · Запущен {Up()}");

    public void EnterIdle()
    {
        if (_idle || IsPriorityMode || IsScanning) return;
        _idle = true;
        ShowNextIdleMeme();
    }

    public void ShowNextIdleMeme()
    {
        if (!_idle || !_enabled || IsPriorityMode) return;
        do _memeIndex = (_memeIndex + 1) % IdleMemes.Length;
        while (IdleMemes[_memeIndex].When is { } when && !when(_ping));
        var (details, state, _) = IdleMemes[_memeIndex];
        _client?.SetPresence(new RichPresence
        {
            Details    = string.Format(details, Up(), P),
            State      = string.Format(state, Up(), P),
            Timestamps = new Timestamps(_startTime),
            Assets     = Logo(),
            Buttons    = Btns()
        });
    }

    public void LeaveIdle()
    {
        if (!_idle) return;
        _idle = false;
        if (IsPriorityMode) return;
        Set(_calm.Details, _calm.State, _calm.Time);
    }

    public void SetMainMenu()
        => Set("Чилит в NetFix", $"Пинг: {P} · Запущен {Up()}");

    public void SetDiagnostics(int percent, int problems)
        => Set($"Сканирование: {percent}%",
               $"Найдено проблем: {problems} · {P}",
               new Timestamps(DateTime.UtcNow), priority: true);

    public void SetFixing()
        => Set("Чинит подключение...",
               $"Пинг: {P} · {Up()}",
               new Timestamps(DateTime.UtcNow), priority: true);

    public void SetAllGood(bool zapret, bool tgws)
        => Set($"Чилит в NetFix с пингом {P}", "NetFix работает");

    public void SetProblems(string what)
        => Set(what, $"Запущена диагностика · {P}");

    public void SetGamePlaying(string track, int combo, int accuracy, DateTime gameStart)
        => Set($"♪ {track}",
               $"Комбо: {combo}x · Точность: {accuracy}%",
               new Timestamps(gameStart), priority: true);

    public void SetGameResults(string track, string rank, int score, int accuracy, int maxCombo)
        => Set($"Ранг {rank} · {score:N0} очков",
               $"Точность: {accuracy}% · Макс. комбо: {maxCombo}x · {track}",
               priority: true);

    public void SetLevelEditor(string track, int noteCount, DateTime start)
        => Set($"Создаёт уровень: {track}",
               $"Нот записано: {noteCount}",
               new Timestamps(start), priority: true);

    public void Dispose()
    {
        _client?.ClearPresence();
        _client?.Dispose();
    }
}
