using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NetFix.Services;

/// <summary>
/// Фоновый «сторож» (Watchdog / Авто-переподбор): раз в 2–3 минуты пингует контрольный список сайтов
/// через ЗАПУЩЕННЫЙ winws2 (WinDivert перехватывает трафик системно — отдельный процесс не поднимается).
/// Если какой-то сайт недоступен 2 проверки ПОДРЯД — зовёт onBlockDetected: при включённой галочке
/// «Автоматически переподбирать стратегию при сбое» это запускает переподбор Geneva в фоне, иначе —
/// уведомление в трее/окне «Обнаружена блокировка (…). Запустить переподбор Geneva?».
/// </summary>
public static class WatchdogService
{
    // 2.5 минуты между проверками (в диапазоне 2–3 мин из ТЗ).
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(150);
    // 3 проверки подряд недоступен → считаем блокировкой (3 × 2.5 мин = 7.5 мин реальной недоступности,
    // а не случайный лаг при загрузке ролика). Меньше ложных срабатываний.
    private const int FailureStreakThreshold = 3;
    // Кулдаун: после уведомления/переподбора не беспокоим минимум 30 минут (не спамим окнами после отказа).
    private static DateTime _cooldownUntilUtc = DateTime.MinValue;

    private static System.Threading.Timer? _timer;
    private static readonly object _gate = new();
    private static int _running;
    private static Func<CancellationToken, Task<List<string>>>? _probeFailingAsync;
    private static Action<List<string>>? _onBlockDetected;
    private static CancellationTokenSource? _cts;
    private static readonly Dictionary<string, int> _streak = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsRunning => _timer != null;

    public static void Start(Func<CancellationToken, Task<List<string>>> probeFailingAsync, Action<List<string>> onBlockDetected, TimeSpan? interval = null)
    {
        lock (_gate)
        {
            _probeFailingAsync = probeFailingAsync ?? throw new ArgumentNullException(nameof(probeFailingAsync));
            _onBlockDetected = onBlockDetected ?? throw new ArgumentNullException(nameof(onBlockDetected));
            _cts = new CancellationTokenSource();
            _timer = new System.Threading.Timer(OnTick, null, interval ?? DefaultInterval, interval ?? DefaultInterval);
            _streak.Clear();
        }
    }

    public static void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _probeFailingAsync = null;
            _onBlockDetected = null;
            _streak.Clear();
        }
    }

    private static async void OnTick(object? state)
    {
        // Кулдаун после уведомления/переподбора: не спамим, пока не пройдёт 30 минут.
        if (DateTime.UtcNow < _cooldownUntilUtc) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return; // предыдущая проверка ещё идёт — не накладываем
        try
        {
            var ct = _cts?.Token ?? CancellationToken.None;
            List<string> failing;
            try
            {
                failing = (_probeFailingAsync != null) ? await _probeFailingAsync(ct).ConfigureAwait(false) : new List<string>();
            }
            catch
            {
                failing = new List<string>();
            }

            // Сбрасываем серию у тех, кто снова доступен; копим у тех, кто всё ещё падает.
            var toNotify = new List<string>();
            lock (_gate)
            {
                foreach (var prev in new List<string>(_streak.Keys))
                    if (!failing.Contains(prev, StringComparer.OrdinalIgnoreCase)) _streak.Remove(prev);
                foreach (var name in failing)
                {
                    var n = _streak.TryGetValue(name, out var c) ? c : 0;
                    if (n + 1 >= FailureStreakThreshold) toNotify.Add(name);
                    _streak[name] = n + 1;
                }
            }

            if (toNotify.Count > 0 && _onBlockDetected != null)
            {
                // Сторож сработал: 30 минут кулдауна, серия сбрасывается (не спамим одним и тем же).
                _cooldownUntilUtc = DateTime.UtcNow.AddMinutes(30);
                lock (_gate) { foreach (var name in toNotify) _streak.Remove(name); }
                try { _onBlockDetected(toNotify); } catch { }
            }
        }
        finally { Interlocked.Exchange(ref _running, 0); }
    }
}