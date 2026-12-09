using System.Windows;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan YtimgCheckDelay = TimeSpan.FromSeconds(3);

    private async void CheckYoutubePreviewPin()
    {
        try
        {
            if (!_settings.ActiveHostsMods.Contains(YtimgPinService.ModFolderName)) return;
            await Task.Delay(YtimgCheckDelay);
            if (!ZapretServiceController.IsWinwsRunning()) return;

            var result = await Task.Run(() => YtimgPinService.EnsureWorkingAsync());
            UiLog($"YouTube превью: {result.State}, адрес {result.Address ?? "-"}, прежний {result.Previous ?? "-"}");
            switch (result.State)
            {
                case YtimgPinState.Replaced:
                    var mods = ModScanner.ScanAll(_settings.ActiveStrategyMods, _settings.ActiveListMods, _settings.ActiveHostsMods);
                    var (ok, error) = await Task.Run(() => ModActivator.ApplyHostsMods(mods.Where(m => m.Type == ModType.Hosts).ToList()));
                    AppendLog(ok
                        ? $"Превью YouTube: прежний адрес i.ytimg.com перестал работать, NetFix переключил его на {result.Address}"
                        : $"Превью YouTube: новый адрес не записался в hosts: {error}", ok ? "info" : "error");
                    break;
                case YtimgPinState.NothingWorks:
                    AppendLog(ZapretYoutubeWs.IsSupported(ZapretPaths.ActiveRoot)
                        ? "Превью YouTube: рабочий адрес i.ytimg.com не найден. Попробуйте другой режим: «Сервисы» → «Дополнительно» → «Загрузка видео YouTube»."
                        : "Превью YouTube: рабочий адрес i.ytimg.com не найден. Попробуйте другую стратегию: «Сервисы» → «Проверить все стратегии».", "warn");
                    break;
            }
        }
        catch (Exception ex)
        {
            UiLog($"YouTube превью: ошибка проверки: {ex.Message}");
        }
    }
}
