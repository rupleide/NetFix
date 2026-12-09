using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private const int BACKUP_LOG_LINES_MAX = 40;
    private const int BACKUP_LOG_LINES_SHOWN = 6;

    private readonly List<string> _backupLogLines = [];
    private DateTime _backupResultShownAt = DateTime.MinValue;
    private DispatcherTimer? _backupResultTimer;
    private bool _backupResultPinned;
    private bool _backupLastResultOk;
    private long _transferLastBytes;
    private long _transferLastTick;
    private long _transferLastUi;
    private double _transferSpeed;

    private void RecordBackupLogLine(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _backupLogLines.Add(message.Trim());
        if (_backupLogLines.Count > BACKUP_LOG_LINES_MAX)
            _backupLogLines.RemoveAt(0);
    }

    private void BeginBackupTransferTracking()
    {
        _transferLastBytes = 0;
        _transferLastTick = Environment.TickCount64;
        _transferLastUi = 0;
        _transferSpeed = 0;
        AutoDownloadService.DownloadBytesChanged += OnBackupTransfer;
    }

    private void EndBackupTransferTracking()
    {
        AutoDownloadService.DownloadBytesChanged -= OnBackupTransfer;
        BackupProgress.IsIndeterminate = true;
        BackupProgress.Value = 0;
    }

    private void OnBackupTransfer(long done, long total)
    {
        long now = Environment.TickCount64;
        if (done < _transferLastBytes)
        {
            _transferLastBytes = 0;
            _transferLastTick = now;
            _transferSpeed = 0;
        }
        if (now - _transferLastTick >= 400)
        {
            double instant = (done - _transferLastBytes) / Math.Max(0.001, (now - _transferLastTick) / 1000.0);
            _transferSpeed = _transferSpeed <= 0 ? instant : _transferSpeed * 0.6 + instant * 0.4;
            _transferLastBytes = done;
            _transferLastTick = now;
        }
        if (now - _transferLastUi < 150 && done != total) return;
        _transferLastUi = now;
        double speed = _transferSpeed;

        Dispatcher.BeginInvoke(() =>
        {
            if (!_backupOperationRunning) return;
            BackupStatusText.Text = FormatOnboardTransfer(done, total, speed);
            if (total > 0)
            {
                BackupProgress.IsIndeterminate = false;
                BackupProgress.Value = Math.Min(100, done * 100.0 / total);
            }
        });
    }

    private void StopBackupResultTimer()
    {
        _backupResultTimer?.Stop();
        _backupResultTimer = null;
    }

    private void DismissBackupResult()
    {
        StopBackupResultTimer();
        if (BackupResultHost.Children.Count == 0) return;
        SmoothClear(BackupResultHost);
    }

    private void ScheduleBackupResultDismiss()
    {
        StopBackupResultTimer();
        _backupResultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _backupResultTimer.Tick += (_, _) =>
        {
            if (_backupResultPinned || BackupResultHost.IsMouseOver || BackupResultHost.IsKeyboardFocusWithin) return;
            DismissBackupResult();
        };
        _backupResultTimer.Start();
    }

    private void ClearBackupResult()
    {
        StopBackupResultTimer();
        BackupResultHost.BeginAnimation(OpacityProperty, null);
        BackupResultHost.Opacity = 1;
        BackupResultHost.Children.Clear();
        _backupLogLines.Clear();
    }

    private void ClearStaleBackupResult()
    {
        if (BackupResultHost.Children.Count > 0 && DateTime.Now - _backupResultShownAt > TimeSpan.FromMinutes(2))
            SmoothClear(BackupResultHost);
    }

    private void ShowBackupResult(string title, bool ok)
    {
        StopBackupResultTimer();
        BackupResultHost.BeginAnimation(OpacityProperty, null);
        BackupResultHost.Opacity = 1;
        _backupResultPinned = false;
        BackupResultHost.Children.Clear();
        var accent = ok ? BackupAccentGreen : BackupAccentRed;
        var lines = _backupLogLines.Where(l => l.Length > 0).ToList();
        var detail = lines.Count > 0 ? lines[^1] : "";

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = CreateComponentIcon(ok ? "LucideCircleCheck" : "LucideCircleAlert", 18, accent);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 8, 0);
        head.Children.Add(icon);

        var text = new StackPanel();
        bool isRestore = title.StartsWith("Восстановление", StringComparison.OrdinalIgnoreCase);
        var headline = isRestore
            ? (ok ? "Копия восстановлена" : "Откат не удался")
            : (ok ? $"{title}: готово" : $"{title}: не получилось");
        text.Children.Add(ComponentText(headline, 14, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary")));
        if (detail.Length > 0)
        {
            var sub = ComponentText(detail, 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            sub.TextWrapping = TextWrapping.Wrap;
            sub.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(sub);
        }
        if (!ok)
        {
            var hint = ComponentText("Прежнее состояние возвращено, если это было возможно.", 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(hint);
        }
        Grid.SetColumn(text, 1);
        head.Children.Add(text);

        if (!ok)
        {
            var close = new Button
            {
                Style = (Style)FindResource("CloseIconButton"),
                Width = 28,
                Height = 28,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "Закрыть"
            };
            close.Content = CreateCloseGlyph(close, 14);
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true);
            close.Click += (_, _) => DismissBackupResult();
            Grid.SetColumn(close, 2);
            head.Children.Add(close);
        }

        var body = new StackPanel();
        body.Children.Add(head);

        if (lines.Count > 1)
        {
            var log = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(30, 8, 0, 0) };
            foreach (var line in lines.TakeLast(BACKUP_LOG_LINES_SHOWN))
            {
                var row = ComponentText(line, 11.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
                row.FontFamily = (FontFamily)FindResource("FontMono");
                row.TextWrapping = TextWrapping.Wrap;
                row.Margin = new Thickness(0, 0, 0, 2);
                log.Children.Add(row);
            }
            var toggle = new Button
            {
                Content = "Подробнее",
                Style = (Style)FindResource("TextLinkButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(24, 4, 0, 0)
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(toggle, true);
            toggle.Click += (_, _) =>
            {
                bool open = log.Visibility != Visibility.Visible;
                _backupResultPinned = open;
                log.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                toggle.Content = open ? "Скрыть" : "Подробнее";
                if (open) PlayEnterAnimation(log, 6, 0.2);
            };
            body.Children.Add(toggle);
            body.Children.Add(log);
        }

        var resultCard = new Border
        {
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 12, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0x14, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Child = body
        };
        AddCardGlow(resultCard, GrayTileGlow());
        SmoothShow(BackupResultHost, resultCard);
        _backupResultShownAt = DateTime.Now;
        _backupLastResultOk = ok;
        if (ok) ScheduleBackupResultDismiss();
        PlayEnterAnimation(BackupResultHost, 8, 0.22);
    }
}
