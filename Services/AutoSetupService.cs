using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using NetFix.Models;

namespace NetFix.Services;

public static class AutoSetupService
{
    private const string ZapretRepo    = "Flowseal/zapret-discord-youtube";
    private const string TgWsProxyRepo = "Flowseal/tg-ws-proxy";

    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(6) };

    static AutoSetupService()
    {
        s_http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");
    }

    public static void Run(
        Action<string, string> logCb,
        Action<double> progressCb,
        Action<bool, string> doneCb,
        AppSettings settings,
        CancellationToken cancel = default)
    {
        Task.Run(async () =>
        {
            try { await RunAsync(logCb, progressCb, doneCb, settings, cancel); }
            catch (OperationCanceledException) { doneCb(false, "cancelled"); }
            catch (Exception e) { logCb($"Неожиданная ошибка: {e.Message}", "error"); doneCb(false, "exception"); }
        });
    }

    private static async Task RunAsync(
        Action<string, string> log,
        Action<double> progress,
        Action<bool, string> done,
        AppSettings settings,
        CancellationToken cancel)
    {
        bool Cancelled()
        {
            if (!cancel.IsCancellationRequested) return false;
            done(false, "cancelled");
            return true;
        }

        if (Cancelled()) return;
        log("Проверяю подключение к интернету…", "info");
        progress(0.05);
        bool hasNet = await DiagnosticsEngine.CheckInternetAsync(cancel);
        if (!hasNet)
        {
            log("Нет интернета. Подключитесь и попробуйте снова.", "error");
            done(false, "no_internet");
            return;
        }
        log("Интернет есть", "ok");
        progress(0.10);

        log("Проверяю последние версии инструментов…", "info");
        string zapretVer   = settings.EnableZapret ? await GetLatestGitHubRelease(ZapretRepo, cancel) : "";
        string tgWsVer     = settings.EnableTgWsProxy ? await GetLatestGitHubRelease(TgWsProxyRepo, cancel) : "";
        progress(0.20);
        if (Cancelled()) return;

        if (settings.EnableZapret)
        {
            if (string.IsNullOrEmpty(settings.ZapretPath) || !File.Exists(settings.ZapretPath))
            {
                log($"Нахожу Zapret {(string.IsNullOrEmpty(zapretVer) ? "последнюю версию" : zapretVer)}…", "info");
                log($"Откройте в браузере и скачайте архив для Windows:\nhttps://github.com/{ZapretRepo}/releases/latest", "link");
                log("⏳ После скачивания укажите путь в Настройках → Пути к файлам", "warn");
            }
            else
            {
                log($"Zapret найден: {settings.ZapretPath}", "ok");
                if (ZapretServiceController.IsWinwsRunning())
                    log("Zapret уже запущен", "ok");
                else
                    await StartZapretAsync(settings.ZapretPath, log, cancel);
            }
        }
        else
        {
            log("Zapret отключён в настройках", "info");
        }
        progress(0.50);
        if (Cancelled()) return;

        if (settings.EnableTgWsProxy)
        {
            if (string.IsNullOrEmpty(settings.TgWsProxyPath) || !File.Exists(settings.TgWsProxyPath))
            {
                log($"Нахожу tg-ws-proxy {(string.IsNullOrEmpty(tgWsVer) ? "последнюю версию" : tgWsVer)}…", "info");
                log($"Откройте в браузере и скачайте для Windows:\nhttps://github.com/{TgWsProxyRepo}/releases/latest", "link");
                log("⏳ После скачивания укажите путь в Настройках → Пути к файлам", "warn");
            }
            else
            {
                log($"tg-ws-proxy найден: {settings.TgWsProxyPath}", "ok");
                if (!IsProcessRunning(["tg-ws-proxy", "tgwsproxy"]))
                {
                    TryLaunch(settings.TgWsProxyPath, log);
                    await UserLauncher.WaitForProcessAsync(Path.GetFileNameWithoutExtension(settings.TgWsProxyPath), TimeSpan.FromSeconds(3));
                }
                else
                    log("tg-ws-proxy уже запущен", "ok");
            }
        }
        else
        {
            log("TgWsProxy отключён в настройках", "info");
        }
        progress(0.75);

        log("", "spacer");
        progress(1.0);
        if (Cancelled()) return;

        log("", "spacer");
        List<string> notStarted = [];
        if (settings.EnableZapret && !ZapretServiceController.IsWinwsRunning())
            notStarted.Add("Zapret");
        if (settings.EnableTgWsProxy && !IsProcessRunning(["tg-ws-proxy", "tgwsproxy"]))
            notStarted.Add("TgWsProxy");

        if (notStarted.Count > 0)
        {
            log($"Не запустилось: {string.Join(", ", notStarted)}", "error");
            done(false, "not_started");
            return;
        }

        log("Готово! Telegram должен работать нормально.", "success");
        done(true, "ok");
    }

    private static async Task StartZapretAsync(string zapretPath, Action<string, string> log, CancellationToken ct)
    {
        var cache = ZapretConfigService.LoadCache();
        if (cache is null || string.IsNullOrEmpty(cache.CurrentConfig))
        {
            log("Стратегия не выбрана, выберите её в карточке «Стратегия»", "warn");
            return;
        }

        log($"Запускаю Zapret ({cache.GetDisplayName(cache.CurrentConfig)})…", "info");
        if (await ZapretConfigService.ApplyConfigAsync(zapretPath, cache.CurrentConfig, ct))
            log("Zapret запущен", "ok");
        else
            log(ZapretConfigService.LastApplyError ?? "Не удалось запустить Zapret", "error");
    }

    private static async Task<string> GetLatestGitHubRelease(string repo, CancellationToken ct = default)
    {
        try
        {
            var json = await s_http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        }
        catch (OperationCanceledException) { throw; }
        catch { return ""; }
    }

    private static bool IsProcessRunning(string[] keywords)
    {
        try
        {
            foreach (var k in keywords)
            {
                var procs = Process.GetProcessesByName(k);
                bool found = procs.Length > 0;
                foreach (var p in procs)
                    p.Dispose();
                if (found)
                    return true;
            }
            return false;
        }
        catch { return false; }
    }

    private static void TryLaunch(string path, Action<string, string> log)
    {
        try
        {
            UserLauncher.Open(path);
            log($"Запускаю {Path.GetFileName(path)}…", "info");
        }
        catch (Exception e)
        {
            log($"Не удалось запустить {Path.GetFileName(path)}: {e.Message}", "warn");
        }
    }
}