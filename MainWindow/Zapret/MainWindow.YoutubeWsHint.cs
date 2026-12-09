using System.Windows;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private const int YoutubeWsSecondHintStart = 3;
    private static readonly TimeSpan YoutubeWsHintDelay = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan ServicesPanelSettleDelay = TimeSpan.FromMilliseconds(350);

    private async void NoteZapretV2StartForYoutubeHint()
    {
        try
        {
            if (ZapretPaths.Active != ZapretPaths.GenerationV2 || _settings.YoutubeWsModeTouched) return;
            if (!ZapretYoutubeWs.IsSupported(GetZapretDirectoryPath())) return;

            _settings.ZapretV2SuccessfulStarts++;
            SettingsService.Save(_settings);
            AppendLog("YouTube не грузится? В Zapret 2 попробуйте другой режим YouTube WS: Сервисы → Дополнительно.", "info");

            int starts = _settings.ZapretV2SuccessfulStarts;
            if (starts != 1 && starts != YoutubeWsSecondHintStart) return;

            await Task.Delay(YoutubeWsHintDelay);
            ShowYoutubeWsHint(starts > 1);
        }
        catch (Exception ex)
        {
            AppendLog($"Подсказка про YouTube WS не показалась: {ex.Message}", "error");
        }
    }

    private void ShowYoutubeWsHint(bool repeated)
    {
        string message = repeated
            ? "Если YouTube всё ещё грузится через раз, дело часто не в конфиге, а в режиме YouTube WS. Переключите его в Сервисы → Дополнительно и обновите вкладку с видео."
            : "В Zapret 2 YouTube иногда не открывается даже с лучшим конфигом. Обычно помогает другой режим YouTube WS: попробуйте Disorder, потом Fake или Disorder 2. Настройка в Сервисы → Дополнительно.";

        ShowDialogCard(
            "YouTube не грузится?",
            message,
            "LucidePlay",
            DialogTone.Normal,
            "Открыть настройку",
            () => _ = OpenYoutubeWsSettingsAsync(),
            "Позже",
            linkText: "Больше не показывать",
            onLink: MarkYoutubeWsModeTouched);
    }

    private Task OpenYoutubeWsSettingsAsync() =>
        OpenServicesSubViewAsync(HeaderExtraFeaturesView, () => ExtraFeaturesBtn_Click(this, new RoutedEventArgs()));

    private Task OpenDnsSettingsAsync() =>
        OpenServicesSubViewAsync(HeaderDnsView, () => DnsMenuBtn_Click(this, new RoutedEventArgs()));

    private async Task OpenServicesSubViewAsync(UIElement header, Action open)
    {
        if (!_servicesOpen)
        {
            ServicesBtn_Click(this, new RoutedEventArgs());
            await Task.Delay(ServicesPanelSettleDelay);
        }
        if (header.Visibility != Visibility.Visible) open();
    }

    private void MarkYoutubeWsModeTouched()
    {
        if (_settings.YoutubeWsModeTouched) return;
        _settings.YoutubeWsModeTouched = true;
        SettingsService.Save(_settings);
    }
}
