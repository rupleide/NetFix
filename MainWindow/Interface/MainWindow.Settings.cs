using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;

namespace NetFix;

public partial class MainWindow
{
    private bool _settingsOpening;
    private bool _settingsCloseQueued;
    private bool _aboutMoreExpanded;

    private void OpenSettings() => AnimateSettings(true);

    private void CloseSettings() => AnimateSettings(false);

    private void AnimateSettings(bool open)
    {
        if (!open && _settingsOpening)
        {
            _settingsCloseQueued = true;
            return;
        }
        if (open)
            _settingsCloseQueued = false;
        if (_settingsOpen == open && (open ? SettingsLayer.Visibility == Visibility.Visible : SettingsLayer.Visibility != Visibility.Visible))
            return;
        _settingsOpen = open;
        UpdateDiscordSection();
        SoundService.Play(open ? UiSound.PanelOpen : UiSound.PanelClose);

        if (open)
        {
            SettingsLayer.Visibility = Visibility.Visible;
            ApplyGlowToCards(SettingsPanel, PanelGlowPeak);
            ShowResetConfirm(false);
            UpdateSettingsAboutTexts();
            MoveSegmentThumb(FixModeSegmentThumb, FixModeSegmentThumbShift, _settings.Mode == FixMode.Fast ? 0 : 1);
            StartDonateHeartbeat();
        }

        double target = open ? 0 : ServicesPanelWidth;
        double remaining = Math.Clamp(Math.Abs(target - SettingsTrans.X) / ServicesPanelWidth, 0, 1);
        var duration = PanelSlideDuration(open, remaining);

        SettingsPanel.CacheMode ??= new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = true };
        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(duration), open ? PanelOpenSpline : PanelCloseSpline));
        _settingsOpening = open;
        slide.Completed += (_, _) =>
        {
            SettingsPanel.CacheMode = null;
            if (_settingsOpen)
            {
                _settingsOpening = false;
                if (_settingsCloseQueued)
                {
                    _settingsCloseQueued = false;
                    AnimateSettings(false);
                }
                return;
            }
            SettingsLayer.Visibility = Visibility.Collapsed;
            StopDonateHeartbeat();
            SettingsScroll.ScrollToTop();
            _aboutMoreExpanded = false;
            AnimateExpander(AboutMorePanel, false, animate: false);
            AboutMoreChevronTurn.BeginAnimation(RotateTransform.AngleProperty, null);
            AboutMoreChevronTurn.Angle = 0;
        };
        SettingsTrans.BeginAnimation(TranslateTransform.XProperty, slide);
        SettingsBackdrop.BeginAnimation(OpacityProperty, CreatePanelDim(open));
    }

    private void UpdateFixModeVisual(FixMode mode)
    {
        MoveSegmentThumb(FixModeSegmentThumb, FixModeSegmentThumbShift, mode == FixMode.Fast ? 0 : 1);
        FixModeHintText.Text = mode == FixMode.Fast
            ? "Быстро - только запуск Zapret и TgWsProxy"
            : "Полностью - старый режим, больше не поддерживается";
    }

    private void FixModeSegment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        HideSegmentHover(btn);

        if (tag != "Full") SelectFixMode(FixMode.Fast);
        else if (_settings.Mode != FixMode.Full) ShowFullModeWarning();
    }

    private void ShowFullModeWarning() =>
        ShowDialogCard(
            "Включить «Полностью»?",
            "Этот режим остался от старых версий и больше не поддерживается. В нём есть ошибки, и он многое не учитывает из того, что NetFix умеет сейчас.\n\nДля обычной работы оставьте «Быстро»: он запускает Zapret и TgWsProxy за несколько секунд.",
            "LucideTriangleAlert",
            DialogTone.Warning,
            "Включить",
            () =>
            {
                _settings.FullModeConfirmed = true;
                SelectFixMode(FixMode.Full);
            });

    private void UpdateSettingsAboutTexts()
    {
        SettingsAppVersionText.Text = $"NetFix {AppVersion.Current}";
        string? zapretVersion = GetInstalledZapretVersion(_settings.ZapretPath);
        SettingsZapretVersionText.Text = string.IsNullOrEmpty(zapretVersion)
            ? "Zapret не установлен"
            : $"Установлен Zapret {zapretVersion}";
        RefreshZapretBranchCards();
    }

    private void ZapretBootCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.SkipZapretOnBoot = ZapretBootCB.IsChecked != true;
        SettingsService.Save(_settings);
        _ = ApplyZapretBootStartAsync();
    }

    private async Task ApplyZapretBootStartAsync()
    {
        try
        {
            await ZapretServiceController.ApplyBootStartAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось изменить автозапуск службы Zapret: {ex.Message}", "error");
        }
    }

    private void ShowResetConfirm(bool show)
    {
        ResetSettingsRow.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ResetConfirmRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResetSettingsRow_Click(object sender, RoutedEventArgs e) => ShowResetConfirm(true);

    private void ResetCancel_Click(object sender, RoutedEventArgs e) => ShowResetConfirm(false);

    private void UpdateThemeButtons()
    {
        if (ThemeChoicePanel.Children.Count == 0)
        {
            AddThemeChoice(ThemeService.Dark, DarkThemeHint, 0);
            AddThemeChoice(ThemeService.Light, LightThemeHint, 2);
        }
        SelectCurrentThemeChoice();
    }

    private void AddThemeChoice(string theme, string hint, int column)
    {
        bool light = theme == ThemeService.Light;
        var preview = light
            ? OnboardThemePreview(System.Windows.Media.Color.FromRgb(0xF4, 0xF4, 0xF5), System.Windows.Media.Color.FromRgb(0x27, 0x27, 0x2A), false)
            : OnboardThemePreview(System.Windows.Media.Color.FromRgb(0x14, 0x14, 0x14), System.Windows.Media.Color.FromRgb(0xF4, 0xF4, 0xF5), false);
        preview.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;

        var content = new StackPanel();
        content.Children.Add(preview);
        content.Children.Add(new TextBlock
        {
            Text = light ? "Светлая" : "Тёмная",
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontText"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("BrushTextPrimary"),
            Margin = new Thickness(0, 8, 0, 0)
        });
        content.Children.Add(new TextBlock
        {
            Text = hint,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontText"),
            FontSize = 12.5,
            Foreground = (Brush)FindResource("BrushTextSecondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });

        var check = new Viewbox
        {
            Width = 13,
            Height = 13,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new System.Windows.Shapes.Path
            {
                Data = (Geometry)FindResource("LucideCircleCheck"),
                Width = 24,
                Height = 24,
                Stroke = BranchBadgeDarkText,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            }
        };
        var badgeText = new TextBlock
        {
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontText"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var badgeRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        badgeRow.Children.Add(check);
        badgeRow.Children.Add(badgeText);
        var badge = new Border
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(9, 2, 9, 2),
            BorderThickness = new Thickness(1),
            Child = badgeRow
        };
        content.Children.Add(badge);

        var card = new System.Windows.Controls.Button
        {
            Style = (Style)FindResource("BranchCardButton"),
            Padding = new Thickness(10, 12, 10, 12),
            Tag = theme,
            Content = content
        };
        card.Resources["ThemeCardCheck"] = check;
        card.Resources["ThemeCardBadge"] = badge;
        card.Resources["ThemeCardBadgeText"] = badgeText;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(card, true);
        System.Windows.Automation.AutomationProperties.SetName(card, light ? "Светлая" : "Тёмная");
        card.Click += (_, _) => RequestThemeChange(theme);
        Grid.SetColumn(card, column);
        ThemeChoicePanel.Children.Add(card);
    }

    private string CurrentThemeChoice => ThemeService.Resolve(_settings.Theme);

    private void SelectCurrentThemeChoice()
    {
        foreach (var card in ThemeChoicePanel.Children.OfType<System.Windows.Controls.Button>())
        {
            bool active = Equals(card.Tag, CurrentThemeChoice);
            var check = (FrameworkElement)card.Resources["ThemeCardCheck"];
            var badge = (Border)card.Resources["ThemeCardBadge"];
            var badgeText = (TextBlock)card.Resources["ThemeCardBadgeText"];
            card.Background = active ? BranchActiveFill : (Brush)FindResource("BrushBackground");
            card.BorderBrush = active ? BranchActiveBorder : (Brush)FindResource("BrushBorder");
            card.IsHitTestVisible = !active;
            check.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            badgeText.Text = active ? "Используется" : "Переключить";
            badgeText.Foreground = active ? BranchBadgeDarkText : (Brush)FindResource("BrushTextPrimary");
            badge.Background = active ? BranchActiveBadgeFill : System.Windows.Media.Brushes.Transparent;
            badge.BorderBrush = active ? System.Windows.Media.Brushes.Transparent : (Brush)FindResource("BrushBorder");
        }
    }

    private void RequestThemeChange(string theme)
    {
        if (theme == CurrentThemeChoice) return;
        Dispatcher.BeginInvoke(SelectCurrentThemeChoice);
        ShowDialogCard("Сменить тему", "NetFix перезапустится, чтобы оформление применилось целиком.", "LucidePalette", DialogTone.Normal, "Перезапустить",
            () =>
            {
                _settings.Theme = theme;
                SettingsService.Save(_settings);
                RestartApp();
            });
    }

    private void RestartApp()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "--restarted") { UseShellExecute = true });
        ExitApp();
    }

    private static readonly string[] HomeBackgrounds = ["Globe", "Cube", "Heart", "Skull", "Knot"];

    private int HomeBackgroundIndex => Math.Max(0, Array.IndexOf(HomeBackgrounds, _settings.HomeBackground));

    private void UpdateHomeBackgroundSegment() =>
        MoveSegmentThumb(BackgroundSegmentThumb, BackgroundSegmentThumbShift, HomeBackgroundIndex);

    private void HomeBackground_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } button || !int.TryParse(tag, out int index)) return;
        HideSegmentHover(button);
        var choice = HomeBackgrounds[index];
        if (choice == _settings.HomeBackground) return;
        _settings.HomeBackground = choice;
        SettingsService.Save(_settings);
        UpdateHomeBackgroundSegment();
        ApplyHomeBackground();
    }

    private void ApplyHomeBackground()
    {
        bool shaped = Enum.TryParse(HomeBackgrounds[HomeBackgroundIndex], out Controls.AsciiShape shape);
        if (shaped) HomeShape.Shape = shape;
        GlobeSlot.Visibility = shaped ? Visibility.Collapsed : Visibility.Visible;
        ShapeSlot.Visibility = shaped ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(UpdateGlobePlacement, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private Controls.MouseTrailLayer? _mouseTrail;

    private void MouseTrailCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.MouseTrail = MouseTrailCB.IsChecked == true;
        SettingsService.Save(_settings);
        ApplyMouseTrail();
    }

    private void ApplyMouseTrail()
    {
        bool enabled = _settings.MouseTrail && !_settings.MaxPerformance;
        if (_mouseTrail is null)
        {
            if (!enabled) return;
            _mouseTrail = new Controls.MouseTrailLayer { Visibility = Visibility.Collapsed };
            System.Windows.Controls.Grid.SetRowSpan(_mouseTrail, MainGrid.RowDefinitions.Count);
            System.Windows.Controls.Panel.SetZIndex(_mouseTrail, 2000);
            MainGrid.Children.Add(_mouseTrail);
        }
        _mouseTrail.Active = enabled;
    }

    private void ExitAppRow_Click(object sender, RoutedEventArgs e) => ExitApp();

    private void SetStartMinimizedVisible(bool visible, bool animate) =>
        AnimateExpander(StartMinimizedSub, visible, animate);

    private void AboutMoreBtn_Click(object sender, RoutedEventArgs e)
    {
        _aboutMoreExpanded = !_aboutMoreExpanded;
        bool expand = _aboutMoreExpanded;
        AnimateExpander(AboutMorePanel, expand, animate: true);
        var turn = new DoubleAnimationUsingKeyFrames();
        turn.KeyFrames.Add(new SplineDoubleKeyFrame(expand ? 180 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
        AboutMoreChevronTurn.BeginAnimation(RotateTransform.AngleProperty, turn);
    }

    private static void AnimateExpander(FrameworkElement panel, bool expand, bool animate)
    {
        panel.BeginAnimation(HeightProperty, null);
        panel.BeginAnimation(OpacityProperty, null);
        panel.Tag = expand;
        if (animate) SoundService.Play(expand ? UiSound.Expand : UiSound.Collapse);

        if (!animate)
        {
            panel.Height = double.NaN;
            panel.Opacity = expand ? 1 : 0;
            panel.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        double from = panel.Visibility == Visibility.Visible ? panel.ActualHeight : 0;
        double target = 0;
        if (expand)
        {
            double width = panel.Parent is FrameworkElement parent ? parent.ActualWidth : panel.ActualWidth;
            panel.Height = double.NaN;
            panel.Visibility = Visibility.Visible;
            panel.Measure(new System.Windows.Size(Math.Max(1, width), double.PositiveInfinity));
            target = panel.DesiredSize.Height - panel.Margin.Top - panel.Margin.Bottom;
        }
        panel.Visibility = Visibility.Visible;
        panel.Height = from;

        var duration = TimeSpan.FromSeconds(expand ? 0.32 : 0.24);
        var grow = new DoubleAnimationUsingKeyFrames();
        grow.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(duration), expand ? PanelOpenSpline : PanelCloseSpline));
        grow.Completed += (_, _) =>
        {
            if (panel.Tag is not bool state || state != expand) return;
            panel.BeginAnimation(HeightProperty, null);
            panel.Height = double.NaN;
            if (!expand)
                panel.Visibility = Visibility.Collapsed;
        };
        panel.BeginAnimation(HeightProperty, grow);
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(expand ? 1 : 0, duration));
    }

    private void StartDonateHeartbeat()
    {
        var beat = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(1.6),
            RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1
        };
        Timeline.SetDesiredFrameRate(beat, 60);
        beat.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.12)), new SineEase { EasingMode = EasingMode.EaseOut }));
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.26)), new SineEase { EasingMode = EasingMode.EaseIn }));
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(1.12, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.38)), new SineEase { EasingMode = EasingMode.EaseOut }));
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.56)), new SineEase { EasingMode = EasingMode.EaseIn }));
        beat.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.6))));
        DonateHeartScale.BeginAnimation(ScaleTransform.ScaleXProperty, beat);
        DonateHeartScale.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
    }

    private void StopDonateHeartbeat()
    {
        DonateHeartScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        DonateHeartScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private string? _appUpdateUrl;
    private bool _appUpdateBusy;

    private async void SettingsUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_appUpdateBusy) return;
        try
        {
            if (_appUpdateUrl is null)
                await CheckAppUpdateInlineAsync();
            else
                await InstallAppUpdateInlineAsync(_appUpdateUrl);
        }
        catch (Exception ex)
        {
            AppendLog($"Проверка обновлений NetFix: {ex.Message}", "error");
            SetAppUpdateState("Не удалось проверить", ErrorNoteBrush, "LucideCircleAlert", "Повторить");
        }
        finally
        {
            _appUpdateBusy = false;
            SettingsUpdateBtn.IsHitTestVisible = true;
        }
    }

    private static readonly SolidColorBrush ErrorNoteBrush = CreateFrozenBrush(0xef, 0x44, 0x44);

    private async Task CheckAppUpdateInlineAsync()
    {
        _appUpdateBusy = true;
        SettingsUpdateBtn.IsHitTestVisible = false;
        SettingsUpdateBtnText.Text = "Проверяю…";
        SettingsAppUpdateNote.Visibility = Visibility.Collapsed;

        const int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var (hasUpdate, newVersion, downloadUrl, error) = await UpdateService.CheckAsync(useWebFallback: attempt == maxAttempts);
            if (string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(newVersion))
            {
                if (hasUpdate && !string.IsNullOrEmpty(downloadUrl))
                {
                    _appUpdateUrl = downloadUrl;
                    SetAppUpdateState($"Доступна {newVersion}", ExtraStatusUpdateBrush, "LucideCircleArrowDown", "Обновить");
                }
                else
                {
                    SetAppUpdateState("Последняя версия", null, "LucideCircleCheck", "Проверить");
                }
                return;
            }
            if (attempt < maxAttempts)
                await Task.Delay(1500);
        }

        SetAppUpdateState("Нет связи с GitHub", ErrorNoteBrush, "LucideCircleAlert", "Повторить");
    }

    private async Task InstallAppUpdateInlineAsync(string url)
    {
        _appUpdateBusy = true;
        SettingsUpdateBtn.IsHitTestVisible = false;
        SettingsUpdateBtnText.Text = "Скачиваю…";
        try
        {
            await UpdateService.DownloadAndInstallAsync(url, progress =>
                Dispatcher.BeginInvoke(() => SettingsUpdateBtnText.Text = $"Скачиваю… {progress}%"));
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось скачать обновление NetFix: {ex.Message}", "error");
            SetAppUpdateState("Не удалось скачать", ErrorNoteBrush, "LucideCircleAlert", "Обновить");
        }
    }

    private void ShowStartupUpdateResultInSettings(bool hasUpdate, string? newVersion, string? downloadUrl, string? error)
    {
        if (_appUpdateBusy || !string.IsNullOrEmpty(error) || string.IsNullOrEmpty(newVersion)) return;

        if (hasUpdate && !string.IsNullOrEmpty(downloadUrl))
        {
            _appUpdateUrl = downloadUrl;
            SetAppUpdateState($"Доступна {newVersion}", ExtraStatusUpdateBrush, "LucideCircleArrowDown", "Обновить");
        }
        else if (!hasUpdate)
        {
            SetAppUpdateState("Последняя версия", null, "LucideCircleCheck", "Проверить");
        }
    }

    private void SetAppUpdateState(string note, Brush? noteBrush, string iconKey, string buttonText)
    {
        SettingsAppUpdateNote.Text = note;
        SettingsAppUpdateNote.Foreground = noteBrush ?? (Brush)FindResource("BrushTextSecondary");
        SettingsAppUpdateNote.Visibility = Visibility.Visible;
        SettingsUpdateIcon.Data = (Geometry)FindResource(iconKey);
        SettingsUpdateIcon.Stroke = noteBrush ?? (Brush)FindResource("BrushTextSecondary");
        SettingsUpdateBtnText.Text = buttonText;
    }
}
