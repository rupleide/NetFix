using System.Collections.Frozen;
using System.IO;
using System.Media;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace NetFix.Services;

public enum UiSound
{
    Hover,
    Click,
    ToggleOn,
    ToggleOff,
    Expand,
    Collapse,
    Error,
    Success,
    PanelOpen,
    PanelClose,
    Disabled,
    Typing,
    Completion,
    PowerOff
}

public static class SoundService
{
    public const string NoSound = "";
    private const string ResourceRoot = "NetFix.Sounds.";
    public const string DefaultPack = "SndSine";

    public static readonly IReadOnlyList<(string Id, string Title)> Packs =
    [
        ("SndSine", "SND · Sine"),
        ("UiMinimal", "UI SFX · Minimal"),
        ("UiSoft", "UI SFX · Soft"),
        ("UiGlass", "UI SFX · Glass"),
        ("SndPiano", "SND · Piano"),
        ("SndIndustrial", "SND · Industrial"),
        ("Kenney", "Kenney"),
    ];
    private static readonly TimeSpan OutcomeWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan OutcomeCooldown = TimeSpan.FromSeconds(1.5);

    public const double DefaultVolume = 0.1;
    private const double HoverGain = 0.6;
    private const double OutputScale = 0.75;

    private static readonly FrozenDictionary<string, string[]> PackPresets = new Dictionary<string, string[]>
    {
        ["SndSine"] = ["tap_05", "button", "toggle_on", "toggle_off", "transition_up", "transition_down", "caution", "notification", "swipe_01", "swipe_02", "disabled", NoSound, "celebration", "caution"],
        ["SndPiano"] = [NoSound, "tap_01", "toggle_on", "toggle_off", "transition_up", "transition_down", "caution", "select", "swipe_01", "swipe_02", "disabled", NoSound, "celebration", "caution"],
        ["SndIndustrial"] = ["tap_01", "select", "toggle_on", "toggle_off", "transition_up", "transition_down", "caution", "notification", "swipe_01", "swipe_02", "disabled", NoSound, "celebration", "caution"],
        ["Kenney"] = ["tick_001", "click_004", "toggle_001", "toggle_002", "open_001", "close_001", "error_004", "confirmation_001", "maximize_009", "minimize_009", "back_001", NoSound, "confirmation_002", "error_006"],
        ["UiMinimal"] = ["hover", "press", "toggle_on", "toggle_off", "expand", "collapse", "error", "success", "open", "close", "blocked", NoSound, "complete", "disconnect"],
        ["UiSoft"] = ["hover", "press", "toggle_on", "toggle_off", "expand", "collapse", "error", "success", "open", "close", "blocked", NoSound, "complete", "disconnect"],
        ["UiGlass"] = ["hover", "press", "toggle_on", "toggle_off", "expand", "collapse", "error", "success", "open", "close", "blocked", NoSound, "complete", "disconnect"],
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<string, string> GroupTitles = new Dictionary<string, string>
    {
        ["back"] = "Назад", ["bong"] = "Бонг", ["click"] = "Клик", ["close"] = "Закрытие",
        ["confirmation"] = "Подтверждение", ["drop"] = "Капля", ["error"] = "Ошибка", ["glass"] = "Стекло",
        ["glitch"] = "Глитч", ["maximize"] = "Разворот", ["minimize"] = "Сворачивание", ["open"] = "Открытие",
        ["pluck"] = "Щипок", ["question"] = "Вопрос", ["scratch"] = "Скрежет", ["scroll"] = "Прокрутка",
        ["select"] = "Выбор", ["switch"] = "Переключатель", ["tick"] = "Тик", ["toggle"] = "Тумблер",
        ["button"] = "Кнопка", ["caution"] = "Внимание", ["celebration"] = "Праздник", ["disabled"] = "Недоступно",
        ["notification"] = "Уведомление", ["swipe"] = "Свайп", ["tap"] = "Касание", ["type"] = "Печать",
        ["hover"] = "Наведение", ["press"] = "Нажатие", ["expand"] = "Раскрытие", ["collapse"] = "Свёртывание",
        ["success"] = "Успех", ["blocked"] = "Блокировка", ["typing"] = "Набор текста", ["complete"] = "Завершение",
        ["disconnect"] = "Отключение", ["sleep"] = "Засыпание",
        ["toggle_on"] = "Включение", ["toggle_off"] = "Выключение", ["transition_up"] = "Переход вверх", ["transition_down"] = "Переход вниз",
    }.ToFrozenDictionary();

    private static readonly Dictionary<UiSound, SoundPlayer> Players = [];
    private static readonly Dictionary<UiSound, string> Choices = [];
    private static readonly ConditionalWeakTable<object, object> Muted = new();
    private static IReadOnlyList<string> _catalog = [];
    private static string _pack = DefaultPack;
    private static double _volume = DefaultVolume;
    private static DateTime _lastUserClick = DateTime.MinValue;
    private static DateTime _lastOutcome = DateTime.MinValue;
    private static DateTime _lastSound = DateTime.MinValue;
    private static WeakReference<object>? _lastHovered;
    private static readonly Dictionary<UiSound, DateTime> LastPlayed = [];
    private static readonly TimeSpan SameSoundMinGap = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan PanelSoundCooldown = TimeSpan.FromMilliseconds(350);
    private static DateTime _lastPanelSound = DateTime.MinValue;
    private static UiSound? _pendingClick;
    private static bool _registered;
    private static DateTime _lastMenuClick = DateTime.MinValue;
    private static readonly TimeSpan MenuClickPriority = TimeSpan.FromMilliseconds(200);

    public static bool Enabled { get; set; } = true;

    public static bool PanelsSwoosh { get; set; } = false;

    public static IReadOnlyList<string> Catalog => _catalog;

    public static string Pack => _pack;

    public static double Volume => _volume;

    public static void Initialize(bool enabled, double volume, string? pack, IReadOnlyDictionary<string, string>? choices)
    {
        Enabled = enabled;
        _volume = Math.Clamp(volume, 0, 1);
        if (!_registered)
        {
            _registered = true;
            NetFix.Controls.ExitGhost.RegisterMenus();
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnAnyButtonClick), true);
            EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnAnyButtonEnter), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.TextBoxBase), UIElement.PreviewTextInputEvent, new System.Windows.Input.TextCompositionEventHandler(OnAnyTextInput), true);
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseLeftButtonDownEvent, new System.Windows.Input.MouseButtonEventHandler(OnWindowMouseDown), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.MenuItem), UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnAnyMenuItemEnter), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.MenuItem), System.Windows.Controls.MenuItem.ClickEvent, new RoutedEventHandler(OnAnyMenuItemClick), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent, new RoutedEventHandler(OnAnyMenuOpened), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.ClosedEvent, new RoutedEventHandler(OnAnyMenuClosed), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Slider), UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnAnySliderEnter), true);
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Slider), UIElement.PreviewMouseLeftButtonDownEvent, new System.Windows.Input.MouseButtonEventHandler(OnAnySliderPress), true);
            foreach (var hoverable in new[] { typeof(ButtonBase), typeof(System.Windows.Controls.MenuItem), typeof(System.Windows.Controls.Slider) })
                EventManager.RegisterClassHandler(hoverable, UIElement.MouseLeaveEvent, new System.Windows.Input.MouseEventHandler(OnHoverableLeave), true);
        }
        ApplyPack(pack is not null && PackPresets.ContainsKey(pack) ? pack : DefaultPack, choices);
    }

    public static void SetPack(string pack) => ApplyPack(PackPresets.ContainsKey(pack) ? pack : DefaultPack, null);

    private static void ApplyPack(string pack, IReadOnlyDictionary<string, string>? choices)
    {
        _pack = pack;
        string prefix = $"{ResourceRoot}{pack}.";
        _catalog = typeof(SoundService).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".wav", StringComparison.Ordinal))
            .Select(n => n[prefix.Length..^4])
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (UiSound sound in Enum.GetValues<UiSound>())
        {
            string choice = choices is not null && choices.TryGetValue(sound.ToString(), out var saved) && (saved == NoSound || _catalog.Contains(saved))
                ? saved
                : DefaultChoice(sound);
            Choices[sound] = choice;
            LoadPlayer(sound);
        }
    }

    public static string GetChoice(UiSound sound) => Choices.TryGetValue(sound, out var choice) ? choice : DefaultChoice(sound);

    public static string DefaultChoice(UiSound sound) => PackPresets[_pack][(int)sound];

    public static void SetChoice(UiSound sound, string choice)
    {
        Choices[sound] = choice;
        LoadPlayer(sound);
    }

    public static void SetVolume(double volume)
    {
        _volume = Math.Clamp(volume, 0, 1);
        foreach (UiSound sound in Enum.GetValues<UiSound>())
            LoadPlayer(sound);
    }

    public static Dictionary<string, string> ExportChoices() =>
        Choices.Where(p => p.Value != DefaultChoice(p.Key)).ToDictionary(p => p.Key.ToString(), p => p.Value);

    public static string DisplayName(string choice)
    {
        if (choice == NoSound) return "Без звука";
        if (GroupTitles.TryGetValue(choice, out var whole)) return whole;
        int split = choice.LastIndexOf('_');
        if (split <= 0) return choice;
        string group = choice[..split];
        string title = GroupTitles.TryGetValue(group, out var t) ? t : group;
        return int.TryParse(choice[(split + 1)..], out int number) ? $"{title} {number}" : title;
    }

    public static void Preview(UiSound sound)
    {
        bool wasEnabled = Enabled;
        Enabled = true;
        Play(sound);
        Enabled = wasEnabled;
    }

    public static void Mute(DependencyObject element) => Muted.AddOrUpdate(element, true);

    private static readonly ConditionalWeakTable<DependencyObject, object> SilentClicks = [];

    public static void MuteClick(DependencyObject element) => SilentClicks.AddOrUpdate(element, true);

    public static void PlayFinal(bool success)
    {
        _lastOutcome = DateTime.UtcNow;
        Play(success ? UiSound.Success : UiSound.Error);
    }

    public static void PlayPowerOff()
    {
        _lastOutcome = DateTime.UtcNow;
        Play(UiSound.PowerOff);
    }

    public static readonly DependencyProperty ClickableProperty = DependencyProperty.RegisterAttached(
        "Clickable", typeof(bool), typeof(SoundService), new PropertyMetadata(false, OnClickableChanged));

    public static bool GetClickable(DependencyObject element) => (bool)element.GetValue(ClickableProperty);

    public static void SetClickable(DependencyObject element, bool value) => element.SetValue(ClickableProperty, value);

    private static void OnClickableChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is UIElement target && e.NewValue is true) Wire(target, UIElement.MouseLeftButtonUpEvent);
    }

    public static void Wire(UIElement element, RoutedEvent clickEvent)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.MouseEnter += (_, _) => PlayHover(element);
        element.MouseLeave += (_, _) => ForgetHover(element);
        element.AddHandler(clickEvent, new System.Windows.Input.MouseButtonEventHandler((_, _) => Play(UiSound.Click)));
    }

    public static void Play(UiSound sound)
    {
        if (sound == UiSound.Hover && _pendingClick is not null) return;
        if (!Enabled || !Players.TryGetValue(Resolve(sound), out var player)) return;
        var now = DateTime.UtcNow;
        if (sound is UiSound.PanelOpen or UiSound.PanelClose)
        {
            if (now - _lastPanelSound < PanelSoundCooldown) return;
            _lastPanelSound = now;
        }
        else if (sound != UiSound.Hover)
        {
            if (LastPlayed.TryGetValue(sound, out var last) && now - last < SameSoundMinGap) return;
            LastPlayed[sound] = now;
        }
        if (sound != UiSound.Hover) _lastSound = now;
        _pendingClick = null;
        try
        {
            player.Play();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SoundService: {sound} не проигрался: {ex.Message}");
        }
    }

    private static UiSound Resolve(UiSound sound) => (sound, PanelsSwoosh) switch
    {
        (UiSound.PanelOpen, false) => UiSound.Expand,
        (UiSound.PanelClose, false) => UiSound.Collapse,
        _ => sound
    };

    public static void PlayOutcome(bool success)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => PlayOutcome(success));
            return;
        }
        var now = DateTime.UtcNow;
        if (now - _lastUserClick > OutcomeWindow || now - _lastOutcome < OutcomeCooldown) return;
        _lastOutcome = now;
        Play(success ? UiSound.Success : UiSound.Error);
    }

    private static void LoadPlayer(UiSound sound)
    {
        if (Players.Remove(sound, out var old))
        {
            old.Stream?.Dispose();
            old.Dispose();
        }
        string choice = GetChoice(sound);
        if (choice == NoSound) return;
        try
        {
            using var resource = typeof(SoundService).Assembly.GetManifestResourceStream($"{ResourceRoot}{_pack}.{choice}.wav");
            if (resource is null) return;
            using var source = new MemoryStream();
            resource.CopyTo(source);
            var player = new SoundPlayer(ScaleWav(source.ToArray(), OutputScale * _volume * (sound == UiSound.Hover ? HoverGain : 1)));
            player.Load();
            Players[sound] = player;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SoundService: не удалось загрузить {choice}.wav: {ex.Message}");
        }
    }

    private static MemoryStream ScaleWav(byte[] wav, double gain)
    {
        const int headerSize = 44;
        var output = new byte[wav.Length];
        Buffer.BlockCopy(wav, 0, output, 0, Math.Min(headerSize, wav.Length));
        for (int i = headerSize; i + 1 < wav.Length; i += 2)
        {
            int sample = (int)(BitConverter.ToInt16(wav, i) * gain);
            short clipped = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
            output[i] = (byte)clipped;
            output[i + 1] = (byte)(clipped >> 8);
        }
        return new MemoryStream(output);
    }

    private static void OnAnyButtonEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not ButtonBase { IsEnabled: true } button || button is RepeatButton || Muted.TryGetValue(button, out _)) return;
        PlayHover(button);
    }

    private static void PlayHover(object target)
    {
        if (!Enabled) return;
        if (_lastHovered is not null && _lastHovered.TryGetTarget(out var previous) && ReferenceEquals(previous, target)) return;
        _lastHovered = new WeakReference<object>(target);
        if (DateTime.UtcNow - _lastSound < TimeSpan.FromMilliseconds(300)) return;
        Play(UiSound.Hover);
    }

    private static void ForgetHover(object target)
    {
        if (_lastHovered is not null && _lastHovered.TryGetTarget(out var previous) && ReferenceEquals(previous, target)) _lastHovered = null;
    }

    private static void OnHoverableLeave(object sender, System.Windows.Input.MouseEventArgs e) => ForgetHover(sender);

    private static void OnAnySliderEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is System.Windows.Controls.Slider { IsEnabled: true } slider) PlayHover(slider);
    }

    private static void OnAnySliderPress(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is DependencyObject slider && SilentClicks.TryGetValue(slider, out _)) return;
        Play(UiSound.Click);
    }

    private static void OnAnyMenuItemEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { IsEnabled: true } item) PlayHover(item);
    }

    private static void OnAnyMenuItemClick(object sender, RoutedEventArgs e)
    {
        _lastUserClick = DateTime.UtcNow;
        if (!ReferenceEquals(e.Source, sender)) return;
        _lastMenuClick = DateTime.UtcNow;
        Play(UiSound.Click);
    }

    private static void OnAnyMenuOpened(object sender, RoutedEventArgs e) => Play(UiSound.Expand);

    private static void OnAnyMenuClosed(object sender, RoutedEventArgs e)
    {
        if (DateTime.UtcNow - _lastMenuClick < MenuClickPriority) return;
        Play(UiSound.Collapse);
    }

    private static void OnAnyTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        if (Enabled && !string.IsNullOrEmpty(e.Text)) Play(UiSound.Typing);
    }

    private static void OnWindowMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!Enabled || sender is not Window window) return;
        if (System.Windows.Media.VisualTreeHelper.HitTest(window, e.GetPosition(window))?.VisualHit is not DependencyObject hit) return;
        for (var node = hit; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase button)
            {
                if (!button.IsEnabled && button is not RepeatButton) Play(UiSound.Disabled);
                return;
            }
            if (node is not System.Windows.Media.Visual) return;
        }
    }

    private static void OnAnyButtonClick(object sender, RoutedEventArgs e)
    {
        _lastUserClick = DateTime.UtcNow;
        if (!ReferenceEquals(e.Source, sender)) return;
        if (!Enabled || sender is not ButtonBase button || button is RepeatButton || Muted.TryGetValue(button, out _) || SilentClicks.TryGetValue(button, out _)) return;

        UiSound sound = button switch
        {
            ToggleButton toggle => toggle.IsChecked == true ? UiSound.ToggleOn : UiSound.ToggleOff,
            Button { Style: { } style } when IsServiceSwitch(style) => Equals(button.Tag, "On") ? UiSound.ToggleOff : UiSound.ToggleOn,
            _ => UiSound.Click
        };
        if (sound != UiSound.Click)
        {
            Play(sound);
            return;
        }

        _pendingClick = sound;
        button.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_pendingClick is not { } pending) return;
            _pendingClick = null;
            Play(pending);
        });
    }

    private static bool IsServiceSwitch(Style style)
    {
        var serviceSwitch = Application.Current?.TryFindResource("ServiceSwitch") as Style;
        return serviceSwitch is not null && ReferenceEquals(style, serviceSwitch);
    }
}
