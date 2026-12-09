using System.IO;
using System.Windows;
using System.Windows.Threading;
using NetFix.Models;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan RepairNormalInterval = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RepairRecheckInterval = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan RepairWindow = TimeSpan.FromHours(1);
    private const int MaxRepairsPerWindow = 3;
    private const int FailuresBeforeRepair = 2;

    private Views.SiteCheckWindow? _siteCheckWindow;
    private DispatcherTimer? _repairTimer;
    private HashSet<string>? _repairBaseline;
    private readonly HashSet<string> _repairTried = [];
    private readonly Queue<DateTime> _repairAttempts = new();
    private int _repairFailures;
    private bool _repairBusy;
    private bool _repairGaveUpLogged;

    private void CheckSitesBtn_Click(object sender, RoutedEventArgs e) => ShowSiteCheckWindow();

    private void ShowSiteCheckWindow()
    {
        if (_siteCheckWindow is not null && _siteCheckWindow.IsVisible && !Controls.WindowEnter.IsLeaving(_siteCheckWindow))
        {
            _siteCheckWindow.Activate();
            return;
        }

        var window = new Views.SiteCheckWindow { Owner = this };
        _siteCheckWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_siteCheckWindow, window)) _siteCheckWindow = null;
        };
        window.Show();
    }

    private void ApplyAutoRepair()
    {
        if (!_settings.AutoRepair)
        {
            _repairTimer?.Stop();
            ResetRepairState();
            return;
        }

        _repairTimer ??= CreateRepairTimer();
        if (!_repairTimer.IsEnabled) _repairTimer.Start();
    }

    private DispatcherTimer CreateRepairTimer()
    {
        var timer = new DispatcherTimer { Interval = RepairNormalInterval };
        timer.Tick += async (_, _) => await RepairTickAsync();
        return timer;
    }

    private void ResetRepairState()
    {
        _repairBaseline = null;
        _repairFailures = 0;
        _repairTried.Clear();
        _repairGaveUpLogged = false;
        if (_repairTimer is not null) _repairTimer.Interval = RepairNormalInterval;
    }

    private bool CanRepairNow() =>
        _settings.AutoRepair
        && !_settings.MaxPerformance
        && _settings.EnableZapret
        && _isConnected
        && !_repairBusy
        && !IsBypassBusy
        && !IsZapretSwitching
        && !IsTgWsSwitching
        && File.Exists(_settings.ZapretPath);

    private async Task RepairTickAsync()
    {
        if (!CanRepairNow())
        {
            if (!_isConnected) ResetRepairState();
            return;
        }

        _repairBusy = true;
        try
        {
            var results = await SiteProbe.ProbeAllAsync(SiteProbe.Core);
            if (_repairBaseline is null)
            {
                var working = results.Where(r => r.Ok).Select(r => r.Site.Name).ToHashSet();
                if (working.Count > 0) _repairBaseline = working;
                return;
            }

            var broken = results.Where(r => !r.Ok && _repairBaseline.Contains(r.Site.Name)).Select(r => r.Site).ToList();
            if (broken.Count == 0)
            {
                ResetRepairFailureState();
                return;
            }

            if (!await DiagnosticsEngine.CheckInternetAsync())
            {
                ResetRepairFailureState();
                return;
            }

            _repairFailures++;
            if (_repairFailures < FailuresBeforeRepair)
            {
                _repairTimer!.Interval = RepairRecheckInterval;
                return;
            }

            await TryRepairWithNextStrategyAsync(broken);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("autorepair", $"Проверка прервалась: {ex.Message}");
        }
        finally
        {
            _repairBusy = false;
        }
    }

    private void ResetRepairFailureState()
    {
        _repairFailures = 0;
        if (_repairTimer is not null) _repairTimer.Interval = RepairNormalInterval;
    }

    private async Task TryRepairWithNextStrategyAsync(List<SiteTarget> broken)
    {
        while (_repairAttempts.Count > 0 && DateTime.UtcNow - _repairAttempts.Peek() > RepairWindow) _repairAttempts.Dequeue();
        if (_repairAttempts.Count >= MaxRepairsPerWindow)
        {
            LogRepairGaveUp("Автопочинка исчерпала попытки на этот час. Смените стратегию вручную.");
            return;
        }

        var cache = ZapretConfigService.LoadCache();
        string current = cache?.CurrentConfig ?? "";
        var next = cache?.GetSelectableConfigs().FirstOrDefault(c => c.Name != current && !_repairTried.Contains(c.Name));
        if (cache is null || next is null)
        {
            LogRepairGaveUp("Автопочинка не нашла запасных стратегий. Запустите «Сервисы» → «Проверить все стратегии».");
            return;
        }

        string names = string.Join(", ", broken.Select(s => s.Name));
        AppendLog($"Не открывается: {names}. Пробую другую стратегию: {next.DisplayName}", "warn");
        _repairAttempts.Enqueue(DateTime.UtcNow);
        _repairTried.Add(next.Name);

        bool applied = false;
        await RunHomeActionAsync(async () =>
        {
            applied = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, next.Name);
            if (!applied) return;
            cache.CurrentConfig = next.Name;
            ZapretConfigService.SaveCache(cache);
        });

        if (!applied)
        {
            AppendLog($"Стратегию «{next.DisplayName}» применить не удалось.", "error");
            return;
        }

        UpdateStrategyCard();
        await Task.Delay(TimeSpan.FromSeconds(6));
        var recheck = await SiteProbe.ProbeAllAsync(broken);
        if (recheck.All(r => r.Ok))
        {
            AppendLog($"Помогло: стратегия «{next.DisplayName}». Сайты открываются.", "ok");
            _repairTried.Clear();
            _repairGaveUpLogged = false;
            ResetRepairFailureState();
            return;
        }

        AppendLog($"Стратегия «{next.DisplayName}» не помогла, попробую следующую.", "warn");
        _repairFailures = FailuresBeforeRepair - 1;
        _repairTimer!.Interval = RepairRecheckInterval;
    }

    private void LogRepairGaveUp(string message)
    {
        ResetRepairFailureState();
        if (_repairGaveUpLogged) return;
        _repairGaveUpLogged = true;
        AppendLog(message, "warn");
    }
}
