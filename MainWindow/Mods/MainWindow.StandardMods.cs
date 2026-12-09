using System.Windows;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;

namespace NetFix;

public partial class MainWindow
{
    private bool _standardModsRestoring;

    private void ShowRestoreStandardModsDialog()
    {
        if (_standardModsRestoring) return;
        if (!StandardModsService.HasSources)
        {
            ShowNotification("Восстановление модов", "Ссылка на стандартный набор модов пока не указана. Переустановите NetFix, чтобы вернуть стандартные моды.", isError: false, isWarning: true);
            return;
        }

        ShowDialogCard(
            "Восстановить стандартные моды?",
            "Скачаю стандартный набор модов с Яндекс Диска, а если не получится, с Google Диска. Стандартные моды заменятся исходными, ваши моды и включённые переключатели останутся.",
            "LucideRotateCcw",
            DialogTone.Normal,
            "Восстановить",
            () => _ = RestoreStandardModsAsync(),
            secondaryText: "Отмена");
    }

    private async Task RestoreStandardModsAsync()
    {
        _standardModsRestoring = true;
        try
        {
            AppendLog("Моды: скачиваю стандартный набор…");
            int lastPercent = -1;
            var progress = new Progress<double>(value =>
            {
                int percent = (int)(value * 100);
                if (percent / 25 == lastPercent / 25) return;
                lastPercent = percent;
                AppendLog($"Моды: скачано {percent}%", activityOnly: true);
            });
            int count = await StandardModsService.RestoreAsync(progress, CancellationToken.None);

            RefreshMods();
            var hostsMods = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
            var listMods = _allMods.Where(m => m.Type == ModType.List).ToList();
            var (hostsOk, hostsError) = await Task.Run(() => ModActivator.ApplyHostsMods(hostsMods));
            var (listsOk, listsError) = await Task.Run(() => ModActivator.ApplyListModsToAll(listMods));
            if (!hostsOk) AppendLog($"Моды: hosts не обновился: {hostsError}", "warn");
            if (!listsOk) AppendLog($"Моды: списки не обновились: {listsError}", "warn");

            _modsHomeActiveShown = null;
            if (ModsHomeScreen.Visibility == Visibility.Visible) RenderModsHome();
            AppendLog($"Моды: восстановлено стандартных модов {count}", "ok");
            ShowNotification("Стандартные моды восстановлены", $"Восстановлено модов: {count}. Если включены списки доменов, перезапустите Zapret.", isError: false);
        }
        catch (Exception ex)
        {
            AppendLog($"Моды: стандартный набор не восстановлен: {ex.Message}", "error");
            ShowNotification("Моды не восстановлены", ex.Message, isError: true);
        }
        finally
        {
            _standardModsRestoring = false;
        }
    }
}
