using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Models;
using NetFix.Services;

using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Path = System.IO.Path;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Cursors = System.Windows.Input.Cursors;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using Panel = System.Windows.Controls.Panel;

namespace NetFix;

public partial class MainWindow
{
    private const double BACKUP_PROGRESS_STEP = 12;
    private const double BACKUP_PROGRESS_MAX = 92;
    private const int BACKUP_DIALOG_Z_INDEX = 100;

    private bool _backupOperationRunning;

    private static readonly SolidColorBrush BackupCardBrush = CreateFrozenBrush(0x25, 0x25, 0x25);
    private static readonly SolidColorBrush BackupCardHoverBrush = CreateFrozenBrush(0x2d, 0x2d, 0x2d);
    private static readonly SolidColorBrush BackupBorderBrush = CreateFrozenBrush(0x33, 0x33, 0x33);
    private static readonly SolidColorBrush BackupMutedBrush = CreateFrozenBrush(0x88, 0x88, 0x88);
    private static readonly SolidColorBrush BackupSubtleBrush = CreateFrozenBrush(0x66, 0x66, 0x66);
    private static readonly SolidColorBrush BackupStatusBrush = CreateFrozenBrush(0xaa, 0xaa, 0xaa);
    private static readonly SolidColorBrush BackupErrorBrush = CreateFrozenBrush(0xef, 0x44, 0x44);
    private static readonly SolidColorBrush BackupDialogTextBrush = CreateFrozenBrush(0xcc, 0xcc, 0xcc);
    private static readonly SolidColorBrush BackupChipBrush = CreateFrozenBrush(0x2c, 0x2c, 0x2e);
    private static readonly SolidColorBrush BackupChipTextBrush = CreateFrozenBrush(0x9a, 0x9a, 0x9a);
    private static readonly FontFamily BackupFont = new("Segoe UI");

