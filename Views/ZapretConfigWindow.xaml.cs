using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Models;
using NetFix.Services;

using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace NetFix.Views;

public partial class ZapretConfigWindow : Window
{
    private readonly string _zapretPath;
    private readonly bool _testMode;
    private ZapretConfigCache? _cache;
    private bool _isTesting = false;
    private Process? _testProcess = null;
    private DateTime _testStartTime;
    private int _totalConfigs = 0;

    public bool ConfigWasApplied { get; private set; } = false;
    public string? ConfigToRestore { get; private set; }
    private string? _selectedConfig;
    private string? _activeDialogConfigName;

    public ZapretConfigWindow(string zapretPath, bool testMode)
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        _zapretPath = zapretPath;
        _testMode = testMode;
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void SetMainButton(System.Windows.Controls.Button main, System.Windows.Controls.Button other)
    {
        Grid.SetColumn(main, 1);
        Grid.SetColumn(other, 2);
        main.Style = (Style)FindResource("PillButton");
        other.Style = (Style)FindResource("OutlinePillButton");
        main.MinWidth = 112;
        other.MinWidth = 96;
        main.Margin = new Thickness(0, 0, 8, 0);
        other.Margin = new Thickness(0);
    }

    private void SetLoneCancelButton()
    {
        Grid.SetColumn(SecondaryBtn, 2);
        SecondaryBtn.Style = (Style)FindResource("OutlinePillButton");
        SecondaryBtn.MinWidth = 96;
        SecondaryBtn.Margin = new Thickness(0);
    }

