using System.Windows;
using System.Windows.Threading;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan DiscordAwayDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DiscordUserIdleDelay = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DiscordMemeInterval = TimeSpan.FromMinutes(5);

    private DispatcherTimer? _discordIdleTimer;
    private DateTime? _discordAwaySince;
    private DateTime _discordLastMeme;
    private string? _discordSection;

    private void StartDiscordIdleWatch()
    {
        if (_discordIdleTimer is not null) return;
        _discordIdleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _discordIdleTimer.Tick += (_, _) => CheckDiscordIdle();
        _discordIdleTimer.Start();
    }

    private void CheckDiscordIdle()
    {
        try
        {
            bool hidden = !IsVisible || WindowState == WindowState.Minimized;
            if (hidden) _discordAwaySince ??= DateTime.UtcNow;
            else _discordAwaySince = null;

            bool away = (_discordAwaySince is { } since && DateTime.UtcNow - since >= DiscordAwayDelay)
                        || UserIdleMonitor.IdleTime() >= DiscordUserIdleDelay;

            if (!away)
            {
                _discord.LeaveIdle();
                return;
            }

            if (!_discord.IsIdle)
            {
                _discord.EnterIdle();
                _discordLastMeme = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - _discordLastMeme >= DiscordMemeInterval)
            {
                _discord.ShowNextIdleMeme();
                _discordLastMeme = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            UiLog($"Discord: не удалось обновить статус простоя: {ex.Message}");
        }
    }

    private void UpdateDiscordSection()
    {
        if (_discord.IsScanning || _isInGame) return;

        var (key, details, state) = CurrentDiscordSection();
        if (key == _discordSection) return;
        _discordSection = key;

        if (key == "home") _discord.SetMainMenu();
        else _discord.SetSection(details, state);
    }

    private (string Key, string Details, string? State) CurrentDiscordSection()
    {
        if (_configWindow is not null && _configWindow.IsVisible) return ("config", "Подбирает стратегию Zapret", "Перебирает конфиги");
        if (_settingsOpen) return ("settings", "Крутит настройки", null);
        if (_servicesOpen) return ("services", "Настраивает сервисы", "Zapret, TgWsProxy и DNS");
        if (GamePage.Visibility == Visibility.Visible) return ("game", "Выбирает трек", "Ритм-игра в NetFix");
        if (ModsPage.Visibility == Visibility.Visible) return ("mods", "Копается в модах", null);
        if (FaqPage.Visibility == Visibility.Visible) return ("faq", "Читает FAQ", "Редкое явление");
        if (DiagPage.Visibility == Visibility.Visible) return ("diag", "Смотрит диагностику", null);
        return ("home", "", null);
    }
}
