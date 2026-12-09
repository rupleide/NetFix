using System.IO;

namespace NetFix.Services;

public static class ZapretSwitchService
{
    public static string? LastError { get; private set; }

    public static bool IsSwitching { get; private set; }

    public static async Task<bool> SwitchAsync(int target, Action<string> onLog, CancellationToken ct = default)
    {
        LastError = null;
        if (target == ZapretPaths.Active) return true;

        if (!ZapretPaths.IsInstalled(target))
        {
            LastError = $"Zapret {target} не установлен";
            return false;
        }

        IsSwitching = true;
        try
        {
            bool wasRunning = ZapretServiceController.IsWinwsRunning();
            var settings = SettingsService.Load();
            int previousGeneration = settings.ZapretGeneration;
            string? previousPath = settings.ZapretPath;
            settings.ZapretGeneration = target;
            settings.ZapretPath = ZapretPaths.ServiceBatFor(target);
            if (!SettingsService.Save(settings))
            {
                LastError = "Не удалось сохранить настройки";
                return false;
            }

            onLog("Останавливаю Zapret и драйвер WinDivert");
            if (!await ZapretServiceController.RemoveServiceAsync(ct))
            {
                LastError = ZapretServiceController.LastError ?? "Не удалось удалить службу zapret";
                settings.ZapretGeneration = previousGeneration;
                settings.ZapretPath = previousPath;
                SettingsService.Save(settings);
                return false;
            }
            await ZapretServiceController.UnloadDriversAsync(delete: true, ct);

            ZapretPaths.Active = target;
            onLog($"Активен Zapret {target}");

            var (modsOk, modsError) = ReapplyListMods(settings);
            onLog(modsOk ? "Списки доменов из модов применены к этой версии" : modsError ?? "Списки модов не применились");

            if (!wasRunning) return true;

            var config = ZapretConfigService.LoadCache()?.CurrentConfig;
            if (string.IsNullOrEmpty(config) || !File.Exists(Path.Combine(ZapretPaths.RootFor(target), config)))
            {
                onLog("Конфиг для этой версии не выбран, выберите его и запустите Zapret");
                return true;
            }

            onLog($"Запускаю Zapret с конфигом {config}");
            if (!await ZapretConfigService.ApplyConfigAsync(ZapretPaths.ServiceBatFor(target), config))
            {
                LastError = ZapretConfigService.LastApplyError ?? "Zapret не запустился";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
        finally
        {
            IsSwitching = false;
        }
    }

    private static (bool Ok, string? Error) ReapplyListMods(NetFix.Models.AppSettings settings)
    {
        try
        {
            var mods = Mods.ModScanner.ScanAll(settings.ActiveStrategyMods, settings.ActiveListMods, settings.ActiveHostsMods);
            return Mods.ModActivator.ApplyListMods(mods.Where(m => m.Type == NetFix.Models.ModType.List).ToList());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