    private static readonly Color BackupAccentBlue = NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6);
    private static readonly Color BackupAccentGreen = NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e);
    private static readonly Color BackupAccentPurple = NetFix.Services.ThemeService.Rgb(0x8b, 0x5c, 0xf6);
    private static readonly Color BackupAccentRed = NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44);

    private async Task EnsureBaselineBackupAsync()
    {
        var reason = SettingsService.IsOnboarded
            ? "Исходное состояние (первый запуск)"
            : "Исходное состояние до NetFix";
        await BackupService.EnsureBaselineAsync(reason);
    }

    private void BackupMenuBtn_Click(object s, RoutedEventArgs e)
    {
        UiLog("Откат: открываю экран резервных копий");
        ResetBackupTransientState();
        HeaderMainView.Visibility = Visibility.Collapsed;
        HeaderBackupView.Visibility = Visibility.Visible;

        ClearStaleBackupResult();
        RefreshBackupList();
        _ = RefreshComponentsAsync();

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, CreateServicesViewSlide(0, -ServicesPanelWidth));
        BackupViewTrans.BeginAnimation(TranslateTransform.XProperty, CreateServicesViewSlide(ServicesPanelWidth, 0));
    }

    private int _restorePreviewVersion;

    private void ResetBackupTransientState()
    {
        _restorePreviewVersion++;
        _restorePreviewBusy = false;
        if (BackupConfirmHost.Children.Count > 0)
            CloseInlineBackupConfirm();
        StopBackupResultTimer();
        _backupResultPinned = false;
        if (BackupResultHost.Children.Count > 0 && _backupLastResultOk)
            ClearBackupResult();
    }

    private void BackupBackBtn_Click(object s, RoutedEventArgs e)
    {
        ResetBackupTransientState();
        HeaderBackupView.Visibility = Visibility.Collapsed;
        HeaderMainView.Visibility = Visibility.Visible;

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, CreateServicesViewSlide(-ServicesPanelWidth, 0));
        BackupViewTrans.BeginAnimation(TranslateTransform.XProperty, CreateServicesViewSlide(0, ServicesPanelWidth));
    }

    private void CreateBackupBtn_Click(object s, RoutedEventArgs e)
    {
        UiLog("Откат: создаю копию вручную");
        _ = RunBackupOperationAsync("Резервная копия", showOnMainScreen: false, async log =>
        {
            log("Создаю резервную копию...");
            var entry = await BackupService.CreateAsync("Создана вручную", isAuto: false);
            log(entry switch
            {
                null => "Копию создать не удалось",
                { Reused: true } => $"Изменений нет, актуальная копия от {entry.Manifest.CreatedAt:dd.MM.yyyy HH:mm} уже есть",
                _ => "Копия создана"
            });
            return entry is not null;
        });
    }

    private async Task RunBackupOperationAsync(string title, bool showOnMainScreen, Func<Action<string>, Task<bool>> operation)
    {
        if (_backupOperationRunning || _isInstalling) return;
        _backupOperationRunning = true;
        ClearBackupResult();
        BeginBackupTransferTracking();
        SetBackupControlsEnabled(false);
        BackupProgress.Visibility = Visibility.Visible;
        SmoothToggle(BackupStatusText, true);
        BackupStatusText.Foreground = BackupStatusBrush;
        BackupStatusText.Text = $"{title}...";

        if (showOnMainScreen)
            EnterBackupWorkingState(title);

        bool ok = false;
        try
        {
            ok = await operation(message => Dispatcher.Invoke(() => ReportBackupStep(message, showOnMainScreen)));
        }
        catch (Exception ex)
        {
            UiLog($"Откат: исключение в «{title}»: {ex.GetType().Name}: {ex.Message}");
            ReportBackupStep($"Ошибка: {ex.Message}", showOnMainScreen);
        }
        finally
        {
            BackupProgress.Visibility = Visibility.Collapsed;
            EndBackupTransferTracking();
            BackupStatusText.Foreground = ok ? StatusRunningBrush : BackupErrorBrush;
            SmoothToggle(BackupStatusText, false);
            ShowBackupResult(title, ok);
            _backupOperationRunning = false;
            SetBackupControlsEnabled(true);

            if (showOnMainScreen)
                ExitBackupWorkingState(title, ok);

            _settings = SettingsService.Load();
            LoadSettingsToPanel();
            RefreshMods();
            _savedGameFilterMode = null;
            _savedIPSetMode = null;
            _savedYoutubeWsMode = null;
            _ = LoadExtraFeaturesStateAsync();
            RefreshBackupList();
            HideVersionPicker();
            _ = RefreshComponentsAsync();
            _ = UpdateVersionStatusAsync();
            UpdateActiveApps();
        }
    }

    private void EnterBackupWorkingState(string title)
    {
        CloseServicesPanel();
        _isInstalling = true;
        EnterWorkingState($"{title}...");
        LogBox.Document.Blocks.Clear();
        AppendLog($"{title.ToUpperInvariant()} [ ВРЕМЯ: {DateTime.Now:HH:mm:ss} ]", "system");
        AppendLog("spacer");
        SetupProg.Value = 0;
    }

    private void ReportBackupStep(string message, bool showOnMainScreen)
    {
        RecordBackupLogLine(message);
        BackupStatusText.Text = message;
        if (!showOnMainScreen) return;

        AppendLog(message, "info");
        SetupProg.Value = Math.Min(BACKUP_PROGRESS_MAX, SetupProg.Value + BACKUP_PROGRESS_STEP);
        SetupProgLbl.Text = message;
    }

    private void ExitBackupWorkingState(string title, bool ok)
    {
        _isInstalling = false;
        StopGlow(ok);
        FixBtn.IsEnabled = true;
        AppendLog("spacer");
        if (ok)
        {
            AnimateProgressBar(100, BackupAccentGreen, "Готово", 0.5);
            AppendLog($"✓ {title}: готово", "final");
            PlaySuccessRing();
        }
        else
        {
            AnimateProgressBar(100, BackupAccentRed, "Ошибка", 0.5);
            AppendLog($"{title}: не получилось. Подробности выше, прежнее состояние можно вернуть в «Сервисы» → «Версии и откат».", "error");
            PlayErrorRing();
        }

        _ = SettleHomeStateAsync(ok);
    }

    private async Task SettleHomeStateAsync(bool ok)
    {
        await Task.Delay(TimeSpan.FromSeconds(ok ? 1.2 : 2.5));
        if (_backupOperationRunning || _isInstalling || _checkInProgress) return;

        var st = DiagnosticsEngine.CheckAppStatus();
        if (st.ZapretRunning || st.TgWsProxyRunning)
            SetFixBtnConnected();
        else
            SetFixBtnDisconnected();
    }

    private void SetBackupControlsEnabled(bool enabled)
    {
        CreateBackupBtn.IsEnabled = enabled;
        BackupListContainer.IsEnabled = enabled;
        ComponentsContainer.IsEnabled = enabled;
    }

    private static string FormatBackupDate(DateTime createdAt) => (DateTime.Today - createdAt.Date).Days switch
    {
        0 => $"Сегодня, {createdAt:HH:mm}",
        1 => $"Вчера, {createdAt:HH:mm}",
        _ => $"{createdAt:dd.MM.yyyy, HH:mm}"
    };

    private static IEnumerable<string> DescribeBackupContents(BackupManifest m)
    {
        if (m.IncludesZapret)
        {
            if (m.SchemaVersion >= 2)
            {
                if (m.ZapretInstalled) yield return $"Zapret 1 {m.ZapretVersion ?? "?"}";
                if (m.V2Installed) yield return $"Zapret 2 {m.V2Version ?? "?"}";
                if (!m.ZapretInstalled && !m.V2Installed) yield return "без Zapret";
            }
            else
            {
                yield return m.ZapretInstalled ? $"Zapret 1 {m.ZapretVersion ?? "?"}" : "без Zapret";
            }
        }
        if (!string.IsNullOrEmpty(m.TgWsProxyVersion))
            yield return $"TgWsProxy {m.TgWsProxyVersion}";
        if (m.IncludesHosts)
            yield return "hosts";
        if (m.Dns is not null)
            yield return m.Dns.IsDhcp ? "DNS: DHCP" : $"DNS: {m.Dns.DisplayName}";
    }

    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current == container) return true;
        }
        return false;
    }

    private static string FormatBackupSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / 1024d / 1024d:0.#} МБ"
            : $"{Math.Max(1, bytes / 1024)} КБ";

    private bool _restorePreviewBusy;

    private async Task ConfirmRestoreAsync(BackupEntry entry)
    {
        if (_isDialogOpen || _backupOperationRunning || _restorePreviewBusy) return;
        _restorePreviewBusy = true;
        int previewVersion = _restorePreviewVersion;

        var m = entry.Manifest;
        BackupComparison diff;
        try
        {
            diff = await Task.Run(() => BackupService.Compare(entry));
        }
        catch (Exception ex)
        {
            if (previewVersion != _restorePreviewVersion) return;
            _restorePreviewBusy = false;
            UiLog($"Откат: не удалось сравнить копию {entry.Directory}: {ex.Message}");
            SmoothToggle(BackupStatusText, true);
            BackupStatusText.Foreground = BackupErrorBrush;
            BackupStatusText.Text = $"Не удалось прочитать копию: {ex.Message}";
            return;
        }

        if (previewVersion != _restorePreviewVersion) return;
        _restorePreviewBusy = false;
        if (!IsBackupViewVisible()) return;

        var source = $"«{m.Reason}» от {m.CreatedAt:dd.MM.yyyy HH:mm}";
        var unchanged = diff.Items.Where(i => !i.Changed).Select(i => i.Name).ToList();

        if (!diff.HasChanges)
        {
            ShowBackupConfirmDialog(
                "Восстанавливать нечего",
                $"{source}.\n\nСейчас всё так же, как в копии: {string.Join(", ", unchanged)}.",
                "Понятно", BackupAccentGreen, () => { }, showCancel: false);
            return;
        }

        void Confirmed()
        {
            UiLog($"Откат: подтверждено восстановление копии {entry.Directory}");
            _ = RunBackupOperationAsync("Восстановление копии", showOnMainScreen: true,
                log => BackupService.RestoreAsync(entry, log));
        }

        const string SafetyNote = "Перед этим будет сделана копия текущего состояния, так что откат тоже можно отменить.";
        if (IsBackupViewVisible())
        {
            ShowInlineBackupConfirm("Восстановить копию?", $"{source}. {SafetyNote}", "Восстановить", Confirmed,
                showCancel: true, changes: diff.Items,
                warning: diff.AnyZapretChanged && DiagnosticsEngine.CheckAppStatus().ZapretRunning ? "На время восстановления Zapret остановится." : null);
            return;
        }

        var changes = string.Join("\n", diff.Items.Where(i => i.Changed).Select(DescribeChange));
        var keep = unchanged.Count > 0 ? $"\n\nНе изменится: {string.Join(", ", unchanged)}." : "";
        ShowBackupConfirmDialog("Восстановить копию?", $"{source}.\n\nИзменится:\n{changes}{keep}\n\n{SafetyNote}",
            "Восстановить", BackupAccentBlue, Confirmed);
    }

    private static string DescribeChange(BackupChange change) => change switch
    {
        { Saved: "из копии" } => $"{change.Name} вернётся из копии",
        _ when change.Saved == change.Current => $"{change.Name} {change.Saved}, файлы вернутся из копии",
        _ => $"{change.Name}: {change.Current} → {change.Saved}"
    };

    private void ConfirmDelete(BackupEntry entry)
    {
        ShowBackupConfirmDialog(
            "Удалить копию?",
            $"«{entry.Manifest.Reason}» от {entry.Manifest.CreatedAt:dd.MM.yyyy HH:mm} будет удалена без возможности восстановления.",
            "Удалить", BackupAccentRed,
            () =>
            {
                BackupService.Delete(entry);
                RefreshBackupList();
            });
    }

    private void ShowBackupConfirmDialog(string title, string message, string confirmText, Color accent, Action onConfirm,
        bool showCancel = true)
    {
        if (IsBackupViewVisible())
        {
            ShowInlineBackupConfirm(title, message, confirmText, onConfirm, showCancel);
            return;
        }
        var tone = accent == BackupAccentRed ? DialogTone.Error : DialogTone.Normal;
        ShowDialogCard(
            title,
            message,
            tone == DialogTone.Error ? "LucideTriangleAlert" : "LucideInfo",
            tone,
            confirmText,
            onConfirm,
            showCancel ? "Отмена" : null);
    }
}
