using System.Windows;
using System.Windows.Media;
using NetFix.Services;

using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;

namespace NetFix;

public partial class MainWindow
{
    private void ZapretBranch1Card_Click(object s, RoutedEventArgs e) => RequestZapretGeneration(ZapretPaths.GenerationV1);

    private void ZapretBranch2Card_Click(object s, RoutedEventArgs e) => RequestZapretGeneration(ZapretPaths.GenerationV2);

    private static readonly SolidColorBrush BranchActiveFill = CreateBranchBrush(Color.FromRgb(0x26, 0x26, 0x26), NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26));
    private static readonly SolidColorBrush BranchActiveBadgeFill = CreateBranchBrush(Color.FromRgb(0xF4, 0xF4, 0xF5), Color.FromRgb(0xDC, 0xE7, 0xFD));
    private static readonly SolidColorBrush BranchBadgeDarkText = CreateBranchBrush(Color.FromRgb(0x16, 0x16, 0x16), Color.FromRgb(0x1D, 0x4E, 0xD8));
    private static readonly SolidColorBrush BranchIconIdle = CreateBranchBrush(Color.FromRgb(0xA1, 0xA1, 0xAA), NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush BranchIconActive = CreateBranchBrush(Color.FromRgb(0xF4, 0xF4, 0xF5), Color.FromRgb(0x1D, 0x4E, 0xD8));
    private static readonly SolidColorBrush BranchActiveBorder = CreateBranchBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF), Color.FromRgb(0x9D, 0xB6, 0xF2));

    private static SolidColorBrush CreateBranchBrush(Color dark, Color light)
    {
        var brush = new SolidColorBrush(NetFix.Services.ThemeService.IsLight ? light : dark);
        brush.Freeze();
        return brush;
    }

    private void RefreshZapretBranchCards()
    {
        bool v2Active = ZapretPaths.Active == ZapretPaths.GenerationV2;
        ApplyBranchCard(ZapretBranch1Card, ZapretBranch1Badge, ZapretBranch1BadgeText, ZapretBranch1Check, ZapretBranch1Icon, ZapretBranch1Sub,
            !v2Active, ZapretPaths.IsInstalled(ZapretPaths.GenerationV1), "старый, без новых стратегий");
        ApplyBranchCard(ZapretBranch2Card, ZapretBranch2Badge, ZapretBranch2BadgeText, ZapretBranch2Check, ZapretBranch2Icon, ZapretBranch2Sub,
            v2Active, ZapretPaths.IsInstalled(ZapretPaths.GenerationV2), "новый, с новыми стратегиями");
    }

    private void ApplyBranchCard(System.Windows.Controls.Button card, System.Windows.Controls.Border badge,
        System.Windows.Controls.TextBlock badgeText, FrameworkElement check, System.Windows.Shapes.Path icon,
        System.Windows.Controls.TextBlock sub, bool active, bool installed, string description)
    {
        card.Background = active ? BranchActiveFill : (System.Windows.Media.Brush)FindResource("BrushBackground");
        card.BorderBrush = active ? BranchActiveBorder : (System.Windows.Media.Brush)FindResource("BrushBorder");
        card.IsHitTestVisible = !active;
        icon.Stroke = active ? BranchIconActive : BranchIconIdle;
        check.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (check is System.Windows.Controls.Viewbox { Child: System.Windows.Shapes.Path checkPath }) checkPath.Stroke = BranchBadgeDarkText;
        badgeText.Text = active ? "Используется" : installed ? "Переключить" : "Установить";
        badgeText.Foreground = active ? BranchBadgeDarkText : (System.Windows.Media.Brush)FindResource("BrushTextPrimary");
        badge.Background = active ? BranchActiveBadgeFill : Brushes.Transparent;
        badge.BorderBrush = active ? Brushes.Transparent : (System.Windows.Media.Brush)FindResource("BrushBorder");
        sub.Text = installed ? description : "не установлен";
    }

    private void RequestZapretGeneration(int target)
    {
        if (target == ZapretPaths.Active || _backupOperationRunning || _isInstalling) return;

        bool installed = ZapretPaths.IsInstalled(target);
        string name = target == ZapretPaths.GenerationV2 ? "Zapret 2" : "Zapret 1";
        string other = target == ZapretPaths.GenerationV2 ? "Zapret 1" : "Zapret 2";
        string text = installed
            ? $"Zapret будет остановлен, службу перенастрою на {name}. Если для {name} уже выбрана стратегия, Zapret запустится снова, если нет, NetFix предложит её подобрать. Списки, моды и настройки каждой версии хранятся отдельно."
            : $"{name} не установлен. Скачаю последнюю версию в {ZapretPaths.RootFor(target)} (если GitHub недоступен, поставлю встроенную копию), {other} не затрону, и переключусь на неё.";

        ShowBackupConfirmDialog(
            installed ? $"Переключиться на {name}?" : $"Установить {name}?",
            text,
            installed ? "Переключить" : "Установить", BackupAccentBlue,
            () =>
            {
                UiLog($"Zapret: запрошено переключение на {name}");
                _ = SwitchGenerationAndOfferStrategyAsync(target, name);
            });
    }

    private async Task SwitchGenerationAndOfferStrategyAsync(int target, string name)
    {
        await RunBackupOperationAsync($"Переключение на {name}", showOnMainScreen: true,
            log => SwitchToGenerationAsync(target, log));
        if (ZapretPaths.Active != target || !string.IsNullOrEmpty(ZapretConfigService.LoadCache()?.CurrentConfig)) return;

        AppendLog($"Для {name} ещё не выбрана стратегия. Нажмите «Включить» на главной или «Сервисы» → «Проверить все стратегии».", "warn");
        ShowDialogCard(
            $"Подобрать стратегию для {name}?",
            $"У {name} свои стратегии, для него ещё ничего не выбрано. NetFix проверит стратегии и включит ту, с которой всё открывается. Это займёт несколько минут.",
            "LucideZap",
            DialogTone.Normal,
            "Подобрать",
            ShowZapretWizard);
    }

    private async void OfferZapret2ToUpgradedUsers()
    {
        try
        {
            if (_settings.Zapret2OfferShown) return;
            _settings.Zapret2OfferShown = true;
            SettingsService.Save(_settings);
            if (ZapretPaths.Active == ZapretPaths.GenerationV2) return;
            await Task.Delay(TimeSpan.FromSeconds(4));
            if (_isInstalling || _backupOperationRunning || ZapretPaths.Active == ZapretPaths.GenerationV2) return;
            ShowZapret2Offer();
        }
        catch (Exception ex)
        {
            UiLog($"Предложение Zapret 2 не показано: {ex.Message}");
        }
    }

    private void ShowZapret2Offer()
    {

        ShowDialogCard(
            "Вышел Zapret 2",
            "Это новая версия Zapret: новые стратегии и отдельная настройка для YouTube. Если сейчас что-то не открывается, попробуйте его. Zapret 1 останется, вернуться можно в настройках → «Zapret».",
            "LucideZap",
            DialogTone.Normal,
            ZapretPaths.IsInstalled(ZapretPaths.GenerationV2) ? "Переключить" : "Установить",
            () => _ = SwitchGenerationAndOfferStrategyAsync(ZapretPaths.GenerationV2, "Zapret 2"),
            secondaryText: "Отмена");
    }

    private static async Task<bool> SwitchToGenerationAsync(int target, Action<string> log)
    {
        if (!ZapretPaths.IsInstalled(target))
        {
            log("Загружаю список версий");
            var releases = await ZapretVersionService.GetAvailableAsync(forceRefresh: true, generation: target);
            var latest = releases.Releases.FirstOrDefault(r => !r.IsEmbedded) ?? releases.Releases.FirstOrDefault();
            if (latest is null)
            {
                log(releases.Warning ?? "Версии не найдены");
                return false;
            }
            if (!await ZapretVersionService.InstallAsync(latest, pinVersion: false, log, target))
                return false;
        }

        if (!await ZapretSwitchService.SwitchAsync(target, log))
        {
            log(ZapretSwitchService.LastError ?? "Переключение не удалось");
            return false;
        }
        return true;
    }
}