    private static readonly Color StatusNeutral = NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA);
    private static readonly Color StatusSuccess = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color StatusWarning = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);
    private static readonly Color StatusError = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    private void SetStatus(string iconKey, Color accent, string title, string body)
    {
        bool wasHidden = StatusPanel.Visibility != Visibility.Visible;
        StatusPanel.Visibility = Visibility.Visible;
        StatusIcon.Data = (Geometry)FindResource(iconKey);
        StatusIcon.Stroke = new SolidColorBrush(accent);
        StatusIconTile.Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B));
        StatusTitle.Text = title;
        StatusText.Text = body;
        if (wasHidden) PlayEnter(StatusPanel);
    }

    private static string TopConfigsText(IEnumerable<ZapretConfig> configs) =>
        string.Join("\n", configs.Take(5).Select((c, i) => $"{i + 1}. {c.DisplayName} · {c.PingText}"));

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }

    private void AppendColoredLog(string text, Color color, System.Windows.Controls.RichTextBox? target = null, System.Windows.Controls.ScrollViewer? scroll = null)
    {
        var paragraph = (target ?? LogTextBox).Document.Blocks.LastBlock as Paragraph;
        if (paragraph == null)
        {
            paragraph = new Paragraph();
            (target ?? LogTextBox).Document.Blocks.Add(paragraph);
        }

        bool isHeader = text.Contains("[HEADER]");
        if (isHeader)
        {
            text = text.Replace("[HEADER]", "").Replace("[/HEADER]", "");
        }

        var run = new Run(text + "\n")
        {
            Foreground = new SolidColorBrush(color),
            FontSize = isHeader ? 16 : 12,
            FontWeight = isHeader ? FontWeights.ExtraBold : FontWeights.Normal
        };
        paragraph.Inlines.Add(run);

        (scroll ?? LogScrollViewer).ScrollToEnd();
    }

    private bool _shutdownDone;

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_shutdownDone) return;
        _shutdownDone = true;
        _isTesting = false;
        StopSingleTest();
        _panelTimer?.Stop();

        if (_testProcess != null && !_testProcess.HasExited)
        {
            try
            {
                ForceKillProcessTree(_testProcess.Id);
                _testProcess.Dispose();
            }
            catch { }
        }

        if (_testMode)
        {
            try
            {
                var processes = ZapretServiceController.GetWinwsProcesses();
                foreach (var proc in processes)
                {
                    try
                    {
                        ForceKillProcessTree(proc.Id);
                        proc.Dispose();
                    }
                    catch { }
                }

                ZapretConfigService.StopRunningTests();
            }
            catch { }
        }
    }

    private static void ForceKillProcessTree(int pid)
    {
        try
        {
            var process = Process.GetProcessById(pid);
            process.Kill(true);
            process.WaitForExit(2000);
        }
        catch (ArgumentException)
        {
        }
        catch (Exception)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = $"/F /PID {pid} /T",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(2000);
            }
            catch { }
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Opacity = 1.0;
        Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
        Controls.CardGlow.Attach(LogContainer, this);
        Controls.CardGlow.Attach(CurrentCard, this);
        Controls.CardGlow.Attach(TestLogCard, this);
        _cache = ZapretConfigService.LoadCache();

        if (_testMode)
        {
            ShowCheckAllIntro(fromList: false);
        }
        else
        {
            if (_cache == null || !_cache.HasAnyConfigs)
            {
                ShowWarningNoCache();
            }
            else
            {
                StopIndeterminateAnimation();
                ShowConfigList();
            }
        }

    }

    private void ShowWarningNoCache()
    {
        StopIndeterminateAnimation();
        HideListMode();
        CloseTestPanel(animate: false);
        StatusPanel.Visibility = Visibility.Visible;
        ProgressBarContainer.Visibility = Visibility.Collapsed;

        SetStatus("LucideTriangleAlert", StatusWarning, "Конфиги ещё не проверены",
            "Пройдите полный тест один раз: NetFix найдёт рабочие конфиги и выберет лучший для вашей сети. Это около 10 минут.");

        SetMainButton(PrimaryBtn, SecondaryBtn);
        SecondaryBtn.Content = "Закрыть";
        PrimaryBtn.Content = "Пройти тест";
        PrimaryBtn.Visibility = Visibility.Visible;
    }

    private async Task StartTestingAsync()
    {
        _isTesting = true;
        _introFromList = false;
        HideListMode();
        CloseTestPanel(animate: false);
        StatusPanel.Visibility = Visibility.Visible;
        SecondaryBtn.Content = "Отмена";
        SetLoneCancelButton();
        PrimaryBtn.Visibility = Visibility.Collapsed;

        SetStatus("LucideRefreshCw", StatusNeutral, "Готовлю проверку", "Это займёт несколько секунд.");

        var st = DiagnosticsEngine.CheckAppStatus();
        if (st.ZapretRunning)
        {
            ConfigToRestore ??= ZapretConfigService.LoadCache()?.CurrentConfig;
            SetStatus("LucideRefreshCw", StatusNeutral, "Останавливаю Zapret", "Во время проверки обход будет выключен.");
            foreach (var p in ZapretServiceController.GetWinwsProcesses())
                try { p.Kill(); } catch { }
            foreach (var p in Process.GetProcessesByName("winws.exe"))
                try { p.Kill(); } catch { }

            await Task.Delay(1000);
        }

        SetStatus("LucideRefreshCw", StatusNeutral, "Удаляю службу Zapret", "Как «Remove Services» в service.bat. После проверки служба создастся заново с выбранным конфигом.");
        if (!await ZapretServiceController.RemoveServiceAsync())
        {
            StatusPanel.Visibility = Visibility.Visible;
            SetStatus("LucideCircleAlert", StatusError, "Служба не удалена",
                ZapretServiceController.LastError ?? "Не удалось удалить службу zapret, поэтому проверка не запущена.");
            SecondaryBtn.Content = "Закрыть";
            SetMainButton(PrimaryBtn, SecondaryBtn);
            PrimaryBtn.Content = "Повторить тест";
            PrimaryBtn.Visibility = Visibility.Visible;
            _isTesting = false;
            return;
        }

        try
        {
            SetStatus("LucideFlaskConical", StatusNeutral, "Запускаю проверку",
                "Около 10 минут. Окно можно свернуть, проверка продолжится.");

            await Task.Delay(3000);

            StatusPanel.Visibility = Visibility.Collapsed;
            ProgressBarContainer.Visibility = Visibility.Visible;
            ProgressText.Visibility = Visibility.Visible;
            TimeRemainingText.Visibility = Visibility.Visible;
            ProgressText.Text = "Тестирование конфигов: 0%";
            TimeRemainingText.Text = "Осталось: ~10 мин";
            LogContainer.Visibility = Visibility.Visible;

            _testStartTime = DateTime.Now;

            LogTextBox.Document.Blocks.Clear();
            AppendColoredLog("Советуем вам подождать 10 минуток на полное сканирование.", NetFix.Services.ThemeService.Rgb(0xf0, 0xf0, 0xf0));
            AppendColoredLog("В дальнейшем это сэкономит вам кучу времени и нервов!\n", NetFix.Services.ThemeService.Rgb(0xf0, 0xf0, 0xf0));
            AppendColoredLog("Запуск тестирования...\n", NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            var (configs, testProcess) = await ZapretConfigService.TestAllConfigsAsync(
                _zapretPath,
                status => Dispatcher.Invoke(() =>
                {
                    Color logColor;
                    if (status.Contains("❌") || status.Contains("НЕ РАБОТАЕТ") || status.Contains("НЕРАБОЧИЙ"))
                        logColor = NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44);
                    else if (status.Contains("✅") || status.Contains("РАБОТАЕТ") || status.Contains("РАБОЧИЙ"))
                        logColor = NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e);
                    else if (status.Contains("🔄") || status.Contains("Тестирую"))
                        logColor = NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa);
                    else if (status.Contains("⚠️") || status.Contains("ЧАСТИЧНО"))
                        logColor = NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08);
                    else
                        logColor = NetFix.Services.ThemeService.Rgb(0xf0, 0xf0, 0xf0);

                    AppendColoredLog(status, logColor);
                }),
                (current, total) => Dispatcher.Invoke(() =>
                {
                    if (_totalConfigs == 0)
                        _totalConfigs = total;

                    var percentage = (current * 100 / total);
                    var progressWidth = (ProgressBarContainer.ActualWidth * current / total);
                    ProgressBar.Width = progressWidth;
                    ProgressText.Text = $"Тестирование конфигов: {current}/{total} ({percentage}%)";

                    if (current > 0)
                    {
                        var elapsed = DateTime.Now - _testStartTime;
                        var avgTimePerConfig = elapsed.TotalSeconds / current;
                        var remainingConfigs = total - current;
                        var estimatedSecondsRemaining = avgTimePerConfig * remainingConfigs;

                        if (estimatedSecondsRemaining < 60)
                            TimeRemainingText.Text = $"Осталось: ~{(int)estimatedSecondsRemaining} сек";
                        else
                            TimeRemainingText.Text = $"Осталось: ~{(int)(estimatedSecondsRemaining / 60)} мин";
                    }
                })
            );

            _testProcess = testProcess;

            if (!_isTesting) return;
            SoundService.Play(UiSound.Completion);

            var idealConfigs = configs.Where(c => c.IsValid).OrderBy(c => c.PingSortKey).ToList();
            var partialConfigs = configs.Where(c => c.IsPartiallyUsable).OrderByDescending(c => c.SuccessCount).ThenBy(c => c.PingSortKey).ToList();

            if (idealConfigs.Count > 0)
            {
                _cache = new ZapretConfigCache
                {
                    LastTested = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    CurrentConfig = idealConfigs[0].Name,
                    ValidConfigs = idealConfigs,
                    PartialConfigs = partialConfigs
                };
                ZapretConfigService.SaveCache(_cache);

                ProgressBarContainer.Visibility = Visibility.Collapsed;
                ProgressText.Visibility = Visibility.Collapsed;
                TimeRemainingText.Visibility = Visibility.Collapsed;
                LogContainer.Visibility = Visibility.Collapsed;
                StopIndeterminateAnimation();
                StatusPanel.Visibility = Visibility.Visible;
                SetStatus("LucideCircleCheck", StatusSuccess, $"Найдено идеальных конфигов: {idealConfigs.Count}",
                    $"Они прошли все тесты без ошибок. Лучшие по пингу:\n\n{TopConfigsText(idealConfigs)}\n\nОткройте список и выберите конфиг.");

                SecondaryBtn.Content = "Выбрать конфиг";
                SetMainButton(SecondaryBtn, PrimaryBtn);
                PrimaryBtn.Visibility = Visibility.Visible;
                PrimaryBtn.Content = "Отмена";
            }
            else if (partialConfigs.Count > 0)
            {
                _cache = new ZapretConfigCache
                {
                    LastTested = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    CurrentConfig = partialConfigs[0].Name,
                    ValidConfigs = new List<ZapretConfig>(),
                    PartialConfigs = partialConfigs
                };
                ZapretConfigService.SaveCache(_cache);

                ProgressBarContainer.Visibility = Visibility.Collapsed;
                ProgressText.Visibility = Visibility.Collapsed;
                TimeRemainingText.Visibility = Visibility.Collapsed;
                LogContainer.Visibility = Visibility.Collapsed;
                StopIndeterminateAnimation();
                StatusPanel.Visibility = Visibility.Visible;
                SetStatus("LucideTriangleAlert", StatusWarning, "Идеальных конфигов нет",
                    $"Нашлось частично рабочих: {partialConfigs.Count}. Их можно использовать как запасной вариант. Лучшие:\n\n{TopConfigsText(partialConfigs)}\n\nЕсли что-то будет работать нестабильно, переключитесь на другой.");

                SecondaryBtn.Content = "Закрыть";
                SetMainButton(PrimaryBtn, SecondaryBtn);
                PrimaryBtn.Content = "Выбрать конфиг";
                PrimaryBtn.Visibility = Visibility.Visible;
            }
            else
            {
                ProgressBarContainer.Visibility = Visibility.Collapsed;
                ProgressText.Visibility = Visibility.Collapsed;
                TimeRemainingText.Visibility = Visibility.Collapsed;
                LogContainer.Visibility = Visibility.Collapsed;
                StatusPanel.Visibility = Visibility.Visible;
                StopIndeterminateAnimation();
                SetStatus("LucideCircleAlert", StatusError, "Рабочих конфигов не нашлось",
                    "Возможно, у вашей сети особые ограничения. Попробуйте повторить проверку позже.");

                SecondaryBtn.Content = "Закрыть";
                SetMainButton(PrimaryBtn, SecondaryBtn);
                PrimaryBtn.Content = "Повторить тест";
                PrimaryBtn.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            ProgressBarContainer.Visibility = Visibility.Collapsed;
            ProgressText.Visibility = Visibility.Collapsed;
            TimeRemainingText.Visibility = Visibility.Collapsed;
            LogContainer.Visibility = Visibility.Collapsed;
            StatusPanel.Visibility = Visibility.Visible;
            StopIndeterminateAnimation();
            SetStatus("LucideCircleAlert", StatusError, "Проверка прервалась", ex.Message);

            SecondaryBtn.Content = "Закрыть";
            SetMainButton(PrimaryBtn, SecondaryBtn);
            PrimaryBtn.Content = "Повторить тест";
            PrimaryBtn.Visibility = Visibility.Visible;
        }

        _isTesting = false;
    }

    private async void SecondaryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SecondaryBtn.Content?.ToString() == "Назад к списку")
        {
            ShowConfigList();
            return;
        }
        else if (SecondaryBtn.Content?.ToString() == "Начать проверку")
        {
            await StartTestingAsync();
            return;
        }
        else if (SecondaryBtn.Content?.ToString() == "Применить")
        {
            var configToApply = !string.IsNullOrEmpty(_selectedConfig) ? _selectedConfig : _cache?.CurrentConfig;
            if (_cache != null && !string.IsNullOrEmpty(configToApply))
            {
                if (NetFix.Services.ThemeService.IsLight) ApplyConfigProgress.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "BrushPrimaryFill");
                    ApplyConfigProgress.Visibility = Visibility.Visible;

                SecondaryBtn.IsEnabled = false;
                PrimaryBtn.IsEnabled = false;
                var originalContent = SecondaryBtn.Content;
                SecondaryBtn.Content = "Применение...";

                bool success = await ZapretConfigService.ApplyConfigAsync(_zapretPath, configToApply);

                SecondaryBtn.IsEnabled = true;
                PrimaryBtn.IsEnabled = true;
                SecondaryBtn.Content = originalContent;

                ApplyConfigProgress.Visibility = Visibility.Collapsed;

                if (success)
                {
                    var oldConfigName = _cache.CurrentConfig;
                    _cache.CurrentConfig = configToApply;
                    ZapretConfigService.SaveCache(_cache);
                    ConfigWasApplied = true;

                    SecondaryBtn.Content = "Применено";

                    await AnimateConfigActivationAsync(oldConfigName, configToApply);
                    Close();
                }
                else
                {
                    bool isModConfig = _cache is not null && (
                        _cache.ValidConfigs?.Any(c => c.Name == configToApply && c.IsFromMod) == true ||
                        _cache.PartialConfigs?.Any(c => c.Name == configToApply && c.IsFromMod) == true);

                    StatusPanel.Visibility = Visibility.Visible;
                    HideListMode();
                    CloseTestPanel(animate: true);
                    SetStatus("LucideCircleAlert", StatusError, "Не удалось применить конфиг", isModConfig
                        ? "Похоже, в моде ошибка или он не подходит как стратегия. Проверьте strategy.bat в редакторе модов и что NetFix запущен от администратора. Подробности - в журнале работы."
                        : "Проверьте, что NetFix запущен от администратора и Zapret установлен в C:\\Zapret. Подробности - в журнале работы.");

                    SecondaryBtn.Content = "Закрыть";
                    SetLoneCancelButton();
                    PrimaryBtn.Visibility = Visibility.Collapsed;
                }
            }
            return;
        }
        else if (SecondaryBtn.Content?.ToString() == "Выбрать конфиг")
        {
            ShowConfigList();
            return;
        }
        else
        {
            _isTesting = false;

            if (_testProcess != null && !_testProcess.HasExited)
            {
                try
                {
                    ForceKillProcessTree(_testProcess.Id);
                    _testProcess.Dispose();
                }
                catch { }
            }

            try
            {
                var processes = ZapretServiceController.GetWinwsProcesses();
                foreach (var proc in processes)
                {
                    try
                    {
                        ForceKillProcessTree(proc.Id);
                        proc.Dispose();
                    }
                    catch { }
                }

                ZapretConfigService.StopRunningTests();
            }
            catch { }

            Close();
        }
    }

    private async void PrimaryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PrimaryBtn.Content?.ToString() == "Отмена")
        {
            if (_introFromList && _cache?.HasAnyConfigs == true)
            {
                _introFromList = false;
                StatusPanel.Visibility = Visibility.Collapsed;
                ShowConfigList();
                return;
            }
            Close();
            return;
        }

        if (ListModeHost.Visibility == Visibility.Visible && _cache != null && (!string.IsNullOrEmpty(_selectedConfig) || !string.IsNullOrEmpty(_cache.CurrentConfig)))
        {
            await TestCurrentConfigAsync();
        }
        else
        {
            if (StatusPanel.Visibility == Visibility.Visible && PrimaryBtn.Content?.ToString() == "Выбрать конфиг")
            {
                ShowConfigList();
            }
            else
            {
                await StartTestingAsync();
            }
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ShowConfigEditDialog(ZapretConfig config, Action? onClosed = null)
    {
        var overlay = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Scrim(0x99)),
            CornerRadius = new CornerRadius(11),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch
        };

        var dialog = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e)),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BrushPopupBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(24, 20, 24, 20),
            Width = 420,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        var stack = new StackPanel();

        var titleBlock = new TextBlock
        {
            Text = "Редактировать конфиг",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = NetFix.Services.ThemeService.WhiteBrush,
            Margin = new Thickness(0, 0, 0, 12)
        };
        stack.Children.Add(titleBlock);

        var messageBlock = new TextBlock
        {
            Text = $"Изменение локального названия для \u00ab{config.Name}\u00bb.",
            FontSize = 13,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16)
        };
        stack.Children.Add(messageBlock);

        var textBox = new System.Windows.Controls.TextBox
        {
            Style = (Style)FindResource("NfTextBox"),
            Text = config.DisplayName,
            Margin = new Thickness(0, 0, 0, 20)
        };

        stack.Children.Add(textBox);

        var btnPanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        void CloseDialog()
        {
            if (!overlay.IsHitTestVisible) return;
            DismissOverlay(overlay);
            onClosed?.Invoke();
        }

        void SaveAndClose()
        {
            var newName = textBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(newName) || newName == config.Name)
            {
                config.CustomName = null;
            }
            else
            {
                config.CustomName = newName;
            }

            if (_cache is not null)
                ZapretConfigService.SaveCache(_cache);
            CloseDialog();
            ShowConfigList(animateEntrance: false);
        }

        textBox.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                SaveAndClose();
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                e.Handled = true;
                CloseDialog();
            }
        };

        var saveBtn = new System.Windows.Controls.Button
        {
            Content = "Сохранить",
            Style = (Style)FindResource("PillButton"),
            MinWidth = 112,
            Margin = new Thickness(0, 0, 8, 0)
        };
        saveBtn.Click += (_, _) => SaveAndClose();

        var cancelBtn = new System.Windows.Controls.Button
        {
            Content = "Отмена",
            Style = (Style)FindResource("OutlinePillButton"),
            MinWidth = 96
        };
        cancelBtn.Click += (_, _) => CloseDialog();

        System.Windows.Controls.Button? resetBtn = null;
        if (!string.IsNullOrWhiteSpace(config.CustomName))
        {
            resetBtn = new System.Windows.Controls.Button
            {
                Content = "Сбросить к исходному имени",
                Style = (Style)FindResource("TextLinkButton"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0)
            };
            resetBtn.Click += (_, _) =>
            {
                config.CustomName = null;
                if (_cache is not null)
                    ZapretConfigService.SaveCache(_cache);
                CloseDialog();
                ShowConfigList(animateEntrance: false);
            };
        }

        btnPanel.Children.Add(saveBtn);
        btnPanel.Children.Add(cancelBtn);
        stack.Children.Add(btnPanel);
        if (resetBtn is not null) stack.Children.Add(resetBtn);
        dialog.Child = stack;
        Controls.CardGlow.Attach(dialog, this, Controls.CardGlow.SurfacePeak);
        overlay.Child = dialog;

        overlay.MouseLeftButtonDown += (_, e) => { if (e.Source == overlay) CloseDialog(); };

        RootGrid.Children.Add(overlay);
        Grid.SetRowSpan(overlay, 4);
        Grid.SetColumnSpan(overlay, 2);
        overlay.Opacity = 0;
        overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        RevealDialog(dialog);

        textBox.Loaded += (_, _) =>
        {
            textBox.Focus();
            textBox.Select(textBox.Text.Length, 0);
        };
        textBox.GotKeyboardFocus += (_, _) =>
        {
            textBox.Select(textBox.Text.Length, 0);
        };
    }

    private void ShowConfigConfirmDelete(string configName, Action onConfirmed, Action? onClosed = null)
    {
        var overlay = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Scrim(0x99)),
            CornerRadius = new CornerRadius(11),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch
        };

        var dialog = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e)),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BrushPopupBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(24, 20, 24, 20),
            Width = 420,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        var stack = new StackPanel();

        var titleBlock = new TextBlock
        {
            Text = "Удалить конфиг?",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = NetFix.Services.ThemeService.WhiteBrush,
            Margin = new Thickness(0, 0, 0, 12)
        };
        stack.Children.Add(titleBlock);

        var messageBlock = new TextBlock
        {
            Text = $"Конфиг \u00ab{configName}\u00bb будет удалён из списка. Вернуть можно только повторным тестированием.",
            FontSize = 13,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 20)
        };
        stack.Children.Add(messageBlock);

        var btnPanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        void CloseDialog()
        {
            if (!overlay.IsHitTestVisible) return;
            DismissOverlay(overlay);
            onClosed?.Invoke();
        }

        var cancelBtn = new System.Windows.Controls.Button
        {
            Content = "Отмена",
            Style = (Style)FindResource("OutlinePillButton"),
            MinWidth = 96
        };
        cancelBtn.Click += (_, _) => CloseDialog();

        var confirmBtn = new System.Windows.Controls.Button
        {
            Content = "Удалить",
            Style = (Style)FindResource("PillButton"),
            MinWidth = 112,
            Margin = new Thickness(0, 0, 8, 0)
        };
        confirmBtn.Click += (_, _) => { CloseDialog(); onConfirmed(); };

        overlay.MouseLeftButtonDown += (_, e) => { if (e.Source == overlay) CloseDialog(); };

        btnPanel.Children.Add(confirmBtn);
        btnPanel.Children.Add(cancelBtn);
        stack.Children.Add(btnPanel);
        dialog.Child = stack;
        Controls.CardGlow.Attach(dialog, this, Controls.CardGlow.SurfacePeak);
        overlay.Child = dialog;

        RootGrid.Children.Add(overlay);
        Grid.SetRowSpan(overlay, 4);
        Grid.SetColumnSpan(overlay, 2);
        overlay.Opacity = 0;
        overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        RevealDialog(dialog);
    }

    private static void RevealDialog(FrameworkElement dialog)
    {
        SoundService.Play(UiSound.PanelOpen);
        PlayEnter(dialog, 8, 0.2);
    }

    private void DismissOverlay(UIElement overlay)
    {
        overlay.IsHitTestVisible = false;
        SoundService.Play(UiSound.PanelClose);
        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.12)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => RootGrid.Children.Remove(overlay);
        overlay.BeginAnimation(OpacityProperty, fade);
    }

    private void StopIndeterminateAnimation()
    {
        ProgressBarContainer.Visibility = Visibility.Collapsed;
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

}
