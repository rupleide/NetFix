using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Interop;
using Microsoft.Win32;
using System.Windows.Threading;
using NetFix.Controls;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;
using NetFix.Views;
using System.Runtime.InteropServices;

using Color        = System.Windows.Media.Color;
using Brushes      = System.Windows.Media.Brushes;
using FontFamily   = System.Windows.Media.FontFamily;
using Clipboard    = System.Windows.Clipboard;
using Cursors      = System.Windows.Input.Cursors;
using Orientation  = System.Windows.Controls.Orientation;
using RadioButton  = System.Windows.Controls.RadioButton;
using Button       = System.Windows.Controls.Button;
using TextBox      = System.Windows.Controls.TextBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Brush        = System.Windows.Media.Brush;
using Panel        = System.Windows.Controls.Panel;
using ListBox      = System.Windows.Controls.ListBox;
using Size         = System.Windows.Size;
using Path         = System.IO.Path;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr handle, IntPtr min, IntPtr max);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    private const int DWMWA_CLOAK = 13;

    private static bool SetCloak(IntPtr hwnd, bool cloak)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            int val = cloak ? 1 : 0;
            int hr = DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref val, sizeof(int));
            return hr == 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint TB_BUTTONCOUNT = 0x0418;

    private AppSettings _settings = SettingsService.Load();
    private bool _settingsOpen = false;
    private bool _onboardForceReserve = false;
    // Флаг «переподбор Geneva уже идёт» (int — для Interlocked) — сторож не запускает второй подбор поверх первого.
    private static volatile int s_reselectInFlight;
    private int _onboardZapretGeneration = ZapretPaths.GenerationV1;
    private bool _onboardIsManual = false;
    private bool _isDialogOpen = false;
    private bool _hostsWarningShown = false;
    private DispatcherTimer? _monitorTimer;
    private System.Windows.Forms.NotifyIcon _trayIcon = null!;
    private DispatcherTimer? _longCheckTimer = null;
    private bool _checkInProgress = false;
    private bool _autoFixRunning = false;
    private int _zapretToggleFails = 0;
    private bool _zapretRepairRunning;
    private int _zapretBusy;
    private int _tgWsBusy;
    private readonly Stopwatch _zapretOperationClock = new();
    private readonly Stopwatch _tgWsOperationClock = new();
    private readonly Dictionary<string, string> _lastToggleSnapshot = [];
    private string? _lastMonitorZapretFact;
    private string? _lastMonitorTgWsFact;
    private int _statusRequestCounter;
    private string? _lastZapretLabel;
    private int _monitorTickCount;
    private volatile bool _networkCheckRunning;
    private string? _lastTgWsLabel;
    private int _lastAppliedStatusRequest;
    private int _mainZapretStartFails = 0;
    private Views.ZapretConfigWindow? _configWindow = null;

    private bool _isConnected;
    private DateTime _connectedSince;
    private DispatcherTimer? _connectedTimer;
    private bool _isInstalling = false;
    private DispatcherTimer? _successRingTimer;
    private SolidColorBrush? _successRingIconBrush;

    private DnsEtwMonitor? _dnsEtwMonitor;
    private DispatcherTimer? _connAnalysisTimer;
    private bool _connAnalysisActive = false;
    private bool _isSystemMode = false;
    private ProcessItemModel? _selectedConnApp;
    private List<ProcessItemModel> _allProcesses = [];
    private readonly HashSet<string> _expandedConnKeys = [];

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer sv) return sv;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var result = FindScrollViewer(VisualTreeHelper.GetChild(parent, i));
            if (result is not null) return result;
        }
        return null;
    }

    private void SubscribeSmoothScroll(ListBox listBox)
    {
        listBox.PreviewMouseWheel += (_, e) =>
        {
            var sv = FindScrollViewer(listBox);
            if (sv is null) return;
            e.Handled = true;

            double delta = e.Delta > 0 ? -40 : 40;
            sv.ScrollToVerticalOffset(sv.VerticalOffset + delta);
        };
    }

    private DispatcherTimer? _gameTimer;
    private List<NoteEntry> _pendingNotes = new();
    private List<NoteEntry> _activeNotes = new();
    private int _gameScore, _gameCombo, _totalNotes, _hitNotes;
    private Stopwatch _gameClock = new();
    private double _currentFallSec = 1.6;
    private double _judgeVisibleUntil = -1;
    private readonly double[] _hitZoneFlashUntil = new double[4];
    private int _missCount = 0;
    private int _consecutiveMisses = 0;
    private bool _gameOverTriggered = false;
    private DispatcherTimer? _auroraGameTimer;
    private int _lastComboAuraLevel = 0;
    private Color _currentComboColor = NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00);

    private bool _halfwayTriggered = false;
    private bool _dangerModeActive = false;
    private DispatcherTimer? _dangerPulseTimer;
    private int _perfectStreak = 0;
    private readonly HashSet<int> _activeLanes = [];
    private readonly HashSet<int> _hitLanesThisFrame = [];

    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _effectQueue = new();
    private DispatcherTimer? _effectTimer;

    private readonly DiscordRpcService _discord = new();
    private DateTime _gameStartDateTime;
    private DispatcherTimer? _discordGameTimer;
    private DispatcherTimer? _discordEditorTimer;
    private int _maxCombo = 0;
    private string _currentTrackTitle = "";
    private bool _isInGame = false;

    private readonly SolidColorBrush[] _laneBrushes = LaneColors
        .Select(c => new SolidColorBrush(c)).ToArray();
    private readonly LinearGradientBrush[] _noteGradients = LaneColors
        .Select(c => new LinearGradientBrush(
            LaneTone(c, 80, 255),
            LaneTone(c, 20, 224), 90))
        .ToArray();

    private DispatcherTimer? _starTimer;
    private int _starBurst = 0;
    private static readonly string[] StarChars = { "★", "✦", "✧" };

    private System.Windows.Media.MediaPlayer _editorPlayer = new();
    private System.Windows.Media.MediaPlayer _previewPlayer = new();
    private bool _previewPlaying = false;
    private List<NoteEntry> _recordedNotes = new();
    private string? _editorMp3Path;
    private bool _editorRecording = false;

    private static readonly string LevelsDir =
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetFix", "levels");

    private static readonly string OsuLevelsDir =
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetFix", "osu_levels");

    private static readonly string BuiltInTracksDir =
        System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tracks");

    private Border? _gameOverlayPanel = null;
    private bool _gameOverlayActive = false;

    private UIElement? _oszReturnView = null;

    private DispatcherTimer? _countdownTimer = null;

    private List<NoteEntry>? _lastGameNotes = null;
    private string? _lastGameMp3Path = null;
    private string? _lastGameTitle = null;
    private double _lastGameBpm = 0;
    private string? _pendingOszPath;

    private ICollectionView? _userTracksView;
    private ICollectionView? _osuTracksView;
    private string _userSearchText = string.Empty;
    private bool _isEntranceAnimating = false;
    private string _osuSearchText = string.Empty;
    private string _statsSearchText = string.Empty;
    private bool _wasClosedToTray = false;
    private bool _cloakedForTrayStart;
    private bool _firstShowAfterTrayStart;

    private bool StartsHiddenInTray =>
        _settings.StartMinimizedToTray && Environment.GetCommandLineArgs().Contains("--autostart");

    private bool _settingsLoaded;
    private bool? _lastZapretActive = null;
    private bool? _lastTgWsActive = null;

    private List<ModEntry> _allMods = [];
    private ModType _currentModsTab = ModType.Strategy;
    private bool _modsLoaded;
    private bool _strategyDirty;
    private bool _listsDirty;
    private bool _hostsDirty;
    private DispatcherTimer? _savePosTimer;
    private DispatcherTimer? _dragPauseTimer;
    private bool _forceClose;
    private ModEntry? _dragMod;
    private bool _dragFromActive;
    private Point _dragStartPoint;
    private bool _isDragPending;
    private ModEntry? _pendingToggleMod;
    private DragAdorner? _currentDragAdorner;

    private DispatcherTimer _netTimer = null!;
    private DispatcherTimer _pingTimer = null!;
    private long _lastBytesReceived = 0;
    private long _lastBytesSent = 0;
    private bool _speedTestDone = false;

    private readonly List<double> _dlSamples = new();
    private readonly List<double> _ulSamples = new();
    private double _finalDownloadMbps = 0;
    private double _finalUploadMbps = 0;

    private DispatcherTimer _auroraTimer = null!;
    private double _t = 0;
    private double _splitProgress = 0;
    private double _splitTarget = 0;
    private double _colorProgress = 0;
    private double _colorTarget = 0;
    private bool _finalSuccess = true;

    private Color[] _baseColors = new Color[]
    {
        NetFix.Services.ThemeService.Rgb(59, 130, 246),
        NetFix.Services.ThemeService.Rgb(139, 92, 246),
        NetFix.Services.ThemeService.Rgb(79, 70, 229)
    };
    private Color _successColor = NetFix.Services.ThemeService.Rgb(34, 197, 94);
    private Color _errorColor = NetFix.Services.ThemeService.Rgb(239, 68, 68);

    public MainWindow()
    {
        InitializeComponent();
        SoundService.Initialize(_settings.UiSoundsEnabled, _settings.UiSoundsVolume, _settings.UiSoundPack, _settings.UiSoundChoices);
        SoundService.PanelsSwoosh = _settings.UiPanelsSwoosh;
        SoundService.MuteClick(FixBtn);
        if (!_settings.MaxPerformance) UiStallWatch.Start(Dispatcher);
        ApplyNewYearSeason();
        ApplyPerformanceModes();
        ContentRendered += (_, _) => _ = PrewarmPanelsAsync();
        TrackDialogSounds();
        TrackHeaderTabs();
        InitGameScreens();
        InitSearchHighlights();

        if (StartsHiddenInTray)
        {
            ShowActivated = false;
            SourceInitialized += (_, _) =>
                _cloakedForTrayStart = SetCloak(new System.Windows.Interop.WindowInteropHelper(this).Handle, true);
        }

        Loaded += OnLoaded;
        SizeChanged += OnSizeChanged;
        InitTray();

        _auroraTimer = new DispatcherTimer(DispatcherPriority.Render);
        _auroraTimer.Interval = TimeSpan.FromMilliseconds(33);
        _auroraTimer.Tick += (s, e) =>
        {
            if (_settings.MaxPerformance || AuroraLayer.Visibility != Visibility.Visible)
            {
                _auroraTimer.Stop();
                return;
            }
            _t += 0.05;

            _splitProgress += (_splitTarget - _splitProgress) * 0.05;
            _colorProgress += (_colorTarget - _colorProgress) * 0.03;

            UpdateBlob(AuroraRect1, 0, 0.50, 0.25, 0.15, 0.06, 0.56, 0.44, 0, 1.2, 0);
            UpdateBlob(AuroraRect2, 1, 0.0, 0.0, 0.10, 0.08, 1.30, 0.96, 2.1, 0.5, 0);
            UpdateBlob(AuroraRect3, 2, 1.0, 0.95, 0.09, 0.09, 1.10, 1.44, 4.2, 2.8, 0);
        };
        _auroraTimer.Start();

        this.StateChanged += (s, e) =>
        {
            if (this.WindowState == WindowState.Minimized)
                _auroraTimer.Stop();
            else
                _auroraTimer.Start();
        };
    }

    private void UpdateBlob(System.Windows.Shapes.Rectangle rect, int index, double bx, double by, double ampX, double ampY, double freqX, double freqY, double phX, double phY, byte baseAlpha)
    {
        var brush = (RadialGradientBrush)rect.Fill;
        double ease = EaseInOut(_splitProgress);
        double colorEase = EaseInOut(_colorProgress);

        double currentAmpX = Lerp(0.03, ampX, ease);
        double currentAmpY = Lerp(0.03, ampY, ease);

        double cx = bx + Math.Sin(_t * freqX + phX) * currentAmpX;
        double cy = by + Math.Cos(_t * freqY + phY) * currentAmpY;

        double baseRadius = index == 0 ? 0.32 : 0.22;

        Color targetColor = _finalSuccess ? _successColor : _errorColor;
        Color currentColor = LerpColor(_baseColors[index], targetColor, colorEase);

        brush.Center = new System.Windows.Point(cx, cy);
        brush.GradientOrigin = new System.Windows.Point(cx, cy);
        brush.RadiusX = baseRadius;
        brush.RadiusY = baseRadius;

        foreach (var stop in brush.GradientStops)
        {
            byte originalAlpha = stop.Color.A;
            stop.Color = Color.FromArgb(originalAlpha, currentColor.R, currentColor.G, currentColor.B);
        }
    }

    private double Lerp(double a, double b, double t) => a + (b - a) * t;

    private double EaseInOut(double t) => t < 0.5 ? 2 * t * t : -1 + (4 - 2 * t) * t;

    private Color LerpColor(Color c1, Color c2, double t) => Color.FromRgb(
        (byte)(c1.R + (c2.R - c1.R) * t),
        (byte)(c1.G + (c2.G - c1.G) * t),
        (byte)(c1.B + (c2.B - c1.B) * t));

    private void StartWatchdogIfEnabled()
    {
        try
        {
            if (_settings == null || !_settings.WatchdogEnabled) return;
            if (WatchdogService.IsRunning) return;
            var rootV2 = WatchdogRootV2();
            WatchdogService.Start(
                async ct =>
                {
                    if (!ZapretServiceController.IsWinwsRunning()) return new List<string>();
                    try
                    {
                        var results = await GeneticStrategyService.ProbeControlTargetsAsync(rootV2, ct);
                        return results.Where(r => !r.Ok).Select(r => r.Name).ToList();
                    }
                    catch { return new List<string>(); }
                },
                OnWatchdogBlockDetected,
                TimeSpan.FromSeconds(150));
        }
        catch { }
    }

    private static string WatchdogRootV2()
    {
        try { return ZapretPaths.RootFor(ZapretPaths.GenerationV2); } catch { return @"C:\Zapret\v2"; }
    }

    private void OnWatchdogBlockDetected(List<string> failing)
    {
        try
        {
            var names = string.Join(", ", failing);
            ServiceDebugLog.Write("tray", $"Watchdog: недоступны {names} 2 проверки подряд.");
            if (_settings.AutoReselectStrategyOnFailure)
            {
                _ = Task.Run(() => ReselectGenevaAsync(names));
            }
            else
            {
                Dispatcher.Invoke(() =>
                {
                    var msg = $"Обнаружена блокировка ({names}). Запустить переподбор Geneva?";
                    var r = System.Windows.MessageBox.Show(this, msg, "NetFix — блокировка", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
                    if (r == System.Windows.MessageBoxResult.Yes) _ = Task.Run(() => ReselectGenevaAsync(names));
                });
            }
        }
        catch { }
    }

    private async Task ReselectGenevaAsync(string reason)
    {
        // Сторожевой таймер на паузу: пока Geneva крутит поколения (останавливает/запускает winws2 каждые ~0.5 с),
        // фоновый тик не должен видеть «winws выключен» и через 2.5 мин запускать второй подбор поверх первого.
        if (Interlocked.Exchange(ref s_reselectInFlight, 1) != 0) return;
        WatchdogService.Stop();
        try
        {
            var rootV2 = WatchdogRootV2();
            if (!Directory.Exists(rootV2) || !File.Exists(Path.Combine(rootV2, "bin", "winws2.exe"))) return;
            void Log(string m) { try { ServiceDebugLog.Write("tray", $"Geneva: {m}"); } catch { } }
            // До остановки службы в RunEvolutionAsync запоминаем текущий конфиг Zapret 2: если подбор
            // не даст результата (winner == null / 0 тестов / исключение), служба останется выключенной —
            // возвращаем прежний конфиг, чтобы не оставлять пользователя без работающего Zapret.
            string? previousV2Config = null;
            try { previousV2Config = ZapretConfigService.LoadCacheFor(ZapretPaths.GenerationV2)?.CurrentConfig; } catch { }
            bool applied = false;
            Log($"Автоматический переподбор по причине блокировки: {reason}");
            var winner = await GeneticStrategyService.RunEvolutionAsync(rootV2, GeneticStrategyService.DefaultGenerations, GeneticStrategyService.DefaultPopulation, Log, CancellationToken.None);
            if (winner != null && winner.PassedTests > 0)
            {
                var batPath = await GeneticStrategyService.SaveWinnerAsync(winner, rootV2);
                if (!string.IsNullOrEmpty(batPath))
                {
                    var batName = Path.GetFileName(batPath);
                    try { var cache = ZapretConfigService.LoadCacheFor(ZapretPaths.GenerationV2); if (cache != null) { cache.CurrentConfig = batName; ZapretConfigService.SaveCacheFor(ZapretPaths.GenerationV2, cache); } } catch { }
                    // Сохранить мало — надо применить к РАБОТАЮЩЕМУ winws2 (иначе RunEvolutionAsync остановила службу,
                    // а geneva_auto_N.bat так и остался лежать: пользователь остаётся с выключенным Zapret).
                    // Путь берём из rootV2 (service.bat именно Zapret 2), а не из _settings.ZapretPath:
                    // если в настройках выбран Zapret 1, ApplyConfigAsync применил бы конфиг не к той папке.
                    try { await ZapretConfigService.ApplyConfigAsync(Path.Combine(rootV2, "service.bat"), batName); applied = true; } catch { }
                    Log($"Победитель применён: {batName} ({winner.PassedTests}/{winner.TotalTargets}, пинг {winner.AvgPing} мс).");
                }
            }
            Log(winner == null ? "Переподбор не дал результата." : $"Переподбор завершён: {winner!.PassedTests}/{winner.TotalTargets}, пинг {winner.AvgPing} мс.");
            if (!applied)
            {
                // Подбор ничего не применил — служба всё ещё остановлена RunEvolutionAsync. Возвращаем прежний конфиг.
                if (!string.IsNullOrEmpty(previousV2Config))
                {
                    try { await ZapretConfigService.ApplyConfigAsync(Path.Combine(rootV2, "service.bat"), previousV2Config); Log($"Возвращён прежний конфиг Zapret 2: {previousV2Config}."); }
                    catch { }
                }
            }
        }
        catch (Exception ex) { try { ServiceDebugLog.Write("tray", $"Watchdog переподбор: {ex.Message}"); } catch { } }
        finally { Interlocked.Exchange(ref s_reselectInFlight, 0); StartWatchdogIfEnabled(); }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_settings.DiscordRpcEnabled)
            _discord.Initialize();
        StartDiscordIdleWatch();
        UpdateMainGridClip();
        LoadSettingsToPanel();
        InitHomeScreen();
        ApplyHomeGlow();
        UpdateSelectedConfigDisplay();
        StartWatchdogIfEnabled();
        PreviewKeyDown += (_, args) => { if (TryCloseLogDrawerByEscape(args.Key)) args.Handled = true; };
        _settingsLoaded = true;

        UseTgWsCB.Checked += (_, _) => AnimateExpander(TgWsSilentSub, true, animate: true);
        UseTgWsCB.Unchecked += (_, _) => AnimateExpander(TgWsSilentSub, false, animate: true);
        AutoAppCB.Checked += (_, _) => SetStartMinimizedVisible(true, animate: true);
        AutoAppCB.Unchecked += (_, _) =>
        {
            StartMinimizedCB.IsChecked = false;
            SetStartMinimizedVisible(false, animate: true);
        };

        if (_settings.RememberWindowSize)
        {
            if (!double.IsNaN(_settings.WindowWidth)) Width = _settings.WindowWidth;
            if (!double.IsNaN(_settings.WindowHeight)) Height = _settings.WindowHeight;
            RestoreWindowPosition();
        }

        _savePosTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _savePosTimer.Tick += (_, _) =>
        {
            _savePosTimer.Stop();
            SaveWindowPosition();
        };
        SizeChanged += (_, _) => { _savePosTimer?.Stop(); _savePosTimer?.Start(); };
        LocationChanged += (_, _) => { _savePosTimer?.Stop(); _savePosTimer?.Start(); };
        SizeChanged += OnWindowDragOrResize;
        LocationChanged += OnWindowDragOrResize;
        _dragPauseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _dragPauseTimer.Tick += (_, _) =>
        {
            _dragPauseTimer.Stop();
            if (IsLoaded)
            {
                HomeGlobe.Paused = false;
                HomeShape.Paused = false;
            }
        };

        _ = EnsureBaselineBackupAsync();

        if (!SettingsService.IsOnboarded)
            ShowOnboarding();
        else
        {
            FadeIn();
            _ = WriteStartupLogAsync();
            OfferZapret2ToUpgradedUsers();
            CheckInternetOnStart();
            StartActiveAppsMonitor();
            CheckInitialServiceState();
            if (!_settings.MaxPerformance) _ = CheckConflictingProgramsAsync();
            _ = Task.Run(ZapretExtraDomains.EnsureTelegramLinksForZapret2);
            UpgradeAutostartTask();

            InitializeVersionFiles();

            if (_settings.AutoUpdates)
            {
                CheckForUpdatesBackgroundAsync();
            }
        }
        InitNetworkMonitor();

        if (_settings.AutoEacBypass)
        {
            AntiCheatBypassService.StartWatcher(OnAntiCheatDetected);
        }

        HandOverTgWsProxyAutostart();
        if (_settings.AutostartTgWsProxy
            && _settings.EnableTgWsProxy
            && !string.IsNullOrEmpty(_settings.TgWsProxyPath)
            && File.Exists(_settings.TgWsProxyPath)
            && !TgWsProxySettingsService.IsRunning())
        {
            _ = StartTgWsProxyOnLaunchAsync();
        }

        LogBox.PreviewMouseLeftButtonDown += LogBox_PreviewMouseLeftButtonDown;
        LogBox.PreviewMouseMove += LogBox_PreviewMouseMove;

        SubscribeSmoothScroll(AvailableList);
        SubscribeSmoothScroll(ActiveList);
        SubscribeSmoothScroll(ListsAvailableList);
        SubscribeSmoothScroll(ListsActiveList);

        if (StartsHiddenInTray)
        {
            Hide();
            UncloakAfterTrayStart();
            ShowActivated = true;
            _firstShowAfterTrayStart = true;
            _auroraTimer?.Stop();
            _monitorTimer?.Stop();
            _netTimer?.Stop();
            _pingTimer?.Stop();
        }
        else if (Environment.GetCommandLineArgs().Contains("--autostart"))
        {
            _ = RefreshFrameWhenDesktopReadyAsync();
        }
    }

    private void UncloakAfterTrayStart()
    {
        if (!_cloakedForTrayStart) return;
        _cloakedForTrayStart = false;
        SetCloak(new System.Windows.Interop.WindowInteropHelper(this).Handle, false);
    }

    private async Task RefreshFrameWhenDesktopReadyAsync()
    {
        try
        {
            await UserLauncher.WaitForDesktopAsync(TimeSpan.FromSeconds(60));
            await Task.Delay(TimeSpan.FromSeconds(1));
            ForceFreshFrame();
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось обновить окно после входа в Windows: {ex.Message}", "warn");
        }
    }

    private void ForceFreshFrame()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!IsVisible || WindowState != WindowState.Normal || double.IsNaN(Width)) return;
            double width = Width;
            InvalidateVisual();
            Width = width + 1;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { Width = width; });
        });
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateMainGridClip();
    }

    private void OnWindowDragOrResize(object? sender, EventArgs e)
    {
        if (_dragPauseTimer is null || !IsLoaded) return;
        if (HomeGlobe is not null && !HomeGlobe.Paused) HomeGlobe.Paused = true;
        if (HomeShape is not null && !HomeShape.Paused) HomeShape.Paused = true;
        _dragPauseTimer.Stop();
        _dragPauseTimer.Start();
    }

    private bool _systemRoundedCorners;

    private void UpdateMainGridClip()
    {
        if (_systemRoundedCorners)
        {
            MainGrid.Clip = null;
            return;
        }

        var rect = new RectangleGeometry(
            new Rect(0, 0, MainGrid.ActualWidth, MainGrid.ActualHeight),
            11, 11);
        MainGrid.Clip = rect;
    }

    private void InitTray()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Visible = true,
            Text = "NetFix"
        };

        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
                ShowFromTray();
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
                ShowTrayMenu();
        };
    }

    private void ShowTrayMenu()
    {
        if ((DateTime.UtcNow - TrayPopup.LastClosedTime).TotalMilliseconds < 300)
            return;

        foreach (Window win in System.Windows.Application.Current.Windows)
        {
            if (win is TrayPopup popupWin)
            {
                popupWin.Close();
                return;
            }
        }

        var popup = new TrayPopup { Owner = this };

        popup.Left = -9999;
        popup.Top  = -9999;
        popup.Show();
        popup.UpdateLayout();

        var pos    = System.Windows.Forms.Cursor.Position;
        var screen = System.Windows.Forms.Screen.FromPoint(pos);

        double popupW = popup.ActualWidth;
        double popupH = popup.ActualHeight;

        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX;
        double sy = dpi.DpiScaleY;

        double cursorX = pos.X / sx;
        double cursorY = pos.Y / sy;

        var work = TaskbarArea.ExcludeAutoHidden(screen.Bounds, screen.WorkingArea);
        double workLeft   = work.Left   / sx;
        double workRight  = work.Right  / sx;
        double workTop    = work.Top    / sy;
        double workBottom = work.Bottom / sy;

        double left = cursorX - popupW;
        double top  = cursorY - popupH;

        if (left < workLeft) left = workLeft + 4;
        if (left + popupW > workRight) left = workRight - popupW - 4;
        if (top < workTop) top = workTop + 4;
        if (top + popupH > workBottom) top = workBottom - popupH - 4;

        popup.Left = left;
        popup.Top  = top;
        popup.Activate();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Normal)
        {
            _auroraTimer?.Start();
            _ = Task.Run(async () =>
            {
                await Task.Delay(350);
                Dispatcher.Invoke(() =>
                {
                    _monitorTimer?.Start();
                    _netTimer?.Start();
                    _pingTimer?.Start();
                });
            });
        }
    }

    public void ShowFromTray()
    {
        bool wasClosedToTray = _wasClosedToTray || !IsVisible || Visibility != Visibility.Visible;
        _wasClosedToTray = false;
        bool firstShowAfterTrayStart = _firstShowAfterTrayStart;
        _firstShowAfterTrayStart = false;
        UncloakAfterTrayStart();
        ShowActivated = true;

        Show();
        WindowState = WindowState.Normal;
        BringBackIfOffScreen();
        Activate();
        if (firstShowAfterTrayStart) ForceFreshFrame();

        var helper = new System.Windows.Interop.WindowInteropHelper(this);
        if (helper.Handle != IntPtr.Zero)
            SetForegroundWindow(helper.Handle);

        _auroraTimer?.Start();
        RunPostponedSpeedTest();
        Dispatcher.BeginInvoke(ShowPendingConflicts, DispatcherPriority.ApplicationIdle);

        if (wasClosedToTray && MainPage != null && MainPage.Visibility == Visibility.Visible && SettingsService.IsOnboarded)
        {
            if (EntranceCurtain != null)
            {
                EntranceCurtain.Visibility = Visibility.Visible;
                EntranceCurtain.Opacity = 1;
            }
            PlayEpicMainEntranceAnimation(0);
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(350);
            Dispatcher.Invoke(() =>
            {
                _monitorTimer?.Start();
                _netTimer?.Start();
                _pingTimer?.Start();
            });
        });
    }

    public void StartAuroraTimer()
    {
        _auroraTimer?.Start();
    }

    private void ExitApp()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private async Task StartTgWsProxyOnLaunchAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            await UserLauncher.WaitForDesktopAsync(TimeSpan.FromSeconds(60));
            if (TgWsProxySettingsService.IsRunning()) return;
            StartTgWsProxyWithActivation();
        }
        catch (Exception ex)
        {
            AppendLog($"TgWsProxy не запущен при старте: {ex.Message}", "error");
        }
    }

    private void HandOverTgWsProxyAutostart()
    {
        if (!_settings.AutostartTgWsProxy || !_settings.EnableTgWsProxy || !_settings.AutostartApp) return;
        if (TgWsProxySettingsService.RemoveOwnAutostart())
            AppendLog("TgWsProxy: его собственный автозапуск выключен, теперь его запускает NetFix. Так он не запустится дважды и не покажет окно «уже запущен».");
    }

    private async Task ActivateTgWsProxyAsync()
    {
        if (_settings.TgWsProxySilentStart) return;
        try
        {
            await Task.Delay(2500);

            string? proxyUrl = await Task.Run(() => GetTgWsProxyUrl());

            if (!string.IsNullOrEmpty(proxyUrl))
            {
                UserLauncher.Open(proxyUrl);
            }
            else
            {
                await Task.Run(() => ClickTrayIconByProcess("TgWsProxy"));
            }
        }
        catch
        {
        }
    }

    private string? GetTgWsProxyUrl()
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string configPath = Path.Combine(appData, "TgWsProxy", "config.json");

            if (File.Exists(configPath))
            {
                string json = File.ReadAllText(configPath);
                string? host = ExtractJsonValue(json, "host");
                string? port = ExtractJsonValue(json, "port");
                string? secret = ExtractJsonValue(json, "secret");

                if (!string.IsNullOrEmpty(host) && !string.IsNullOrEmpty(port) && !string.IsNullOrEmpty(secret))
                {
                    string linkHost = host == "0.0.0.0" ? "127.0.0.1" : host;
                    return $"tg://proxy?server={linkHost}&port={port}&secret=dd{secret}";
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private string? ExtractJsonValue(string json, string key)
    {
        try
        {
            string pattern = $"\"{key}\"\\s*:\\s*\"?([^,\"}}]+)\"?";
            var match = System.Text.RegularExpressions.Regex.Match(json, pattern);
            if (match.Success)
            {
                return match.Groups[1].Value.Trim();
            }
        }
        catch { }
        return null;
    }

    private void ClickTrayIconByProcess(string processName)
    {
        try
        {
            IntPtr taskbarHandle = FindWindow("Shell_TrayWnd", null);
            if (taskbarHandle == IntPtr.Zero) return;

            IntPtr trayHandle = FindWindowEx(taskbarHandle, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayHandle == IntPtr.Zero) return;

            IntPtr sysPagerHandle = FindWindowEx(trayHandle, IntPtr.Zero, "SysPager", null);
            if (sysPagerHandle == IntPtr.Zero) return;

            IntPtr notificationAreaHandle = FindWindowEx(sysPagerHandle, IntPtr.Zero, "ToolbarWindow32", null);
            if (notificationAreaHandle == IntPtr.Zero) return;

            int buttonCount = (int)SendMessage(notificationAreaHandle, TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero);

            if (buttonCount > 0)
            {
                if (GetClientRect(notificationAreaHandle, out RECT rect))
                {
                    int centerX = (rect.Right - rect.Left) / 2;
                    int centerY = (rect.Bottom - rect.Top) / 2;

                    POINT pt = new POINT { X = centerX, Y = centerY };
                    ClientToScreen(notificationAreaHandle, ref pt);

                    SetCursorPos(pt.X, pt.Y);
                    Thread.Sleep(100);
                    mouse_event(MOUSEEVENTF_LEFTDOWN, pt.X, pt.Y, 0, UIntPtr.Zero);
                    Thread.Sleep(50);
                    mouse_event(MOUSEEVENTF_LEFTUP, pt.X, pt.Y, 0, UIntPtr.Zero);
                }
            }
        }
        catch
        {
        }
    }

    private async void ServicesBtn_Click(object s, RoutedEventArgs e)
    {
        StopGame();
        StopEditorRecording();

        UpdateSelectedConfigDisplay();
        UpdateServicesDnsValue();

        AnimateServicesPanel(true);

        await UpdateVersionStatusAsync();
    }

    private void CloseServicesPanel()
    {
        ResetBackupTransientState();
        ResetDnsTransientState();
        AnimateServicesPanel(false);
    }

    private void ResetServicesPanelViews()
    {
        HeaderDnsView.Visibility = Visibility.Collapsed;
        ResetDnsTransientState();
        HeaderExtraFeaturesView.Visibility = Visibility.Collapsed;
        HeaderMainView.Visibility = Visibility.Visible;
        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, null);
        MainViewTrans.X = 0;
        DnsViewTrans.BeginAnimation(TranslateTransform.XProperty, null);
        DnsViewTrans.X = ServicesPanelWidth;
        ExtraFeaturesViewTrans.BeginAnimation(TranslateTransform.XProperty, null);
        ExtraFeaturesViewTrans.X = ServicesPanelWidth;
        HeaderBackupView.Visibility = Visibility.Collapsed;
        ResetBackupTransientState();
        BackupViewTrans.BeginAnimation(TranslateTransform.XProperty, null);
        BackupViewTrans.X = ServicesPanelWidth;
    }

    private void ServicesCloseBtn_Click(object s, RoutedEventArgs e) => CloseServicesPanel();
    private void ServicesBackdrop_Click(object s, MouseButtonEventArgs e) => CloseServicesPanel();

    private enum ServiceToggleState { Stopped, Starting, Running, Stopping }

    private async void ZapretToggle_Click(object s, RoutedEventArgs e)
    {
        if (_zapretBusy > 0)
        {
            UiLog($"Zapret: клик проигнорирован, операция уже идёт (busy={_zapretBusy})");
            return;
        }
        if (RefuseWhileBypassBusy()) return;

        var st = DiagnosticsEngine.CheckAppStatus();
        UiLog($"Zapret: КЛИК по кнопке. Факт до клика: winws={(st.ZapretRunning ? st.ZapretProcName : "нет")}, путь «{_settings.ZapretPath}» → {(st.ZapretRunning ? "останавливаю" : "запускаю")}");
        BeginZapretOperation(st.ZapretRunning ? ServiceToggleState.Stopping : ServiceToggleState.Starting);
        bool startFailed = false;

        try
        {
            if (st.ZapretRunning)
            {
                AppendLog("Выключаю Zapret…", "info");
                if (await ZapretServiceController.StopAsync())
                {
                    SoundService.PlayPowerOff();
                    AppendLog("Zapret выключен", "ok");
                }
                else
                {
                    SoundService.PlayFinal(success: false);
                    AppendLog(ZapretServiceController.LastError ?? "Не удалось остановить Zapret", "warn");
                }
                _zapretToggleFails = 0;
                return;
            }

            if (string.IsNullOrEmpty(_settings.ZapretPath) || !File.Exists(_settings.ZapretPath))
            {
                UiLog($"Zapret: путь не задан или файла нет, запуск отменён");
                return;
            }

            var isServiceBat = System.IO.Path.GetFileName(_settings.ZapretPath).Equals("service.bat", StringComparison.OrdinalIgnoreCase);
            if (isServiceBat)
            {
                var cache = ZapretConfigService.LoadCache();
                UiLog($"Zapret: кэш конфигов: {(cache is null ? "нет" : $"есть, текущий «{cache.CurrentConfig}», valid={cache.ValidConfigs.Count}")}");
                if (cache == null || !cache.HasAnyConfigs)
                {
                    UiLog("Zapret: конфигов нет, показываю окно «нужно сканирование»");
                    ShowFullScanRequiredNotification(
                        "Конфиги Zapret не найдены",
                        "Приложение не смогло обнаружить рабочие конфиги для Zapret.\n\n" +
                        "Сначала пройдите полное сканирование, чтобы NetFix нашёл доступные конфиги и подготовил запуск сервиса.");
                    _zapretToggleFails = 0;
                    return;
                }

                if (string.IsNullOrEmpty(cache.CurrentConfig))
                {
                    AppendLog("Стратегия Zapret не выбрана. Выберите её: «Сервисы» → «Стратегия».", "warn");
                    _zapretToggleFails = 0;
                    return;
                }

                AppendLog($"Запускаю Zapret ({cache.GetDisplayName(cache.CurrentConfig)})…", "info");
                if (!await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, cache.CurrentConfig))
                    AppendLog(ZapretConfigService.LastApplyError ?? "Не удалось запустить Zapret", "error");
            }
            else
            {
                UiLog($"Zapret: путь не service.bat, запускаю файл напрямую");
                Process.Start(new ProcessStartInfo(_settings.ZapretPath) { UseShellExecute = true });
                await Task.Delay(2000);
            }

            startFailed = !ZapretServiceController.IsWinwsRunning();
            AppendLog(startFailed ? AdminRights.ZapretStartFailedText : "Zapret запущен", startFailed ? "error" : "ok");
            UiLog($"Zapret: проверка после запуска: winws {(startFailed ? "НЕ запущен" : "запущен")}, неудач подряд={_zapretToggleFails + (startFailed ? 1 : 0)}");
            if (!startFailed)
            {
                _zapretToggleFails = 0;
                CheckYoutubePreviewPin();
            }
        }
        catch (Exception ex)
        {
            UiLog($"Zapret: исключение {ex.GetType().Name}: {ex.Message}");
            AppendLog($"Zapret: {ex.Message}", "error");
        }
        finally
        {
            EndZapretOperation();
        }

        if (startFailed)
        {
            SetRepairAttention(true);
            OfferAntivirusHelp(ZapretConfigService.LastApplyError);
            TrackZapretStartFail();
        }
    }

    private async void TgWsToggle_Click(object s, RoutedEventArgs e)
    {
        if (_tgWsBusy > 0)
        {
            UiLog($"TgWsProxy: клик проигнорирован, операция уже идёт (busy={_tgWsBusy})");
            return;
        }
        if (RefuseWhileBypassBusy()) return;

        var st = DiagnosticsEngine.CheckAppStatus();
        UiLog($"TgWsProxy: КЛИК по кнопке. Факт до клика: {(st.TgWsProxyRunning ? "запущен" : "не запущен")} → {(st.TgWsProxyRunning ? "останавливаю" : "запускаю")}");
        BeginTgWsOperation(st.TgWsProxyRunning ? ServiceToggleState.Stopping : ServiceToggleState.Starting);

        try
        {
            if (st.TgWsProxyRunning)
            {
                AppendLog("Выключаю TgWsProxy…", "info");
                foreach (var p in Process.GetProcessesByName("TgWsProxy"))
                {
                    try
                    {
                        UiLog($"TgWsProxy: завершаю PID {p.Id}");
                        p.Kill(true);
                        p.WaitForExit(3000);
                    }
                    catch (Exception ex)
                    {
                        UiLog($"TgWsProxy: PID {p.Id} не завершён: {ex.Message}");
                        AppendLog($"Не удалось остановить TgWsProxy: {ex.Message}", "warn");
                    }
                    finally { p.Dispose(); }
                }

                var waitClock = Stopwatch.StartNew();
                while (DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning && waitClock.ElapsedMilliseconds < 3000)
                    await Task.Delay(200);
                UiLog($"TgWsProxy: после остановки процесс {(DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning ? "ВСЁ ЕЩЁ виден" : "исчез")} через {waitClock.ElapsedMilliseconds} мс");
                if (DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning)
                {
                    SoundService.PlayFinal(success: false);
                    AppendLog("Не удалось остановить TgWsProxy", "warn");
                    return;
                }
                SoundService.PlayPowerOff();
                AppendLog("TgWsProxy выключен", "ok");
                return;
            }

            if (string.IsNullOrEmpty(_settings.TgWsProxyPath) || !File.Exists(_settings.TgWsProxyPath))
            {
                AppendLog("Файл TgWsProxy не найден. Проверьте путь в настройках.", "error");
                return;
            }

            UiLog($"TgWsProxy: запускаю «{_settings.TgWsProxyPath}»");
            AppendLog("Запускаю TgWsProxy…", "info");
            UserLauncher.Open(_settings.TgWsProxyPath);
            await ActivateTgWsProxyAsync();
            AppendLog("TgWsProxy запущен", "ok");
        }
        catch (Exception ex)
        {
            UiLog($"TgWsProxy: исключение {ex.GetType().Name}: {ex.Message}");
            AppendLog($"TgWsProxy: {ex.Message}", "error");
        }
        finally
        {
            EndTgWsOperation();
        }
    }

    private void BeginZapretOperation(ServiceToggleState state)
    {
        _zapretBusy++;
        _zapretOperationClock.Restart();
        UiLog($"Zapret: начало операции {state}, busy={_zapretBusy}");
        ApplyToggleState(ZapretToggleBtn, ZapretToggleProgress, state, "начало операции");
    }

    private void EndZapretOperation()
    {
        if (_zapretBusy > 0) _zapretBusy--;
        UiLog($"Zapret: конец операции за {_zapretOperationClock.ElapsedMilliseconds} мс, busy={_zapretBusy}{(_zapretBusy == 0 ? "" : ", ещё идёт другая операция")}");
        if (_zapretBusy > 0) return;

        ApplyZapretStatus(ZapretServiceController.IsWinwsRunning(), "конец операции (свежий статус)");
        DiscardPendingStatusRequests();
        UpdateActiveApps();
    }

    private void BeginTgWsOperation(ServiceToggleState state)
    {
        _tgWsBusy++;
        _tgWsOperationClock.Restart();
        UiLog($"TgWsProxy: начало операции {state}, busy={_tgWsBusy}");
        ApplyToggleState(TgWsToggleBtn, TgWsToggleProgress, state, "начало операции");
    }

    private void EndTgWsOperation()
    {
        if (_tgWsBusy > 0) _tgWsBusy--;
        UiLog($"TgWsProxy: конец операции за {_tgWsOperationClock.ElapsedMilliseconds} мс, busy={_tgWsBusy}");
        if (_tgWsBusy > 0) return;

        ApplyTgWsStatus(DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning, "конец операции (свежий статус)");
        DiscardPendingStatusRequests();
        UpdateActiveApps();
    }

    internal bool IsZapretSwitching => _zapretBusy > 0;

    internal bool IsTgWsSwitching => _tgWsBusy > 0;

    internal void BeginTrayZapretOperation(bool stopping) =>
        BeginZapretOperation(stopping ? ServiceToggleState.Stopping : ServiceToggleState.Starting);

    internal void EndTrayZapretOperation()
    {
        EndZapretOperation();
        if (!IsZapretSwitching) SyncButtonWithRunningServices();
    }

    internal void BeginTrayTgWsOperation(bool stopping) =>
        BeginTgWsOperation(stopping ? ServiceToggleState.Stopping : ServiceToggleState.Starting);

    internal void EndTrayTgWsOperation()
    {
        EndTgWsOperation();
        if (!IsTgWsSwitching) SyncButtonWithRunningServices();
    }

    private static void UiLog(string message) => ServiceDebugLog.Write("ui", message);

    private static readonly SolidColorBrush StatusRunningBrush = CreateFrozenBrush(0x22, 0xc5, 0x5e);
    private static readonly SolidColorBrush StatusStoppedBrush = CreateFrozenBrush(0x88, 0x88, 0x88);
    private static readonly SolidColorBrush ServicesStatusOffBrush = CreateFrozenBrush(0xa1, 0xa1, 0xaa);
    private static readonly SolidColorBrush NetworkErrorBrush = CreateFrozenBrush(0xef, 0x44, 0x44);
    private const int NETWORK_CHECK_EVERY_TICKS = 3;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void ApplyZapretStatus(bool running, string source)
    {
        var brush = running ? StatusRunningBrush : StatusStoppedBrush;
        ZapretDot.Fill = brush;
        ZapretDot2.Fill = running ? brush : ServicesStatusOffBrush;
        ZapretStatusLbl.Text = running ? "Работает" : "Выключен";
        ZapretStatusLbl.Foreground = running ? brush : ServicesStatusOffBrush;
        LogStatusLabel("Zapret", ZapretStatusLbl.Text, source, ref _lastZapretLabel);
        ApplyToggleState(ZapretToggleBtn, ZapretToggleProgress,
            running ? ServiceToggleState.Running : ServiceToggleState.Stopped, source);
                UpdateActiveConfigDisplay(running);
        UpdateSelectedConfigDisplay();
        if (running && !_servicesZapretRunning) _servicesError = false;
        if (running) SetRepairAttention(false);
        _servicesZapretRunning = running;
        UpdateServicesCard();
    }

    private void ApplyTgWsStatus(bool running, string source)
    {
        var brush = running ? StatusRunningBrush : StatusStoppedBrush;
        TgWsDot.Fill = brush;
        TgWsDot2.Fill = running ? brush : ServicesStatusOffBrush;
        TgWsStatusLbl.Text = running ? "Работает" : "Выключен";
        TgWsStatusLbl.Foreground = running ? brush : ServicesStatusOffBrush;
        LogStatusLabel("TgWsProxy", TgWsStatusLbl.Text, source, ref _lastTgWsLabel);
        ApplyToggleState(TgWsToggleBtn, TgWsToggleProgress,
            running ? ServiceToggleState.Running : ServiceToggleState.Stopped, source);
                if (running && !_servicesTgWsRunning) _servicesError = false;
        _servicesTgWsRunning = running;
        UpdateServicesCard();
    }

    private static void LogStatusLabel(string service, string text, string source, ref string? lastText)
    {
        if (lastText == text) return;
        UiLog($"{service}: надпись статуса «{text}», точки и иконка {(text == "Работает" ? "зелёные" : "серые")} (источник: {source})");
        lastText = text;
    }

    private void ApplyToggleState(Button btn, System.Windows.Controls.ProgressBar progress, ServiceToggleState state, string source)
    {
        bool isRunningStyle = state is ServiceToggleState.Running or ServiceToggleState.Starting;
        btn.Tag = isRunningStyle ? "On" : "Off";
        btn.IsEnabled = state is ServiceToggleState.Stopped or ServiceToggleState.Running;
        btn.Content = state switch
        {
            ServiceToggleState.Running => "Остановить",
            ServiceToggleState.Starting => "Запуск...",
            ServiceToggleState.Stopping => "Остановка...",
            _ => "Запустить"
        };
        progress.Visibility = state is ServiceToggleState.Starting or ServiceToggleState.Stopping
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (btn == ZapretToggleBtn) _zapretGlowRunning = state == ServiceToggleState.Running;
        if (btn == TgWsToggleBtn) _tgWsGlowRunning = state == ServiceToggleState.Running;
        RefreshServiceGlows();

        var statusLabel = btn == ZapretToggleBtn ? ZapretStatusLbl : btn == TgWsToggleBtn ? TgWsStatusLbl : null;
        if (statusLabel is not null && state is ServiceToggleState.Starting or ServiceToggleState.Stopping)
            statusLabel.Text = state == ServiceToggleState.Starting ? "Запускается…" : "Выключается…";

        var snapshot = $"state={state}, текст «{btn.Content}», активна={btn.IsEnabled}, переключатель={(isRunningStyle ? "вкл" : "выкл")}, прогресс-бар={(progress.Visibility == Visibility.Visible ? "ВИДЕН" : "скрыт")}";
        if (!_lastToggleSnapshot.TryGetValue(btn.Name, out var previous) || previous != snapshot)
        {
            _lastToggleSnapshot[btn.Name] = snapshot;
            UiLog($"{btn.Name}: {snapshot} (источник: {source})");
        }
    }

    private void ShowConfigWindow(bool testMode, Action<Views.ZapretConfigWindow>? onClosed = null)
    {
        if (_configWindow is not null && _configWindow.IsVisible && !Controls.WindowEnter.IsLeaving(_configWindow))
        {
            _configWindow.Activate();
            return;
        }
        if (_configWindow is not null)
        {
            _configWindow.Close();
            _configWindow = null;
        }

        if (string.IsNullOrEmpty(_settings.ZapretPath) || !File.Exists(_settings.ZapretPath))
            return;

        var w = new Views.ZapretConfigWindow(_settings.ZapretPath, testMode);
        _configWindow = w;
        w.Owner = this;
        w.Closed += (_, _) =>
        {
            if (ReferenceEquals(_configWindow, w)) _configWindow = null;
            else if (_configWindow is not null) return;
            UpdateDiscordSection();
            onClosed?.Invoke(w);
            if (!w.ConfigWasApplied && w.ConfigToRestore is { Length: > 0 } previous)
                _ = RestoreZapretAfterTestAsync(previous);
        };
        w.Show();
        UpdateDiscordSection();
    }

    private async Task RestoreZapretAfterTestAsync(string configName)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (Dispatcher.HasShutdownStarted || _configWindow is not null || IsBypassBusy) return;
            if (ZapretServiceController.IsWinwsRunning()) return;

            AppendLog("Проверка закрыта без выбора стратегии, возвращаю прежнюю…", "info");
            // Конфиг может лежать в папке Zapret 2 (geneva_auto_N.bat из «Генетического подбора»), а
            // _settings.ZapretPath в этот момент может указывать на Zapret 1 — тогда ApplyConfigAsync
            // применил бы конфиг не к той папке. Берём service.bat той папки, где реально лежит конфиг.
            var applyBat = _settings.ZapretPath;
            try
            {
                var activeBat = ZapretPaths.ActiveServiceBat;
                var cfgInActive = !string.IsNullOrEmpty(activeBat) && File.Exists(Path.Combine(Path.GetDirectoryName(activeBat) ?? "", configName));
                var cfgInSettings = !string.IsNullOrEmpty(_settings.ZapretPath) && File.Exists(Path.Combine(Path.GetDirectoryName(_settings.ZapretPath) ?? "", configName));
                if (cfgInActive && !cfgInSettings) applyBat = activeBat;
            }
            catch { }
            bool restored = await ZapretConfigService.ApplyConfigAsync(applyBat, configName);
            AppendLog(restored ? "Zapret снова включён" : ZapretConfigService.LastApplyError ?? "Zapret не включился", restored ? "ok" : "error");
            UpdateActiveApps();
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось вернуть Zapret: {ex.Message}", "error");
        }
    }

    private void TestConfigsBtn_Click(object s, RoutedEventArgs e)
    {
        ShowConfigWindow(testMode: true);
    }

    private async void SelectConfigBtn_Click(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_settings.ZapretPath) || !File.Exists(_settings.ZapretPath))
            return;

        if (_configWindow is not null && _configWindow.IsVisible && !Controls.WindowEnter.IsLeaving(_configWindow))
        {
            _configWindow.Activate();
            return;
        }
        if (_configWindow is not null)
        {
            _configWindow.Close();
            _configWindow = null;
        }

        var cache = ZapretConfigService.LoadCache();
        if (cache == null || !cache.HasAnyConfigs)
        {
            ShowFullScanRequiredNotification();
            return;
        }

        ShowConfigWindow(testMode: false, onClosed: async (w) =>
        {
            UpdateSelectedConfigDisplay();

            if (w.ConfigWasApplied)
            {
                var applied = ZapretConfigService.LoadCache();
                if (applied is not null && !string.IsNullOrEmpty(applied.CurrentConfig))
                    AppendLog($"Стратегия изменена: {applied.GetDisplayName(applied.CurrentConfig)}", "ok");
                var status = DiagnosticsEngine.CheckAppStatus();
                if (!status.ZapretRunning)
                {
                    ZapretToggle_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                }
                else
                {

                }
            }

        });
    }

    private void ModsBtn_Click(object s, RoutedEventArgs e)
    {
        CloseServicesPanel();
        ShowModsPage();
    }

    private void ModsNavBtn_Click(object s, RoutedEventArgs e)
    {
        StopConnectionAnalysis();
        StopGame();
        StopEditorRecording();
        ShowModsPage();
    }

    private void ShowModsPage()
    {
        bool alreadyOpen = ModsPage.IsVisible;
        StopConnectionAnalysis();
        MainPage.Visibility = Visibility.Collapsed;
        GamePage.Visibility = Visibility.Collapsed;
        FaqPage.Visibility = Visibility.Collapsed;
        DiagPage.Visibility = Visibility.Collapsed;
        ModsPage.Visibility = Visibility.Visible;

        ModsNavBtn.Foreground = NetFix.Services.ThemeService.WhiteBrush;
        ServicesBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        GameNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        FaqNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        DiagNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

        if (alreadyOpen)
        {
            if (ModsHomeScreen.Visibility != Visibility.Visible)
            {
                ShowModsSubScreen(ModsHomeScreen, "Моды");
                _modsHomeActiveShown = null;
                RenderModsHome();
                PlayEnterAnimation(ModsHomeScreen, 12, 0.28);
            }
            return;
        }

        SetCornerGlow(ModsCornerGlow);
        ShowModsSubScreen(ModsHomeScreen, "Моды");

        if (!_modsLoaded)
        {
            ModScanner.EnsureDirectories();
            AutoHostsModService.EnsureAutoMods();
            RefreshMods();
            _modsLoaded = true;
            UpdateModsStatus();
            ResetArrows();
        }
        _modsHomeActiveShown = null;
        RenderModsHome();
        ApplyGlowToCards(ModsPage);
        PlayPageEnterAnimation(ModsPage, ModsCornerGlow, 18, 0.34);
        OfferRecommendedModsOnFirstVisit();
    }

    private void ShowModsSubScreen(Grid screen, string title)
    {
        ModsHomeScreen.Visibility = Visibility.Collapsed;
        ModsStrategyListScreen.Visibility = Visibility.Collapsed;
        ModsFileEditorScreen.Visibility = Visibility.Collapsed;
        ModsImportScreen.Visibility = Visibility.Collapsed;
        ModsStrategiesScreen.Visibility = Visibility.Collapsed;
        ModsListsScreen.Visibility = Visibility.Collapsed;
        ModsHostsScreen.Visibility = Visibility.Collapsed;
        ModsListsChoiceScreen.Visibility = Visibility.Collapsed;
        ModsMyModsScreen.Visibility = Visibility.Collapsed;
        ModsEditorScreen.Visibility = Visibility.Collapsed;
        screen.Visibility = Visibility.Visible;
        ModsHeaderTitle.Text = title;

        var showStatus = screen == ModsListsScreen || screen == ModsHostsScreen || screen == ModsMyModsScreen;
        ModsHeaderStatus.Visibility = showStatus ? Visibility.Visible : Visibility.Collapsed;
        ModsHeaderActions.Visibility = screen == ModsStrategyListScreen ? Visibility.Visible : Visibility.Collapsed;
        ModsEditorActions.Visibility = screen == ModsFileEditorScreen ? Visibility.Visible : Visibility.Collapsed;
        ModsImportActions.Visibility = screen == ModsImportScreen ? Visibility.Visible : Visibility.Collapsed;
        if (showStatus) ModsStatusText.Text = "";
    }

    private void ModsBackBtn_Click(object s, RoutedEventArgs e)
    {
        if (ModsImportScreen.Visibility == Visibility.Visible)
        {
            CloseModImport();
            return;
        }
        if (ModsFileEditorScreen.Visibility == Visibility.Visible && FileEditorDirty)
        {
            ConfirmLeaveEditorFile(() =>
            {
                ResetEditorFile();
                ModsBackBtn_Click(s, e);
            });
            return;
        }
        if (ModsFileEditorScreen.Visibility == Visibility.Visible && LeaveFileEditorToReturnScreen())
            return;
        if (ModsHomeScreen.Visibility == Visibility.Visible)
        {
            ModsPage.Visibility = Visibility.Collapsed;
            MainPage.Visibility = Visibility.Visible;
            ModsNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            PlayEnterAnimation(MainPage, 0, 0.26);
        }
        else
        {
            ShowModsSubScreen(ModsHomeScreen, "Моды");
            _modsHomeActiveShown = null;
            RenderModsHome();
            PlayEnterAnimation(ModsHomeScreen, 12, 0.28);
        }
    }

    private void ModsCardStrategies_Click(object s, RoutedEventArgs e)
    {
        ShowModsStrategies();
    }

    private void ModsCardLists_Click(object s, RoutedEventArgs e)
    {
        ShowModsSubScreen(ModsListsChoiceScreen, "Списки обхода");
    }

    private void ChoiceDomainLists_Click(object s, RoutedEventArgs e)
    {
        ShowModsTypeList(ModType.List);
    }

    private void ChoiceHostsLists_Click(object s, RoutedEventArgs e)
    {
        ShowModsTypeList(ModType.Hosts);

        _ = AutoHostsModService.UpdateAutoModsMetadataAsync().ContinueWith(_ =>
            Dispatcher.Invoke(() => { if (_modsLoaded) RefreshModsLists(); }));
        _ = AutoHostsModService.RefreshAutoModFilesAsync();

        if (!_hostsWarningShown && _settings.ShowHostsInfoDialog)
        {
            _hostsWarningShown = true;
            ShowHostsWarningDialog(() => { });
        }
    }

    private void ModsCardMyMods_Click(object s, RoutedEventArgs e)
    {
        ShowModsAll();
    }

    private void ModsCardEditor_Click(object s, RoutedEventArgs e)
    {
        _fileEditorReturnScreen = null;
        try
        {
            ShowFileEditor();
        }
        catch (Exception ex)
        {
            AppendLog($"Редактор файлов не открылся: {ex}", "error");
        }
    }

    private void RefreshMods()
    {
        var activeStrategy = _settings.ActiveStrategyMods ?? [];
        var activeLists = _settings.ActiveListMods ?? [];
        var activeHosts = _settings.ActiveHostsMods ?? [];
        _allMods = ModScanner.ScanAll(activeStrategy, activeLists, activeHosts);
        RefreshModsLists();
        SyncActiveStrategyMods();
    }

    private static bool IsStrategyModCompatible(ModEntry mod) =>
        ZapretPaths.GenerationOfBatFile(ModScanner.FindStrategyBat(mod)) == ZapretPaths.Active;

    private void SyncActiveStrategyMods()
    {
        if (string.IsNullOrEmpty(_settings.ZapretPath)) return;

        ZapretConfigService.RemoveAllModConfigs();

        foreach (var mod in _allMods.Where(m => m.Type == ModType.Strategy && m.IsActive && IsStrategyModCompatible(m)))
        {
            var dirName = ModScanner.GetModDirName(mod);
            ZapretConfigService.InstallModBat(_settings.ZapretPath, mod.FolderPath, dirName);
            ZapretConfigService.InjectModConfig(_settings.ZapretPath, mod.Name, dirName);
        }
    }

    private void RefreshModsLists()
    {
        var activeNames = _currentModsTab switch
        {
            ModType.Strategy => _settings.ActiveStrategyMods ?? [],
            ModType.List => _settings.ActiveListMods ?? [],
            ModType.Hosts => _settings.ActiveHostsMods ?? [],
            _ => []
        };

        var activeMods = _allMods
            .Where(m => m.Type == _currentModsTab && m.IsActive)
            .OrderBy(m => { var idx = activeNames.IndexOf(ModScanner.GetModDirName(m)); return idx < 0 ? 999 : idx; })
            .ToList();

        var availableMods = _allMods
            .Where(m => m.Type == _currentModsTab && !m.IsActive)
            .ToList();

        if (_currentModsTab == ModType.Strategy)
        {
            AvailableList.ItemsSource = availableMods;
            ActiveList.ItemsSource = activeMods;
            AvailableList.SelectedItem = null;
            ActiveList.SelectedItem = null;

            AvailableCount.Text = availableMods.Count.ToString();
            ActiveCount.Text = activeMods.Count.ToString();
            ActiveCount.Foreground = new SolidColorBrush(activeMods.Count > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            ModsApplyBtn.IsEnabled = _strategyDirty;
            ModsApplyBtn.Style = (Style)FindResource(_strategyDirty ? "AccentBtn" : "OutlineBtn");
        }
        else if (_currentModsTab == ModType.List)
        {
            ListsAvailableList.ItemsSource = availableMods;
            ListsActiveList.ItemsSource = activeMods;
            ListsAvailableList.SelectedItem = null;
            ListsActiveList.SelectedItem = null;

            ListsAvailableCount.Text = availableMods.Count.ToString();
            ListsActiveCount.Text = activeMods.Count.ToString();
            ListsActiveCount.Foreground = new SolidColorBrush(activeMods.Count > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            ListsStatusText.Text = $"Листов: {availableMods.Count + activeMods.Count} | Активных: {activeMods.Count}";
            ListsApplyBtn.IsEnabled = _listsDirty;
            ListsApplyBtn.Style = (Style)FindResource(_listsDirty ? "AccentBtn" : "OutlineBtn");
            ResetListsArrows();
        }
        else if (_currentModsTab == ModType.Hosts)
        {
            HostsAvailableList.ItemsSource = availableMods;
            HostsActiveList.ItemsSource = activeMods;
            HostsAvailableList.SelectedItem = null;
            HostsActiveList.SelectedItem = null;

            HostsAvailableCount.Text = availableMods.Count.ToString();
            HostsActiveCount.Text = activeMods.Count.ToString();
            HostsActiveCount.Foreground = new SolidColorBrush(activeMods.Count > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            HostsStatusText.Text = $"Листов Hosts: {availableMods.Count + activeMods.Count} | Активных: {activeMods.Count}";
            HostsApplyBtn.IsEnabled = _hostsDirty;
            HostsApplyBtn.Style = (Style)FindResource(_hostsDirty ? "AccentBtn" : "OutlineBtn");
            ResetHostsArrows();
        }

        UpdateModsStatus();
        if (ModsStrategyListScreen.Visibility == Visibility.Visible)
            RenderModsStrategies();
    }

    private void UpdateModsStatus()
    {
        var currentTab = _currentModsTab;
        var allCount = _allMods.Count(m => m.Type == currentTab);

        var activeCount = currentTab switch
        {
            ModType.Strategy => ActiveList.Items.Count,
            ModType.List => ListsActiveList.Items.Count,
            ModType.Hosts => HostsActiveList.Items.Count,
            _ => 0
        };

        var availCount = currentTab switch
        {
            ModType.Strategy => AvailableList.Items.Count,
            ModType.List => ListsAvailableList.Items.Count,
            ModType.Hosts => HostsAvailableList.Items.Count,
            _ => 0
        };

        ModsHeaderStatus.Text = activeCount > 0
            ? $"ВКЛЮЧЕНО: {activeCount} модов"
            : "Нет активных";
        ModsHeaderStatus.Foreground = new SolidColorBrush(activeCount > 0
            ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
            : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

        if (currentTab == ModType.Strategy)
        {
            AvailableCount.Text = availCount.ToString();
            ActiveCount.Text = activeCount.ToString();
            ActiveCount.Foreground = new SolidColorBrush(activeCount > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        }
        else if (currentTab == ModType.List)
        {
            ListsAvailableCount.Text = availCount.ToString();
            ListsActiveCount.Text = activeCount.ToString();
            ListsActiveCount.Foreground = new SolidColorBrush(activeCount > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        }
        else if (currentTab == ModType.Hosts)
        {
            HostsAvailableCount.Text = availCount.ToString();
            HostsActiveCount.Text = activeCount.ToString();
            HostsActiveCount.Foreground = new SolidColorBrush(activeCount > 0
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        }
    }

    private void ResetArrows()
    {
        MoveRightBtn.IsEnabled = false;
        MoveLeftBtn.IsEnabled = false;
        if (MoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (MoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void MoveRightBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        MoveRightBtn.IsEnabled = false;
        MoveLeftBtn.IsEnabled = false;
        if (MoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (MoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, true);
    }

    private void MoveLeftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        MoveRightBtn.IsEnabled = false;
        MoveLeftBtn.IsEnabled = false;
        if (MoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (MoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, false);
    }

    private void CardToggleActive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ModEntry mod)
        {
            ToggleModActive(mod, !mod.IsActive);
        }
    }

    private void ToggleModActive(ModEntry mod, bool activate)
    {
        if (activate && mod.Type == ModType.Strategy && !IsStrategyModCompatible(mod))
        {
            AppendLog(ZapretPaths.Active == ZapretPaths.GenerationV2
                ? "Эта стратегия написана для Zapret 1 (в ней winws.exe). Для Zapret 2 нужна стратегия на winws2.exe. Переключитесь на Zapret 1 в настройках."
                : "Эта стратегия написана для Zapret 2 (в ней winws2.exe). Переключитесь на Zapret 2 в настройках.", "warn");
            RefreshModsLists();
            return;
        }
        if (activate && mod.Type == ModType.Hosts)
        {
            var listFile = ModScanner.FindListFile(mod);
            if (listFile != null && File.Exists(listFile))
            {
                try
                {
                    int lineCount = File.ReadLines(listFile).Count(l => !string.IsNullOrWhiteSpace(l));
                    if (lineCount > 10000)
                    {
                        ShowConfirmDialog(
                            "Внимание: Большой список",
                            $"Мод «{mod.Name}» содержит большое количество записей ({lineCount} строк).\n\nБольшое количество строк в файле hosts может сильно замедлить скорость интернета или даже полностью его отключить из-за ограничений службы DNS в Windows.\n\nВы действительно хотите включить этот мод?",
                            ok =>
                            {
                                if (ok)
                                {
                                    ExecuteToggleModActive(mod, true);
                                }
                                else
                                {
                                    mod.IsActive = false;
                                    RefreshModsLists();
                                    if (ModsMyModsScreen.Visibility == Visibility.Visible)
                                        RefreshMyMods();
                                }
                            },
                            confirmText: "Включить",
                            confirmIsDestructive: true
                        );
                        return;
                    }
                }
                catch (Exception ex)
                {
                    AppendLog($"Ошибка проверки размера мода: {ex.Message}", "error");
                }
            }
        }

        ExecuteToggleModActive(mod, activate);
    }

    private void ExecuteToggleModActive(ModEntry mod, bool activate)
    {
        mod.IsActive = activate;

        List<string> list;
        if (mod.Type == ModType.Strategy)
            list = _settings.ActiveStrategyMods;
        else if (mod.Type == ModType.List)
            list = _settings.ActiveListMods;
        else
            list = _settings.ActiveHostsMods;

        var dirName = ModScanner.GetModDirName(mod);

        if (activate)
        {
            if (!list.Contains(dirName))
                list.Add(dirName);
        }
        else
        {
            list.Remove(dirName);
        }

        SaveModsSettings();
        if (mod.Type == ModType.List) _listsDirty = true;
        else if (mod.Type == ModType.Hosts) _hostsDirty = true;
        else _strategyDirty = true;

        string? applyError = null;
        try
        {
            if (mod.Type == ModType.Strategy && !string.IsNullOrEmpty(_settings.ZapretPath))
            {
                if (activate)
                {
                    ZapretConfigService.InstallModBat(_settings.ZapretPath, mod.FolderPath, dirName);
                    ZapretConfigService.InjectModConfig(_settings.ZapretPath, mod.Name, dirName);
                }
                else
                {
                    ZapretConfigService.UninstallModBat(_settings.ZapretPath, dirName);
                    ZapretConfigService.RemoveModConfig(_settings.ZapretPath, dirName);
                }
            }
            else if (mod.Type == ModType.List)
            {
                var (ok, error) = ModActivator.ApplyListModsToAll(_allMods.Where(m => m.Type == ModType.List).ToList());
                if (!ok) applyError = error ?? "не удалось записать списки Zapret";
            }
            else if (mod.Type == ModType.Hosts)
            {
                var (ok, error) = ModActivator.ApplyHostsMods(_allMods.Where(m => m.Type == ModType.Hosts).ToList());
                if (!ok) applyError = error ?? "не удалось записать файл hosts";
                else if (activate)
                {
                    WarnAboutGeoHideConflict(mod);
                    if (dirName == YtimgPinService.ModFolderName) CheckYoutubePreviewPin();
                }
            }
        }
        catch (Exception ex)
        {
            applyError = ex.Message;
        }

        if (applyError is not null)
        {
            mod.IsActive = !activate;
            if (activate) list.Remove(dirName);
            else if (!list.Contains(dirName)) list.Add(dirName);
            SaveModsSettings();
            _modsStrategyNote = $"Не удалось {(activate ? "включить" : "выключить")} «{mod.Name}»: {applyError}";
            AppendLog(_modsStrategyNote, "error");
        }

        if (ModsMyModsScreen.Visibility == Visibility.Visible)
            RefreshMyMods();
        else
            RefreshModsLists();
    }

    private void RefreshMyMods()
    {
        var activeMods = _allMods.Where(m => m.IsActive).ToList();
        MyModsList.ItemsSource = null;
        MyModsList.ItemsSource = activeMods;
        MyModsEmptyState.Visibility = activeMods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MyModsCount.Text = activeMods.Count.ToString();
        MyModsCount.Foreground = activeMods.Count > 0
            ? new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e))
            : new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        ModsHeaderStatus.Text = activeMods.Count > 0
            ? $"ВКЛЮЧЕНО: {activeMods.Count} модов"
            : "Нет активных";
        ModsHeaderStatus.Foreground = new SolidColorBrush(activeMods.Count > 0
            ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
            : NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
    }

    private void MyModsScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
    }

    private void RecalcMyModsColumns()
    {
        if (!MyModsList.IsLoaded) return;
        double available = MyModsList.ActualWidth;
        if (available <= 0) return;

        const double targetTile = 280;
        const double gap = 12;
        int cols = Math.Max(1, (int)((available + gap) / (targetTile + gap)));
        var grid = FindVisualChild<UniformGrid>(MyModsList);
        if (grid is not null) grid.Columns = cols;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void ListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            var item = FindListBoxItem(e.OriginalSource as DependencyObject);
            if (item?.DataContext is ModEntry mod)
            {
                _dragMod = mod;
                _dragFromActive = listBox == ActiveList;
                _dragStartPoint = e.GetPosition(null);
                _isDragPending = true;
            }
            else
            { }
        }
    }

    private void ListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragPending || e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(null);
        var diff = _dragStartPoint - pos;

        if (Math.Abs(diff.X) > 4 || Math.Abs(diff.Y) > 4)
        {
            _isDragPending = false;
            if (_dragMod != null && sender is ListBox listBox)
            {
                DragDrop.DoDragDrop(listBox, _dragMod, DragDropEffects.Move);
            }
        }
    }

    private void ListBox_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(typeof(ModEntry)) is ModEntry ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void AvailableList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (_dragFromActive)
            ToggleModActive(_dragMod, false);
        _dragMod = null;
        RemoveDragAdorner();
    }

    private void ActiveList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (!_dragFromActive)
            ToggleModActive(_dragMod, true);
        _dragMod = null;
        RemoveDragAdorner();
    }

    private void RemoveDragAdorner()
    {
        if (_currentDragAdorner is null) return;
        var layer = AdornerLayer.GetAdornerLayer(_currentDragAdorner.AdornedElement);
        layer?.Remove(_currentDragAdorner);
        _currentDragAdorner = null;
    }

    private static ListBoxItem? FindListBoxItem(DependencyObject? element)
    {
        while (element is not null and not ListBoxItem)
        {
            try { element = VisualTreeHelper.GetParent(element); }
            catch { break; }
        }
        return element as ListBoxItem;
    }

    private void CreateModBtn_Click(object sender, RoutedEventArgs e)
    {
        var type = _currentModsTab;
        var dialog = new CreateModWindow(type);
        dialog.Owner = this;

        if (dialog.ShowDialog() == true && dialog.CreatedEntry is not null)
        {
            _allMods.Add(dialog.CreatedEntry);
            SaveModsSettings();
            if (dialog.CreatedEntry.IsActive)
            {
                if (_currentModsTab == ModType.Strategy) _strategyDirty = true;
                else if (_currentModsTab == ModType.List) _listsDirty = true;
                else if (_currentModsTab == ModType.Hosts) _hostsDirty = true;
            }
            RefreshModsLists();
            if (ModsMyModsScreen.Visibility == Visibility.Visible)
                RefreshMyMods();
        }
    }

    private async void ModsImportBtn_Click(object sender, RoutedEventArgs e)
    {
        var openDialog = new OpenFileDialog
        {
            Filter = "NetFix Mod (*.netfix-mod)|*.netfix-mod|All files (*.*)|*.*",
            Title = "Выберите файл мода",
        };

        if (openDialog.ShowDialog() == true)
            await ModsImportModAsync(openDialog.FileName);
    }

    private async Task ModsImportModAsync(string zipPath)
    {
        await ShowModImportAsync(zipPath);
    }

    private void ModsApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveModsSettings();

        var title = _currentModsTab switch
        {
            ModType.Strategy => "Применение стратегий",
            ModType.List => "Применение списков",
            ModType.Hosts => "Применение Hosts-файла",
            _ => "Применение изменений"
        };
        var message = _currentModsTab switch
        {
            ModType.Strategy => "Сохранить порядок .bat стратегий?",
            ModType.List => "Применить активные списки доменов?",
            ModType.Hosts => "Применить активные Hosts-моды к системному файлу hosts?",
            _ => "Применить изменения?"
        };

        ShowConfirmDialog(title, message, ok =>
        {
            if (!ok) return;

            if (_currentModsTab == ModType.List)
            {
                var allLists = _allMods.Where(m => m.Type == ModType.List).ToList();
                var (success, error) = ModActivator.ApplyListModsToAll(allLists);
                if (!success)
                    ShowModsError(error ?? "Ошибка применения");
                else
                    ShowModsSuccess("Списки доменов применены");
                _listsDirty = false;
            }
            else if (_currentModsTab == ModType.Hosts)
            {
                var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
                var activeAutoMods = allHosts.Where(m => m.IsActive).ToList();

                ModsStatusText.Text = "Загрузка авто-списков...";
                ModsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

                _ = AutoHostsModService.DownloadAutoModsFilesAsync(activeAutoMods).ContinueWith(t =>
                    Dispatcher.Invoke(() =>
                    {
                        // без свежих авто-списков в hosts лучше ничего не писать
                        if (t.IsFaulted || !t.Result)
                        {
                            ShowModsError("Не удалось загрузить авто-списки. Hosts не применены.");
                            return;
                        }

                        var (success, error) = ModActivator.ApplyHostsMods(allHosts);
                        if (!success)
                            ShowModsError(error ?? "Ошибка применения");
                        else
                            ShowModsSuccess("Hosts-файлы применены");
                        _hostsDirty = false;
                        RefreshModsLists();
                    }));
                return;
            }
            else
            {
                ShowModsSuccess("Порядок стратегий сохранён");
                _strategyDirty = false;
            }

            RefreshModsLists();
        }, confirmText: "Применить", confirmIsDestructive: false);
    }

    private void MyModsApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveModsSettings();
        ShowConfirmDialog("Применение модов", "Применить активные моды?", ok =>
        {
            if (!ok) return;

            var allLists = _allMods.Where(m => m.Type == ModType.List).ToList();
            var (listOk, listErr) = ModActivator.ApplyListModsToAll(allLists);
            if (!listOk)
            {
                ShowModsError(listErr ?? "Ошибка применения списков");
                return;
            }
            _listsDirty = false;

            var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
            var (hostsOk, hostsErr) = ModActivator.ApplyHostsMods(allHosts);
            if (!hostsOk)
            {
                ShowModsError(hostsErr ?? "Ошибка применения hosts");
                return;
            }
            _hostsDirty = false;
            ShowModsSuccess("Активные моды применены");
        }, confirmText: "Применить", confirmIsDestructive: false);
    }

    private void RefreshMods_Click(object sender, RoutedEventArgs e) => RefreshMods();

    private void AvailableList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        ActiveList.SelectedItem = null;
        MoveRightBtn.IsEnabled = true;
        MoveLeftBtn.IsEnabled = false;
        if (MoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
        if (MoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void ActiveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        AvailableList.SelectedItem = null;
        MoveRightBtn.IsEnabled = false;
        MoveLeftBtn.IsEnabled = true;
        if (MoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (MoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x50, 0x90, 0xd0));
    }

    private async void ExportSingleMod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ModEntry mod) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = mod.Name,
            DefaultExt = ".netfix-mod",
            Filter = "NetFix Mod (*.netfix-mod)|*.netfix-mod|ZIP Archive (*.zip)|*.zip"
        };

        if (dlg.ShowDialog() != true) return;

        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"NetFix_Export_{Guid.NewGuid()}");
        try
        {
            Directory.CreateDirectory(dir);
            var result = await ModPackager.ExportAsync(mod, dir);
            File.Copy(result, dlg.FileName, overwrite: true);
            AppendLog($"Мод «{mod.Name}» экспортирован", "ok");
            ShowNotification("Мод экспортирован", dlg.FileName, isError: false);
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось экспортировать мод «{mod.Name}»: {ex.Message}", "error");
            ShowNotification("Не удалось экспортировать мод", ex.Message, isError: true);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    private void EditModCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ModEntry mod) return;
        OpenModInFileEditor(mod);
    }

    private void OpenModLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ModEntry mod) return;
        if (Directory.Exists(mod.FolderPath))
            Process.Start("explorer.exe", mod.FolderPath);
    }

    private void MyModCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.DataContext is not ModEntry mod) return;
        OpenModInFileEditor(mod);
    }

    private void EditorOpenFileLocation_Click(object sender, RoutedEventArgs e)
    {
        if (ModsEditorFileList.SelectedItem is FileListItem item && !string.IsNullOrEmpty(item.FilePath))
        {
            var dir = System.IO.Path.GetDirectoryName(item.FilePath);
            if (Directory.Exists(dir))
                Process.Start("explorer.exe", dir);
        }
    }

    private async void EditorAddFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Создать новый файл",
            Filter = "Все поддерживаемые (*.bat;*.txt)|*.bat;*.txt",
            InitialDirectory = ZapretPaths.ActiveRoot,
            OverwritePrompt = true
        };

        if (dialog.ShowDialog() == true)
        {
            await File.WriteAllTextAsync(dialog.FileName, "");
            LoadEditorFileLists();

            for (int i = 0; i < ModsEditorFileList.Items.Count; i++)
            {
                if (ModsEditorFileList.Items[i] is FileListItem fi && fi.FilePath == dialog.FileName)
                {
                    ModsEditorFileList.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private void DeleteModCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ModEntry mod) return;
        if (mod.IsAutoMod) return;

        ShowConfirmDialog(
            "Удалить мод?",
            $"Мод «{mod.Name}» будет удалён безвозвратно.",
            confirmed =>
            {
                if (!confirmed) return;

                try
                {
                    if (mod.Type == ModType.List)
                    {
                        var lists = _allMods.Where(m => m.Type == ModType.List)
                            .Select(m => ReferenceEquals(m, mod) ? m with { IsActive = false } : m)
                            .ToList();
                        var (ok, error) = ModActivator.ApplyListModsToAll(lists);
                        if (!ok) throw new IOException(error);
                    }

                    if (Directory.Exists(mod.FolderPath))
                        Directory.Delete(mod.FolderPath, true);
                }
                catch (Exception ex)
                {
                    var message = ex.Message;
                    if (mod.Type == ModType.List)
                    {
                        var (restored, restoreError) = ModActivator.ApplyListModsToAll(_allMods.Where(m => m.Type == ModType.List).ToList());
                        if (!restored) message += $"\n\nСписки Zapret тоже не вернулись: {restoreError}";
                    }
                    AppendLog($"Не удалось удалить мод «{mod.Name}»: {ex.Message}", "error");
                    ShowNotification("Не удалось удалить мод", message, isError: true);
                    return;
                }

                _allMods.Remove(mod);
                SaveModsSettings();
                if (mod.IsActive)
                {
                    if (mod.Type == ModType.List) _listsDirty = true;
                    else if (mod.Type == ModType.Hosts) _hostsDirty = true;
                    else _strategyDirty = true;
                }

                if (mod.Type == ModType.Hosts)
                {
                    var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
                    var (hostsApplied, hostsError) = ModActivator.ApplyHostsMods(allHosts);
                    if (!hostsApplied)
                    {
                        AppendLog($"Мод удалён, но hosts не обновлён: {hostsError}", "error");
                        ShowNotification("Мод удалён, но hosts не обновлён", hostsError ?? "Не удалось записать файл hosts", isError: true);
                    }
                }

                RefreshModsLists();
                RefreshMyMods();
                ShowModsSuccess($"Мод '{mod.Name}' удалён");
            });
    }

    private void SaveModsSettings() => SettingsService.Save(_settings);

    private void ShowModsError(string message)
    {
        ModsStatusText.Text = $"{message}";
        ModsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
    }

    private void ShowModsSuccess(string message)
    {
        ModsStatusText.Text = $"{message}";
        ModsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
    }

    private void OnModCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid grid)
        {
            double radius = 9;
            if (grid.Parent is Border parentBorder && parentBorder.CornerRadius.TopLeft > 10)
                radius = Math.Max(0, parentBorder.CornerRadius.TopLeft - 1);

            double w = Math.Max(0, e.NewSize.Width - 2);
            double h = Math.Max(0, e.NewSize.Height - 2);
            grid.Clip = new RectangleGeometry(new Rect(1, 1, w, h), radius, radius);
        }
    }

    private string? _modsEditorFilePath;

    private ListBox? _editorFileList;
    private TextBox? _editorTextBox;
    private Button? _editorResetBtn;
    private Button? _editorSaveBtn;
    private TextBlock? _editorZoomLevel;
    private bool _editorLoaded;

    private sealed record FileListItem(
        string Display,
        string? FilePath,
        bool IsHeader,
        FontWeight FontWeight,
        Brush Foreground,
        Thickness Padding,
        string FontFamily = "Consolas",
        double FontSize = 12
    );

    private void EnsureEditorControls()
    {
        if (_editorLoaded) return;
        _editorLoaded = true;
        _editorFileList = FindName("ModsEditorFileList") as ListBox;
        _editorTextBox = FindName("ModsEditorTextBox") as TextBox;
        _editorResetBtn = FindName("ModsEditorResetBtn") as Button;
        _editorSaveBtn = FindName("ModsEditorSaveBtn") as Button;
        _editorZoomLevel = FindName("EditorZoomLevel") as TextBlock;
    }

    private void LoadEditorFileLists(string? folderPath = null)
    {
        EnsureEditorControls();
        if (_editorFileList is null) { ModsStatusText.Text = "Ошибка инициализации редактора"; return; }

        _editorFileList.Items.Clear();

        if (folderPath is not null)
        {
            var items = new List<FileListItem>();
            items.Add(new FileListItem("← Назад", null, false,
                FontWeights.Normal, new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88)),
                new Thickness(12, 6, 12, 6), "Segoe UI", 12));
            AddFolderFiles(items, folderPath);
            foreach (var item in items)
                _editorFileList.Items.Add(item);
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is FileListItem fi && !fi.IsHeader && fi.FilePath is not null)
                { _editorFileList.SelectedIndex = i; break; }
            }
            return;
        }

        AddFolderFiles(_editorFileList.Items, Path.Combine(ZapretPaths.ActiveRoot, "lists"), "Листы:", "*.txt");
        AddFolderFiles(_editorFileList.Items, ZapretPaths.ActiveRoot, "Bat файлы:", "*.bat");

        AddModFolders(_editorFileList.Items);

        var hostsPath = Services.Mods.ModActivator.GetSystemHostsPath();
        if (File.Exists(hostsPath))
        {
            _editorFileList.Items.Add(MakeHeader("Системный hosts:"));
            _editorFileList.Items.Add(MakeFile("hosts", hostsPath));
        }

        if (_editorFileList.Items.Count > 0)
        {
            for (int i = 0; i < _editorFileList.Items.Count; i++)
            {
                if (_editorFileList.Items[i] is FileListItem fi && !fi.IsHeader)
                {
                    _editorFileList.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private static FileListItem MakeHeader(string text) => new(
        Display: text,
        FilePath: null,
        IsHeader: true,
        FontFamily: "Segoe UI",
        FontSize: 11,
        FontWeight: FontWeights.Bold,
        Foreground: new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x66, 0x66, 0x69)),
        Padding: new Thickness(12, 10, 12, 4)
    );

    private static FileListItem MakeSubHeader(string text) => new(
        Display: text,
        FilePath: null,
        IsHeader: true,
        FontFamily: "Segoe UI",
        FontSize: 10,
        FontWeight: FontWeights.SemiBold,
        Foreground: new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x77, 0x77, 0x7a)),
        Padding: new Thickness(20, 6, 12, 2)
    );

    private static FileListItem MakeFile(string fileName, string fullPath) => new(
        Display: fileName,
        FilePath: fullPath,
        IsHeader: false,
        FontFamily: "Consolas",
        FontSize: 12,
        FontWeight: FontWeights.Normal,
        Foreground: new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xbb, 0xbb, 0xbb)),
        Padding: new Thickness(24, 6, 12, 6)
    );

    private static void AddFolderFiles(System.Collections.IList items, string dir, string? header = null, string? pattern = null)
    {
        if (!Directory.Exists(dir)) return;

        if (header is null && pattern is null)
        {
            foreach (var f in Directory.GetFiles(dir).OrderBy(f => System.IO.Path.GetFileName(f)))
                items.Add(MakeFile(System.IO.Path.GetFileName(f), f));
            return;
        }

        if (header is not null)
            items.Add(MakeHeader(header));
        if (pattern is not null)
        {
            foreach (var f in Directory.GetFiles(dir, pattern)
                .Where(f => !System.IO.Path.GetFileName(f).Equals("service.bat", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => System.IO.Path.GetFileName(f)))
                items.Add(MakeFile(System.IO.Path.GetFileName(f), f));
        }
    }

    private static void AddModFolders(System.Collections.IList items)
    {
        var modsDir = Path.Combine(AppContext.BaseDirectory, "Mods");
        if (!Directory.Exists(modsDir)) return;

        items.Add(MakeHeader("Моды:"));

        var strategiesDir = Path.Combine(modsDir, "strategies");
        if (Directory.Exists(strategiesDir))
        {
            items.Add(MakeSubHeader("strategies:"));
            foreach (var dir in Directory.GetDirectories(strategiesDir).OrderBy(d => System.IO.Path.GetFileName(d)))
            {
                var name = System.IO.Path.GetFileName(dir);
                items.Add(MakeFile(name, dir));
            }
        }

        var listsDir = Path.Combine(modsDir, "lists");
        if (Directory.Exists(listsDir))
        {
            items.Add(MakeSubHeader("lists:"));
            foreach (var dir in Directory.GetDirectories(listsDir).OrderBy(d => System.IO.Path.GetFileName(d)))
            {
                var name = System.IO.Path.GetFileName(dir);
                items.Add(MakeFile(name, dir));
            }
        }

        var hostsDir = Path.Combine(modsDir, "hosts");
        if (Directory.Exists(hostsDir))
        {
            items.Add(MakeSubHeader("hosts:"));
            foreach (var dir in Directory.GetDirectories(hostsDir).OrderBy(d => System.IO.Path.GetFileName(d)))
            {
                var name = System.IO.Path.GetFileName(dir);
                items.Add(MakeFile(name, dir));
            }
        }
    }

    private void ModsEditorFileList_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        EnsureEditorControls();
        if (_editorFileList?.SelectedItem is not FileListItem fi || fi.IsHeader)
        {
            if (_editorTextBox is not null)
                _editorTextBox.Text = "";
            return;
        }

        if (fi.Display == "← Назад")
        {
            LoadEditorFileLists();
            return;
        }

        if (fi.FilePath is null)
        {
            if (_editorTextBox is not null)
                _editorTextBox.Text = "";
            return;
        }

        if (Directory.Exists(fi.FilePath))
        {
            LoadEditorFileLists(fi.FilePath);
            return;
        }

        _modsEditorFilePath = fi.FilePath;

        try
        {
            if (_editorTextBox is not null)
                _editorTextBox.Text = File.ReadAllText(_modsEditorFilePath, Encoding.UTF8);
        }
        catch
        {
            if (_editorTextBox is not null)
                _editorTextBox.Text = "Ошибка чтения файла";
        }
    }

    private void ModsEditorSaveBtn_Click(object s, RoutedEventArgs e)
    {
        EnsureEditorControls();
        if (_modsEditorFilePath is null || _editorTextBox is null) return;

        ShowConfirmDialog(
            "Сохранение",
            $"Сохранить изменения в «{System.IO.Path.GetFileName(_modsEditorFilePath)}»?",
            ok =>
            {
                if (!ok) return;
                try
                {
                    File.WriteAllText(_modsEditorFilePath, _editorTextBox.Text, Encoding.UTF8);

                    var editedMod = _allMods.FirstOrDefault(m =>
                        _modsEditorFilePath.StartsWith(m.FolderPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

                    if (editedMod is not null)
                    {
                        if (editedMod.Type == ModType.List)
                        {
                            var allLists = _allMods.Where(m => m.Type == ModType.List).ToList();
                            var (success, error) = ModActivator.ApplyListModsToAll(allLists);
                            if (!success)
                                ModsStatusText.Text = $"Сохранено, но ошибка применения: {error}";
                        }
                        else if (editedMod.Type == ModType.Hosts)
                        {
                            var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
                            var (success, error) = ModActivator.ApplyHostsMods(allHosts);
                            if (!success)
                                ModsStatusText.Text = $"Сохранено, но ошибка применения: {error}";
                        }
                    }

                    var strategyNames = _settings.ActiveStrategyMods ?? [];
                    var listNames = _settings.ActiveListMods ?? [];
                    var hostsNames = _settings.ActiveHostsMods ?? [];
                    _allMods = ModScanner.ScanAll(strategyNames, listNames, hostsNames);
                    SyncActiveStrategyMods();
                    RefreshModsLists();
                    if (ModsMyModsScreen.Visibility == Visibility.Visible)
                        RefreshMyMods();

                    ModsStatusText.Text = $"Сохранено и применено: {System.IO.Path.GetFileName(_modsEditorFilePath)}";
                    ModsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                }
                catch (Exception ex)
                {
                    ModsStatusText.Text = $"Ошибка: {ex.Message}";
                    ModsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                }
            },
            confirmText: "Сохранить",
            confirmIsDestructive: false);
    }

    private void ModsEditorResetBtn_Click(object s, RoutedEventArgs e)
    {
        EnsureEditorControls();
        if (_modsEditorFilePath is null || _editorTextBox is null) return;

        ShowConfirmDialog(
            "Сброс",
            "Сбросить изменения? Все несохранённые изменения будут потеряны.",
            ok =>
            {
                if (!ok) return;
                try
                {
                    _editorTextBox.Text = File.ReadAllText(_modsEditorFilePath, Encoding.UTF8);
                }
                catch { }
            },
            confirmText: "Сбросить");
    }

    private void UpdateZoomDisplay()
    {
        if (_editorTextBox is not null && _editorZoomLevel is not null)
            _editorZoomLevel.Text = _editorTextBox.FontSize.ToString("0.0");
    }

    private void EditorZoomIn_Click(object sender, RoutedEventArgs e)
    {
        EnsureEditorControls();
        if (_editorTextBox is null) return;
        _editorTextBox.FontSize = Math.Min(40, _editorTextBox.FontSize + 1);
        UpdateZoomDisplay();
    }

    private void EditorZoomOut_Click(object sender, RoutedEventArgs e)
    {
        EnsureEditorControls();
        if (_editorTextBox is null) return;
        _editorTextBox.FontSize = Math.Max(6, _editorTextBox.FontSize - 1);
        UpdateZoomDisplay();
    }

    private void ModsEditorTextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || _editorTextBox is null) return;
        _editorTextBox.FontSize = Math.Clamp(
            _editorTextBox.FontSize + (e.Delta > 0 ? 1 : -1), 6, 40);
        UpdateZoomDisplay();
        e.Handled = true;
    }

    private void ResetListsArrows()
    {
        ListsMoveRightBtn.IsEnabled = false;
        ListsMoveLeftBtn.IsEnabled = false;
        if (ListsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (ListsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void ListsMoveRightBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        ListsMoveRightBtn.IsEnabled = false;
        ListsMoveLeftBtn.IsEnabled = false;
        if (ListsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (ListsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, true);
    }

    private void ListsMoveLeftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        ListsMoveRightBtn.IsEnabled = false;
        ListsMoveLeftBtn.IsEnabled = false;
        if (ListsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (ListsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, false);
    }

    private void ListsAvailableList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        ListsActiveList.SelectedItem = null;
        ListsMoveRightBtn.IsEnabled = true;
        ListsMoveLeftBtn.IsEnabled = false;
        if (ListsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
        if (ListsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void ListsActiveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        ListsAvailableList.SelectedItem = null;
        ListsMoveRightBtn.IsEnabled = false;
        ListsMoveLeftBtn.IsEnabled = true;
        if (ListsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (ListsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x50, 0x90, 0xd0));
    }

    private void ListsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            var item = FindListBoxItem(e.OriginalSource as DependencyObject);
            if (item?.DataContext is ModEntry mod)
            {
                _dragMod = mod;
                _dragFromActive = listBox == ListsActiveList;
                _dragStartPoint = e.GetPosition(null);
                _isDragPending = true;
            }
            else
            { }
        }
    }

    private void ListsAvailableList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (_dragFromActive)
            ToggleModActive(_dragMod, false);
        _dragMod = null;
        RemoveDragAdorner();
    }

    private void ListsActiveList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (!_dragFromActive)
            ToggleModActive(_dragMod, true);
        _dragMod = null;
        RemoveDragAdorner();
    }
    private void ListsCreateBtn_Click(object sender, RoutedEventArgs e)
    {
        _currentModsTab = ModType.List;
        CreateModBtn_Click(sender, e);
    }

    private void HostsCreateBtn_Click(object sender, RoutedEventArgs e)
    {
        _currentModsTab = ModType.Hosts;
        CreateModBtn_Click(sender, e);
    }

    private async Task ImportModInternalAsync(ModType defaultType)
    {
        var openDialog = new OpenFileDialog
        {
            Filter = "NetFix Mod (*.netfix-mod)|*.netfix-mod|All files (*.*)|*.*",
            Title = "Выберите файл мода",
        };

        var statusText = defaultType == ModType.Hosts ? HostsStatusText : ListsStatusText;

        if (openDialog.ShowDialog() == true)
        {
            var (meta, readError) = await ModPackager.ReadModMetaFromArchive(openDialog.FileName);
            if (meta is null || readError is not null)
            {
                statusText.Text = $"Ошибка: {readError ?? "Не удалось прочитать"}";
                statusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                return;
            }

            var importDialog = new ImportModWindow(meta);
            importDialog.Owner = this;

            if (importDialog.ShowDialog() == true)
            {
                var activeStrategy = _settings.ActiveStrategyMods ?? [];
                var activeLists = _settings.ActiveListMods ?? [];
                var activeHosts = _settings.ActiveHostsMods ?? [];
                var (entry, importError) = await ModPackager.ImportAsync(openDialog.FileName, activeStrategy, activeLists, activeHosts);

                if (entry is not null)
                {
                    _allMods.Add(entry);
                    SaveModsSettings();
                    if (entry.IsActive)
                    {
                        if (entry.Type == ModType.List) _listsDirty = true;
                        else if (entry.Type == ModType.Hosts) _hostsDirty = true;
                        else _strategyDirty = true;
                    }
                    RefreshModsLists();
                    statusText.Text = $"Мод '{meta.Name}' импортирован";
                    statusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                }
                else
                {
                    statusText.Text = $"{importError ?? "Ошибка импорта"}";
                    statusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                }
            }
        }
    }

    private async void ListsImportBtn_Click(object sender, RoutedEventArgs e)
    {
        await ImportModInternalAsync(ModType.List);
    }

    private async void HostsImportBtn_Click(object sender, RoutedEventArgs e)
    {
        await ImportModInternalAsync(ModType.Hosts);
    }

    private void HostsOpenFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        var dir = Path.GetDirectoryName(hostsPath);
        if (Directory.Exists(dir))
        {
            try
            {
                Process.Start("explorer.exe", $"/select,\"{hostsPath}\"");
            }
            catch
            {
                Process.Start("explorer.exe", dir);
            }
        }
    }

    private void HostsResetBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowConfirmDialog(
            "Пересоздание Hosts-файла",
            "Вы уверены, что хотите пересоздать системный файл hosts? Все активные hosts-моды будут отключены и перенесены в доступные, а текущие записи в файле hosts стерты и заменены стандартным шаблоном.",
            ok =>
            {
                if (!ok) return;
                try
                {
                    var hostsPath = ModActivator.GetSystemHostsPath();
                    var dir = Path.GetDirectoryName(hostsPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
                    foreach (var mod in allHosts)
                    {
                        mod.IsActive = false;
                    }
                    _settings.ActiveHostsMods.Clear();
                    SaveModsSettings();

                    var sb = new StringBuilder();
                    sb.AppendLine("# Copyright (c) 1993-2009 Microsoft Corp.");
                    sb.AppendLine("#");
                    sb.AppendLine("# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.");
                    sb.AppendLine("#");
                    sb.AppendLine("# This file contains the mappings of IP addresses to host names. Each");
                    sb.AppendLine("# entry should be kept on an individual line. The IP address should");
                    sb.AppendLine("# be placed in the first column followed by the corresponding host name.");
                    sb.AppendLine("# The IP address and the host name should be separated by at least one");
                    sb.AppendLine("# space.");
                    sb.AppendLine("#");
                    sb.AppendLine("# Additionally, comments (such as these) may be inserted on individual");
                    sb.AppendLine("# lines or following the machine name denoted by a '#' symbol.");
                    sb.AppendLine("#");
                    sb.AppendLine("# For example:");
                    sb.AppendLine("#");
                    sb.AppendLine("#      102.54.94.97     rhino.acme.com          # source server");
                    sb.AppendLine("#       38.25.63.10     x.acme.com              # x client host");
                    sb.AppendLine();
                    sb.AppendLine("# localhost name resolution is handled within DNS itself.");
                    sb.AppendLine("#	127.0.0.1       localhost");
                    sb.AppendLine("#	::1             localhost");
                    sb.AppendLine();
                    sb.AppendLine("149.154.167.220 my.telegram.org");
                    sb.AppendLine("149.154.167.220 oauth.telegram.org");
                    sb.AppendLine("149.154.167.220 cdn.telesco.pe");
                    sb.AppendLine("149.154.167.220 cdn1.telesco.pe");
                    sb.AppendLine("149.154.167.220 cdn2.telesco.pe");
                    sb.AppendLine("149.154.167.220 cdn3.telesco.pe");
                    sb.AppendLine("149.154.167.220 cdn4.telesco.pe");
                    sb.AppendLine("149.154.167.220 cdn5.telesco.pe");
                    sb.AppendLine("149.154.167.220 core.telegram.org");
                    sb.AppendLine("149.154.167.220 zws4.web.telegram.org");
                    sb.AppendLine("149.154.167.220 vesta.web.telegram.org");
                    sb.AppendLine("149.154.167.220 vesta-1.web.telegram.org");
                    sb.AppendLine("149.154.167.220 venus-1.web.telegram.org");
                    sb.AppendLine("149.154.167.220 telegram.me");
                    sb.AppendLine("149.154.167.220 telegram.dog");
                    sb.AppendLine("149.154.167.220 telegram.space");
                    sb.AppendLine("149.154.167.220 telesco.pe");
                    sb.AppendLine("149.154.167.220 tg.dev");
                    sb.AppendLine("149.154.167.220 telegram.org");
                    sb.AppendLine("149.154.167.220 t.me");
                    sb.AppendLine("149.154.167.220 api.telegram.org");
                    sb.AppendLine("149.154.167.220 td.telegram.org");
                    sb.AppendLine("149.154.167.220 venus.web.telegram.org");
                    sb.AppendLine("149.154.167.220 web.telegram.org");
                    sb.AppendLine("149.154.167.220 kws2-1.web.telegram.org");
                    sb.AppendLine("149.154.167.220 kws2.web.telegram.org");
                    sb.AppendLine("149.154.167.220 kws4-1.web.telegram.org");
                    sb.AppendLine("149.154.167.220 kws4.web.telegram.org");
                    sb.AppendLine("149.154.167.220 zws2-1.web.telegram.org");
                    sb.AppendLine("149.154.167.220 zws2.web.telegram.org");
                    sb.AppendLine("149.154.167.220 zws4-1.web.telegram.org");
                    sb.AppendLine();
                    sb.AppendLine("185.199.109.133 raw.githubusercontent.com");
                    sb.AppendLine("185.199.109.133 release-assets.githubusercontent.com");
                    sb.AppendLine("185.199.108.133 private-user-images.githubusercontent.com");
                    sb.AppendLine("185.199.108.133 gist.githubusercontent.com");
                    sb.AppendLine("185.199.108.133 avatars.githubusercontent.com");
                    sb.AppendLine();
                    for (int i = 10000; i <= 10199; i++)
                    {
                        sb.AppendLine($"104.25.158.178 finland{i}.discord.media");
                    }

                    File.WriteAllText(hostsPath, sb.ToString(), Encoding.UTF8);

                    HostsStatusText.Text = "Hosts-файл успешно пересоздан, все моды деактивированы";
                    HostsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                    _hostsDirty = false;
                    RefreshModsLists();
                    if (ModsMyModsScreen.Visibility == Visibility.Visible)
                        RefreshMyMods();
                }
                catch (Exception ex)
                {
                    HostsStatusText.Text = "Ошибка: " + ex.Message;
                    HostsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                }
            },
            confirmText: "Пересоздать",
            confirmIsDestructive: true
        );
    }

    private void ListsApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveModsSettings();

        ShowConfirmDialog("Применение списков", "Применить активные списки доменов?", ok =>
        {
            if (!ok) return;

            var allLists = _allMods.Where(m => m.Type == ModType.List).ToList();
            var (success, error) = ModActivator.ApplyListModsToAll(allLists);
            if (!success)
            {
                ListsStatusText.Text = $"{error ?? "Ошибка применения"}";
                ListsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
            }
            else
            {
                ListsStatusText.Text = "Списки доменов применены";
                ListsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
            }
            _listsDirty = false;
            RefreshModsLists();
        }, confirmText: "Применить", confirmIsDestructive: false);
    }

    private void HostsApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveModsSettings();

        ShowConfirmDialog("Применение Hosts-файла", "Применить активные Hosts-моды к системному файлу hosts?", ok =>
        {
            if (!ok) return;

            var allHosts = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
            var (success, error) = ModActivator.ApplyHostsMods(allHosts);
            if (!success)
            {
                HostsStatusText.Text = $"{error ?? "Ошибка применения"}";
                HostsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
            }
            else
            {
                HostsStatusText.Text = "Hosts-файлы применены";
                HostsStatusText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
            }
            _hostsDirty = false;
            RefreshModsLists();
        }, confirmText: "Применить", confirmIsDestructive: false);
    }

    private void ResetHostsArrows()
    {
        HostsMoveRightBtn.IsEnabled = false;
        HostsMoveLeftBtn.IsEnabled = false;
        if (HostsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (HostsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void HostsMoveRightBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        HostsMoveRightBtn.IsEnabled = false;
        HostsMoveLeftBtn.IsEnabled = false;
        if (HostsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (HostsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, true);
    }

    private void HostsMoveLeftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingToggleMod is not ModEntry mod)
        {
            return;
        }

        HostsMoveRightBtn.IsEnabled = false;
        HostsMoveLeftBtn.IsEnabled = false;
        if (HostsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (HostsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));

        _pendingToggleMod = null;
        ToggleModActive(mod, false);
    }

    private void HostsAvailableList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        HostsActiveList.SelectedItem = null;
        HostsMoveRightBtn.IsEnabled = true;
        HostsMoveLeftBtn.IsEnabled = false;
        if (HostsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
        if (HostsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
    }

    private void HostsActiveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _isDragPending = false;
        _pendingToggleMod = e.AddedItems.Count > 0 ? e.AddedItems[0] as ModEntry : null;

        if (_pendingToggleMod is null) return;

        HostsAvailableList.SelectedItem = null;
        HostsMoveRightBtn.IsEnabled = false;
        HostsMoveLeftBtn.IsEnabled = true;
        if (HostsMoveRightBtn.Content is System.Windows.Shapes.Path rp)
            rp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x58));
        if (HostsMoveLeftBtn.Content is System.Windows.Shapes.Path lp)
            lp.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
    }

    private void HostsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            var item = FindListBoxItem(e.OriginalSource as DependencyObject);
            if (item?.DataContext is ModEntry mod)
            {
                _dragMod = mod;
                _dragFromActive = listBox == HostsActiveList;
                _dragStartPoint = e.GetPosition(null);
                _isDragPending = true;
            }
            else
            { }
        }
    }

    private void HostsAvailableList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (_dragFromActive)
            ToggleModActive(_dragMod, false);
        _dragMod = null;
        RemoveDragAdorner();
    }

    private void HostsActiveList_Drop(object sender, DragEventArgs e)
    {
        if (_dragMod is null) return;
        if (!_dragFromActive)
            ToggleModActive(_dragMod, true);
        _dragMod = null;
        RemoveDragAdorner();
    }

    private void UpdateComponentsBtn_Click(object s, RoutedEventArgs e)
    {
        ShowUpdateComponentsDialog();
    }

    private async void FixServiceBtn_Click(object s, RoutedEventArgs e)
    {
        if (_zapretRepairRunning || RefuseWhileServiceSwitching()) return;

        if (string.IsNullOrEmpty(_settings.ZapretPath) || !File.Exists(_settings.ZapretPath))
        {
            AppendLog($"Zapret не найден: {_settings.ZapretPath}", "error");
            return;
        }

        UiLog("Исправить: КЛИК, начинаю ремонт службы");
        _zapretRepairRunning = true;
        FixServiceBtn.IsEnabled = false;
        BeginZapretOperation(ServiceToggleState.Starting);

        try
        {
            AppendLog("ИСПРАВЛЕНИЕ ZAPRET", "system");

            var serviceBat = ZapretPaths.ActiveServiceBat;
            if (!File.Exists(serviceBat))
            {
                AppendLog($"service.bat не найден: {serviceBat}", "error");
                return;
            }

            AppendLog($"Запускаю {serviceBat}...", "info");
            await RunServiceBatAndExitAsync(serviceBat);

            var cache = ZapretConfigService.LoadCache();
            var config = cache?.CurrentConfig;
            if (string.IsNullOrEmpty(config))
            {
                AppendLog("Стратегия не выбрана. Выберите её: «Сервисы» → «Стратегия».", "warn");
                return;
            }

            AppendLog($"Создаю службу заново с конфигом {config}...", "info");
            if (await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, config))
            {
                AppendLog("Zapret запущен", "ok");
                _zapretToggleFails = 0;
                _mainZapretStartFails = 0;
            }
            else
            {
                AppendLog(ZapretConfigService.LastApplyError ?? "Не удалось запустить Zapret", "error");
            }
        }
        catch (Exception ex)
        {
            UiLog($"Исправить: исключение {ex.GetType().Name}: {ex.Message}");
            AppendLog($"Ошибка: {ex.Message}", "error");
        }
        finally
        {
            UiLog("Исправить: завершено");
            FixServiceBtn.IsEnabled = true;
            _zapretRepairRunning = false;
            EndZapretOperation();
        }
    }

    private async Task RunServiceBatAndExitAsync(string serviceBat)
    {
        using var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{serviceBat}\" admin")
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardInput = true,
            WorkingDirectory = Path.GetDirectoryName(serviceBat) ?? ZapretPaths.ActiveRoot
        });
        if (proc is null) return;

        await Task.Delay(3000);
        if (!proc.HasExited)
            await proc.StandardInput.WriteLineAsync("0");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await proc.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            UiLog("Исправить: service.bat не закрылся за 10 с, завершаю");
            try { proc.Kill(true); }
            catch (Exception ex) { UiLog($"Исправить: не удалось закрыть service.bat: {ex.Message}"); }
        }
    }

    private void TrackZapretStartFail()
    {
        _zapretToggleFails++;
        UiLog($"Zapret: неудачный запуск №{_zapretToggleFails} подряд{(_zapretToggleFails >= 2 ? ", автоматически запускаю «Исправить»" : "")}");
        if (_zapretToggleFails >= 2)
        {
            _zapretToggleFails = 0;
            AppendLog("2 неудачных попытки запуска, запускаю «Исправить службу»", "warn");
            FixServiceBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void TrackMainZapretStartFail()
    {
        SetRepairAttention(true);
        OfferAntivirusHelp(ZapretConfigService.LastApplyError);
        _mainZapretStartFails++;
        if (_mainZapretStartFails >= 2)
        {
            _mainZapretStartFails = 0;
            AppendLog("2 неудачных попытки запуска с главной кнопки, запускаю «Исправить службу»", "warn");
            FixServiceBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void ShowUpdateComponentsDialog()
    {
        var preserveListsRow = CreateDialogSwitch("Не обновлять ipset-exclude-user.txt и другие -user файлы", true, out var preserveListsCB);
        preserveListsRow.Margin = new Thickness(0, 12, 0, 0);
        var stack = new StackPanel
        {
            Children =
            {
                CreateDialogNote("Если обновление прервётся, службы Zapret и TgWsProxy могут остановиться.", NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08)),
                preserveListsRow
            }
        };
        ShowDialogCard(
            "Обновить компоненты?",
            "Приложение скачает и установит последние версии Zapret и TgWsProxy. Существующие файлы будут обновлены.",
            "LucideRefreshCw",
            DialogTone.Normal,
            "Обновить",
            async () =>
            {
                CloseServicesPanel();
                await RunAutoInstallAsync(preserveListsCB.IsChecked == true);
            },
            extra: stack);
    }


    private void UpdateSelectedConfigDisplay()
    {
        UpdateStrategyCard();
        var cache = ZapretConfigService.LoadCache();
        string? fullConfigName = cache is not null && !string.IsNullOrEmpty(cache.CurrentConfig)
            ? cache.GetDisplayName(cache.CurrentConfig)
            : null;
        SelectedConfigText.Text = fullConfigName is null ? "не выбрана" : ShortStrategyName(fullConfigName);
        SelectConfigBtn.ToolTip = fullConfigName;
    }

    private void UpdateActiveConfigDisplay(bool zapretRunning)
    {
        var cache = ZapretConfigService.LoadCache();

        if (zapretRunning && cache != null && !string.IsNullOrEmpty(cache.CurrentConfig))
        {
            ActiveConfigText.Visibility = Visibility.Visible;

            string configName = cache.GetDisplayName(cache.CurrentConfig);
            if (configName.Length > 25)
            {
                configName = configName.Substring(0, 22) + "...";
            }

            ActiveConfigName.Text = configName;
        }
        else
        {
            ActiveConfigText.Visibility = Visibility.Collapsed;
        }
    }

    private async Task UpdateVersionStatusAsync()
    {
        AppendLog(UpdateSearchText, activityOnly: true, updateSearch: true);
        try
        {
            VersionStatusIcon.Data = Geometry.Parse("M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 15h-2v-2h2v2zm0-4h-2V7h2v6z");
            VersionStatusIcon.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            VersionStatusTitle.Text = "Проверяем...";
            VersionStatusTitle.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            ZapretVersionText.Text = "...";
            ZapretVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            ZapretVersionIcon.Visibility = Visibility.Collapsed;

            TgWsProxyVersionText.Text = "...";
            TgWsProxyVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            TgWsProxyVersionIcon.Visibility = Visibility.Collapsed;

            var versionInfo = await GetDetailedVersionInfoAsync();
            ApplyServicesVersionInfo(false, versionInfo.zapretCurrent, versionInfo.zapretNeedsUpdate, versionInfo.zapretLatest,
                versionInfo.tgWsProxyCurrent, versionInfo.tgWsProxyNeedsUpdate, versionInfo.tgWsProxyLatest);

            if (versionInfo.allUpToDate)
            {
                VersionStatusIcon.Data = Geometry.Parse("M9 16.17L4.83 12l-1.42 1.41L9 19 21 7l-1.41-1.41z");
                VersionStatusIcon.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                VersionStatusTitle.Text = "Компоненты обновлены!";
                VersionStatusTitle.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
            }
            else
            {
                VersionStatusIcon.Data = Geometry.Parse("M12 6v3l4-4-4-4v3c-4.42 0-8 3.58-8 8 0 1.57.46 3.03 1.24 4.26L6.7 14.8c-.45-.83-.7-1.79-.7-2.8 0-3.31 2.69-6 6-6zm6.76 1.74L17.3 9.2c.44.84.7 1.79.7 2.8 0 3.31-2.69 6-6 6v-3l-4 4 4 4v-3c4.42 0 8-3.58 8-8 0-1.57-.46-3.03-1.24-4.26z");
                VersionStatusIcon.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6));
                VersionStatusTitle.Text = "Нужно обновить!";
                VersionStatusTitle.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6));
            }

            if (!string.IsNullOrEmpty(versionInfo.zapretCurrent))
            {
                if (versionInfo.zapretNeedsUpdate && !string.IsNullOrEmpty(versionInfo.zapretLatest))
                {
                    ZapretVersionText.Text = $"{versionInfo.zapretCurrent} → {versionInfo.zapretLatest}";
                    ZapretVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08));
                    ZapretVersionIcon.Visibility = Visibility.Collapsed;
                }
                else
                {
                    ZapretVersionText.Text = versionInfo.zapretCurrent;
                    ZapretVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                    ZapretVersionIcon.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ZapretVersionText.Text = "Не установлен";
                ZapretVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
                ZapretVersionIcon.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrEmpty(versionInfo.tgWsProxyCurrent))
            {
                if (versionInfo.tgWsProxyNeedsUpdate && !string.IsNullOrEmpty(versionInfo.tgWsProxyLatest))
                {
                    TgWsProxyVersionText.Text = $"{versionInfo.tgWsProxyCurrent} → {versionInfo.tgWsProxyLatest}";
                    TgWsProxyVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08));
                    TgWsProxyVersionIcon.Visibility = Visibility.Collapsed;
                }
                else
                {
                    TgWsProxyVersionText.Text = versionInfo.tgWsProxyCurrent;
                    TgWsProxyVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                    TgWsProxyVersionIcon.Visibility = Visibility.Visible;
                }
            }
            else
            {
                TgWsProxyVersionText.Text = "Не установлен";
                TgWsProxyVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
                TgWsProxyVersionIcon.Visibility = Visibility.Collapsed;
            }

            var activity = DescribeComponentUpdateActivity(versionInfo.zapretNeedsUpdate, versionInfo.zapretCurrent, versionInfo.zapretLatest,
                versionInfo.tgWsProxyNeedsUpdate, versionInfo.tgWsProxyCurrent, versionInfo.tgWsProxyLatest);
            AppendLog(activity.Text, activity.Kind, activityOnly: true, updateSearch: false);
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось проверить обновления компонентов", "warn", activityOnly: true, updateSearch: false);
            VersionStatusIcon.Data = Geometry.Parse("M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 15h-2v-2h2v2zm0-4h-2V7h2v6z");
            VersionStatusIcon.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            VersionStatusTitle.Text = "Не удалось проверить";
            ApplyServicesVersionInfo(true, "", false, "", "", false, "");
            VersionStatusTitle.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

            ZapretVersionText.Text = "-";
            ZapretVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            ZapretVersionIcon.Visibility = Visibility.Collapsed;

            TgWsProxyVersionText.Text = "-";
            TgWsProxyVersionText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            TgWsProxyVersionIcon.Visibility = Visibility.Collapsed;
        }
    }

    private async Task<(bool allUpToDate, bool zapretNeedsUpdate, bool tgWsProxyNeedsUpdate,
                        string zapretCurrent, string zapretLatest, string tgWsProxyCurrent, string tgWsProxyLatest)>
        GetDetailedVersionInfoAsync()
    {
        bool zapretInstalled = !string.IsNullOrEmpty(_settings.ZapretPath) && File.Exists(_settings.ZapretPath);
        bool tgWsProxyInstalled = !string.IsNullOrEmpty(_settings.TgWsProxyPath) && File.Exists(_settings.TgWsProxyPath);

        string zapretCurrent = "";
        string zapretLatest = "";
        bool zapretNeedsUpdate = false;

        string tgWsProxyCurrent = "";
        string tgWsProxyLatest = "";
        bool tgWsProxyNeedsUpdate = false;

        if (zapretInstalled)
        {
            zapretCurrent = GetInstalledZapretVersion(_settings.ZapretPath) ?? "";
            if (ZapretPaths.Active == ZapretPaths.GenerationV2)
            {
                zapretLatest = await ZapretVersionService.GetLatestVersionAsync(ZapretPaths.GenerationV2) ?? "";
                zapretNeedsUpdate = !ComponentVersionService.IsZapretPinned(_settings, zapretCurrent)
                    && !string.IsNullOrEmpty(zapretLatest) && !string.IsNullOrEmpty(zapretCurrent)
                    && IsNewerVersion(zapretLatest, zapretCurrent);
            }
            else
                zapretLatest = await ZapretVersionService.GetLatestVersionAsync(ZapretPaths.GenerationV1) ?? "";

            if (ZapretPaths.Active == ZapretPaths.GenerationV1
                && !ComponentVersionService.IsZapretPinned(_settings, zapretCurrent)
                && !string.IsNullOrEmpty(zapretLatest) && !string.IsNullOrEmpty(zapretCurrent)
                && ZapretVersionService.IsSupportedStableVersion(zapretLatest))
            {
                zapretNeedsUpdate = IsNewerVersion(zapretLatest, zapretCurrent);
            }
        }

        if (tgWsProxyInstalled)
        {
            tgWsProxyCurrent = GetInstalledTgWsProxyVersion(_settings.TgWsProxyPath) ?? "";
            tgWsProxyLatest = await ComponentVersionService.GetLatestTgWsProxyVersionAsync() ?? "";

            if (!string.IsNullOrEmpty(tgWsProxyLatest) && !string.IsNullOrEmpty(tgWsProxyCurrent))
            {
                tgWsProxyNeedsUpdate = IsNewerVersion(tgWsProxyLatest, tgWsProxyCurrent);
            }
        }

        bool allUpToDate = !zapretNeedsUpdate && !tgWsProxyNeedsUpdate && (zapretInstalled || tgWsProxyInstalled);

        return (allUpToDate, zapretNeedsUpdate, tgWsProxyNeedsUpdate,
                zapretCurrent, zapretLatest, tgWsProxyCurrent, tgWsProxyLatest);
    }

    private string? GetInstalledZapretVersion(string serviceBatPath)
    {
        try
        {
            var zapretDir = Path.GetDirectoryName(serviceBatPath);
            if (string.IsNullOrEmpty(zapretDir))
                return null;

            var versionFile = Path.Combine(zapretDir, "version.txt");
            if (File.Exists(versionFile))
            {
                var version = File.ReadAllText(versionFile).Trim();
                if (!string.IsNullOrEmpty(version))
                    return version;
            }

            var readmeFiles = Directory.GetFiles(zapretDir, "README*", SearchOption.TopDirectoryOnly);
            foreach (var readme in readmeFiles)
            {
                try
                {
                    var content = File.ReadAllText(readme);
                    var patterns = new[]
                    {
                        @"version[:\s]+([0-9]+\.[0-9]+\.[0-9]+[a-z]?)",
                        @"v([0-9]+\.[0-9]+\.[0-9]+[a-z]?)",
                        @"([0-9]+\.[0-9]+\.[0-9]+[a-z]?)"
                    };

                    foreach (var pattern in patterns)
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(content, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            return match.Groups[1].Value;
                        }
                    }
                }
                catch { }
            }

            return "установлен";
        }
        catch
        {
            return null;
        }
    }

    private string? GetInstalledTgWsProxyVersion(string exePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir))
                return null;

            var versionFile = Path.Combine(dir, "tgwsproxy_version.txt");
            if (File.Exists(versionFile))
            {
                var version = File.ReadAllText(versionFile).Trim();
                if (!string.IsNullOrEmpty(version))
                    return version;
            }

            var versionInfo = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
            if (!string.IsNullOrEmpty(versionInfo.ProductVersion))
            {
                var version = versionInfo.ProductVersion.Trim();
                var parts = version.Split('.');

                int lastNonZero = parts.Length - 1;
                while (lastNonZero > 0 && parts[lastNonZero] == "0")
                {
                    lastNonZero--;
                }

                return string.Join(".", parts.Take(lastNonZero + 1));
            }

            if (!string.IsNullOrEmpty(versionInfo.FileVersion))
            {
                var version = versionInfo.FileVersion.Trim();
                var parts = version.Split('.');

                int lastNonZero = parts.Length - 1;
                while (lastNonZero > 0 && parts[lastNonZero] == "0")
                {
                    lastNonZero--;
                }

                return string.Join(".", parts.Take(lastNonZero + 1));
            }

            return "установлен";
        }
        catch
        {
            return null;
        }
    }

    private bool IsNewerVersion(string version1, string version2)
    {
        try
        {
            version1 = version1.TrimStart('v');
            version2 = version2.TrimStart('v');

            if (Version.TryParse(version1, out var v1) && Version.TryParse(version2, out var v2))
            {
                return v1 > v2;
            }

            return string.Compare(version1, version2, StringComparison.OrdinalIgnoreCase) > 0;
        }
        catch
        {
            return false;
        }
    }

    private async void InitializeVersionFiles()
    {
        try
        {
            if (!string.IsNullOrEmpty(_settings.ZapretPath) && File.Exists(_settings.ZapretPath))
            {
                var zapretDir = Path.GetDirectoryName(_settings.ZapretPath);
                if (!string.IsNullOrEmpty(zapretDir))
                {
                    var versionFile = Path.Combine(zapretDir, "version.txt");

                    if (!File.Exists(versionFile))
                    {
                        try
                        {
                            var latestVersion = await ZapretVersionService.GetLatestVersionAsync(ZapretPaths.GenerationV1);
                            if (!string.IsNullOrEmpty(latestVersion) && ZapretVersionService.IsSupportedStableVersion(latestVersion))
                            {
                                File.WriteAllText(versionFile, latestVersion);

                            }
                        }
                        catch { }
                    }
                }
            }

            if (!string.IsNullOrEmpty(_settings.TgWsProxyPath) && File.Exists(_settings.TgWsProxyPath))
            {
                var tgWsDir = Path.GetDirectoryName(_settings.TgWsProxyPath);
                if (!string.IsNullOrEmpty(tgWsDir))
                {
                    var versionFile = Path.Combine(tgWsDir, "tgwsproxy_version.txt");

                    if (!File.Exists(versionFile))
                    {
                        try
                        {
                            var versionInfo = System.Diagnostics.FileVersionInfo.GetVersionInfo(_settings.TgWsProxyPath);
                            string? version = null;

                            if (!string.IsNullOrEmpty(versionInfo.ProductVersion))
                            {
                                var parts = versionInfo.ProductVersion.Trim().Split('.');
                                int lastNonZero = parts.Length - 1;
                                while (lastNonZero > 0 && parts[lastNonZero] == "0")
                                {
                                    lastNonZero--;
                                }
                                version = string.Join(".", parts.Take(lastNonZero + 1));
                            }

                            if (string.IsNullOrEmpty(version))
                            {
                                version = await ComponentVersionService.GetLatestTgWsProxyVersionAsync();
                            }

                            if (!string.IsNullOrEmpty(version))
                            {
                                File.WriteAllText(versionFile, version);

                            }
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
    }

    private void StartLongCheckTimer()
    {
        StopLongCheckTimer();

        _longCheckTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(10)
        };

        _longCheckTimer.Tick += (s, e) =>
        {
            StopLongCheckTimer();

            if (_checkInProgress && _settings.ShowLongCheckDialog)
            {
                ShowLongCheckDialog();
            }
            else
            {

            }
        };

        _longCheckTimer.Start();
    }

    private void StopLongCheckTimer()
    {
        if (_longCheckTimer != null)
        {
            _longCheckTimer.Stop();
            _longCheckTimer = null;
        }
    }

    private void ShowLongCheckDialog()
    {
        var showAgainRow = CreateDialogSwitch("Больше не показывать", !_settings.ShowLongCheckDialog, out var showAgainCb);
        void Save()
        {
            _settings.ShowLongCheckDialog = showAgainCb.IsChecked != true;
            SettingsService.Save(_settings);
            ShowServiceReminderCB.IsChecked = _settings.ShowLongCheckDialog;
        }
        ShowDialogCard(
            "Проверка продолжается",
            "Отменить запуск можно здесь или нажатием на большую кнопку.\n\nПроверка может длиться долго. Если вы нажимаете эту кнопку не первый раз, решить проблему быстрее можно во вкладке «Сервисы», не дожидаясь полной проверки.\n\nЕсли включён режим «Полностью», переключите кнопку на «Быстро» в настройках: так всё запускается за несколько секунд.",
            "LucideClock",
            DialogTone.Normal,
            "Понятно",
            Save,
            secondaryText: "Отменить запуск",
            onSecondary: () =>
            {
                Save();
                CancelStart();
            },
            extra: showAgainRow,
            onDismiss: Save);
    }

    public enum FallbackDialogResult
    {
        InstallReserve,
        Retry,
        Cancel
    }

    private Task<FallbackDialogResult> ShowFallbackDialogAsync(string componentName, string version, string date, bool hasInternet = true)
    {
        TaskCompletionSource<FallbackDialogResult> tcs = new();
        string title = hasInternet ? "GitHub недоступен" : "Нет подключения к интернету";
        string status = hasInternet
            ? $"NetFix не может подключиться к GitHub, чтобы скачать {componentName} напрямую. Возможно, это временная блокировка или проблема сети."
            : "Нет подключения к интернету. Проверьте сетевое подключение.";
        string message = $"{status}\n\nМожно установить резервную копию: она хранится внутри NetFix, но может быть не самой свежей (версия {version}, актуальна на {date}).";
        Dispatcher.Invoke(() => ShowDialogCard(
            title,
            message,
            "LucideTriangleAlert",
            DialogTone.Warning,
            "Установить",
            () => tcs.TrySetResult(FallbackDialogResult.InstallReserve),
            "Повторить",
            () => tcs.TrySetResult(FallbackDialogResult.Retry),
            linkText: "Отмена",
            onLink: () => tcs.TrySetResult(FallbackDialogResult.Cancel),
            onDismiss: () => tcs.TrySetResult(FallbackDialogResult.Cancel)));
        return tcs.Task;
    }

    private Task<bool> ShowConfirmDialogAsync(string title, string text, string okBtnText = "Да", string cancelBtnText = "Отмена")
    {
        TaskCompletionSource<bool> tcs = new();
        Dispatcher.Invoke(() => ShowChoiceDialog(title, text, okBtnText, true, tcs.SetResult, cancelBtnText));
        return tcs.Task;
    }

    private void ShowFullScanRequiredNotification(
        string title = "Требуется полное сканирование",
        string description = "Пройдите сначала полное сканирование, чтобы менять конфиги.\n\n" +
                             "Это займёт около 10 минут, но зато приложение найдёт все рабочие конфиги " +
                             "и вы сможете легко переключаться между ними когда что-то перестанет работать.")
    {
        ShowDialogCard(
            title,
            description,
            "LucideTriangleAlert",
            DialogTone.Warning,
            "Сканировать",
            () => ShowConfigWindow(testMode: true));
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_forceClose)
        {
            StopConnectionAnalysis();
            _discord.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        PerformCloseToTray();
    }

    private void PerformCloseToTray()
    {
        _wasClosedToTray = true;
        StopGameSessionsForTray();
        StopConnectionAnalysis();
        _auroraTimer?.Stop();
        _monitorTimer?.Stop();
        _netTimer?.Stop();
        _pingTimer?.Stop();

        if (MainPage != null && MainPage.Visibility == Visibility.Visible && SettingsService.IsOnboarded)
        {
            if (EntranceCurtain != null)
            {
                EntranceCurtain.Visibility = Visibility.Visible;
                EntranceCurtain.Opacity = 1;
            }
            PrepareMainEntranceState();
            UpdateLayout();
        }

        int frameCount = 0;
        void OnRenderFrame(object? sender, EventArgs e)
        {
            frameCount++;
            if (!_wasClosedToTray)
            {
                CompositionTarget.Rendering -= OnRenderFrame;
                return;
            }
            if (frameCount >= 2)
            {
                CompositionTarget.Rendering -= OnRenderFrame;
                Hide();
            }
        }

        CompositionTarget.Rendering += OnRenderFrame;
    }

    public void OpenStrategyPickerFromTray()
    {
        ShowFromTray();
        ShowZapretWizard();
    }

    public void ForceExit()
    {
        _forceClose = true;
        System.Windows.Application.Current.Shutdown();
    }

    private void FadeIn()
    {
        PlayEpicMainEntranceAnimation(0);
    }

    private void Header_Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void MinBtn_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object s, RoutedEventArgs e)
    {
        PerformCloseToTray();
    }

    private void DiagNavBtn_Click(object s, RoutedEventArgs e)
    {
        StopGame();
        StopEditorRecording();

        ShowDiagnosticsTab();
    }

    private void GameNavBtn_Click(object s, RoutedEventArgs e)
    {
        if (GamePage.Visibility == Visibility.Visible)
        {
            if (GamePlayView.Visibility == Visibility.Visible)
            {
                StopGame();
                ShowGameView(GameMenuView);
                return;
            }
            if (GameEditorView.Visibility == Visibility.Visible) StopEditorRecording();
            if (GameMenuView.Visibility != Visibility.Visible) ShowGameView(GameMenuView);
            return;
        }

        StopConnectionAnalysis();
        StopGame();
        StopEditorRecording();

        ShowGameView(GameMenuView);
        MainPage.Visibility = Visibility.Collapsed;
        FaqPage.Visibility = Visibility.Collapsed;
        DiagPage.Visibility = Visibility.Collapsed;
        ModsPage.Visibility = Visibility.Collapsed;
        GamePage.Visibility = Visibility.Visible;

        GameNavBtn.Foreground = NetFix.Services.ThemeService.WhiteBrush;
        ServicesBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        FaqNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        DiagNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        ModsNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

        LoadUserLevels();
    }

    private void GameBackBtn_Click(object s, RoutedEventArgs e)
    {
        _previewPlayer.Stop();
        _previewPlaying = false;

        if (OszDifficultyView.Visibility == Visibility.Visible)
        {
            _pendingOszPath = null;
            ShowGameView(_oszReturnView ?? GameTrackSelectView);
            return;
        }

        if (GameStatsDetailView.Visibility == Visibility.Visible)
        {
            GameStatsDetailView.Visibility = Visibility.Collapsed;
            GameStatsView.Visibility = Visibility.Visible;
            GameStatsView.Focus();
            return;
        }
        if (GameStatsView.Visibility == Visibility.Visible)
        {
            ShowGameView(GameMenuView);
            return;
        }

        if (GameSettingsView.Visibility == Visibility.Visible)
        {
            _listeningLane = -1;
            ShowGameView(GameMenuView);
            return;
        }

        if (_gameOverlayActive)
        {
            _gameOverlayActive = false;
            StopGame();
            GamePage.Visibility = Visibility.Collapsed;
            Panel.SetZIndex(GamePage, 0);
            GamePage.Opacity = 1;
            GamePage.Background = Brushes.Transparent;

            MainPage.Effect = null;
            MainPage.Opacity = 1.0;

            ServicesBtn.IsEnabled = true;
            GameNavBtn.IsEnabled = true;
            FaqNavBtn.IsEnabled = true;
            DiagNavBtn.IsEnabled = true;
            SettingsBtn.IsEnabled = true;
            ModsNavBtn.IsEnabled = true;

            return;
        }

        if (GameEditorView.Visibility == Visibility.Visible)
        {
            StopEditorRecording();
            ShowGameView(GameMenuView);
            return;
        }

        if (GameTrackSelectView.Visibility == Visibility.Visible)
        {
            ShowGameView(GameMenuView);
            return;
        }

        if (OsuModeView.Visibility == Visibility.Visible)
        {
            ShowGameView(GameTrackSelectView);
            return;
        }

        if (GamePlayView.Visibility == Visibility.Visible)
        {
            StopGame();
            ShowGameView(_gameReturnView ?? GameTrackSelectView);
            return;
        }

        if (GameMenuView.Visibility == Visibility.Visible)
        {
            GamePage.Visibility = Visibility.Collapsed;
            MainPage.Visibility = Visibility.Visible;
            GameNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
            PlayEnterAnimation(MainPage, 0, 0.26);
            return;
        }
    }


    private void BackBtn_Click(object s, RoutedEventArgs e)
    {
        StopConnectionAnalysis();
        DiagPage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        DiagNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        PlayEnterAnimation(MainPage, 0, 0.26);
    }

    private void CheckInternetOnStart()
    {
        AppendLog(UpdateSearchText, activityOnly: true, updateSearch: true);
        Task.Run(async () =>
        {
            bool ok = await DiagnosticsEngine.CheckInternetAsync();
            if (_settings.ForceNetworkOk) ok = true;
            Dispatcher.Invoke(() =>
            {
                if (ok)
                {
                    NetDot.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e));
                    NetLbl.Text = "Сеть";
                }
                else
                {
                    NetDot.Fill = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                    NetLbl.Text = "Нет сети";
                    NetLbl.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
                }
            });

            if (ok && !_settings.MaxPerformance)
            {
                try
                {
                    var availability = await GitHubAvailabilityChecker.CheckAvailabilityAsync();
                    if (availability == GitHubAvailabilityResult.Available)
                    {
                        var (needsUpdate, reason) = await ComponentVersionService.CheckIfUpdateNeededAsync(_settings);
                        if (needsUpdate)
                        {
                            await Task.Delay(2000);
                            Dispatcher.Invoke(() =>
                            {
                                AppendLog($"{reason}. Нажмите главную кнопку, чтобы продолжить.", "info", activityText: "");
                                _servicesUpdateAvailable = true;
                                UpdateServicesCard();
                            });
                        }
                        ReportComponentUpdateActivity(needsUpdate, reason);
                    }
                    else
                    {
                        AppendLog("Не удалось проверить обновления компонентов", "warn", activityOnly: true, updateSearch: false);
                    }
                }
                catch (Exception ex)
                {
                    UiLog($"Проверка обновлений при запуске: {ex.Message}");
                    AppendLog("Не удалось проверить обновления компонентов", "warn", activityOnly: true, updateSearch: false);
                }
            }
            else if (!ok)
            {
                AppendLog("Нет интернета для проверки обновлений", "warn", activityOnly: true, updateSearch: false);
            }
        });
    }

    private static void LogMonitorFact(string service, string fact, ref string? lastFact)
    {
        if (lastFact == fact) return;
        UiLog($"Таймер статуса: {service}: {fact}{(lastFact is null ? "" : $" (было: {lastFact})")}");
        lastFact = fact;
    }

    private void StartActiveAppsMonitor()
    {
        if (_monitorTimer is not null)
        {
            UiLog("Таймер статуса: уже был создан, останавливаю старый, чтобы не было двух таймеров");
            _monitorTimer.Stop();
        }
        _monitorTimer = new DispatcherTimer { Interval = StatusInterval };
        _monitorTimer.Tick += (_, _) =>
        {
            RefreshServiceStatus();
            if (++_monitorTickCount % NetworkCheckEveryTicks == 0)
                RefreshNetworkStatus();
        };
        _monitorTimer.Start();
        UpdateActiveApps();
    }

    private void UpdateActiveApps()
    {
        RefreshServiceStatus();
        RefreshNetworkStatus();
    }

    private void RefreshServiceStatus()
    {
        int requestId = Interlocked.Increment(ref _statusRequestCounter);
        Task.Run(() =>
        {
            var st = DiagnosticsEngine.CheckAppStatus();

            Dispatcher.Invoke(() =>
            {
                if (requestId < _lastAppliedStatusRequest)
                {
                    UiLog($"Таймер статуса: устаревший результат #{requestId} отброшен (уже применён #{_lastAppliedStatusRequest})");
                    return;
                }
                _lastAppliedStatusRequest = requestId;

                LogMonitorFact("Zapret", st.ZapretRunning ? $"winws запущен ({st.ZapretProcName})" : "winws не запущен", ref _lastMonitorZapretFact);
                if (_zapretBusy == 0)
                    ApplyZapretStatus(st.ZapretRunning, "таймер статуса");
                else
                    UiLog($"Таймер статуса: Zapret не трогаю, идёт операция (busy={_zapretBusy}), факт: winws {(st.ZapretRunning ? "запущен" : "не запущен")}");

                LogMonitorFact("TgWsProxy", st.TgWsProxyRunning ? $"запущен ({st.TgWsProxyProcName})" : "не запущен", ref _lastMonitorTgWsFact);
                if (_tgWsBusy == 0)
                    ApplyTgWsStatus(st.TgWsProxyRunning, "таймер статуса");
                else
                    UiLog($"Таймер статуса: TgWsProxy не трогаю, идёт операция (busy={_tgWsBusy}), факт: {(st.TgWsProxyRunning ? "запущен" : "не запущен")}");

                if (!_isInGame && !_discord.IsScanning)
                    _discord.SetAllGood(st.ZapretRunning, st.TgWsProxyRunning);

                bool allEnabledRunning = AllEnabledServicesRunning(st);
                bool idle = !_isInstalling && !_autoFixRunning && !_checkInProgress && !_homeActionRunning
                    && !IsZapretSwitching && !IsTgWsSwitching;

                if (!allEnabledRunning && _isConnected && idle)
                    SetFixBtnDisconnected();

                if (allEnabledRunning && !_isConnected && idle)
                    SetConnectedFromStatus();
            });
        });
    }

    private const int NetworkFailuresToReport = 2;
    private int _networkFailStreak;

    private bool ConfirmNetworkState(bool probeSucceeded)
    {
        int streak = probeSucceeded ? 0 : _networkFailStreak + 1;
        if (streak == NetworkFailuresToReport)
            UiLog("Проверка сети: интернет не отвечает");
        else if (streak == 0 && _networkFailStreak >= NetworkFailuresToReport)
            UiLog("Проверка сети: интернет снова доступен");
        _networkFailStreak = streak;
        return streak < NetworkFailuresToReport;
    }

    private void RefreshNetworkStatus()
    {
        if (_networkCheckRunning) return;
        _networkCheckRunning = true;

        Task.Run(async () =>
        {
            try
            {
                bool vpn = DiagnosticsEngine.DetectVpn(out string vpnAdapter);
                bool netOk = ConfirmNetworkState(await DiagnosticsEngine.CheckInternetAsync() || _settings.ForceNetworkOk);

                Dispatcher.Invoke(() =>
                {
                    VpnDot.Fill = vpn ? StatusRunningBrush : StatusStoppedBrush;
                    VpnAdapterTipText.Text = vpn ? $"Сейчас трафик идёт через адаптер «{vpnAdapter}»." : "";
                    VpnAdapterTipText.Visibility = vpn ? Visibility.Visible : Visibility.Collapsed;
                    NetDot.Fill = netOk ? StatusRunningBrush : NetworkErrorBrush;
                    NetLbl.Text = netOk ? "Сеть" : "Нет сети";
                    NetLbl.Foreground = netOk ? StatusStoppedBrush : NetworkErrorBrush;
                });
            }
            catch (Exception ex)
            {
                UiLog($"Проверка сети: исключение {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                _networkCheckRunning = false;
            }
        });
    }

    private static void AnimateServiceIconState(UIElement? iconColorBorder, bool active, ref bool? lastState)
    {
        if (iconColorBorder is null) return;
        if (lastState == active) return;

        bool isFirstTime = lastState == null;
        lastState = active;
        double targetOpacity = active ? 1.0 : 0.0;

        if (isFirstTime)
        {
            iconColorBorder.BeginAnimation(UIElement.OpacityProperty, null);
            iconColorBorder.Opacity = targetOpacity;
            return;
        }

        var anim = new DoubleAnimation
        {
            To = targetOpacity,
            Duration = TimeSpan.FromMilliseconds(250),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
        };
        iconColorBorder.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private void ApplyServiceIconsState()
    {
        var st = DiagnosticsEngine.CheckAppStatus();
        bool zapretColor = st.ZapretRunning && !_settings.EffectiveAlwaysGrayscaleIcons;
        bool tgWsColor = st.TgWsProxyRunning && !_settings.EffectiveAlwaysGrayscaleIcons;
        AnimateServiceIconState(ZapretIconColor, zapretColor, ref _lastZapretActive);
        AnimateServiceIconState(TgWsIconColor, tgWsColor, ref _lastTgWsActive);
    }

    private static string RunProcess(string name, string args)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(name, args)
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return o;
        }
        catch { return ""; }
    }

    private async Task WriteStartupLogAsync()
    {
        const int d = 60;
        var hour = DateTime.Now.Hour;
        string greeting = hour >= 5 && hour < 12 ? "Доброе утро" :
                          hour >= 12 && hour < 18 ? "Добрый день" :
                          "Добрый вечер";

        await Task.Delay(d);
        AppendLog($"{greeting}! Добро пожаловать в NetFix", "final");
        await Task.Delay(d);
        AppendLog("Инициализация компонентов системы...", "info");
        await Task.Delay(d);
        if (ZapretPaths.TakeNotice() is { } zapretNotice)
        {
            AppendLog(zapretNotice, "warn");
            await Task.Delay(d);
        }
        AppendLink("Мой Telegram-канал: ", "t.me/NetFixRuBi", " - информация об обновлениях, новые способы обходов и гайды. Максимально полезная информация, советую подписаться", "https://t.me/NetFixRuBi");
        await Task.Delay(d);
        AppendLog("spacer");

        var status = DiagnosticsEngine.CheckAppStatus();
        bool admin = AdminRights.IsElevated;

        await Task.Delay(d);
        AppendLog("СТАТУС СЕРВИСОВ И ПРИЛОЖЕНИЙ", "system");
        await Task.Delay(d);
        AppendLog($"Обход блокировок (Zapret):    [ {(status.ZapretRunning ? "ЗАПУЩЕН" : "ВЫКЛЮЧЕН")} ]", status.ZapretRunning ? "ok" : "warn");
        await Task.Delay(d);
        AppendLog($"Прокси для Telegram:          [ {(status.TgWsProxyRunning ? "ЗАПУЩЕН" : "ВЫКЛЮЧЕН")} ]", status.TgWsProxyRunning ? "ok" : "warn");
        await Task.Delay(d);
        AppendLog($"Права администратора (UAC):   [ {(admin ? "ПОДТВЕРЖДЕНЫ" : "НЕ ПОЛУЧЕНЫ")} ]", admin ? "ok" : "warn");
        await Task.Delay(d);
        if (!admin)
        {
            AppendLog($"{AdminRights.NotElevatedAdvice}, иначе Zapret не запустится.", "warn");
            await Task.Delay(d);
        }
        AppendLog("spacer");

        if (status.ZapretRunning && status.TgWsProxyRunning && admin)
        {
            await Task.Delay(d);
            AppendLog("Всё запущено и всё работает НОРМАЛЬНО!", "final");
            await Task.Delay(d);
            AppendLog("Zapret включен. Discord и YouTube должны работать нормально.", "ok");
            await Task.Delay(d);
            AppendLog("Прокси настроен. Telegram должен работать стабильно.", "ok");
        }
        else
        {
            await Task.Delay(d);
            AppendLog("Если что-то всё еще не грузит, перейдите во вкладку «FAQ».", "info");
        }
        if (!AnyRecommendedModActive())
        {
            await Task.Delay(d);
            AppendLog(RecommendedModsLogHint, "info");
        }
        await Task.Delay(d);
        AppendLog("spacer");
    }

    private void AppendLink(string prefix, string linkText, string suffix, string url)
    {
        string ts = DateTime.Now.ToString("HH:mm:ss");
        Dispatcher.Invoke(() =>
        {
            var para = new System.Windows.Documents.Paragraph { Margin = new Thickness(0, 1, 0, 1) };
            para.Inlines.Add(new System.Windows.Documents.Run($"[{ts}] [INFO] ")
            {
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x55)),
                FontSize = 10,
                FontFamily = new FontFamily("Consolas")
            });
            para.Inlines.Add(new System.Windows.Documents.Run(prefix)
            {
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xcc, 0xcc, 0xcc)),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI")
            });
            var linkRun = new System.Windows.Documents.Run(linkText)
            {
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6)),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI"),
                TextDecorations = TextDecorations.Underline,
                Tag = url
            };
            para.Inlines.Add(linkRun);
            para.Inlines.Add(new System.Windows.Documents.Run(suffix)
            {
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xcc, 0xcc, 0xcc)),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI")
            });
            LogBox.Document.Blocks.Add(para);
            LogBox.ScrollToEnd();
            UpdateLogBar($"{prefix}{linkText}{suffix}", "info");
        });
    }

    private void LogBox_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(LogBox);
        var pointer = LogBox.GetPositionFromPoint(pos, true);
        if (pointer?.Parent is System.Windows.Documents.Run run && run.Tag is string url && !string.IsNullOrEmpty(url))
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            e.Handled = true;
        }
    }

    private void LogBox_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(LogBox);
        var pointer = LogBox.GetPositionFromPoint(pos, true);
        LogBox.Cursor = pointer?.Parent is System.Windows.Documents.Run run && run.Tag is string url && !string.IsNullOrEmpty(url)
            ? System.Windows.Input.Cursors.Hand
            : System.Windows.Input.Cursors.Arrow;
    }

    private void AppendLog(string msg, string kind = "info", string? activityText = null, bool activityOnly = false, bool? updateSearch = null)
    {
        if (activityOnly)
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.Invoke(() =>
            {
                if (updateSearch is bool started)
                    UpdateActivitySearch(msg, kind, started);
                else
                    PushActivity(msg, kind, activityText ?? msg);
            });
            return;
        }

        if (msg == "spacer") {
            Dispatcher.Invoke(() => LogBox.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.LineBreak()) { Margin = new Thickness(0, 5, 0, 5) }));
            return;
        }

        if (string.IsNullOrWhiteSpace(msg)) return;
        if (kind is "error" or "ok" && !(_checkInProgress || _autoFixRunning || _isInstalling)) SoundService.PlayOutcome(kind == "ok");
        if (kind != "frame")
            ServiceDebugLog.Write("log", $"{kind}: {msg}");

        Dispatcher.Invoke(() =>
        {
            string ts = DateTime.Now.ToString("HH:mm:ss");
            Color textColor = NetFix.Services.ThemeService.Rgb(0xcc, 0xcc, 0xcc);
            string prefix = "";
            double fontSize = 12;
            bool isBold = false;

            switch (kind)
            {
                case "frame":
                    textColor = NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6);
                    isBold = true;
                    break;
                case "system":
                    textColor = NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0xff);
                    prefix = "[#] ";
                    isBold = true;
                    break;
                case "net": prefix = "[NET] "; break;
                case "speed": prefix = "[SPEED] "; break;
                case "dpi": prefix = "[DPI] "; break;
                case "ok":
                    textColor = NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e);
                    prefix = "[OK] ";
                    break;
                case "warn":
                    textColor = NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08);
                    prefix = "[WARN] ";
                    break;
                case "error":
                    textColor = NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44);
                    prefix = "[ERROR] ";
                    break;
                case "final":
                    textColor = NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e);
                    fontSize = 15;
                    isBold = true;
                    prefix = "";
                    break;
                case "info":
                    prefix = "[INFO] ";
                    break;
                default:
                    prefix = "";
                    break;
            }

            var para = new System.Windows.Documents.Paragraph { Margin = new Thickness(0, 1, 0, 1) };

            if (kind != "frame" && kind != "final")
            {
                para.Inlines.Add(new System.Windows.Documents.Run($"[{ts}] ")
                {
                    Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x55)),
                    FontSize = 10,
                    FontFamily = new FontFamily("Consolas")
                });
            }

            para.Inlines.Add(new System.Windows.Documents.Run($"{prefix}{msg}")
            {
                Foreground = new SolidColorBrush(textColor),
                FontSize = fontSize,
                FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
                FontFamily = (kind == "frame" || kind == "progress") ? new FontFamily("Consolas") : new FontFamily("Segoe UI")
            });

            LogBox.Document.Blocks.Add(para);
            while (LogBox.Document.Blocks.Count > 600 && LogBox.Document.Blocks.FirstBlock is { } oldest)
                LogBox.Document.Blocks.Remove(oldest);
            LogBox.ScrollToEnd();
            UpdateLogBar(msg, kind, activityText);
            TrackServiceError(msg, kind);
        });
    }

    private string GetProgressBar(double percent)
    {
        int totalBlocks = 20;
        int filledBlocks = (int)(percent / 100 * totalBlocks);
        return "[" + new string('█', filledBlocks) + new string('░', totalBlocks - filledBlocks) + $"] {percent:0}%";
    }

    private void ClearLog_Click(object s, RoutedEventArgs e) => LogBox.Document.Blocks.Clear();

    private void ShowPlayWhileScanDialog()
    {
        if (!_settings.ShowGameOfferDialog) return;

        var dontShowAgainRow = CreateDialogSwitch("Больше не показывать", !_settings.ShowGameOfferDialog, out var dontShowAgain);
        void SaveChoice()
        {
            if (dontShowAgain.IsChecked == true)
            {
                _settings.ShowGameOfferDialog = false;
                SettingsService.Save(_settings);
            }
            ShowGameOfferCB.IsChecked = _settings.ShowGameOfferDialog;
        }
        ShowDialogCard(
            "Скучно ждать?",
            "Проверка займёт время. Хотите сыграть, пока она идёт?",
            "LucideGamepad2",
            DialogTone.Normal,
            "Поиграть",
            () =>
            {
                SaveChoice();
                ShowGameOverlay();
            },
            "Нет",
            SaveChoice,
            extra: dontShowAgainRow,
            onDismiss: () => { });
    }

    private void CopyLog_Click(object s, RoutedEventArgs e)
    {
        var textRange = new System.Windows.Documents.TextRange(LogBox.Document.ContentStart, LogBox.Document.ContentEnd);
        if (!string.IsNullOrWhiteSpace(textRange.Text))
        {
            try { Clipboard.SetText(textRange.Text); } catch { }
        }
    }

    private async void FixBtn_Click(object s, RoutedEventArgs e)
    {
        UiLog($"Главная кнопка: КЛИК (проверка={_checkInProgress}, автонастройка={_autoFixRunning}, установка={_isInstalling}, режим={_settings.Mode})");
        if (CanCancelStart)
        {
            if (DateTime.UtcNow - _startRequestedAt > StartCancelGuard) CancelStart();
            return;
        }
        if (_checkInProgress || _autoFixRunning || _isInstalling || _homeActionRunning) return;
        if (RefuseWhileServiceSwitching()) return;

        if (_isConnected)
        {
            await RunHomeActionAsync(TurnOffAllAsync);
            return;
        }

        ShowPlayWhileScanDialog();

        if (!_settings.EnableZapret && !_settings.EnableTgWsProxy)
        {
            AppendLog("Оба компонента отключены в настройках. Включите хотя бы один.", "warn",
                activityText: "Включите компонент в настройках");
            return;
        }

        var statusBeforeStart = DiagnosticsEngine.CheckAppStatus();
        _runningBeforeStart = (statusBeforeStart.ZapretRunning, statusBeforeStart.TgWsProxyRunning);
        _startRequestedAt = DateTime.UtcNow;
        _startCancel = new CancellationTokenSource();
        var cancel = _startCancel.Token;
        _checkInProgress = true;
        StartLongCheckTimer();

        if (_settings.Mode == FixMode.Fast)
        {
            await StartFastModeAsync();
            return;
        }

        if (ComponentsPresent() && !await ConfirmInternetOrStopAsync(cancel))
            return;

        AppendLog(UpdateSearchText, activityOnly: true, updateSearch: true);
        bool needsUpdate;
        string reason;
        try
        {
            (needsUpdate, reason) = await ComponentVersionService.CheckIfUpdateNeededAsync(_settings).WaitAsync(cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return;
        }
        ReportComponentUpdateActivity(needsUpdate, reason);

        if (needsUpdate)
        {
            StopLongCheckTimer();
            _checkInProgress = false;
            await RunAutoInstallAsync();
            return;
        }

        var st = DiagnosticsEngine.CheckAppStatus();

        if (_settings.EnableZapret
            && !st.ZapretRunning
            && !string.IsNullOrWhiteSpace(_settings.ZapretPath)
            && File.Exists(_settings.ZapretPath)
            && !await TryStartRememberedZapretAsync())
        {
            StopLongCheckTimer();
            _checkInProgress = false;
            FixBtn.IsEnabled = true;
            AppendLog("Выберите стратегию Zapret", activityOnly: true);
            ShowZapretWizard();
            return;
        }

        if (_settings.EnableTgWsProxy
            && !st.TgWsProxyRunning
            && !string.IsNullOrWhiteSpace(_settings.TgWsProxyPath)
            && File.Exists(_settings.TgWsProxyPath))
        {
            StartTgWsProxyWithActivation();
        }

        RunAutoFix();
    }

    private async void RunAutoFix()
    {
        if (_autoFixRunning)
        {
            return;
        }

        _autoFixRunning = true;
        var cancel = _startCancel?.Token ?? CancellationToken.None;

        EnterWorkingState("Подготовка...");
        FixBtn.IsEnabled = true;
        LogBox.Document.Blocks.Clear();

        string timeStr = DateTime.Now.ToString("HH:mm:ss");
        AppendLog($"СИСТЕМНАЯ ДИАГНОСТИКА [ ВРЕМЯ: {timeStr} ]", "system");
        AppendLog("spacer");

        _discord.IsScanning = true;
        _discord.SetFixing();

        AppendLog("СЕТЕВАЯ СРЕДА", "system");
        DiagReport report;
        try
        {
            bool netOk = await DiagnosticsEngine.CheckInternetAsync(cancel).WaitAsync(cancel);
            AppendLog($"Интернет-соединение: {(netOk ? "[ ПОДКЛЮЧЕНО ]" : "[ ОШИБКА ]")}", netOk ? "ok" : "error",
                activityText: netOk ? "Интернет есть" : "Нет интернета");

            AppendLog("АНАЛИЗ ТРАФИКА И DPI", "system");
            report = await DiagnosticsEngine.RunFullDiagnosticsAsync(
                (ratio, label) => Dispatcher.Invoke(() => {
                    if (cancel.IsCancellationRequested) return;
                    SetupProg.Value = ratio * 50;
                    SetupProgLbl.Text = label;

                    var lastPara = LogBox.Document.Blocks.LastBlock as System.Windows.Documents.Paragraph;
                    if (lastPara?.Tag?.ToString() == "prog") LogBox.Document.Blocks.Remove(lastPara);

                    var p = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("    " + GetProgressBar(ratio * 100)))
                    {
                        Tag = "prog",
                        Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6)),
                        Margin = new Thickness(0, 4, 0, 4),
                        FontFamily = new FontFamily("Consolas")
                    };
                    LogBox.Document.Blocks.Add(p);
                })
            ).WaitAsync(cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return;
        }

        Dispatcher.Invoke(() => RenderDiagReport(report));

        if (report.BlockTypes.Contains(BlockType.SniBlock))
            AppendLog("Обнаружена блокировка протоколов (DPI/ТСПУ)", "dpi");
        AppendLog("spacer");

        AppendLog("СОСТОЯНИЕ СЕРВИСОВ", "system");
        AppendLog($"Telegram Desktop: {(report.AppStatus?.TelegramRunning == true ? "[ ЗАПУЩЕН ]" : "[ НЕ В СЕТИ ]")}", "net");
        AppendLog($"Discord App:      {(report.AppStatus?.DiscordRunning == true ? "[ ЗАПУЩЕН ]" : "[ НЕ В СЕТИ ]")}", "net");

        int srvOk = report.DcResults.Count(d => d.Ok);
        AppendLog($"Доступность серверов Telegram: {srvOk} из {report.DcResults.Count}", srvOk > 0 ? "ok" : "warn",
            activityText: $"Серверы Telegram: {srvOk} из {report.DcResults.Count}");
        AppendLog("spacer");

        AppendLog("ЗАПУСК ИСПРАВЛЕНИЙ", "system");
        AutoSetupService.Run(
            logCb: (msg, kind) => AppendLog(msg, kind == "step" ? "speed" : kind),
            progressCb: ratio => Dispatcher.Invoke(() => {
                if (cancel.IsCancellationRequested) return;
                SetupProg.Value = 50 + (ratio * 50);
                SetupProgLbl.Text = $"Настройка: {(int)(ratio * 100)}%";
            }),
            doneCb: (success, _) => Dispatcher.Invoke(async () => {
                if (cancel.IsCancellationRequested)
                {
                    StopLongCheckTimer();
                    await FinishCancelledStartAsync();
                    return;
                }
                _startCancel = null;
                StopGlow(success);

                _discord.IsScanning = false;

                if (success)
                {
                    SetFixBtnConnected();
                    _discord.SetAllGood(true, true);
                }
                else _discord.SetProblems("Ошибка автонастройки");

                FixBtn.IsEnabled = true;

                StopLongCheckTimer();
                _checkInProgress = false;

                _autoFixRunning = false;

                if (success) {
                    PlaySuccessRing();
                    AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(34, 197, 94), "Готово", 0.5);
                    AppendLog("spacer");
                    if (_settings.EnableZapret)
                        AppendLog("Zapret работает", "ok", activityText: "Zapret работает");
                    if (_settings.EnableTgWsProxy)
                        AppendLog("TgWsProxy работает", "ok", activityText: "TgWsProxy работает");
                    AppendLog("Настройка завершена", "final", activityText: "Настройка завершена");
                    AppendLog("Если что-то всё еще не грузит, перейдите во вкладку «FAQ».", "info");
                    StartPostStartActions();
                } else {
                    PlayErrorRing();
                    AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(239, 68, 68), "Ошибка", 0.5);
                    AppendLog("Произошла ошибка при автоматической настройке. Проверьте пути в настройках.", "error",
                        activityText: "Настройка не завершена");
                }

                await Task.Delay(2500);

                var appStatus = DiagnosticsEngine.CheckAppStatus();
                _discord.SetAllGood(appStatus.ZapretRunning, appStatus.TgWsProxyRunning);

                if (_settings.EnableZapret)
                {
                    if (!appStatus.ZapretRunning)
                    {
                        TrackMainZapretStartFail();
                    }
                    else
                    {
                        _mainZapretStartFails = 0;
                    }
                }
            }),
            settings: _settings,
            cancel: cancel);
    }

    private async Task StartFastModeAsync()
    {
        var status = DiagnosticsEngine.CheckAppStatus();
        bool zapretDown = _settings.EnableZapret && !status.ZapretRunning;
        bool tgWsDown = _settings.EnableTgWsProxy && !status.TgWsProxyRunning;

        if ((zapretDown && !File.Exists(_settings.ZapretPath)) || (tgWsDown && !File.Exists(_settings.TgWsProxyPath)))
        {
            StopLongCheckTimer();
            _checkInProgress = false;
            await RunAutoInstallAsync();
            return;
        }

        if (zapretDown && NeedsStrategyChoice())
        {
            StopLongCheckTimer();
            _checkInProgress = false;
            FixBtn.IsEnabled = true;
            AppendLog("Выберите стратегию Zapret", activityOnly: true);
            ShowZapretWizard();
            return;
        }

        RunFastFix();
    }

    private async Task<bool> TryStartRememberedZapretAsync()
    {
        if (NeedsStrategyChoice()) return false;

        bool isServiceBat = Path.GetFileName(_settings.ZapretPath)
            .Equals("service.bat", StringComparison.OrdinalIgnoreCase);
        if (!isServiceBat) return false;

        string config = ZapretConfigService.LoadCache()?.CurrentConfig ?? "";
        AppendLog($"Запускаю Zapret со стратегией {Path.GetFileNameWithoutExtension(config)}…", "info");
        bool started = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, config);
        if (started)
        {
            _mainZapretStartFails = 0;
            AppendLog("Zapret запущен", "ok");
            UpdateActiveApps();
            return true;
        }

        string reason = ZapretConfigService.LastApplyError ?? (AdminRights.IsElevated ? "причина записана в журнал работы" : AdminRights.NotElevatedAdvice);
        AppendLog($"Не удалось запустить Zapret: {reason}. Выберите другую стратегию.", "error");
        return false;
    }

    private bool NeedsStrategyChoice() =>
        Path.GetFileName(_settings.ZapretPath).Equals("service.bat", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(ZapretConfigService.LoadCache()?.CurrentConfig);

    private async void RunFastFix()
    {
        try
        {
            await RunFastFixCoreAsync();
        }
        catch (Exception ex)
        {
            UiLog($"Быстрый запуск: исключение {ex.GetType().Name}: {ex.Message}");
            AppendLog($"Запуск прервался из-за ошибки: {ex.Message}", "error", activityText: "Запуск не завершён");
            StopGlow(false);
            StopLongCheckTimer();
            _checkInProgress = false;
            _autoFixRunning = false;
            FixBtn.IsEnabled = true;
        }
    }

    private async Task RunFastFixCoreAsync()
    {
        if (_autoFixRunning) return;
        _autoFixRunning = true;
        var cancel = _startCancel?.Token ?? CancellationToken.None;

        EnterWorkingState("Быстрый запуск...");
        FixBtn.IsEnabled = true;
        LogBox.Document.Blocks.Clear();

        string timeStr = DateTime.Now.ToString("HH:mm:ss");
        AppendLog($"БЫСТРЫЙ ЗАПУСК [ {timeStr} ]", "system");
        AppendLog("spacer");

        _discord.IsScanning = true;
        _discord.SetFixing();

        var st = DiagnosticsEngine.CheckAppStatus();
        bool zapretNeeded = _settings.EnableZapret
            && !st.ZapretRunning
            && !string.IsNullOrWhiteSpace(_settings.ZapretPath)
            && File.Exists(_settings.ZapretPath);
        bool tgwsNeeded = _settings.EnableTgWsProxy
            && !st.TgWsProxyRunning
            && !string.IsNullOrWhiteSpace(_settings.TgWsProxyPath)
            && File.Exists(_settings.TgWsProxyPath);

        AppendLog("СОСТОЯНИЕ СЕРВИСОВ", "system");
        bool tgRunning = Process.GetProcessesByName("Telegram").Length > 0;
        AppendLog($"Telegram Desktop: [ {(tgRunning ? "ЗАПУЩЕН" : "НЕ ЗАПУЩЕН")} ]", "net");
        bool dcRunning = Process.GetProcessesByName("Discord").Length > 0;
        AppendLog($"Discord App:      [ {(dcRunning ? "ЗАПУЩЕН" : "НЕ ЗАПУЩЕН")} ]", "net");

        AppendLog("spacer");
        AppendLog("СЕТЕВАЯ СРЕДА", "system");
        bool netOk = await DiagnosticsEngine.CheckInternetAsync(cancel);
        if (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return;
        }
        AppendLog($"Интернет-соединение: [ {(netOk ? "ПОДКЛЮЧЕНО" : "НЕТ ПОДКЛЮЧЕНИЯ")} ]", netOk ? "ok" : "error",
            activityText: netOk ? "Интернет есть" : "Нет интернета");

        AppendLog("spacer");
        AppendLog("ЗАПУСК ИСПРАВЛЕНИЙ", "system");
        if (!zapretNeeded && !tgwsNeeded)
        {
            if (_settings.EnableZapret) ReportFastComponentActivity("Zapret", st.ZapretRunning);
            if (_settings.EnableTgWsProxy) ReportFastComponentActivity("TgWsProxy", st.TgWsProxyRunning);

            StopGlow(true);
            Dispatcher.Invoke(() => SetFixBtnConnected());
            _discord.IsScanning = false;
            _discord.SetAllGood(true, true);
            AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(34, 197, 94), "Всё уже работает", 0.5);
            PlaySuccessRing();
            StopLongCheckTimer();
            _checkInProgress = false;
            _autoFixRunning = false;
            FixBtn.IsEnabled = true;
            StartPostStartActions();
            return;
        }

        bool zapretOk = !zapretNeeded;
        bool tgwsOk = !tgwsNeeded;

        if (zapretNeeded)
        {
            AppendLog("Zapret не запущен, запускаю...", "info");
            var isServiceBat = Path.GetFileName(_settings.ZapretPath)
                .Equals("service.bat", StringComparison.OrdinalIgnoreCase);

            if (isServiceBat)
            {
                var cache = ZapretConfigService.LoadCache();
                bool success = await ZapretConfigService.ApplyConfigAsync(
                    _settings.ZapretPath, cache?.CurrentConfig ?? "");
                zapretOk = success;
            }
            else
            {
                try
                {
                    Process.Start(new ProcessStartInfo(_settings.ZapretPath) { UseShellExecute = true });
                    zapretOk = true;
                }
                catch (Exception ex) { AppendLog($"Ошибка: {ex.Message}", "error"); }
            }

            if (zapretOk)
            {
                _mainZapretStartFails = 0;
                AppendLog("Zapret запущен", "ok");
            }
            else
            {
                string reason = ZapretConfigService.LastApplyError ?? (AdminRights.IsElevated ? "причина записана в журнал работы" : AdminRights.NotElevatedAdvice);
                AppendLog($"Не удалось запустить Zapret: {reason}", "error");
                TrackMainZapretStartFail();
            }
        }
        else if (_settings.EnableZapret)
        {
            ReportFastComponentActivity("Zapret", st.ZapretRunning);
        }

        if (!cancel.IsCancellationRequested)
        {
            SetupProg.Value = 50;
            SetupProgLbl.Text = "TgWsProxy...";
        }
        if (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return;
        }

        if (tgwsNeeded)
        {
            AppendLog("TgWsProxy не запущен, запускаю...", "info");
            if (!string.IsNullOrWhiteSpace(_settings.TgWsProxyPath) && File.Exists(_settings.TgWsProxyPath))
            {
                try
                {
                    string tgwsProcess = System.IO.Path.GetFileNameWithoutExtension(_settings.TgWsProxyPath);
                    UserLauncher.Open(_settings.TgWsProxyPath);
                    await UserLauncher.WaitForProcessAsync(tgwsProcess, TimeSpan.FromSeconds(3));
                    tgwsOk = Process.GetProcessesByName(tgwsProcess).Length > 0 || DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning;
                    AppendLog(tgwsOk ? "TgWsProxy запущен" : "TgWsProxy не запустился. Возможно, его заблокировал антивирус", tgwsOk ? "ok" : "error");
                }
                catch (Exception ex) { AppendLog($"Не удалось запустить TgWsProxy: {ex.Message}", "error"); }
            }
            else
            {
                AppendLog("Путь к TgWsProxy не указан или файл не найден", "warn", activityText: "Файл TgWsProxy не найден");
            }
        }
        else if (_settings.EnableTgWsProxy)
        {
            ReportFastComponentActivity("TgWsProxy", st.TgWsProxyRunning);
        }

        if (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return;
        }
        _startCancel = null;
        AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(34, 197, 94), "Готово", 0.5);

        StopGlow(zapretOk || tgwsOk);
        _discord.IsScanning = false;

        bool allOk = zapretOk && tgwsOk;
        bool partlyOk = !allOk && ((zapretNeeded && zapretOk) || (tgwsNeeded && tgwsOk));
        if (allOk)
        {
            Dispatcher.Invoke(() => SetFixBtnConnected());
            _discord.SetAllGood(true, true);
            AppendLog("spacer");
            AppendLog("Если что-то всё еще не грузит, перейдите во вкладку «FAQ».", "info");
            PlaySuccessRing();
            StartPostStartActions();
            NoteZapretV2StartForYoutubeHint();
            CheckYoutubePreviewPin();
        }
        else if (partlyOk)
        {
            Dispatcher.Invoke(SyncButtonWithRunningServices);
            _discord.SetProblems("Работает не всё");
            AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(234, 179, 8), "Работает не всё", 0.5);
            AppendLog(zapretOk
                ? "Zapret работает, а TgWsProxy не запустился: Telegram может не открываться. Подробности выше."
                : "TgWsProxy работает, а Zapret не запустился: YouTube и Discord могут не открываться. Подробности выше.", "warn", activityText: "Работает не всё");
            StartPostStartActions();
            if (zapretOk) CheckYoutubePreviewPin();
        }
        else
        {
            _discord.SetProblems("Ошибка запуска");
            AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(239, 68, 68), "Ошибка", 0.5);
            AppendLog("Не удалось запустить сервисы. Причина записана выше, в «FAQ» есть разбор частых ошибок.", "error", activityText: "Запуск не завершён");
            PlayErrorRing();
        }

        StopLongCheckTimer();
        _checkInProgress = false;
        _autoFixRunning = false;
        FixBtn.IsEnabled = true;
    }

    private async Task RunAutoInstallAsync(bool preserveLists = true)
    {
        _isInstalling = true;
        EnterWorkingState("Подготовка к установке...");
        LogBox.Document.Blocks.Clear();

        string timeStr = DateTime.Now.ToString("HH:mm:ss");
        AppendLog($"АВТОМАТИЧЕСКАЯ УСТАНОВКА КОМПОНЕНТОВ [ ВРЕМЯ: {timeStr} ]", "system");
        AppendLog("spacer");

        AppendLog("Проверяю доступность GitHub...", "info");
        var availability = await GitHubAvailabilityChecker.CheckAvailabilityAsync();

        bool useReserve = false;

        if (availability != GitHubAvailabilityResult.Available)
        {
            string reason = availability == GitHubAvailabilityResult.Timeout ? "таймаут подключения" : "блокировка или проблемы с сетью";
            AppendLog($"GitHub недоступен ({reason}). Автоматически переключаюсь на встроенную резервную копию...", "warn");
            useReserve = true;
        }

        AppendLog("Запуск автоматической установки компонентов...", "info", activityText: "Устанавливаю компоненты");
        AppendLog("Это может занять несколько минут.", "info");
        AppendLog("spacer");

        bool success = await AutoDownloadService.AutoInstallAllAsync(
            onLog: msg => Dispatcher.Invoke(() => AppendLog(msg, "info")),
            onProgress: ratio => Dispatcher.Invoke(() => {
                SetupProg.Value = ratio * 100;
                SetupProgLbl.Text = $"Установка: {(int)(ratio * 100)}%";
            }),
            onError: err => Dispatcher.Invoke(() => {
                AppendLog("spacer");
                AppendLog(err, "error");
            }),
            preserveLists: preserveLists,
            forceReserve: useReserve
        );

        if (success && !useReserve && ZapretPaths.Active == ZapretPaths.GenerationV2)
        {
            AppendLog("Обновляю Zapret 2...", "info");
            if (!await ZapretVersionService.UpdateToLatestAsync(ZapretPaths.GenerationV2, msg => Dispatcher.Invoke(() => AppendLog(msg, "info"))))
                AppendLog("Zapret 2 не обновился. Zapret 1 обновлён, Zapret 2 остался прежним.", "warn");
        }
        else if (success && useReserve && ZapretPaths.Active == ZapretPaths.GenerationV2 && !ZapretPaths.IsInstalled(ZapretPaths.GenerationV2)
            && ReserveComponentProvider.ZapretMetadataFor(ZapretPaths.GenerationV2) is { } reserveV2)
        {
            AppendLog($"GitHub недоступен, восстанавливаю Zapret 2 из встроенной копии {reserveV2.Version}...", "info");
            if (!await ZapretVersionService.InstallAsync(new ZapretRelease(reserveV2.Version, null, null, IsEmbedded: true), pinVersion: false,
                    msg => Dispatcher.Invoke(() => AppendLog(msg, "info")), ZapretPaths.GenerationV2))
                AppendLog("Zapret 2 из встроенной копии не установился.", "warn");
        }

        if (success) ZapretExtraDomains.EnsureTelegramLinksForZapret2();

        bool zapret2Missing = success && ZapretPaths.Active == ZapretPaths.GenerationV2 && !ZapretPaths.IsInstalled(ZapretPaths.GenerationV2);

        Dispatcher.Invoke(() => {
            _isInstalling = false;
            bool complete = success && !zapret2Missing;
            StopGlow(complete);
            FixBtn.IsEnabled = true;

            if (success)
            {
                _settings = SettingsService.Load();
                LoadSettingsToPanel();

                if (complete) PlaySuccessRing();
                AnimateProgressBar(100, complete ? NetFix.Services.ThemeService.Rgb(34, 197, 94) : NetFix.Services.ThemeService.Rgb(234, 179, 8), complete ? "Установка завершена" : "Установлено не всё", 0.5);
                AppendLog("spacer");
                if (zapret2Missing)
                    AppendLog("Zapret 2 не установлен: его не удалось скачать с GitHub. Повторите установку позже или выберите Zapret 1 в настройках.", "warn", activityText: "Zapret 2 не установлен");
                else
                    AppendLog("Компоненты установлены", "final", activityText: "Компоненты установлены");
                AppendLog("Теперь можно запустить сервисы через панель управления.", "ok");
                AppendLog("Или нажмите кнопку «Включить» на главной ещё раз.", "info");
                _ = SettleHomeStateAsync(complete);

                UpdateActiveApps();

                if ((_settings.ActiveStrategyMods is { Count: > 0 }) || (_settings.ActiveListMods is { Count: > 0 }))
                {
                    AppendLog("Переустанавливаю активные моды...", "info");
                    RefreshMods();

                    var listMods = _allMods.Where(m => m.Type == ModType.List).ToList();
                    if (listMods.Count > 0)
                        ModActivator.ApplyListModsToAll(listMods);

                    AppendLog("✓ Моды применены к обновлённым компонентам", "ok");
                }
            }
            else
            {
                _isConnected = false;
                _connectedTimer?.Stop();
                _connectedTimer = null;
                var line1 = FixBtn.Template.FindName("BtnLine1", FixBtn) as TextBlock;
                var line2 = FixBtn.Template.FindName("BtnLine2", FixBtn) as TextBlock;
                if (line1 is not null) line1.Text = IdleLine1;
                if (line2 is not null) line2.Text = IdleLine2;
                SetHomeVisualState(GlobeStatus.Error);

                AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(239, 68, 68), "Ошибка установки", 0.5);
                AppendLog("spacer");
                AppendLog("Произошла ошибка при установке компонентов.", "error", activityText: "Не удалось установить компоненты");
                AppendLog("Попробуйте установить компоненты вручную через настройки.", "error", activityText: "");
                AppendLog("spacer");
                AppendLog("Чтобы поставить компоненты вручную, откройте настройки → «Пройти знакомство заново»,", "info");
                AppendLog("и на шаге установки нажмите «Указать файлы».", "info");
                PlayErrorRing();
            }
        });
    }

    private void PlaySuccessRing()
    {
        SoundService.PlayFinal(success: true);
        StopSuccessRing();

        HideAllRings();
        AnimateSuccessArc(0.6);
        AnimateIconColor(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e), 0.5);
    }

    private void StartGlow()
    {
        _splitTarget = 1;
        _colorTarget = 0;
        _finalSuccess = true;

        HideAllRings();

        FadeElementIn(SpinArc, 0.3);
        FadeElementIn(SpinArc2, 0.3);

        var spin1 = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1.4)))
            { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
        SpinOffset.BeginAnimation(RotateTransform.AngleProperty, spin1);

        var spin2 = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1.9)))
            { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
        SpinRotation2.BeginAnimation(RotateTransform.AngleProperty, spin2);

        SetHomeVisualState(GlobeStatus.Connecting);

        if (GetFixButtonIcon() is System.Windows.Shapes.Path iconEl)
        {
            var animBrush = new SolidColorBrush(WorkingIconColorA);
            iconEl.Stroke = animBrush;

            var colorAnim = new ColorAnimation(
                WorkingIconColorA,
                WorkingIconColorB,
                new Duration(TimeSpan.FromSeconds(1.8)))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1
            };
            animBrush.BeginAnimation(SolidColorBrush.ColorProperty, colorAnim);
        }
    }

    private void StopGlow(bool success)
    {
        _finalSuccess = success;
        _splitTarget = 0;
        _colorTarget = 1;

        SpinOffset.BeginAnimation(RotateTransform.AngleProperty, null);
        SpinRotation2.BeginAnimation(RotateTransform.AngleProperty, null);

        FadeElementOut(SpinArc, 0.3);
        FadeElementOut(SpinArc2, 0.3);

        StopSuccessRing();

        if (GetFixButtonIcon() is System.Windows.Shapes.Path iconEl)
        {
            iconEl.BeginAnimation(System.Windows.Shapes.Path.StrokeProperty, null);
            iconEl.Stroke = new SolidColorBrush(success
                ? NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e)
                : NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));
        }
    }

    private async Task StopAllBypassServicesAsync()
    {
        var st = DiagnosticsEngine.CheckAppStatus();
        if (st.ZapretRunning)
            await ZapretServiceController.StopAsync();
        if (st.TgWsProxyRunning)
            await KillTgWsProxyProcessesAsync();

        StopGlow(false);
    }

    private void PlayErrorRing()
    {
        SoundService.PlayFinal(success: false);
        StopSuccessRing();

        HideAllRings();
        FadeElementIn(ErrorRing, 0.3);
        SetHomeVisualState(GlobeStatus.Error);

        AnimateIconColor(NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44), 0.4);

        var shakeTransform = new TranslateTransform();
        FixBtn.RenderTransform = shakeTransform;

        var shakeAnimation = new DoubleAnimationUsingKeyFrames();
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(-4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80))));
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160))));
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(-4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320))));
        shakeAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400))));

        shakeTransform.BeginAnimation(TranslateTransform.XProperty, shakeAnimation);
    }

    private System.Windows.Shapes.Path? GetFixButtonIcon()
    {
        FixBtn.ApplyTemplate();
        return FixBtn.Template.FindName("BtnIcon", FixBtn) as System.Windows.Shapes.Path;
    }

    private void SetFixButtonIconColor(Color color)
    {
        if (GetFixButtonIcon() is not System.Windows.Shapes.Path icon)
            return;

        icon.BeginAnimation(System.Windows.Shapes.Path.StrokeProperty, null);
        icon.Stroke = new SolidColorBrush(color);
    }

    private void SetFixBtnConnected()
    {
        _servicesUpdateAvailable = false;
        UpdateServicesCard();
        _isConnected = true;
        _connectedSince = DateTime.Now;

        AnimateButtonLabel(ConnectedLine1, FormatConnectedTime(TimeSpan.Zero));
        SetButtonLine2Mono(true);
        SetHomeVisualState(GlobeStatus.Connected);

        _connectedTimer?.Stop();
        _connectedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _connectedTimer.Tick += (_, _) => UpdateConnectedTimer();
        _connectedTimer.Start();
    }

    private void SetFixBtnDisconnected()
    {
        _isConnected = false;
        _connectedTimer?.Stop();
        _connectedTimer = null;

        StopSuccessRing();

        AnimateButtonLabel(IdleLine1, IdleLine2);
        SetButtonLine2Mono(false);
        SetHomeVisualState(GlobeStatus.Off);

        AnimateProgressBar(0, NetFix.Services.ThemeService.Rgb(0x2e, 0x2e, 0x2e), "", 0.5);
        SetupProgLbl.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

        HideAllRings();
        FadeElementIn(IdleRingOuter, 0.4);
        FadeElementIn(IdleRingInner, 0.5);

        AnimateIconColor(IdleIconColor, 0.4);

        _splitTarget = 0;
        _colorTarget = 0;
        _finalSuccess = true;
    }

    private void HideAllRings()
    {
        IdleRingOuter.Visibility = Visibility.Collapsed;
        IdleRingInner.Visibility = Visibility.Collapsed;
        SpinArc.Visibility = Visibility.Collapsed;
        SpinArc2.Visibility = Visibility.Collapsed;
        SuccessArc.Visibility = Visibility.Collapsed;
        ErrorRing.Visibility = Visibility.Collapsed;
        SuccessCheck.Visibility = Visibility.Collapsed;
    }

    private void StopSuccessRing()
    {
        _successRingTimer?.Stop();
        _successRingTimer = null;
        if (_successRingIconBrush is not null)
        {
            _successRingIconBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _successRingIconBrush = null;
        }
    }

    private void EnterWorkingState(string label)
    {
        _isConnected = false;
        _connectedTimer?.Stop();
        _connectedTimer = null;

        AnimateButtonLabel(WorkingLine1, label);
        SetButtonLine2Mono(false);
        SetHomeVisualState(GlobeStatus.Connecting);

        FixBtn.IsEnabled = false;

        SetupProg.BeginAnimation(System.Windows.Controls.ProgressBar.ValueProperty, null);
        SetupProg.BeginAnimation(System.Windows.Controls.ProgressBar.ForegroundProperty, null);
        SetupProg.Value = 0;

        var dur = new Duration(TimeSpan.FromSeconds(0.4));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var fromColor = SetupProg.Foreground is SolidColorBrush bc ? bc.Color : NetFix.Services.ThemeService.Rgb(0x2e, 0x2e, 0x2e);
        var animBrush = new SolidColorBrush(fromColor);
        SetupProg.Foreground = animBrush;
        animBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(fromColor, NetFix.Services.ThemeService.Rgb(59, 130, 246), dur) { EasingFunction = ease });
        SetupProgLbl.Text = label;

        StopSuccessRing();

        _splitTarget = 1;
        _colorTarget = 0;
        _finalSuccess = true;

        HideAllRings();
        FadeElementIn(SpinArc, 0.3);
        FadeElementIn(SpinArc2, 0.3);

        var spin1 = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1.4)))
            { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
        SpinOffset.BeginAnimation(RotateTransform.AngleProperty, spin1);

        var spin2 = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1.9)))
            { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
        SpinRotation2.BeginAnimation(RotateTransform.AngleProperty, spin2);

        if (GetFixButtonIcon() is System.Windows.Shapes.Path iconEl)
        {
            var iconBrush = new SolidColorBrush(WorkingIconColorA);
            iconEl.Stroke = iconBrush;
            var colorAnim = new ColorAnimation(
                WorkingIconColorA,
                WorkingIconColorB,
                new Duration(TimeSpan.FromSeconds(1.8)))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1
            };
            iconBrush.BeginAnimation(SolidColorBrush.ColorProperty, colorAnim);
        }
    }

    private void AnimateButtonLabel(string text1, string text2)
    {
        var line1 = FixBtn.Template.FindName("BtnLine1", FixBtn) as TextBlock;
        var line2 = FixBtn.Template.FindName("BtnLine2", FixBtn) as TextBlock;
        if (line1 is null || line2 is null) return;

        var dur = new Duration(TimeSpan.FromSeconds(0.2));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var fadeOut = new DoubleAnimation(1, 0, dur) { EasingFunction = ease };
        fadeOut.Completed += (_, _) =>
        {
            line1.Text = text1;
            line2.Text = text2;
            line1.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            line2.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        };
        line1.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        line2.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, dur) { EasingFunction = ease });
    }

    private void AnimateProgressBar(double targetValue, Color targetColor, string label, double durationSec = 0.6)
    {
        SetupProg.BeginAnimation(System.Windows.Controls.ProgressBar.ValueProperty, null);
        SetupProg.BeginAnimation(System.Windows.Controls.ProgressBar.ForegroundProperty, null);

        var dur = new Duration(TimeSpan.FromSeconds(durationSec));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var valAnim = new DoubleAnimation(SetupProg.Value, targetValue, dur) { EasingFunction = ease };
        SetupProg.BeginAnimation(System.Windows.Controls.ProgressBar.ValueProperty, valAnim);
        var fromColor = SetupProg.Foreground is SolidColorBrush bc ? bc.Color : NetFix.Services.ThemeService.Rgb(0x2e, 0x2e, 0x2e);
        var animBrush = new SolidColorBrush(fromColor);
        SetupProg.Foreground = animBrush;
        animBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(fromColor, targetColor, dur) { EasingFunction = ease });

        if (label is not null)
            SetupProgLbl.Text = label;
    }

    private void FadeElementIn(FrameworkElement element, double durationSec = 0.3)
    {
        element.Visibility = Visibility.Visible;
        element.Opacity = 0;
        var anim = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromSeconds(durationSec)))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private void FadeElementOut(FrameworkElement element, double durationSec = 0.2)
    {
        var anim = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromSeconds(durationSec)))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        anim.Completed += (_, _) => element.Visibility = Visibility.Collapsed;
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private void AnimateSuccessArc(double durationSec = 0.6)
    {
        double strokeRadius = (SuccessArc.Width - SuccessArc.StrokeThickness) / 2;
        double circumference = 2 * Math.PI * strokeRadius / SuccessArc.StrokeThickness;
        SuccessArc.StrokeDashArray = new DoubleCollection { 0, circumference };
        FadeElementIn(SuccessArc, 0.3);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var timer = new System.Windows.Threading.DispatcherTimer
            { Interval = TimeSpan.FromMilliseconds(16) };
        _successRingTimer = timer;
        timer.Tick += (s, e) =>
        {
            double t = Math.Min(sw.Elapsed.TotalSeconds / durationSec, 1.0);
            double ease = t == 0 ? 0 : 1 - Math.Pow(2, -10 * t);
            SuccessArc.StrokeDashArray = new DoubleCollection { ease * circumference, circumference };
            if (t >= 1.0)
            {
                timer.Stop();
                _successRingTimer = null;
            }
        };
        timer.Start();
    }

    private void AnimateIconColor(Color targetColor, double durationSec = 0.5)
    {
        if (GetFixButtonIcon() is not System.Windows.Shapes.Path iconEl) return;
        iconEl.BeginAnimation(System.Windows.Shapes.Path.StrokeProperty, null);
        var fromColor = iconEl.Stroke is SolidColorBrush bc ? bc.Color : IdleIconColor;
        var brush = new SolidColorBrush(fromColor);
        iconEl.Stroke = brush;
        _successRingIconBrush = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(targetColor, new Duration(TimeSpan.FromSeconds(durationSec)))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    private void CheckInitialServiceState()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            var st = DiagnosticsEngine.CheckAppStatus();
            bool allRunning = (!_settings.EnableZapret || st.ZapretRunning)
                           && (!_settings.EnableTgWsProxy || st.TgWsProxyRunning);
            if (!allRunning) return;

            HideAllRings();
            AnimateSuccessArc(0.6);
            AnimateIconColor(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e), 0.5);

            _splitTarget = 0;
            _colorTarget = 1;
            _finalSuccess = true;

            AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e), "Всё уже работает", 0.6);
            SetFixBtnConnected();
        };
        t.Start();
    }

    private void SetConnectedFromStatus()
    {
        StopSuccessRing();

        AnimateProgressBar(100, NetFix.Services.ThemeService.Rgb(34, 197, 94), "Всё уже работает", 0.6);

        HideAllRings();
        AnimateSuccessArc(0.6);

        AnimateIconColor(NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e), 0.5);

        _splitTarget = 0;
        _colorTarget = 1;
        _finalSuccess = true;

        SetFixBtnConnected();
    }

    private void UpdateConnectedTimer()
    {
        if (!_isConnected) return;
        var elapsed = DateTime.Now - _connectedSince;
        var line2 = FixBtn.Template.FindName("BtnLine2", FixBtn) as TextBlock;
        if (line2 is not null)
            line2.Text = FormatConnectedTime(elapsed);
    }


    private Color ColorFromKey(string ck) => ck switch
    {
        "green"  => NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e),
        "yellow" => NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08),
        "red"    => NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44),
        _        => NetFix.Services.ThemeService.Rgb(0x6b, 0x72, 0x80),
    };

    private void SettingsBtn_Click(object s, RoutedEventArgs e)
    {
        if (_settingsOpen) CloseSettings();
        else OpenSettings();
    }

    private void SettingsBackdrop_Click(object s, MouseButtonEventArgs e) => CloseSettings();
    private void SettingsCloseBtn_Click(object s, RoutedEventArgs e) => CloseSettings();

    private void LoadSettingsToPanel()
    {
        _settingsLoaded = false;
        ZapretBox.Text   = _settings.ZapretPath;
        TgWsBox.Text     = _settings.TgWsProxyPath;
        AutoTgWsCB.IsChecked    = _settings.AutostartTgWsProxy;
        AutoAppCB.IsChecked     = _settings.AutostartApp;
        StartMinimizedCB.IsChecked = _settings.StartMinimizedToTray;
        SetStartMinimizedVisible(AutoAppCB.IsChecked == true, animate: false);
        _settings.TgWsProxyCheckUpdates = TgWsProxySettingsService.GetCheckUpdates();
        TgWsCheckUpdatesCB.IsChecked    = _settings.TgWsProxyCheckUpdates;
        TgWsNoSecureCB.IsChecked = TgWsProxySettingsService.GetNoSecure();
        DiscordRpcCB.IsChecked      = _settings.DiscordRpcEnabled;
        AutoUpdatesCB.IsChecked     = _settings.AutoUpdates;
        UseZapretCB.IsChecked = _settings.EnableZapret;
        UseTgWsCB.IsChecked = _settings.EnableTgWsProxy;
        TgWsSilentCB.IsChecked = _settings.TgWsProxySilentStart;
        AnimateExpander(TgWsSilentSub, UseTgWsCB.IsChecked == true, animate: false);
        AutoEacBypassCB.IsChecked = _settings.AutoEacBypass;
        PerformanceModeCB.IsChecked = _settings.PerformanceMode;
        MaxPerformanceCB.IsChecked = _settings.MaxPerformance;
        AutoRepairCB.IsChecked = _settings.AutoRepair;
        UpdateThemeButtons();
        BuildSettingsSearch();
        UpdateHomeBackgroundSegment();
        MouseTrailCB.IsChecked = _settings.MouseTrail;
        NewYearCB.IsChecked = _settings.NewYearAtmosphere;
        StartNewYearRowEffect();
        UpdateEditorModeVisual();
        ApplyPerformanceModes();
        ApplyAutoRepair();
        StartProgramTriggerWatcher();
        ShowGameOfferCB.IsChecked   = _settings.ShowGameOfferDialog;
        ShowServiceReminderCB.IsChecked = _settings.ShowLongCheckDialog;
        ShowActivityFeedCB.IsChecked = _settings.ShowActivityFeed;
        UiSoundsCB.IsChecked = _settings.UiSoundsEnabled;
        BuildUiSoundsPanel();
        QuickLaunchTitleBox.Text = _settings.QuickLaunchTitle;
        QuickLaunchTargetBox.Text = _settings.QuickLaunchTarget;
        UpdateFixModeVisual(_settings.Mode);
        ComboEffectCB.IsChecked = _settings.DisableComboEffect;
        VolumeSlider.Value = _settings.GameVolume;
        double linear = Math.Pow(_settings.GameVolume, 3);
        _editorPlayer.Volume = linear;
        _previewPlayer.Volume = linear;
        if (VolumePercent != null)
            VolumePercent.Text = $"{(int)(_settings.GameVolume * 100)}%";
        RememberSizeCB.IsChecked = _settings.RememberWindowSize;
        ForceNetOkCB.IsChecked = _settings.ForceNetworkOk;
        AdvancedSettingsCB.IsChecked = _settings.ShowAdvancedSettings;
        AdvancedSettingsPanel.Visibility = _settings.ShowAdvancedSettings ? Visibility.Visible : Visibility.Collapsed;
        AlwaysGrayscaleIconsCB.IsChecked = _settings.AlwaysGrayscaleServiceIcons;
        QuickDnsTrayCB.IsChecked = _settings.QuickDnsInTray;
        ZapretBootCB.IsChecked = !_settings.SkipZapretOnBoot;
        UpdateSettingsAboutTexts();
        LoadKeyLabels();
        _settingsLoaded = true;
    }

    private void AutoSaveSettings()
    {
        _settings.ZapretPath       = ZapretBox.Text.Trim();
        _settings.TgWsProxyPath    = TgWsBox.Text.Trim();
        _settings.AutostartTgWsProxy = AutoTgWsCB.IsChecked == true;
        bool autostartChanged = _settings.AutostartApp != (AutoAppCB.IsChecked == true);
        _settings.AutostartApp     = AutoAppCB.IsChecked == true;
        HandOverTgWsProxyAutostart();
        _settings.StartMinimizedToTray = StartMinimizedCB.IsChecked == true;
        _settings.AutoUpdates      = AutoUpdatesCB.IsChecked == true;
        _settings.ShowGameOfferDialog  = ShowGameOfferCB.IsChecked == true;
        _settings.ShowLongCheckDialog  = ShowServiceReminderCB.IsChecked == true;
        _settings.ShowActivityFeed = ShowActivityFeedCB.IsChecked == true;
        _settings.UiSoundsEnabled = UiSoundsCB.IsChecked == true;
        SoundService.Enabled = _settings.UiSoundsEnabled;
        ApplyActivityFeedMode();
        _settings.EnableZapret = UseZapretCB.IsChecked == true;
        _settings.EnableTgWsProxy = UseTgWsCB.IsChecked == true;
        _settings.TgWsProxySilentStart = TgWsSilentCB.IsChecked == true;
        _settings.AutoEacBypass = AutoEacBypassCB.IsChecked == true;
        _settings.PerformanceMode = PerformanceModeCB.IsChecked == true;
        _settings.MaxPerformance = MaxPerformanceCB.IsChecked == true;
        _settings.AutoRepair = AutoRepairCB.IsChecked == true;
        ApplyPerformanceModes();
        ApplyAutoRepair();
        _settings.RememberWindowSize = RememberSizeCB.IsChecked == true;
        _settings.ForceNetworkOk = ForceNetOkCB.IsChecked == true;
        _settings.ShowAdvancedSettings = AdvancedSettingsCB.IsChecked == true;
        _settings.AlwaysGrayscaleServiceIcons = AlwaysGrayscaleIconsCB.IsChecked == true;
        _settings.QuickDnsInTray = QuickDnsTrayCB.IsChecked == true;
        SettingsService.Save(_settings);
        LoadDnsServers();
        if (autostartChanged)
            SetAutostart(_settings.AutostartApp);

        if (_settings.AutoEacBypass)
            AntiCheatBypassService.StartWatcher(OnAntiCheatDetected);
        else
            AntiCheatBypassService.StopWatcher();
    }

    private void QuickDnsTrayCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.QuickDnsInTray = QuickDnsTrayCB.IsChecked == true;
        SettingsService.Save(_settings);
        LoadDnsServers();
    }

    private void OnAntiCheatDetected(string processName)
    {
        Dispatcher.BeginInvoke(() =>
        {
            AppendLog($"Запуск игры ({processName}). Zapret перезапущен для обхода античита.", "info");
        });
    }

    private void SaveWindowPosition()
    {
        if (!_settings.RememberWindowSize) return;
        if (WindowState == WindowState.Normal)
        {
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            SettingsService.Save(_settings);
        }
    }

    private void SelectFixMode(FixMode mode)
    {
        _settings.Mode = mode;
        SettingsService.Save(_settings);
        UpdateFixModeVisual(mode);
    }

    private void SettingCB_Checked(object sender, RoutedEventArgs e) { if (_settingsLoaded) AutoSaveSettings(); }
    private void SettingCB_Unchecked(object sender, RoutedEventArgs e) { if (_settingsLoaded) AutoSaveSettings(); }

    private void AutoRepairCB_Checked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        AutoSaveSettings();
        ShowDialogCard("Экспериментальная функция", "Автопочинка пока проверена мало, и нет уверенности, что она реально поможет. Включайте на своё усмотрение: если что-то пойдёт не так, выключите её здесь же.", "LucideFlaskConical", DialogTone.Warning, "Понятно", null, secondaryText: null);
    }

    private void TgWsSetting_Checked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        HandleTgWsToggle(sender, true);
    }

    private void TgWsSetting_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        HandleTgWsToggle(sender, false);
    }

    private void HandleTgWsToggle(object sender, bool newValue)
    {
        if (sender == TgWsCheckUpdatesCB)
        {
            TgWsProxySettingsService.SetCheckUpdates(newValue);
            bool actual = TgWsProxySettingsService.GetCheckUpdates();
            _settings.TgWsProxyCheckUpdates = actual;
            TgWsCheckUpdatesCB.IsChecked = actual;
        }
        else if (sender == TgWsNoSecureCB)
        {
            _ = ApplyTgWsNoSecureAsync(newValue);
            return;
        }
        SettingsService.Save(_settings);
    }

    private async Task ApplyTgWsNoSecureAsync(bool value)
    {
        try
        {
            if (!TgWsProxySettingsService.SetNoSecure(value))
            {
                _settingsLoaded = false;
                TgWsNoSecureCB.IsChecked = TgWsProxySettingsService.GetNoSecure();
                _settingsLoaded = true;
                AppendLog("TgWsProxy: не удалось изменить настройку TLS. Запустите TgWsProxy хотя бы раз, чтобы появился его файл настроек.", "warn");
                return;
            }

            AppendLog(value ? "TgWsProxy: TLS для CF-прокси выключен" : "TgWsProxy: TLS для CF-прокси включён", "ok");
            if (!TgWsProxySettingsService.IsRunning() || string.IsNullOrEmpty(_settings.TgWsProxyPath) || !File.Exists(_settings.TgWsProxyPath)) return;

            AppendLog("Перезапускаю TgWsProxy, чтобы применить настройку…", activityOnly: true);
            await KillTgWsProxyProcessesAsync();
            UserLauncher.Open(_settings.TgWsProxyPath);
            AppendLog("TgWsProxy перезапущен. Если Telegram не переподключился сам, перезапустите его.", "ok");
        }
        catch (Exception ex)
        {
            AppendLog($"TgWsProxy: настройка TLS не применилась: {ex.Message}", "error");
        }
    }

    private void ZapretBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.ZapretPath = ZapretBox.Text.Trim();
        SyncZapretGenerationToPath();
        SettingsService.Save(_settings);
    }

    private void SyncZapretGenerationToPath()
    {
        if (string.IsNullOrEmpty(_settings.ZapretPath) || !File.Exists(_settings.ZapretPath)) return;
        int generation = ZapretPaths.DetectGeneration(_settings.ZapretPath);
        if (generation == ZapretPaths.Active && _settings.ZapretGeneration == generation) return;
        _settings.ZapretGeneration = generation;
        ZapretPaths.Active = generation;
    }

    private void TgWsBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.TgWsProxyPath = TgWsBox.Text.Trim();
        SettingsService.Save(_settings);
    }

    private void DiscordRpcCB_Checked(object sender, RoutedEventArgs e)
    {
        _settings.DiscordRpcEnabled = true;
        _discord.Enable();
        SettingsService.Save(_settings);
    }

    private void DiscordRpcCB_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded)
            return;

        _settings.DiscordRpcEnabled = false;
        _discord.Disable();
        SettingsService.Save(_settings);
    }

    private void ComboEffectCB_Checked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        ShowConfirmDialog(
            "Отключить комбо-эффект?",
            "Этот эффект создаёт яркую вспышку при одновременном нажатии трёх любых дорожек, " +
            "он усиливает эмоциональную отдачу от прохождения и делает игру более зрелищной.\n\n" +
            "Однако на очень сложных уровнях с высокой плотностью нот визуальный шум может " +
            "сбивать концентрацию. В таком случае отключение оправдано.",
            ok =>
            {
                if (ok)
                {
                    _settings.DisableComboEffect = true;
                    SettingsService.Save(_settings);
                }
                else
                {
                    ComboEffectCB.IsChecked = false;
                }
            },
            confirmText: "Отключить",
            confirmIsDestructive: true);
    }

    private void ComboEffectCB_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.DisableComboEffect = false;
        SettingsService.Save(_settings);
    }

    private void VolumeSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_settingsLoaded) return;

        double linear = Math.Pow(e.NewValue, 3);
        _editorPlayer.Volume = linear;
        _previewPlayer.Volume = linear;
        _settings.GameVolume = e.NewValue;
        if (VolumePercent != null)
            VolumePercent.Text = $"{(int)(e.NewValue * 100)}%";
        SettingsService.Save(_settings);
    }



    private string? BrowseExe(string title)
    {
        var dlg = new OpenFileDialog
        {
            Title  = title,
            Filter = "Исполняемый файл (*.exe;*.bat)|*.exe;*.bat|Все файлы (*.*)|*.*"
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private void ReOnboard_Click(object s, RoutedEventArgs e)
    {
        CloseSettings();
        SettingsService.ResetOnboarding();
        Dispatcher.InvokeAsync(() => ShowOnboarding(), DispatcherPriority.Background);
    }

    private void ResetSettings_Click(object s, RoutedEventArgs e)
    {
        ShowResetConfirm(false);
        _settings = new AppSettings();
        SettingsService.Save(_settings);
        SettingsService.ResetOnboarding();
        LoadSettingsToPanel();
        CloseSettings();
    }

    private void ImportLegacyTestResults(string fileName)
    {
        try
        {
            var json = File.ReadAllText(fileName);
            var importedCache = System.Text.Json.JsonSerializer.Deserialize<ZapretConfigCache>(json);

            if (importedCache == null || !importedCache.HasAnyConfigs)
            {
                ShowNotification("Ошибка импорта",
                    "Файл не содержит валидных результатов тестирования",
                    "#ef4444");
                return;
            }

            var cacheFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "NetFix", ZapretPaths.ConfigCacheFileName(ZapretPaths.Active));

            var cacheDir = Path.GetDirectoryName(cacheFile);
            if (!string.IsNullOrEmpty(cacheDir) && !Directory.Exists(cacheDir))
            {
                Directory.CreateDirectory(cacheDir);
            }

            if (File.Exists(cacheFile))
            {
                var backupFile = cacheFile + $".backup_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
                File.Copy(cacheFile, backupFile, true);
            }

            File.Copy(fileName, cacheFile, true);

            UpdateSelectedConfigDisplay();

            var validCount = importedCache.ValidConfigs.Count;
            var partialCount = importedCache.PartialConfigs.Count;
            var currentConfig = string.IsNullOrEmpty(importedCache.CurrentConfig) ? "не выбран" : importedCache.CurrentConfig;

            ShowNotification("Импорт успешен",
                $"Результаты тестирования успешно загружены!\n\n" +
                $"Импортировано:\n" +
                $"• Идеальных конфигов: {validCount}\n" +
                $"• Частично рабочих: {partialCount}\n" +
                $"• Активный конфиг: {currentConfig}\n" +
                $"• Дата тестирования: {importedCache.LastTested}\n\n" +
                $"Теперь можете выбрать конфиг на вкладке 'Серверы'",
                "#22c55e");
        }
        catch (Exception ex)
        {
            ShowNotification("Ошибка импорта",
                $"Не удалось загрузить результаты:\n{ex.Message}",
                "#ef4444");
        }
    }

    private void ShowNotification(string title, string message, string color)
    {
        var normalized = color.Trim().ToLowerInvariant();
        bool isError = normalized is "#ef4444" or "#dc2626";
        bool isWarning = normalized is "#eab308" or "#fb923c" or "#f59e0b";
        ShowNotification(title, message, isError, isWarning);
    }

    private void DonateBtn_Click(object s, RoutedEventArgs e)
    {
        var w = new DonateWindow { Owner = this };
        w.ShowDialog();
    }

    private void LinkZapret_Click(object s, RoutedEventArgs e) =>
        OpenUrl("https://github.com/Flowseal/zapret-discord-youtube");
    private void LinkTgWs_Click(object s, RoutedEventArgs e) =>
        OpenUrl("https://github.com/Flowseal/tg-ws-proxy");
    private void LinkNetFix_Click(object s, RoutedEventArgs e) =>
        OpenUrl("https://github.com/rupleide/NetFix");
    private void LinkNetFixMobile_Click(object s, RoutedEventArgs e) =>
        OpenUrl("https://github.com/rupleide/NetFixMobile");

    private void OpenTelegramChannel_Click(object s, RoutedEventArgs e)
    {
        try {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName = "https://t.me/NetFixRuBi",
                UseShellExecute = true
            });
        } catch { }
    }

    private void PlayMenuBtn_Click(object s, MouseButtonEventArgs e)
    {
        ServicesBtn.IsEnabled = false;
        GameNavBtn.IsEnabled = false;
        FaqNavBtn.IsEnabled = false;
        DiagNavBtn.IsEnabled = false;
        SettingsBtn.IsEnabled = false;
        ModsNavBtn.IsEnabled = false;

        LoadUserLevels();
        ShowGameView(GameTrackSelectView);

        ServicesBtn.IsEnabled = true;
        GameNavBtn.IsEnabled = true;
        FaqNavBtn.IsEnabled = true;
        DiagNavBtn.IsEnabled = true;
        SettingsBtn.IsEnabled = true;
        ModsNavBtn.IsEnabled = true;
    }

    private void EditorMenuBtn_Click(object s, MouseButtonEventArgs e)
    {
        ShowGameView(GameEditorView);
    }

    private void UserLevelCard_MouseEnter(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (s is Border border)
            border.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x2a, 0x2a, 0x2a));
    }

    private void UserLevelCard_MouseLeave(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (s is Border border)
            border.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e));
    }

    private void ShowGameView(UIElement view)
    {
        GameMenuView.Visibility = Visibility.Collapsed;
        GameTrackSelectView.Visibility = Visibility.Collapsed;
        GamePlayView.Visibility = Visibility.Collapsed;
        GameEditorView.Visibility = Visibility.Collapsed;
        GameStatsView.Visibility = Visibility.Collapsed;
        GameStatsDetailView.Visibility = Visibility.Collapsed;
        OsuModeView.Visibility = Visibility.Collapsed;
        OszDifficultyView.Visibility = Visibility.Collapsed;
        GameSettingsView.Visibility = Visibility.Collapsed;
        _listeningLane = -1;
        view.Visibility = Visibility.Visible;
    }

    private void DefaultLevelBtn_Click(object s, MouseButtonEventArgs e)
    {
        ShowGameView(GamePlayView);
        StartDefaultTrack();
    }

    private void LoadUserLevels()
    {
        string[] levelDirs;
        try
        {
            Directory.CreateDirectory(LevelsDir);
            levelDirs = Directory.GetDirectories(LevelsDir);
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось прочитать папку своих треков: {ex.Message}", "error");
            levelDirs = [];
        }
        var levels = levelDirs
            .Select(d =>
            {
                var notesFile = System.IO.Path.Combine(d, "notes.json");
                if (!File.Exists(notesFile)) return null;
                try
                {
                    var map = JsonSerializer.Deserialize<NoteMap>(File.ReadAllText(notesFile));
                    if (map != null)
                    {
                        map.LevelDir = d;
                        if (map.DateAdded == default)
                            map.DateAdded = Directory.GetCreationTime(d);
                    }
                    return map;
                }
                catch
                {
                    return null;
                }
            })
            .OfType<NoteMap>()
            .ToList();

        if (levels.Count == 0)
        {
            UserLevelsEmpty.Visibility = Visibility.Visible;
            UserLevelsList.Visibility = Visibility.Collapsed;
            UserLevelsList.ItemsSource = null;
            _userTracksView = null;
        }
        else
        {
            UserLevelsEmpty.Visibility = Visibility.Collapsed;
            UserLevelsList.Visibility = Visibility.Visible;
            UserLevelsList.ItemsSource = levels;
            _userTracksView = CollectionViewSource.GetDefaultView(UserLevelsList.ItemsSource);
            _userTracksView.Filter = UserTrackFilterPredicate;
            ApplyUserSorting();
        }

        LoadBuiltInTracks();
        RenderTrackSelect();
    }

    private void LoadBuiltInTracks()
    {
        var builtInTracks = GetBuiltInTracks();

        BuiltInTracksList.Children.Clear();

        foreach (var map in builtInTracks)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x17, 0x1b, 0x32)),
                CornerRadius = new CornerRadius(10),
                BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x34, 0x3a, 0x78)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand,
                Tag = map
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBorder = new Border
            {
                Width = 32, Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x20, 0x27, 0x5a)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            iconBorder.Child = new TextBlock
            {
                Text = "♪",
                FontSize = 18,
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x81, 0x8c, 0xf8)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };

            var info = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = map.Title ?? "Без названия",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                Foreground = NetFix.Services.ThemeService.WhiteBrush,
                FontWeight = FontWeights.SemiBold
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{map.Notes?.Count ?? 0} нот · {map.Bpm:0} BPM",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11,
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x81, 0x8c, 0xf8))
            });

            Grid.SetColumn(iconBorder, 0);
            Grid.SetColumn(info, 1);
            grid.Children.Add(iconBorder);
            grid.Children.Add(info);
            card.Child = grid;

            NetFix.Services.SoundService.Wire(card, UIElement.MouseLeftButtonUpEvent);
            card.MouseLeftButtonUp += BuiltInTrackCard_Click;
            card.MouseEnter += (_, _) => card.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x24, 0x42));
            card.MouseLeave += (_, _) => card.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x17, 0x1b, 0x32));

            BuiltInTracksList.Children.Add(card);
        }
    }

    private void BuiltInTrackCard_Click(object s, MouseButtonEventArgs e)
    {
        if ((s as Border)?.Tag is not NoteMap map) return;

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NetFix_Tracks", map.Title ?? "track");

        try
        {
            Directory.CreateDirectory(tempDir);
            using var archive = ZipFile.OpenRead(map.LevelDir!);

            var mp3Entry = archive.Entries.FirstOrDefault(e =>
                e.Name.Equals(map.TrackFile ?? "track.mp3", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.EndsWith(map.TrackFile ?? "track.mp3", StringComparison.OrdinalIgnoreCase));

            string? mp3Path = null;
            if (mp3Entry != null)
            {
                mp3Path = System.IO.Path.Combine(tempDir, mp3Entry.Name);
                mp3Entry.ExtractToFile(mp3Path, overwrite: true);
            }

            var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;

            GamePage.Visibility = Visibility.Visible;
            ShowGameView(GamePlayView);
            StartGame(map.Notes, mp3Path, map.Title ?? "NetFix Track", bpm);
        }
        catch (Exception ex)
        {
            AppendLog($"Музыка трека «{map.Title}» не распаковалась, играем без неё: {ex.Message}", "warn");
            var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;
            GamePage.Visibility = Visibility.Visible;
            ShowGameView(GamePlayView);
            StartGame(map.Notes, null, map.Title ?? "NetFix Track", bpm);
        }
    }

    private List<NoteMap> GetUserLevelMaps()
    {
        var result = new List<NoteMap>();
        if (!Directory.Exists(LevelsDir)) return result;
        foreach (var dir in Directory.GetDirectories(LevelsDir))
        {
            var f = System.IO.Path.Combine(dir, "notes.json");
            if (!File.Exists(f)) continue;
            try
            {
                var m = JsonSerializer.Deserialize<NoteMap>(File.ReadAllText(f));
                if (m != null) result.Add(m);
            }
            catch { }
        }
        return result;
    }

    private List<NoteMap> GetBuiltInTracks()
    {
        var result = new List<NoteMap>();
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> zipFiles = NetFix.Services.TrackPackService.TrackFiles()
            .Concat(Directory.Exists(BuiltInTracksDir) ? Directory.GetFiles(BuiltInTracksDir, "*.zip") : []);

        foreach (var zipPath in zipFiles)
        {
            try
            {
                using var archive = ZipFile.OpenRead(zipPath);

                var notesEntry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals("notes.json", StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.EndsWith("notes.json", StringComparison.OrdinalIgnoreCase));

                if (notesEntry == null) continue;

                using var stream = notesEntry.Open();
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();

                var map = JsonSerializer.Deserialize<NoteMap>(json);
                if (map != null && seenTitles.Add(map.Title ?? zipPath))
                {
                    map.LevelDir = zipPath;
                    result.Add(map);
                }
            }
            catch
            {
            }
        }

        return result.OrderBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private bool UserTrackFilterPredicate(object item)
    {
        if (string.IsNullOrWhiteSpace(_userSearchText)) return true;
        if (item is not NoteMap track) return false;
        return track.Title?.Contains(_userSearchText, StringComparison.OrdinalIgnoreCase) == true;
    }

    private bool OsuTrackFilterPredicate(object item)
    {
        if (string.IsNullOrWhiteSpace(_osuSearchText)) return true;
        if (item is not NoteMap track) return false;
        return track.Title?.Contains(_osuSearchText, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void TrackSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var tb = (TextBox)sender;
        var text = tb.Text;

        if (tb.Name == "OsuTrackSearchBox")
        {
            _osuSearchText = text;
            if (FindName("OsuSearchPlaceholder") is TextBlock ph)
                ph.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;
            _osuTracksView?.Refresh();
        }
        else
        {
            _userSearchText = text;
            if (FindName("SearchPlaceholder") is TextBlock ph)
                ph.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;
            _userTracksView?.Refresh();
        }
    }

    private void StatsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var tb = (TextBox)sender;
        _statsSearchText = tb.Text;
        if (FindName("StatsSearchPlaceholder") is TextBlock ph)
            ph.Visibility = string.IsNullOrEmpty(_statsSearchText) ? Visibility.Visible : Visibility.Collapsed;
        PopulateStatsList();
    }

    private void TrackSearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox tb) return;
        var border = (tb.Parent as FrameworkElement)?.Parent switch
        {
            Grid g => g.Parent as Border,
            Border b => b,
            _ => null
        };
        if (border != null)
            border.BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6));
    }

    private void TrackSearchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox tb) return;
        var border = (tb.Parent as FrameworkElement)?.Parent switch
        {
            Grid g => g.Parent as Border,
            Border b => b,
            _ => null
        };
        if (border != null)
            border.BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x2a, 0x2a, 0x2a));
    }

    private void SortMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        var btn = (Button)sender;
        var menu = btn.Tag as ContextMenu;
        if (menu != null)
        {
            menu.PlacementTarget = btn;
            NetFix.Controls.MenuToggle.Open(menu);
        }
    }

    private void SortMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        var tag = item.Tag?.ToString() ?? "DateAddedDesc";

        var ctx = item.Parent as ContextMenu;
        var target = ctx?.PlacementTarget;
        if (target is Button btn && btn.Name == "OsuSortMenuBtn")
        {
            _settings.OsuSortMode = tag;
            SettingsService.Save(_settings);
            ApplyOsuSorting();
            _osuTracksView?.Refresh();
        }
        else if (target is Button btn2 && btn2.Name == "StatsSortMenuBtn")
        {
            _settings.StatsSortMode = tag;
            SettingsService.Save(_settings);
            PopulateStatsList();
        }
        else
        {
            _settings.UserSortMode = tag;
            SettingsService.Save(_settings);
            ApplyUserSorting();
            _userTracksView?.Refresh();
        }
    }

    private void ApplyUserSorting()
    {
        if (_userTracksView == null) return;
        ApplySortingToView(_userTracksView, _settings.UserSortMode);
    }

    private void ApplyOsuSorting()
    {
        if (_osuTracksView == null) return;
        ApplySortingToView(_osuTracksView, _settings.OsuSortMode);
    }

    private void ApplySortingToView(ICollectionView view, string sortMode)
    {
        view.SortDescriptions.Clear();
        switch (sortMode)
        {
            case "TitleAsc":
                view.SortDescriptions.Add(new SortDescription("Title", ListSortDirection.Ascending));
                break;
            case "DateAddedDesc":
                view.SortDescriptions.Add(new SortDescription("DateAdded", ListSortDirection.Descending));
                break;
            case "DateAddedAsc":
                view.SortDescriptions.Add(new SortDescription("DateAdded", ListSortDirection.Ascending));
                break;
            case "LastPlayedDesc":
                view.SortDescriptions.Add(new SortDescription("LastPlayed", ListSortDirection.Descending));
                break;
            case "NotesAsc":
                view.SortDescriptions.Add(new SortDescription("NoteCount", ListSortDirection.Ascending));
                break;
            case "NotesDesc":
                view.SortDescriptions.Add(new SortDescription("NoteCount", ListSortDirection.Descending));
                break;
        }
    }

    private const double FALL_SEC = 1.6;
    private const double REFERENCE_BPM = 140.0;
    private const double HIT_PERFECT = 0.06;
    private const double HIT_GOOD = 0.15;
    private const double ExtremeFallFactor = 0.27;
    private const double ExtremeFallMinSec = 0.42;
    private const double ExtremeFallMaxSec = 0.75;

    private const double LANE_WIDTH = 50;
    private const double LANE_SPACING = 60;
    private const double LANE_OFFSET = 85;
    private const double CANVAS_WIDTH = 400;
    private const double NOTE_SIZE = 50;
    private const double ARROW_FONT_SIZE = 20;

    private static double GetLaneLeft(int lane) => LANE_OFFSET + lane * LANE_SPACING;
    private static double GetLaneCenterX(int lane) => GetLaneLeft(lane) + (LANE_WIDTH / 2);

    private static readonly string[] ArrowChars = { "◀", "▼", "▲", "▶" };
    private static readonly Color[] LaneColors =
    {
        NetFix.Services.ThemeService.Rgb(0xf4, 0x3f, 0x5e),
        NetFix.Services.ThemeService.Rgb(0xf5, 0x9e, 0x0b),
        NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e),
        NetFix.Services.ThemeService.Rgb(0x81, 0x8c, 0xf8),
    };

    private void StartDefaultTrack()
    {
        var notes = new List<NoteEntry>();
        int[] pattern = { 0, 2, 1, 3, 0, 1, 2, 3, 1, 0, 3, 2 };
        double beatSec = 60.0 / REFERENCE_BPM;

        for (int i = 0; i < 48; i++)
            notes.Add(new NoteEntry { Time = beatSec * (i + 2), Lane = pattern[i % pattern.Length] });

        StartGame(notes, null, "NetFix, Default Beat", REFERENCE_BPM);
    }

    private void ShowGameOverlay()
    {
        if (_gameOverlayPanel != null) return;

        ServicesBtn.IsEnabled = false;
        GameNavBtn.IsEnabled = false;
        FaqNavBtn.IsEnabled = false;
        DiagNavBtn.IsEnabled = false;
        SettingsBtn.IsEnabled = false;
        ModsNavBtn.IsEnabled = false;

        var blurEffect = new System.Windows.Media.Effects.BlurEffect { Radius = 6 };
        MainPage.Effect = blurEffect;
        MainPage.Opacity = 0.45;

        _gameOverlayPanel = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0xF2, 0x12, 0x12, 0x12)),
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Opacity = 0
        };
        Panel.SetZIndex(_gameOverlayPanel, 8);

        var innerBorder = new Border
        {
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Margin = new Thickness(0)
        };

        var trackSelectGrid = BuildInlineTrackSelect();
        innerBorder.Child = trackSelectGrid;
        _gameOverlayPanel.Child = innerBorder;

        Grid.SetRow(_gameOverlayPanel, 1);
        ContentGrid.Children.Add(_gameOverlayPanel);

        _gameOverlayPanel.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void HideGameOverlay()
    {
        if (_gameOverlayPanel == null) return;

        ServicesBtn.IsEnabled = true;
        GameNavBtn.IsEnabled = true;
        FaqNavBtn.IsEnabled = true;
        DiagNavBtn.IsEnabled = true;
        SettingsBtn.IsEnabled = true;
        ModsNavBtn.IsEnabled = true;

        MainPage.Effect = null;
        MainPage.Opacity = 1.0;

        var panel = _gameOverlayPanel;
        _gameOverlayPanel = null;

        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
        fadeOut.Completed += (_, _) => ContentGrid.Children.Remove(panel);
        panel.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void ShowGameInOverlay(Action startGameAction)
    {
        MainPage.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 };
        MainPage.Opacity = 0.35;

        ServicesBtn.IsEnabled = false;
        GameNavBtn.IsEnabled = false;
        FaqNavBtn.IsEnabled = false;
        DiagNavBtn.IsEnabled = false;
        SettingsBtn.IsEnabled = false;
        ModsNavBtn.IsEnabled = false;

        GamePage.Background = new SolidColorBrush(Colors.Transparent);
        GamePage.Visibility = Visibility.Visible;
        Panel.SetZIndex(GamePage, 9);

        ShowGameView(GamePlayView);

        _gameOverlayActive = true;

        GamePage.Opacity = 0;
        GamePage.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        startGameAction();
    }

    private void StartGame(List<NoteEntry> notes, string? mp3Path, string title, double bpm)
    {
        StopGame();
        notes = (notes ?? []).Where(n => n is not null && n.Lane is >= 0 and <= 3 && double.IsFinite(n.Time) && n.Time >= 0).ToList();
        if (notes.Count == 0)
        {
            if (!_gameOverlayActive) ShowGameView(GameTrackSelectView);
            ShowNotification("Трек пустой", $"В треке «{title}» нет нот, в которые можно играть. Возможно, файл уровня повреждён.", isError: true);
            return;
        }

        _lastGameNotes = notes.Select(n => new NoteEntry { Time = n.Time, Lane = n.Lane }).ToList();
        _lastGameMp3Path = mp3Path;
        _lastGameTitle = title;
        _lastGameBpm = bpm;

        if (!_gameOverlayActive)
        {
            ServicesBtn.IsEnabled = false;
            FaqNavBtn.IsEnabled = false;
            DiagNavBtn.IsEnabled = false;
            SettingsBtn.IsEnabled = false;
            ModsNavBtn.IsEnabled = false;
        }

        _currentFallSec = GetFallSecondsForBpm(bpm);
        if (_settings.ExtremeMode) _currentFallSec = Math.Clamp(_currentFallSec * ExtremeFallFactor, ExtremeFallMinSec, ExtremeFallMaxSec);
        _pendingNotes = notes
            .Select(n => new NoteEntry { Time = n.Time, Lane = n.Lane })
            .OrderBy(n => n.Time)
            .ToList();
        _activeNotes = new();
        _gameScore = 0;
        _gameCombo = 0;
        _totalNotes = notes.Count;
        _hitNotes = 0;
        _missCount = 0;
        _consecutiveMisses = 0;
        _gameOverTriggered = false;
        _lastComboAuraLevel = 0;
        _maxCombo = 0;
        _currentTrackTitle = title;
        _gameStartDateTime = DateTime.Now;
        _isInGame = true;
        _discord.IsPriorityMode = true;

        GameScore.Text = "0";
        GameCombo.Text = "0x";
        GameAccuracy.Text = "100%";
        GameBpm.Text = $"{bpm:0}";
        GameHeaderTitle.Text = _settings.ExtremeMode ? $"{title} · {bpm:0} BPM · экстрим" : $"{title} · {bpm:0} BPM";
        GameHUDPanel.Visibility = Visibility.Visible;
        JudgeText.Opacity = 0;
        _judgeVisibleUntil = -1;
        Array.Fill(_hitZoneFlashUntil, -1);
        RebuildGameCanvasBase();
        Dispatcher.BeginInvoke(new Action(RebuildGameCanvasBase), DispatcherPriority.Loaded);

        CountdownOverlay.Visibility = Visibility.Visible;
        CountdownText.Text = "3";
        if (mp3Path != null)
        {
            try
            {
                _editorPlayer.Volume = Math.Pow(_settings.GameVolume, 3);
                _editorPlayer.Open(new Uri(mp3Path));
            }
            catch (Exception ex)
            {
                AppendLog($"Музыка трека «{title}» не открылась: {ex.Message}", "warn");
            }
        }
        var countdownClock = Stopwatch.StartNew();
        _countdownTimer?.Stop();
        var countdownTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        _countdownTimer = countdownTimer;
        countdownTimer.Tick += (_, _) =>
        {
            int remaining = 3 - (int)countdownClock.Elapsed.TotalSeconds;
            if (remaining > 0)
            {
                string shown = remaining.ToString();
                if (CountdownText.Text != shown) CountdownText.Text = shown;
                return;
            }
            countdownTimer.Stop();
            CountdownOverlay.Visibility = Visibility.Collapsed;

            if (mp3Path != null)
            {
                try
                {
                    _editorPlayer.Play();
                }
                catch (Exception ex)
                {
                    AppendLog($"Музыка трека «{title}» не запустилась, играем без звука: {ex.Message}", "warn");
                }
            }

            _gameClock.Restart();
            CompositionTarget.Rendering -= GameTick;
            CompositionTarget.Rendering += GameTick;
            PreviewKeyDown += Game_KeyDown;
            PreviewKeyUp += Game_KeyUp;
        };

        _effectTimer?.Stop();
        _effectTimer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(16) };
        _effectTimer.Tick += (_, _) => {
            for (int i = 0; i < 3 && _effectQueue.TryDequeue(out var action); i++)
                action();
        };
        _effectTimer.Start();

        _countdownTimer.Start();

        _discordGameTimer?.Stop();
        _discordGameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _discordGameTimer.Tick += (_, _) => {
            int acc = _totalNotes > 0 ? (int)((double)_hitNotes / _totalNotes * 100) : 100;
            _discord.SetGamePlaying(_currentTrackTitle, _gameCombo, acc, _gameStartDateTime);
        };
        _discordGameTimer.Start();
        _discord.SetGamePlaying(_currentTrackTitle, 0, 100, _gameStartDateTime);
    }

    private static double GetFallSecondsForBpm(double bpm)
    {
        if (bpm <= 0) bpm = REFERENCE_BPM;
        double ratio = REFERENCE_BPM / bpm;
        double adjusted = Math.Pow(ratio, 1.2);
        return Math.Clamp(FALL_SEC * adjusted, 0.6, 2.6);
    }

    private void RebuildGameCanvasBase()
    {
        double canvasH = GameCanvas.ActualHeight > 0 ? GameCanvas.ActualHeight : 500;
        double hitY = canvasH - 70;
        GameCanvas.Children.Clear();

        for (int i = 0; i < 4; i++)
        {
            var laneStrip = new System.Windows.Shapes.Rectangle
            {
                Width = LANE_WIDTH,
                Height = canvasH,
                IsHitTestVisible = false
            };
            laneStrip.Fill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(LaneStripTone(LaneColors[i], 0, 0.03), 0),
                    new GradientStop(LaneStripTone(LaneColors[i], 18, 0.10), 0.5),
                    new GradientStop(LaneStripTone(LaneColors[i], 8, 0.16), 1),
                },
                new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
            Canvas.SetLeft(laneStrip, GetLaneLeft(i));
            Canvas.SetTop(laneStrip, 0);
            GameCanvas.Children.Add(laneStrip);

            var laneBorder = new System.Windows.Shapes.Rectangle
            {
                Width = 1,
                Height = canvasH,
                Fill = new SolidColorBrush(LaneTone(LaneColors[i], 25, 90)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(laneBorder, GetLaneLeft(i));
            Canvas.SetTop(laneBorder, 0);
            GameCanvas.Children.Add(laneBorder);
        }

        var hitLine = new System.Windows.Shapes.Rectangle
        {
            Width = CANVAS_WIDTH,
            Height = 2,
            IsHitTestVisible = false
        };
        hitLine.Fill = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(NetFix.Services.ThemeService.Argb(0, 255, 255, 255), 0),
                new GradientStop(NetFix.Services.ThemeService.Argb(50, 255, 255, 255), 0.5),
                new GradientStop(NetFix.Services.ThemeService.Argb(0, 255, 255, 255), 1),
            },
            new System.Windows.Point(0, 0), new System.Windows.Point(1, 0));
        Canvas.SetLeft(hitLine, 0);
        Canvas.SetTop(hitLine, hitY + 24);
        GameCanvas.Children.Add(hitLine);

        for (int i = 0; i < 4; i++)
        {
            var hz = new Border
            {
                Width = NOTE_SIZE,
                Height = NOTE_SIZE,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(LaneTone(LaneColors[i], 90, 230)),
                Background = new SolidColorBrush(LaneTone(LaneColors[i], 25, 38)),
                Child = new TextBlock
                {
                    Text = ArrowChars[i],
                    FontSize = ARROW_FONT_SIZE,
                    Foreground = new SolidColorBrush(LaneTone(LaneColors[i], 180, 255)),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = LaneColors[i],
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.3
                }
            };
            Canvas.SetLeft(hz, GetLaneLeft(i));
            Canvas.SetTop(hz, hitY);
            GameCanvas.Children.Add(hz);
        }
    }

    private void GameTick(object? s, EventArgs e)
    {
        double now = _gameClock.Elapsed.TotalSeconds;
        double canvasH = GameCanvas.ActualHeight > 0 ? GameCanvas.ActualHeight : 500;
        double hitY = canvasH - 70;

        while (_pendingNotes.Count > 0 && _pendingNotes[0].Time - now <= _currentFallSec)
        {
            var note = _pendingNotes[0];
            _pendingNotes.RemoveAt(0);

            var effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = LaneColors[note.Lane],
                BlurRadius = 12,
                ShadowDepth = 0,
                Opacity = 0.6
            };

            var arrow = new Border
            {
                Width = NOTE_SIZE, Height = NOTE_SIZE,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1.5),
                BorderBrush = _laneBrushes[note.Lane],
                Background = _noteGradients[note.Lane],
                Tag = note,
                Child = new TextBlock
                {
                    Text = ArrowChars[note.Lane], FontSize = ARROW_FONT_SIZE,
                    Foreground = NetFix.Services.ThemeService.IsLight ? Brushes.White : _laneBrushes[note.Lane],
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                Effect = effect
            };
            Canvas.SetLeft(arrow, GetLaneLeft(note.Lane));
            Canvas.SetTop(arrow, -50);
            GameCanvas.Children.Add(arrow);
            _activeNotes.Add(note);
            note.Visual = arrow;
            note.Effect = effect;
        }

        var toRemove = new List<NoteEntry>();
        foreach (var note in _activeNotes)
        {
            if (note.Visual == null) continue;
            double progress = (now - (note.Time - _currentFallSec)) / _currentFallSec;
            double top = -50 + progress * (hitY + 50);
            Canvas.SetTop(note.Visual, top);

            double distToHit = Math.Abs(top - hitY);
            if (distToHit < 90 && note.Effect != null)
            {
                double proximity = 1.0 - (distToHit / 90.0);
                note.Effect.BlurRadius = 12 + proximity * 22;
                note.Effect.Opacity = 0.6 + proximity * 0.35;
            }

            if (top > canvasH + 10 && now - note.Time > HIT_GOOD)
            {
                GameCanvas.Children.Remove(note.Visual);
                toRemove.Add(note);
                _gameCombo = 0;
                _missCount++;
                _consecutiveMisses++;
                ShowJudge("MISS", NetFix.Services.ThemeService.Map(Colors.Gray));
                _effectQueue.Enqueue(() => UpdateComboAura());
                UpdateHUD();

                if ((_missCount >= 10 || _consecutiveMisses >= 10) && !_gameOverTriggered)
                {
                    _gameOverTriggered = true;
                    GameOver(failed: true);
                    return;
                }
            }
        }
        foreach (var n in toRemove) _activeNotes.Remove(n);

        if (_judgeVisibleUntil > 0 && now >= _judgeVisibleUntil)
        {
            JudgeText.Opacity = 0;
            _judgeVisibleUntil = -1;
        }

        for (int lane = 0; lane < _hitZoneFlashUntil.Length; lane++)
        {
            if (_hitZoneFlashUntil[lane] > 0 && now >= _hitZoneFlashUntil[lane])
            {
                SetHitZoneOpacity(lane, 1.0);
                _hitZoneFlashUntil[lane] = -1;
            }
        }

        if (!_gameOverTriggered && _pendingNotes.Count == 0 && _activeNotes.Count == 0)
            GameOver(failed: false);
    }

    private void Game_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
    {
        if (e.IsRepeat)
            return;

        int lane = GetGameLane(e.Key);
        if (lane < 0) return;
        e.Handled = true;

        _activeLanes.Add(lane);

        double now = _gameClock.Elapsed.TotalSeconds;

        var best = _activeNotes
            .Where(n => n.Lane == lane && !n.Hit)
            .OrderBy(n => n.Time)
            .FirstOrDefault();

        if (best == null) return;

        double bestDist = Math.Abs(best.Time - now);

        if (bestDist <= HIT_PERFECT)
        {
            HitNote(best, lane, 300, "PERFECT", LaneColors[lane]);
        }
        else if (bestDist <= HIT_GOOD)
        {
            HitNote(best, lane, 100, "GOOD", NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa));
        }
        else
        {
            _gameCombo = 0;
            ShowJudge("MISS", NetFix.Services.ThemeService.Map(Colors.Gray));
        }

        UpdateHUD();
    }

    private void Game_KeyUp(object s, System.Windows.Input.KeyEventArgs e)
    {
        int lane = GetGameLane(e.Key);
        if (lane < 0) return;
        _activeLanes.Remove(lane);
        if (_activeLanes.Count == 0)
            _hitLanesThisFrame.Clear();
        e.Handled = true;
    }

    private void HitNote(NoteEntry note, int lane, int baseScore, string judge, Color color)
    {
        note.Hit = true;
        _gameCombo++;
        if (_gameCombo > _maxCombo) _maxCombo = _gameCombo;
        _hitNotes++;
        _consecutiveMisses = 0;
        _gameScore += baseScore * _gameCombo;
        _hitLanesThisFrame.Add(lane);

        if (!_settings.DisableComboEffect)
        {
            bool extremeHit = _activeLanes.Contains(0) && _activeLanes.Contains(3) &&
                              _hitLanesThisFrame.Contains(0) && _hitLanesThisFrame.Contains(3);
            bool tripleHit = _activeLanes.Count >= 3 && _hitLanesThisFrame.Count >= 3;
            if (extremeHit || tripleHit)
            {
                _effectQueue.Enqueue(() => SpawnDoubleStrikeEffect(_currentComboColor));
                _hitLanesThisFrame.Clear();
            }
        }

        if (judge == "PERFECT")
        {
            _perfectStreak++;
            if (_perfectStreak > 0 && _perfectStreak % 10 == 0)
            {
                _effectQueue.Enqueue(() =>
                    SpawnMilestoneAnnounce($"PERFECT ×{_perfectStreak}!",
                        NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00)));
            }
        }
        else
        {
            _perfectStreak = 0;
        }

        ShowJudge(judge, color);
        FlashHitZone(lane);

        int capturedLane = lane;
        string capturedJudge = judge;
        _effectQueue.Enqueue(() =>
        {
            SpawnHitEffect(capturedLane, capturedJudge);
            UpdateComboAura();
        });

        if (note.Visual != null)
            GameCanvas.Children.Remove(note.Visual);

        _activeNotes.Remove(note);
    }

    private void UpdateHUD()
    {
        GameScore.Text = _gameScore.ToString("N0");
        GameCombo.Text = _gameCombo + "x";
        int acc = _totalNotes > 0 ? (int)((double)_hitNotes / _totalNotes * 100) : 100;
        GameAccuracy.Text = acc + "%";

        if (_gameCombo > 1)
        {
            if (GameCombo.RenderTransform is not ScaleTransform)
            {
                GameCombo.RenderTransform = new ScaleTransform(1, 1);
                GameCombo.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            }
            var pulse = new DoubleAnimation(1.35, 1.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 }
            };
            ((ScaleTransform)GameCombo.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            ((ScaleTransform)GameCombo.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(1.35, 1.0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 }
                });
        }

        CheckGameEvents();
    }

    private void UpdateComboAura()
    {
        int newLevel = 0;
        int[] thresholds = [7, 15, 22, 30, 37, 45, 52, 60, 67, 75, 82, 90, 97, 105, 112, 120, 150, 200, 220, 250, 300];
        for (int i = thresholds.Length - 1; i >= 0; i--)
        {
            if (_gameCombo >= thresholds[i]) { newLevel = i + 1; break; }
        }
        if (newLevel == _lastComboAuraLevel) return;
        _lastComboAuraLevel = newLevel;

        var levels = new (Color main, Color? accent, string announce, byte alpha)[]
        {
            (NetFix.Services.ThemeService.Rgb(0x38, 0xbf, 0xf8), null, "COMBO ×7!", 60),
            (NetFix.Services.ThemeService.Rgb(0x63, 0x66, 0xf1), null, "COMBO ×15!", 70),
            (NetFix.Services.ThemeService.Rgb(0x10, 0xb9, 0x81), null, "COMBO ×22!", 75),
            (NetFix.Services.ThemeService.Rgb(0xf5, 0x9e, 0x0b), null, "COMBO ×30!", 80),
            (NetFix.Services.ThemeService.Rgb(0xf9, 0x73, 0x16), null, "COMBO ×37!", 85),
            (NetFix.Services.ThemeService.Rgb(0xf4, 0x3f, 0x5e), null, "COMBO ×45!", 90),
            (NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44), null, "COMBO ×52!", 95),
            (NetFix.Services.ThemeService.Rgb(0xa8, 0x55, 0xf7), null, "COMBO ×60!", 100),
            (NetFix.Services.ThemeService.Rgb(0xec, 0x4e, 0xff), null, "COMBO ×67!", 105),
            (NetFix.Services.ThemeService.Rgb(0xff, 0x6b, 0xb5), NetFix.Services.ThemeService.Rgb(0x38, 0xbf, 0xf8), "COMBO ×75!", 110),
            (NetFix.Services.ThemeService.Rgb(0xff, 0xeb, 0x3b), NetFix.Services.ThemeService.Rgb(0xff, 0xa0, 0x00), "COMBO ×82!", 115),
            (NetFix.Services.ThemeService.Rgb(0x7c, 0x3a, 0xed), NetFix.Services.ThemeService.Rgb(0xec, 0x4e, 0xff), "COMBO ×90!", 120),
            (NetFix.Services.ThemeService.Rgb(0xff, 0x45, 0x00), NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00), "COMBO ×97!", 125),
            (NetFix.Services.ThemeService.Rgb(0x00, 0xff, 0xff), NetFix.Services.ThemeService.Rgb(0x00, 0x80, 0xff), "COMBO ×105!", 130),
            (NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0xff), NetFix.Services.ThemeService.Rgb(0xff, 0x6b, 0xb5), "COMBO ×112!", 135),
            (NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00), NetFix.Services.ThemeService.Rgb(0xff, 0x45, 0x00), "COMBO ×120!", 138),
            (NetFix.Services.ThemeService.Rgb(0x00, 0xff, 0x88), NetFix.Services.ThemeService.Rgb(0x00, 0xcc, 0xff), "COMBO ×150!", 140),
            (NetFix.Services.ThemeService.Rgb(0xff, 0x00, 0xff), NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0x00), "COMBO ×200!", 145),
            (NetFix.Services.ThemeService.Rgb(0xff, 0x45, 0x00), NetFix.Services.ThemeService.Rgb(0x7c, 0x3a, 0xed), "COMBO ×220!", 148),
            (NetFix.Services.ThemeService.Rgb(0x00, 0xff, 0xff), NetFix.Services.ThemeService.Rgb(0xff, 0x00, 0xff), "COMBO ×250!", 150),
            (NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0xff), NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00), "MAX COMBO ×300!!", 155),
        };

        var oldAuras = GamePlayView.Children
            .OfType<System.Windows.Shapes.Rectangle>()
            .Where(r => r.Tag?.ToString() == "combo_aura").ToList();
        _auroraGameTimer?.Stop();
        foreach (var old in oldAuras)
        {
            var fo = new DoubleAnimation(old.Opacity, 0, TimeSpan.FromMilliseconds(500))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            fo.Completed += (_, _) => GamePlayView.Children.Remove(old);
            old.BeginAnimation(UIElement.OpacityProperty, fo);
        }

        if (newLevel == 0) return;

        var (mainColor, accentColor, announceText, alpha) = levels[newLevel - 1];
        Color c = mainColor;
        _currentComboColor = mainColor;
        if (NetFix.Services.ThemeService.IsLight) alpha = (byte)(alpha * 0.55);

        var vignette = new System.Windows.Shapes.Rectangle
        {
            Tag = "combo_aura",
            IsHitTestVisible = false,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Opacity = 0
        };

        var stops = new GradientStopCollection();

        if (newLevel >= 10 && accentColor.HasValue)
        {
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.15), accentColor.Value.R, accentColor.Value.G, accentColor.Value.B), 0.00));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.08), accentColor.Value.R, accentColor.Value.G, accentColor.Value.B), 0.35));
            stops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.45));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.25), c.R, c.G, c.B), 0.60));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.50), c.R, c.G, c.B), 0.75));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.75), c.R, c.G, c.B), 0.88));
            stops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 1.00));
        }
        else
        {
            stops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.00));
            stops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.45));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.20), c.R, c.G, c.B), 0.60));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.45), c.R, c.G, c.B), 0.75));
            stops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.70), c.R, c.G, c.B), 0.88));
            stops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 1.00));
        }

        vignette.Fill = new RadialGradientBrush(stops)
        {
            ColorInterpolationMode = ColorInterpolationMode.ScRgbLinearInterpolation,
            Center = new System.Windows.Point(0.5, 0.5),
            GradientOrigin = new System.Windows.Point(0.5, 0.5),
            RadiusX = 0.85, RadiusY = 0.85
        };

        GamePlayView.Children.Add(vignette);

        vignette.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        double pulse = 0;
        double speed = 0.025 + newLevel * 0.010;
        double ampli = 0.15 + newLevel * 0.010;

        _auroraGameTimer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(40) };
        _auroraGameTimer.Tick += (_, _) =>
        {
            pulse += speed;
            double p = 1.0 - ampli + Math.Sin(pulse) * ampli;
            vignette.Opacity = p;
        };
        _auroraGameTimer.Start();

        if (newLevel >= 4) StartStarBurst(c, Math.Min(newLevel - 3, 4));

        SpawnComboAnnounce(newLevel, c, announceText);
    }

    private void StartStarBurst(Color color, int level)
    {
        _starTimer?.Stop();

        _starBurst = level >= 12 ? 20 : (level >= 3 ? 12 : 8);

        var rng = new Random();
        _starTimer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(level >= 12 ? 80 : (level >= 3 ? 130 : 190)) };

        _starTimer.Tick += (_, _) =>
        {
            if (_starBurst <= 0 || _lastComboAuraLevel < 2)
            {
                _starTimer?.Stop();
                return;
            }
            _starBurst--;

            int count = level >= 12 ? 10 : (level >= 3 ? 6 : 3);
            double viewWidth  = GameCanvas.ActualWidth;
            double viewHeight = GameCanvas.ActualHeight;

            for (int i = 0; i < count; i++)
            {
                double startX = rng.NextDouble() * viewWidth;
                double startY = viewHeight + 10;
                double endX   = startX + rng.Next(-80, 80);
                double endY   = rng.Next((int)(viewHeight * 0.2), (int)(viewHeight * 0.7));
                double size   = rng.Next(6, level >= 3 ? 18 : 14);
                double dur    = 1200 + rng.Next(0, 600);

                Color starColor;
                if (color == NetFix.Services.ThemeService.White)
                {
                    var rainbowColors = new[]
                    {
                        NetFix.Services.ThemeService.Rgb(0xff, 0x6b, 0xb5),
                        NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00),
                        NetFix.Services.ThemeService.Rgb(0x00, 0xff, 0xff),
                        NetFix.Services.ThemeService.Rgb(0xff, 0x45, 0x00),
                        NetFix.Services.ThemeService.Rgb(0xec, 0x4e, 0xff),
                        NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e),
                    };
                    starColor = rainbowColors[rng.Next(rainbowColors.Length)];
                }
                else
                {
                    starColor = Color.FromArgb(
                        (byte)rng.Next(200, 255),
                        (byte)Math.Min(255, color.R + 40),
                        (byte)Math.Min(255, color.G + 40),
                        (byte)Math.Min(255, color.B + 40));
                }

                var star = new TextBlock
                {
                    Text = StarChars[rng.Next(StarChars.Length)],
                    FontSize = size,
                    Foreground = new SolidColorBrush(starColor),
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                    RenderTransform = new TransformGroup
                    {
                        Children =
                        {
                            new TranslateTransform(),
                            new RotateTransform(),
                            new ScaleTransform(0.3, 0.3)
                        }
                    }
                };

                Canvas.SetLeft(star, startX);
                Canvas.SetTop(star, endY);
                GameCanvas.Children.Add(star);

                var tg        = (TransformGroup)star.RenderTransform;
                var translate = (TranslateTransform)tg.Children[0];
                var rotate    = (RotateTransform)tg.Children[1];
                var scale     = (ScaleTransform)tg.Children[2];

                var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

                var moveX = new DoubleAnimation(endX - startX, 0,
                    TimeSpan.FromMilliseconds(dur)) { EasingFunction = easeOut };
                var moveY = new DoubleAnimation(startY - endY, 0,
                    TimeSpan.FromMilliseconds(dur)) { EasingFunction = easeOut };

                var spin = new DoubleAnimation(0, rng.Next(90, 270),
                    TimeSpan.FromMilliseconds(dur));

                var scaleAnim = new DoubleAnimationUsingKeyFrames();
                scaleAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0.3, KeyTime.FromPercent(0)));
                scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.2, KeyTime.FromPercent(0.35),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1.0),
                    new CubicEase { EasingMode = EasingMode.EaseIn }));
                scaleAnim.Duration = TimeSpan.FromMilliseconds(dur);

                var fade = new DoubleAnimation(1, 0,
                    TimeSpan.FromMilliseconds(dur * 0.4))
                    { BeginTime = TimeSpan.FromMilliseconds(dur * 0.6) };
                fade.Completed += (_, _) => GameCanvas.Children.Remove(star);

                translate.BeginAnimation(TranslateTransform.XProperty, moveX);
                translate.BeginAnimation(TranslateTransform.YProperty, moveY);
                rotate.BeginAnimation(RotateTransform.AngleProperty, spin);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim.Clone());
                star.BeginAnimation(UIElement.OpacityProperty, fade);
            }
        };

        _starTimer.Start();
    }

    private void CheckGameEvents()
    {
        if (_gameOverTriggered) return;
        int totalPlayed = _hitNotes + _missCount;

        if (!_halfwayTriggered && _totalNotes > 0 && totalPlayed >= _totalNotes / 2)
        {
            _halfwayTriggered = true;
            SpawnMilestoneAnnounce("ПОЛПУТИ!", NetFix.Services.ThemeService.Rgb(0x06, 0xb6, 0xd4));
            FlashScreenOnce(NetFix.Services.ThemeService.Argb(30, 0x06, 0xb6, 0xd4), 800);
        }

        int livesLeft = 10 - _missCount;
        bool danger = livesLeft <= 3 && livesLeft > 0 && !_gameOverTriggered;
        if (danger && !_dangerModeActive)
        {
            _dangerModeActive = true;
            StartDangerMode();
        }
        else if (!danger && _dangerModeActive)
        {
            _dangerModeActive = false;
            StopDangerMode();
        }
    }

    private void SpawnMilestoneAnnounce(string text, Color color)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = (FontFamily)FindResource("FontAccent"),
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(AnnounceInk(color)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Opacity = 0,
            Margin = new Thickness(0, 120, 0, 0),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.7, 0.7),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
                { Color = AnnounceHalo(color), BlurRadius = 16, ShadowDepth = 0, Opacity = 1 }
        };
        GamePlayView.Children.Add(tb);

        var st = (ScaleTransform)tb.RenderTransform;
        tb.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)));
        st.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.7, 1.05, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } });
        st.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.7, 1.05, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } });

        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(600))
            { BeginTime = TimeSpan.FromMilliseconds(2000) };
        fadeOut.Completed += (_, _) => GamePlayView.Children.Remove(tb);
        tb.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }

    private void FlashScreenOnce(Color color, int durationMs)
    {
        var flash = new System.Windows.Shapes.Rectangle
        {
            Fill = new SolidColorBrush(color),
            IsHitTestVisible = false,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Opacity = 0
        };
        GamePlayView.Children.Add(flash);

        var up = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs * 0.3));
        var down = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs * 0.7))
            { BeginTime = TimeSpan.FromMilliseconds(durationMs * 0.3) };
        down.Completed += (_, _) => GamePlayView.Children.Remove(flash);
        flash.BeginAnimation(UIElement.OpacityProperty, up);
        flash.BeginAnimation(UIElement.OpacityProperty, down);
    }

    private void StartDangerMode()
    {
        SpawnMilestoneAnnounce("ОСТОРОЖНО!", NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44));

        var danger = new System.Windows.Shapes.Rectangle
        {
            Tag = "danger_vignette",
            IsHitTestVisible = false,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Opacity = 0
        };

        danger.Fill = new RadialGradientBrush(new GradientStopCollection
        {
            new GradientStop(NetFix.Services.ThemeService.Argb(0, 0xef, 0x44, 0x44), 0.00),
            new GradientStop(NetFix.Services.ThemeService.Argb(0, 0xef, 0x44, 0x44), 0.45),
            new GradientStop(NetFix.Services.ThemeService.Argb(15, 0xef, 0x44, 0x44), 0.60),
            new GradientStop(NetFix.Services.ThemeService.Argb(35, 0xef, 0x44, 0x44), 0.75),
            new GradientStop(NetFix.Services.ThemeService.Argb(60, 0xef, 0x44, 0x44), 0.88),
            new GradientStop(NetFix.Services.ThemeService.Argb(80, 0xef, 0x44, 0x44), 1.00),
        })
        {
            ColorInterpolationMode = ColorInterpolationMode.ScRgbLinearInterpolation,
            Center = new System.Windows.Point(0.5, 0.5),
            GradientOrigin = new System.Windows.Point(0.5, 0.5),
            RadiusX = 0.85, RadiusY = 0.85
        };

        GamePlayView.Children.Add(danger);

        _dangerPulseTimer?.Stop();
        double dp = 0;
        _dangerPulseTimer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(50) };
        _dangerPulseTimer.Tick += (_, _) =>
        {
            dp += 0.08;
            danger.Opacity = 0.5 + Math.Sin(dp) * 0.5;
        };
        _dangerPulseTimer.Start();
    }

    private void StopDangerMode()
    {
        _dangerPulseTimer?.Stop();
        _dangerPulseTimer = null;

        var vigsToRemove = GamePlayView.Children.OfType<System.Windows.Shapes.Rectangle>()
            .Where(r => r.Tag?.ToString() == "danger_vignette").ToList();
        foreach (var v in vigsToRemove)
        {
            var fo = new DoubleAnimation(v.Opacity, 0, TimeSpan.FromMilliseconds(500));
            fo.Completed += (_, _) => GamePlayView.Children.Remove(v);
            v.BeginAnimation(UIElement.OpacityProperty, fo);
        }
    }

    private void SpawnComboAnnounce(int level, Color color, string text)
    {
        double fontSize = Math.Min(14 + level * 1.2, 32);

        var announce = new TextBlock
        {
            Text = text,
            FontFamily = (FontFamily)FindResource("FontAccent"),
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(AnnounceInk(color)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Opacity = 0,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.5, 0.5),
            Margin = new Thickness(0, level >= 8 ? 55 : 75, 0, 0),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = AnnounceHalo(color),
                BlurRadius = 8 + level * 2,
                ShadowDepth = 0,
                Opacity = 0.9
            }
        };
        GamePlayView.Children.Add(announce);

        double amplitude = 0.25 + Math.Min(level * 0.05, 0.4);
        double peakScale = 1.0 + amplitude;
        var st = (ScaleTransform)announce.RenderTransform;

        announce.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        st.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.5, peakScale, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude } });
        st.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.5, peakScale, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude } });

        var scaleBack = new DoubleAnimation(peakScale, 1.0, TimeSpan.FromMilliseconds(200))
            { BeginTime = TimeSpan.FromMilliseconds(300) };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, scaleBack);
        st.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(peakScale, 1.0, TimeSpan.FromMilliseconds(200))
            { BeginTime = TimeSpan.FromMilliseconds(300) });

        int holdMs = 1400 + Math.Min(level * 60, 600);
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(350))
            { BeginTime = TimeSpan.FromMilliseconds(holdMs) };
        fadeOut.Completed += (_, _) => GamePlayView.Children.Remove(announce);
        announce.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }

    private void ShowJudge(string text, Color color)
    {
        if (text == "MISS")
        {
            JudgeText.Text = "MISS";
            JudgeText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Argb(200, 0xA1, 0xA1, 0xAA));
            JudgeText.Opacity = 1;
            _judgeVisibleUntil = _gameClock.Elapsed.TotalSeconds + 0.35;
        }
    }

    private void FlashHitZone(int lane)
    {
        SetHitZoneOpacity(lane, 0.45);
        _hitZoneFlashUntil[lane] = _gameClock.Elapsed.TotalSeconds + 0.08;
    }

    private static readonly Random HitRandom = new();
    private static readonly Brush[] LaneSolidBrushes = BuildLaneBrushes(c => new SolidColorBrush(c));
    private static readonly Brush[] LaneGlowBrushes = BuildLaneBrushes(c => new RadialGradientBrush(
        new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(150, c.R, c.G, c.B), 0),
            new GradientStop(Color.FromArgb(60, c.R, c.G, c.B), 0.45),
            new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1)
        }));
    private static readonly Brush[] LaneRingBrushes = BuildLaneBrushes(c => new SolidColorBrush(Color.FromArgb(200, c.R, c.G, c.B)));
    private static readonly Brush[] LaneBeamBrushes = BuildLaneBrushes(c => new LinearGradientBrush(
        new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0),
            new GradientStop(Color.FromArgb(70, c.R, c.G, c.B), 0.75),
            new GradientStop(Color.FromArgb(120, c.R, c.G, c.B), 1)
        }, new System.Windows.Point(0, 0), new System.Windows.Point(0, 1)));

    private static Brush[] BuildLaneBrushes(Func<Color, Brush> factory)
    {
        var result = new Brush[LaneColors.Length];
        for (int i = 0; i < LaneColors.Length; i++)
        {
            result[i] = factory(LaneColors[i]);
            result[i].Freeze();
        }
        return result;
    }

    private void SpawnHitEffect(int lane, string judge)
    {
        double canvasH = GameCanvas.ActualHeight > 0 ? GameCanvas.ActualHeight : 500;
        double hitY = canvasH - 70;
        double centerX = GetLaneCenterX(lane);
        double centerY = hitY + (NOTE_SIZE / 2);
        bool perfect = judge == "PERFECT";
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var beam = new System.Windows.Shapes.Rectangle
        {
            Width = LANE_WIDTH, Height = perfect ? 190 : 130, Fill = LaneBeamBrushes[lane], IsHitTestVisible = false,
            RadiusX = 8, RadiusY = 8
        };
        Canvas.SetLeft(beam, GetLaneLeft(lane));
        Canvas.SetTop(beam, hitY + NOTE_SIZE - beam.Height);
        GameCanvas.Children.Insert(Math.Min(GameCanvas.Children.Count, 8), beam);
        var fadeBeam = new DoubleAnimation(perfect ? 1 : 0.7, 0, TimeSpan.FromMilliseconds(perfect ? 320 : 240));
        fadeBeam.Completed += (_, _) => GameCanvas.Children.Remove(beam);
        beam.BeginAnimation(UIElement.OpacityProperty, fadeBeam);

        var glow = new Ellipse
        {
            Width = 72, Height = 72, Fill = LaneGlowBrushes[lane], IsHitTestVisible = false,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.4, 0.4)
        };
        Canvas.SetLeft(glow, centerX - 36);
        Canvas.SetTop(glow, centerY - 36);
        GameCanvas.Children.Add(glow);
        var grow = new DoubleAnimation(0.4, perfect ? 2.1 : 1.6, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease };
        var fadeGlow = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(380));
        fadeGlow.Completed += (_, _) => GameCanvas.Children.Remove(glow);
        ((ScaleTransform)glow.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        ((ScaleTransform)glow.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        glow.BeginAnimation(UIElement.OpacityProperty, fadeGlow);

        var ring = new System.Windows.Shapes.Rectangle
        {
            Width = NOTE_SIZE, Height = NOTE_SIZE, RadiusX = 8, RadiusY = 8,
            Stroke = LaneRingBrushes[lane], StrokeThickness = 2, IsHitTestVisible = false,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1)
        };
        Canvas.SetLeft(ring, centerX - NOTE_SIZE / 2);
        Canvas.SetTop(ring, centerY - NOTE_SIZE / 2);
        GameCanvas.Children.Add(ring);
        var ringGrow = new DoubleAnimation(1, (perfect ? 1.9 : 1.5) + (_settings.ExtremeMode ? 0.9 : 0), TimeSpan.FromMilliseconds(420)) { EasingFunction = ease };
        var fadeRing = new DoubleAnimation(0.9, 0, TimeSpan.FromMilliseconds(420));
        fadeRing.Completed += (_, _) => GameCanvas.Children.Remove(ring);
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, ringGrow);
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, ringGrow);
        ring.BeginAnimation(UIElement.OpacityProperty, fadeRing);

        int particleCount = (perfect ? 10 : 6) + (_settings.ExtremeMode ? 9 : 0);
        for (int p = 0; p < particleCount; p++)
        {
            double angle = -90 + (p - (particleCount - 1) / 2.0) * (150.0 / particleCount) + HitRandom.Next(-10, 10);
            double rad = angle * Math.PI / 180.0;
            double dist = 40 + HitRandom.Next(10, perfect ? 70 : 45) + (_settings.ExtremeMode ? 25 : 0);
            double size = perfect ? HitRandom.Next(4, 8) : HitRandom.Next(3, 6);
            var particle = new System.Windows.Shapes.Rectangle
            {
                Width = size, Height = size, RadiusX = size / 2, RadiusY = size / 2,
                Fill = LaneSolidBrushes[lane], IsHitTestVisible = false, RenderTransform = new TranslateTransform()
            };
            Canvas.SetLeft(particle, centerX - size / 2);
            Canvas.SetTop(particle, centerY - size / 2);
            GameCanvas.Children.Add(particle);
            var duration = TimeSpan.FromMilliseconds(380 + HitRandom.Next(0, 160));
            var tx = new DoubleAnimation(0, Math.Cos(rad) * dist, duration) { EasingFunction = ease };
            var ty = new DoubleAnimation(0, Math.Sin(rad) * dist, duration) { EasingFunction = ease };
            var fadeP = new DoubleAnimation(1, 0, duration);
            fadeP.Completed += (_, _) => GameCanvas.Children.Remove(particle);
            ((TranslateTransform)particle.RenderTransform).BeginAnimation(TranslateTransform.XProperty, tx);
            ((TranslateTransform)particle.RenderTransform).BeginAnimation(TranslateTransform.YProperty, ty);
            particle.BeginAnimation(UIElement.OpacityProperty, fadeP);
        }

        if (perfect || judge == "GOOD")
        {
            var floatText = new TextBlock
            {
                Text = perfect ? "PERFECT" : "GOOD",
                FontFamily = (FontFamily)FindResource("FontAccent"),
                FontSize = perfect ? 15 : 13,
                FontWeight = FontWeights.Bold,
                Foreground = perfect ? LaneSolidBrushes[lane] : (Brush)FindResource("BrushTextSecondary"),
                IsHitTestVisible = false
            };
            floatText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(floatText, centerX - floatText.DesiredSize.Width / 2);
            Canvas.SetTop(floatText, hitY - 18);
            GameCanvas.Children.Add(floatText);
            var moveUp = new DoubleAnimation(hitY - 18, hitY - 62, TimeSpan.FromMilliseconds(620)) { EasingFunction = ease };
            var fadeText = new DoubleAnimationUsingKeyFrames();
            fadeText.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
            fadeText.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620))));
            fadeText.Completed += (_, _) => GameCanvas.Children.Remove(floatText);
            floatText.BeginAnimation(Canvas.TopProperty, moveUp);
            floatText.BeginAnimation(UIElement.OpacityProperty, fadeText);
        }
    }

    private void SetHitZoneOpacity(int lane, double opacity)
    {
        foreach (var child in GameCanvas.Children.OfType<Border>())
        {
            if (Math.Abs(Canvas.GetLeft(child) - GetLaneLeft(lane)) < 1 && child.Tag == null)
            {
                child.Opacity = opacity;
                break;
            }
        }
    }

    private void GameOver(bool failed = false)
    {
        CompositionTarget.Rendering -= GameTick;
        PreviewKeyDown -= Game_KeyDown;
        PreviewKeyUp -= Game_KeyUp;
        _activeLanes.Clear();
        _hitLanesThisFrame.Clear();
        _editorPlayer.Stop();
        _gameClock.Stop();
        _auroraGameTimer?.Stop();

        int acc = _totalNotes > 0 ? (int)((double)_hitNotes / _totalNotes * 100) : 100;
        string rank = failed ? "F" : acc >= 95 ? "S" : acc >= 85 ? "A" : acc >= 70 ? "B" : acc >= 50 ? "C" : "D";

        _discordGameTimer?.Stop();
        _discordGameTimer = null;
        _discord.SetGameResults(_currentTrackTitle, rank, _gameScore, acc, _maxCombo);

        var existing = _settings.TrackHistory
            .FirstOrDefault(x => x.TrackTitle == _currentTrackTitle);
        if (existing is null)
        {
            existing = new GameTrackStats
            {
                TrackTitle = _currentTrackTitle ?? "Unknown",
                FirstPlayed = DateTime.Now
            };
            _settings.TrackHistory.Add(existing);
        }

        existing.TimesPlayed++;
        existing.LastPlayed = DateTime.Now;
        existing.TotalHits += _hitNotes;
        existing.TotalMisses += _missCount;
        existing.TotalNotes += _totalNotes;
        existing.TotalKeyPresses += _hitNotes + _missCount;
        if (_gameScore > existing.BestScore) existing.BestScore = _gameScore;
        if (_gameScore < existing.MinScore) existing.MinScore = _gameScore;
        if (acc > existing.BestAccuracy) existing.BestAccuracy = Math.Round((double)acc, 1);
        if (acc < existing.WorstAccuracy) existing.WorstAccuracy = Math.Round((double)acc, 1);
        if (_maxCombo > existing.BestCombo) existing.BestCombo = _maxCombo;
        string[] rankOrder = ["S", "A", "B", "C", "D", "F"];
        if (Array.IndexOf(rankOrder, rank) < Array.IndexOf(rankOrder, existing.BestRank))
            existing.BestRank = rank;

        SettingsService.Save(_settings);


        Color rankColor = rank switch
        {
            "S" => NetFix.Services.ThemeService.Rgb(0xff, 0xd7, 0x00),
            "A" => NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e),
            "B" => NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6),
            "C" => NetFix.Services.ThemeService.Rgb(0xf5, 0x9e, 0x0b),
            "D" => NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88),
            "F" => NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44),
            _ => NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88)
        };

        var overlay = new Border
        {
            Tag = "game_results_overlay",
            Background = new SolidColorBrush(ModalShade()),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Opacity = 0
        };

        var content = new StackPanel
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new TranslateTransform(0, 30)
        };

        var rankBrush = rank switch
        {
            "S" => new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08)),
            "F" => new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44)),
            _ => new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5))
        };
        var rankBorder = new Border
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0, 0),
            Child = new TextBlock
            {
                Text = rank,
                FontFamily = (FontFamily)FindResource("FontAccent"),
                FontSize = 64,
                FontWeight = FontWeights.Bold,
                Foreground = rankBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            }
        };
        content.Children.Add(rankBorder);

        content.Children.Add(new TextBlock
        {
            Text = failed ? "Провал" : "Результаты",
            FontFamily = (FontFamily)FindResource("FontAccent"),
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("BrushTextPrimary"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 20)
        });

        var statsGrid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        int column = 0;
        void AddStat(string label, string value, Brush? accent = null)
        {
            if (column > 0)
            {
                statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
                var divider = new Border { Width = 1, Background = (Brush)FindResource("BrushBorder"), Margin = new Thickness(0, 6, 0, 6) };
                Grid.SetColumn(divider, statsGrid.ColumnDefinitions.Count - 1);
                statsGrid.Children.Add(divider);
            }
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
            sp.Children.Add(FaqText(label, 12.5, primary: false));
            var number = FaqText(value, 20, primary: true, top: 4);
            number.FontWeight = FontWeights.Bold;
            number.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            if (accent is not null) number.Foreground = accent;
            ((TextBlock)sp.Children[0]).HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            sp.Children.Add(number);
            Grid.SetColumn(sp, statsGrid.ColumnDefinitions.Count - 1);
            statsGrid.Children.Add(sp);
            column++;
        }

        int misses = _missCount;
        AddStat("Очки", NetFix.Services.GameStatsQueries.FormatScore(_gameScore));
        AddStat("Точность", $"{acc}%");
        AddStat("Комбо", $"×{_maxCombo}");
        AddStat("Промахи", misses.ToString(), misses > 0 ? new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44)) : null);
        content.Children.Add(statsGrid);

        string motivation = rank switch
        {
            "S" => "Абсолютное мастерство.",
            "A" => "Отличная игра.",
            "B" => "Хороший результат.",
            "C" => "Неплохо, но можно лучше.",
            "D" => "Попробуйте ещё раз.",
            _ => failed ? "Слишком много промахов." : "Попробуйте ещё раз."
        };
        var motivationText = FaqText(motivation, 14, primary: false);
        motivationText.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        motivationText.Margin = new Thickness(0, 0, 0, 22);
        content.Children.Add(motivationText);

        var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };

        var retryBtn = new Button
        {
            Content = new TextBlock { Text = "Ещё раз" },
            Style = (Style)FindResource("PillButton"),
            MinWidth = 120,
            Margin = new Thickness(0, 0, 8, 0)
        };
        bool resultsClosed = false;
        retryBtn.Click += (_, _) =>
        {
            if (resultsClosed) return;
            resultsClosed = true;
            RemoveLayerAnimated(GamePlayView, overlay);

            _isInGame = false;
            _discord.IsPriorityMode = false;

            if (_lastGameNotes != null && _lastGameTitle != null)
            {
                StartGame(_lastGameNotes, _lastGameMp3Path, _lastGameTitle, _lastGameBpm);
            }
            else
            {
                ShowGameView(GameTrackSelectView);
                StopGame();
            }
        };

        var menuBtn = new Button
        {
            Content = new TextBlock { Text = "В меню" },
            Style = (Style)FindResource("OutlinePillButton"),
            MinWidth = 120
        };
        menuBtn.Click += (_, _) =>
        {
            if (resultsClosed) return;
            resultsClosed = true;
            RemoveLayerAnimated(GamePlayView, overlay);

            _isInGame = false;
            _discord.IsPriorityMode = false;

            StopGame();
            ShowGameView(GameMenuView);
        };

        btnPanel.Children.Add(retryBtn);
        btnPanel.Children.Add(menuBtn);
        content.Children.Add(btnPanel);

        var card = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1E, 0x1E, 0x1E)),
            BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(36, 26, 36, 28),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = content
        };
        AddCardGlow(card, TileGlow(Controls.CardGlow.Gray, PanelGlowPeak));
        overlay.Child = card;
        GamePlayView.Children.Add(overlay);

        overlay.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)));
        content.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(500)))
            { BeginTime = TimeSpan.FromMilliseconds(200) });
        ((TranslateTransform)content.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(30, 0, TimeSpan.FromMilliseconds(500))
            {
                BeginTime = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });

        var rankScale = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
        {
            BeginTime = TimeSpan.FromMilliseconds(400),
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
        };
        ((ScaleTransform)rankBorder.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, rankScale);
        ((ScaleTransform)rankBorder.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
            {
                BeginTime = TimeSpan.FromMilliseconds(400),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
            });
    }

    private void StopGameSessionsForTray()
    {
        try
        {
            if (_editorRecording) StopEditorRecording();
            if (!_isInGame && !(GamePlayView.IsVisible && CountdownOverlay.IsVisible)) return;
            StopGame();
            if (!_gameOverlayActive && GamePage.Visibility == Visibility.Visible)
                ShowGameView(_gameReturnView ?? GameTrackSelectView);
        }
        catch (Exception ex)
        {
            AppendLog($"Игра не остановилась при сворачивании в трей: {ex.Message}", "warn");
        }
    }

    private void StopGame()
    {
        CompositionTarget.Rendering -= GameTick;
        _gameTimer?.Stop();
        _gameTimer = null;
        PreviewKeyDown -= Game_KeyDown;
        PreviewKeyUp -= Game_KeyUp;
        _activeLanes.Clear();
        _hitLanesThisFrame.Clear();
        _editorPlayer.Stop();
        _editorPlayer.SpeedRatio = 1.0;
        _gameClock.Stop();
        GameCanvas.Children.Clear();

        _countdownTimer?.Stop();
        _countdownTimer = null;
        CountdownOverlay.Visibility = Visibility.Collapsed;

        _auroraGameTimer?.Stop();
        _auroraGameTimer = null;
        _lastComboAuraLevel = 0;

        _effectTimer?.Stop();
        _effectTimer = null;
        while (_effectQueue.TryDequeue(out _)) { }

        _starTimer?.Stop();
        _starTimer = null;

        _dangerPulseTimer?.Stop();
        _dangerPulseTimer = null;
        _halfwayTriggered = false;
        _dangerModeActive = false;
        _perfectStreak = 0;

        _discordGameTimer?.Stop();
        _discordGameTimer = null;
        _isInGame = false;
        _discord.IsPriorityMode = false;
        _discord.SetMainMenu();

        var vigs = GamePlayView.Children.OfType<System.Windows.Shapes.Rectangle>()
            .Where(r => r.Tag?.ToString() == "danger_vignette").ToList();
        foreach (var v in vigs) GamePlayView.Children.Remove(v);

        var auras = GamePlayView.Children.OfType<System.Windows.Shapes.Rectangle>()
            .Where(r => r.Tag?.ToString() == "combo_aura").ToList();
        foreach (var aura in auras)
        {
            var fadeOut = new DoubleAnimation(aura.Opacity, 0, TimeSpan.FromMilliseconds(600));
            fadeOut.Completed += (_, _) => GamePlayView.Children.Remove(aura);
            aura.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        var resultsOverlays = GamePlayView.Children.OfType<Border>()
            .Where(b => b.Tag?.ToString() == "game_results_overlay").ToList();
        foreach (var overlay in resultsOverlays)
        {
            GamePlayView.Children.Remove(overlay);
        }

        if (!_gameOverlayActive)
        {
            ServicesBtn.IsEnabled = true;
            FaqNavBtn.IsEnabled = true;
            DiagNavBtn.IsEnabled = true;
            SettingsBtn.IsEnabled = true;
            ModsNavBtn.IsEnabled = true;
        }

        RefreshGameHeaderTitle();
        GameHUDPanel.Visibility = Visibility.Collapsed;
    }

    private void UserLevelCard_Click(object s, MouseButtonEventArgs e)
    {
        if ((s as Border)?.Tag is not NoteMap map) return;
        var dir = map.LevelDir ?? System.IO.Path.Combine(LevelsDir, map.Title ?? "level");
        var mp3 = System.IO.Path.Combine(dir, map.TrackFile ?? "track.mp3");
        var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;
        ShowGameView(GamePlayView);
        StartGame(map.Notes, File.Exists(mp3) ? mp3 : null, map.Title ?? "Custom Level", bpm);
    }

    private void PlayUserLevel_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((s as Button)?.Tag is not NoteMap map) return;
        var dir = System.IO.Path.Combine(LevelsDir, map.Title ?? "level");
        var mp3 = System.IO.Path.Combine(dir, map.TrackFile ?? "track.mp3");
        var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;
        ShowGameView(GamePlayView);
        StartGame(map.Notes, File.Exists(mp3) ? mp3 : null, map.Title ?? "Custom Level", bpm);
    }

    private void ExportUserLevel_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((s as Button)?.Tag is not NoteMap map) return;
        var dir = map.LevelDir ?? System.IO.Path.Combine(LevelsDir, map.Title ?? "level");
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = map.Title + "_export",
            DefaultExt = ".zip",
            Filter = "ZIP-архив|*.zip"
        };
        if (dlg.ShowDialog() != true) return;
        ExportLevelFolder(dir, dlg.FileName, map.Title);
    }

    private void ExportLevelFolder(string dir, string zipPath, string? title)
    {
        try
        {
            if (!Directory.Exists(dir))
            {
                ShowNotification("Экспорт", $"Папка уровня «{title}» не найдена", isError: true);
                return;
            }
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(dir, zipPath);
            ShowNotification("Экспорт", $"Трек «{title}» экспортирован", isError: false);
        }
        catch (Exception ex)
        {
            AppendLog($"Экспорт уровня «{title}» не удался: {ex.Message}", "error");
            ShowNotification("Экспорт", $"Не получилось: {ex.Message}", isError: true);
        }
    }

    private void ImportLevel_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выбрать уровень",
            Filter = "Уровни|*.zip;*.osz|ZIP архив NetFix|*.zip|osu!mania архив|*.osz",
            DefaultExt = ".zip"
        };
        if (dlg.ShowDialog() != true) return;

        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext == ".osz")
        {
            ShowNotification("Карта osu!", "Чтобы импортировать .osz, откройте раздел «osu! режим» и нажмите «Импорт .osz».", isError: false, isWarning: true);
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "NetFix_level_" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(tempDir);
            ZipFile.ExtractToDirectory(dlg.FileName, tempDir);

            var notesJsonPath = Path.Combine(tempDir, "notes.json");
            if (!File.Exists(notesJsonPath))
            {
                ShowNotification("Ошибка импорта", "Архив не содержит файл notes.json", isError: true);
                Directory.Delete(tempDir, true);
                return;
            }
            var json = File.ReadAllText(notesJsonPath);
            var map = JsonSerializer.Deserialize<NoteMap>(json);
            if (map is null || string.IsNullOrEmpty(map.Title))
            {
                ShowNotification("Ошибка импорта", "Некорректный формат notes.json", isError: true);
                Directory.Delete(tempDir, true);
                return;
            }
            FinishLevelImport(map, tempDir);
        }
        catch (Exception ex)
        {
            DeleteImportTemp(tempDir);
            ShowNotification("Ошибка импорта", $"Не удалось импортировать трек: {ex.Message}", isError: true);
        }
    }

    private void StartOszImport(string oszPath, bool isOsuMode = false)
    {
        try
        {
            var difficulties = new List<(string Name, string FileName, int KeyCount)>();
            int otherModeMaps = 0;

            using (var archive = ZipFile.OpenRead(oszPath))
            {
                foreach (var entry in archive.Entries
                    .Where(e => e.Name.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)))
                {
                    string diffName = entry.Name;
                    int keyCount = 4;
                    int mode = -1;

                    using var reader = new StreamReader(entry.Open(), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    string? line;
                    string section = "";
                    while ((line = reader.ReadLine()) is not null)
                    {
                        line = line.Trim().TrimStart('﻿');
                        if (line.StartsWith('[')) { section = line.ToLowerInvariant(); continue; }
                        int colon = line.IndexOf(':');
                        if (colon <= 0) continue;
                        string key = line[..colon].Trim().ToLowerInvariant();
                        string value = line[(colon + 1)..].Trim();
                        if (section == "[general]" && key == "mode")
                            int.TryParse(value, out mode);
                        if (section == "[difficulty]" && key == "circlesize"
                            && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double circle))
                            keyCount = (int)Math.Round(circle);
                        if (section == "[metadata]" && key == "version")
                            diffName = value;
                    }

                    if (mode == 3)
                        difficulties.Add((diffName, entry.Name, keyCount));
                    else
                        otherModeMaps++;
                }
            }

            if (difficulties.Count == 0)
            {
                ShowNotification("Не та карта",
                    otherModeMaps > 0
                        ? "В архиве карты другого режима osu! (обычный osu!, taiko или catch). NetFix играет только osu!mania 4K, на сайте osu.ppy.sh в поиске выберите режим «mania»."
                        : "В архиве нет карт osu!mania.",
                    isError: true);
                return;
            }
            int otherKeyCounts = difficulties.Count(d => d.KeyCount != 4);
            difficulties.RemoveAll(d => d.KeyCount != 4);
            if (difficulties.Count == 0)
            {
                ShowNotification("Не подходит", "В архиве только карты 5K-7K. NetFix играет карты osu!mania 4K.", isError: true);
                return;
            }
            if (otherKeyCounts > 0)
                AppendLog($"Из архива пропущено сложностей не 4K: {otherKeyCounts}", "info");

            if (difficulties.Count == 1)
            {
                ExecuteOszImport(oszPath, difficulties[0].FileName, difficulties[0].KeyCount, isOsuMode);
                return;
            }

            _pendingOszPath = oszPath;
            _oszReturnView = OsuModeView.Visibility == Visibility.Visible
                ? OsuModeView
                : (UIElement)GameTrackSelectView;
            ShowGameView(OszDifficultyView);
            ShowOszDifficultyPicker(difficulties, isOsuMode);
        }
        catch (Exception ex)
        {
            ShowNotification("Ошибка импорта", ex.Message, isError: true);
        }
    }

    private void ShowOszDifficultyPicker(List<(string Name, string FileName, int KeyCount)> difficulties, bool isOsuMode = false)
    {
        OszDifficultyPanel.Children.Clear();
        OszDifficultySubtext.Text = $"В архиве {difficulties.Count} сложностей, выберите одну для импорта";

        var rows = new StackPanel();
        for (int i = 0; i < difficulties.Count; i++)
        {
            var captured = difficulties[i];
            if (i > 0) rows.Children.Add(FaqSeparator());
            rows.Children.Add(FaqLinkRow("LucideTarget", captured.Name, $"osu!mania · {captured.KeyCount}K", () =>
            {
                string? path = _pendingOszPath;
                _pendingOszPath = null;
                ShowGameView(_oszReturnView ?? GameTrackSelectView);
                if (path is not null)
                    ExecuteOszImport(path, captured.FileName, captured.KeyCount, isOsuMode);
            }));
        }
        OszDifficultyPanel.Children.Add(GlowGroup(rows));
    }

    private async void ExecuteOszImport(string oszPath, string osuFileName, int keyCount, bool isOsuMode = false)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NetFix_osu_" + Guid.NewGuid());

        NoteMap? map = null;

        try
        {
            Directory.CreateDirectory(tempDir);
            string audioFilename = "audio.mp3";
            string title = "Unknown", artist = "", version = "";
            var notes = new List<NoteEntry>();

            using (var archive = ZipFile.OpenRead(oszPath))
            {
                var osuEntry = archive.Entries.First(e =>
                    e.Name.Equals(osuFileName, StringComparison.OrdinalIgnoreCase));

                using (var reader = new StreamReader(osuEntry.Open()))
                {
                    string? line;
                    string section = "";
                    while ((line = reader.ReadLine()) is not null)
                    {
                        line = line.Trim();
                        if (line.StartsWith('[')) { section = line; continue; }

                        if (section == "[General]" && line.StartsWith("AudioFilename:"))
                            audioFilename = line["AudioFilename:".Length..].Trim();
                        else if (section == "[Metadata]")
                        {
                            if (line.StartsWith("Title:"))
                                title = line["Title:".Length..].Trim();
                            else if (line.StartsWith("Artist:"))
                                artist = line["Artist:".Length..].Trim();
                            else if (line.StartsWith("Version:"))
                                version = line["Version:".Length..].Trim();
                        }
                        else if (section == "[HitObjects]" &&
                                 line.Length > 0 && !line.StartsWith("//"))
                        {
                            var parts = line.Split(',');
                            if (parts.Length < 3) continue;
                            if (!int.TryParse(parts[0], out int x)) continue;
                            if (!int.TryParse(parts[2], out int timeMs)) continue;

                            int sourceLane = (int)Math.Floor((double)x * keyCount / 512.0);
                            sourceLane = Math.Clamp(sourceLane, 0, keyCount - 1);

                            int targetLane = keyCount > 1
                                ? (int)Math.Round((double)sourceLane * 3.0 / (keyCount - 1))
                                : 0;
                            targetLane = Math.Clamp(targetLane, 0, 3);

                            notes.Add(new NoteEntry { Time = timeMs / 1000.0, Lane = targetLane });
                        }
                    }
                }

                var audioEntry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals(audioFilename, StringComparison.OrdinalIgnoreCase));
                if (audioEntry is null)
                {
                    Directory.Delete(tempDir, true);
                    ShowNotification("Ошибка", $"Аудио '{audioFilename}' не найдено в архиве", isError: true);
                    return;
                }

                var audioExt = Path.GetExtension(audioFilename).ToLowerInvariant();
                var audioDestPath = Path.Combine(tempDir, "track" + audioExt);
                audioEntry.ExtractToFile(audioDestPath);

                if (audioExt == ".ogg")
                {
                    var ffmpegPath = ResolveFfmpegPath();
                    if (ffmpegPath is null)
                    {
                        Directory.Delete(tempDir, true);
                        ShowNotification("Нужен ffmpeg",
                            "Звук этой карты в формате .ogg. Скачайте ffmpeg в разделе «osu! режим» и импортируйте карту снова.",
                            isError: true);
                        return;
                    }

                    var mp3DestPath = Path.Combine(tempDir, "track.mp3");
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = $"-y -loglevel error -i \"{audioDestPath}\" -q:a 2 \"{mp3DestPath}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg не запустился");
                    using var convertTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                    try
                    {
                        await proc.WaitForExitAsync(convertTimeout.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        try { proc.Kill(true); } catch (Exception killEx) { AppendLog($"ffmpeg не остановлен: {killEx.Message}", "warn"); }
                    }

                    if (!proc.HasExited || proc.ExitCode != 0 || !File.Exists(mp3DestPath) || new FileInfo(mp3DestPath).Length == 0)
                    {
                        Directory.Delete(tempDir, true);
                        ShowNotification("Ошибка конвертации",
                            "FFmpeg не смог конвертировать аудио", isError: true);
                        return;
                    }

                    File.Delete(audioDestPath);
                    audioDestPath = mp3DestPath;
                    audioExt = ".mp3";
                }

                var trackTitle = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} - {title}";
                if (!string.IsNullOrWhiteSpace(version))
                    trackTitle += $" [{version}]";
                trackTitle = string.Concat(trackTitle.Split(Path.GetInvalidFileNameChars()));

                map = new NoteMap
                {
                    Title = trackTitle,
                    Author = "osu!",
                    TrackFile = Path.GetFileName(audioDestPath),
                    Bpm = 160,
                    Notes = RemoveLaneDuplicates(notes.OrderBy(n => n.Time).ToList())
                };

                File.WriteAllText(Path.Combine(tempDir, "notes.json"),
                    JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

                if (isOsuMode)
                    File.WriteAllText(Path.Combine(tempDir, "source.osz.path"), oszPath);

            }

            if (isOsuMode && map is not null && map.NoteCount > 1100)
            {
                var m = map;
                var tmp = tempDir;
                ShowHighNoteCountDialog(ok =>
                {
                    if (ok)
                        FinishLevelImport(m, tmp, isOsuMode);
                    else
                        try { Directory.Delete(tmp, true); } catch { }
                });
                return;
            }

            FinishLevelImport(map, tempDir, isOsuMode);
        }
        catch (Exception ex)
        {
            if (Directory.Exists(tempDir))
                try { Directory.Delete(tempDir, true); } catch { }
            ShowNotification("Ошибка импорта", ex.Message, isError: true);
        }
    }

    private static List<NoteEntry> RemoveLaneDuplicates(List<NoteEntry> sorted)
    {
        const double minGap = 0.030;
        double[] lastTime = [-999, -999, -999, -999];
        var result = new List<NoteEntry>(sorted.Count);

        foreach (var note in sorted)
        {
            if (note.Time - lastTime[note.Lane] >= minGap)
            {
                result.Add(note);
                lastTime[note.Lane] = note.Time;
            }
        }
        return result;
    }

    private void FinishLevelImport(NoteMap map, string tempDir, bool isOsuMode = false)
    {
        var baseDir = isOsuMode ? OsuLevelsDir : LevelsDir;
        string folderName = string.Concat((map.Title ?? "").Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        if (folderName.Length == 0 || folderName is "." or "..")
        {
            DeleteImportTemp(tempDir);
            ShowNotification("Ошибка импорта", "У уровня некорректное название.", isError: true);
            return;
        }
        var targetDir = Path.Combine(baseDir, folderName);
        void Done()
        {
            try
            {
                if (isOsuMode) LoadOsuLevelsList(); else LoadUserLevels();
                if (GameTrackSelectView.IsVisible) RenderTrackSelect();
            }
            catch (Exception ex)
            {
                AppendLog($"Трек импортирован, но список не обновился: {ex.Message}", "warn");
            }
            ShowNotification("Успешно", $"Трек «{map.Title}» импортирован", isError: false);
        }
        if (Directory.Exists(targetDir))
        {
            ShowConfirmDialog("Уровень уже существует",
                $"Уровень «{map.Title}» уже существует. Заменить его?",
                confirmed =>
                {
                    if (!confirmed) { DeleteImportTemp(tempDir); return; }
                    string backupDir = targetDir + ".old_" + Guid.NewGuid().ToString("N")[..8];
                    try
                    {
                        Directory.Move(targetDir, backupDir);
                    }
                    catch (Exception ex)
                    {
                        DeleteImportTemp(tempDir);
                        ShowNotification("Ошибка импорта", $"Старый уровень занят или недоступен, замена отменена: {ex.Message}", isError: true);
                        return;
                    }
                    try
                    {
                        Directory.Move(tempDir, targetDir);
                    }
                    catch (Exception moveEx)
                    {
                        DeleteImportTemp(tempDir);
                        try
                        {
                            Directory.Move(backupDir, targetDir);
                            ShowNotification("Ошибка импорта", $"Не удалось заменить уровень, прежний оставлен: {moveEx.Message}", isError: true);
                        }
                        catch (Exception restoreEx)
                        {
                            AppendLog($"Уровень не восстановлен: {restoreEx.Message}", "error");
                            ShowNotification("Ошибка импорта", $"Не удалось заменить уровень. Прежняя версия сохранена в папке {backupDir}", isError: true);
                        }
                        return;
                    }
                    try { Directory.Delete(backupDir, true); }
                    catch (Exception cleanupEx) { AppendLog($"Старая копия уровня не удалена: {cleanupEx.Message}", "warn"); }
                    ForgetCoverKey(targetDir);
                    Done();
                },
                confirmText: "Заменить",
            confirmIsDestructive: true);
        }
        else
        {
            try
            {
                Directory.CreateDirectory(baseDir);
                Directory.Move(tempDir, targetDir);
            }
            catch (Exception ex)
            {
                DeleteImportTemp(tempDir);
                ShowNotification("Ошибка импорта", $"Не удалось сохранить уровень: {ex.Message}", isError: true);
                return;
            }
            Done();
        }
    }

    private void DeleteImportTemp(string tempDir)
    {
        try
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
        catch (Exception ex)
        {
            AppendLog($"Временная папка импорта не удалена: {ex.Message}", "warn");
        }
    }

    private void OsuModeBtn_Click(object s, RoutedEventArgs e)
    {
        ShowGameView(OsuModeView);
        CheckFfmpegStatus();
        LoadOsuLevelsList();
    }

    private void OsuModeBtn_Loaded(object s, RoutedEventArgs e)
    {
        if (s is not Button btn) return;
        if (btn.Template.FindName("GlowBorder", btn) is not Border border) return;

        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0.5),
            EndPoint = new System.Windows.Point(1, 0.5)
        };
        brush.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Rgb(0xe8, 0x4d, 0x8a), 0.0));
        brush.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Rgb(0xff, 0x9a, 0x5c), 0.5));
        brush.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Rgb(0xe8, 0x4d, 0x8a), 1.0));

        var transform = new RotateTransform(0);
        brush.RelativeTransform = transform;
        border.Background = brush;

        var anim = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(4)))
        {
            RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1
        };
        transform.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private void OsuModeBackBtn_Click(object s, RoutedEventArgs e)
    {
        ShowGameView(GameTrackSelectView);
    }

    private void ImportOszBtn_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выбрать osu!mania карту",
            Filter = "osu! архив|*.osz",
            DefaultExt = ".osz"
        };
        if (dlg.ShowDialog() != true) return;
        StartOszImport(dlg.FileName, isOsuMode: true);
    }

    private void LoadOsuLevelsList()
    {
        if (!Directory.Exists(OsuLevelsDir))
        {
            OsuLevelsEmpty.Visibility = Visibility.Visible;
            OsuLevelsList.Visibility = Visibility.Collapsed;
            RenderTrackSelect();
            return;
        }

        var maps = new List<NoteMap>();
        string[] osuDirs;
        try
        {
            osuDirs = Directory.GetDirectories(OsuLevelsDir);
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось прочитать папку карт osu!: {ex.Message}", "error");
            osuDirs = [];
        }
        foreach (var dir in osuDirs)
        {
            var json = Path.Combine(dir, "notes.json");
            if (!File.Exists(json)) continue;
            try
            {
                var map = JsonSerializer.Deserialize<NoteMap>(File.ReadAllText(json));
                if (map != null)
                {
                    map.LevelDir = dir;
                    if (map.DateAdded == default)
                        map.DateAdded = Directory.GetCreationTime(dir);
                    var sourcePath = Path.Combine(dir, "source.osz.path");
                    if (File.Exists(sourcePath))
                        map.SourceOszPath = File.ReadAllText(sourcePath).Trim();
                    maps.Add(map);
                }
            }
            catch { }
        }

        if (maps.Count == 0)
        {
            OsuLevelsEmpty.Visibility = Visibility.Visible;
            OsuLevelsList.Visibility = Visibility.Collapsed;
            OsuLevelsList.ItemsSource = null;
            _osuTracksView = null;
        }
        else
        {
            OsuLevelsEmpty.Visibility = Visibility.Collapsed;
            OsuLevelsList.Visibility = Visibility.Visible;
            OsuLevelsList.ItemsSource = maps;
            _osuTracksView = CollectionViewSource.GetDefaultView(OsuLevelsList.ItemsSource);
            _osuTracksView.Filter = OsuTrackFilterPredicate;
            ApplyOsuSorting();
        }
        RenderTrackSelect();
    }

    private void OsuLevelCard_Click(object s, MouseButtonEventArgs e)
    {
        if ((s as FrameworkElement)?.Tag is not NoteMap map) return;
        string? mp3 = null;
        try
        {
            if (map.LevelDir is not null && Directory.Exists(map.LevelDir))
            {
                string declared = Path.Combine(map.LevelDir, Path.GetFileName(map.TrackFile ?? ""));
                mp3 = !string.IsNullOrEmpty(map.TrackFile) && File.Exists(declared)
                    ? declared
                    : Directory.GetFiles(map.LevelDir, "*.mp3").FirstOrDefault();
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось открыть папку карты «{map.Title}»: {ex.Message}", "error");
        }
        if (mp3 is null)
        {
            ShowNotification("Ошибка", "Файл звука карты не найден, возможно, папку удалили. Список карт обновлён.", isError: true);
            LoadOsuLevelsList();
            return;
        }
        ShowGameView(GamePlayView);
        StartGame(map.Notes, mp3, map.Title ?? "Osu! трек", map.Bpm);
    }

    private void DeleteOsuLevel_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((s as Button)?.Tag is not NoteMap map) return;

        ShowConfirmDialog(
            "Удалить osu! уровень?",
            $"Уровень «{map.Title}» будет удалён безвозвратно.",
            confirmed =>
            {
                if (!confirmed) return;
                try
                {
                    if (map.LevelDir != null && Directory.Exists(map.LevelDir))
                        Directory.Delete(map.LevelDir, recursive: true);
                }
                catch (Exception ex)
                {
                    ShowNotification("Удаление", $"Не получилось: {ex.Message}", isError: true);
                }
                LoadOsuLevelsList();
            });
    }

    private void ExportOsuLevel_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((s as Button)?.Tag is not NoteMap map) return;

        if (!string.IsNullOrEmpty(map.SourceOszPath) && File.Exists(map.SourceOszPath))
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = map.Title,
                DefaultExt = ".osz",
                Filter = "osu! архив|*.osz"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                File.Copy(map.SourceOszPath, dlg.FileName!, overwrite: true);
                ShowNotification("Экспорт", $"Трек «{map.Title}» экспортирован", isError: false);
            }
            catch (Exception ex)
            {
                ShowNotification("Экспорт", $"Не получилось: {ex.Message}", isError: true);
            }
            return;
        }

        var dir = map.LevelDir ?? Path.Combine(OsuLevelsDir, map.Title ?? "level");
        var dlg2 = new Microsoft.Win32.SaveFileDialog
        {
            FileName = map.Title + "_export",
            DefaultExt = ".zip",
            Filter = "ZIP-архив|*.zip"
        };
        if (dlg2.ShowDialog() != true) return;
        ExportLevelFolder(dir, dlg2.FileName, map.Title);
    }

    private bool _ffmpegDownloading;

    private string? ResolveFfmpegPath()
    {
        if (!string.IsNullOrEmpty(_settings.FfmpegPath) && File.Exists(_settings.FfmpegPath)) return _settings.FfmpegPath;
        var nearApp = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        return File.Exists(nearApp) ? nearApp : null;
    }

    private async void DownloadFfmpegBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_ffmpegDownloading) return;
        _ffmpegDownloading = true;
        try
        {
            if (GameTrackSelectView.IsVisible && _trackTab == TrackTab.Osu) RenderTrackBody();
            DownloadFfmpegBtn.IsEnabled = false;
            FfmpegBtnText.Text = "Скачиваем...";
            var ffmpegDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "NetFix", "ffmpeg");
            Directory.CreateDirectory(ffmpegDir);

            var zipPath = Path.Combine(ffmpegDir, "ffmpeg.zip");
            var ffmpegExe = Path.Combine(ffmpegDir, "ffmpeg.exe");

            const string url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

            using var http = new System.Net.Http.HttpClient();
            http.Timeout = TimeSpan.FromMinutes(5);
            FfmpegBtnText.Text = "Скачиваем... (это может занять минуту)";

            var bytes = await http.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(zipPath, bytes);

            FfmpegBtnText.Text = "Распаковываем...";
            await Task.Run(() =>
            {
                var extractDir = Path.Combine(ffmpegDir, "extracted");
                if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
                ZipFile.ExtractToDirectory(zipPath, extractDir);

                var found = Directory.GetFiles(extractDir, "ffmpeg.exe", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (found != null)
                    File.Copy(found, ffmpegExe, overwrite: true);

                Directory.Delete(extractDir, true);
                File.Delete(zipPath);
            });

            if (File.Exists(ffmpegExe))
            {
                _settings.FfmpegPath = ffmpegExe;
                SettingsService.Save(_settings);
                CheckFfmpegStatus();
                ShowNotification("ffmpeg", "ffmpeg успешно установлен!", isError: false);
            }
            else
            {
                throw new Exception("ffmpeg.exe не найден в архиве");
            }
        }
        catch (Exception ex)
        {
            FfmpegBtnText.Text = "Скачать ffmpeg";
            DownloadFfmpegBtn.IsEnabled = true;
            ShowNotification("Ошибка", $"Не удалось скачать ffmpeg: {ex.Message}", isError: true);
        }
        finally
        {
            _ffmpegDownloading = false;
            if (GameTrackSelectView.IsVisible && _trackTab == TrackTab.Osu) RenderTrackSelect();
        }
    }

    private void CheckFfmpegStatus()
    {
        bool ok = ResolveFfmpegPath() is not null;
        FfmpegOkBadge.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        DownloadFfmpegBtn.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ManualFfmpegLink_Click(object sender, RoutedEventArgs e)
    {
        ManualInstallPanel.Visibility = ManualInstallPanel.Visibility == Visibility.Collapsed
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void CheckFfmpegStatus_Click(object sender, RoutedEventArgs e)
    {
        CheckFfmpegStatus();
        var btn = (Button)sender;
        var original = btn.Content.ToString();
        bool ok = !string.IsNullOrEmpty(_settings.FfmpegPath) && File.Exists(_settings.FfmpegPath);
        btn.Content = ok ? "✓ Файл найден!" : "✗ Файл не найден";
        Task.Delay(2000).ContinueWith(_ =>
            Dispatcher.Invoke(() => btn.Content = original));
    }


    private void ShowNotification(string title, string message, bool isError, bool isWarning = false)
    {
        var tone = isError ? DialogTone.Error : isWarning ? DialogTone.Warning : DialogTone.Success;
        ShowDialogCard(title, message, isError || isWarning ? "LucideCircleAlert" : "LucideCircleCheck", tone, "Понятно", null, secondaryText: null);
    }

    private void DeleteUserLevel_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((s as Button)?.Tag is not NoteMap map) return;

        ShowConfirmDialog(
            "Удалить уровень?",
            $"Уровень «{map.Title}» будет удалён безвозвратно.",
            confirmed =>
            {
                if (!confirmed) return;
                var dir = map.LevelDir ?? System.IO.Path.Combine(LevelsDir, map.Title ?? "level");
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex)
                {
                    ShowNotification("Удаление", $"Не получилось: {ex.Message}", isError: true);
                }
                LoadUserLevels();
            });
    }

    private void ShowHostsWarningDialog(Action onClose)
    {
        var win = new NetFix.Views.HostsInfoWindow { Owner = this };
        win.ShowDialog();
        if (win.DontShowAgain)
        {
            _settings.ShowHostsInfoDialog = false;
            SettingsService.Save(_settings);
        }
        onClose();
    }

    private void ShowConfirmDialog(string title, string message, Action<bool> callback,
        string confirmText = "Удалить", bool confirmIsDestructive = true) =>
        ShowChoiceDialog(title, message, confirmText, confirmIsDestructive, callback);

    private void ShowHighNoteCountDialog(Action<bool> callback) =>
        ShowChoiceDialog("Слишком много нот",
            "В этой карте больше 1100 нот. Скорее всего, в NetFix в неё будет неудобно играть из-за плотного потока нот. Всё равно добавить?",
            "Добавить", false, callback);

    private void ShowChoiceDialog(string title, string message, string actionText, bool destructive, Action<bool> callback, string cancelText = "Отмена")
    {
        bool answered = false;
        Border? overlay = null;
        void Answer(bool result)
        {
            if (answered) return;
            answered = true;
            RemoveLayerAnimated(MainGrid, overlay);
            try
            {
                callback(result);
            }
            catch (Exception ex)
            {
                AppendLog($"Действие «{actionText}» не выполнено: {ex.Message}", "error");
                ShowNotification("Ошибка", ex.Message, isError: true);
            }
        }

        var heading = FaqText(title, 18, primary: true);
        heading.FontFamily = (FontFamily)FindResource("FontAccent");
        heading.FontWeight = FontWeights.Bold;
        heading.TextWrapping = TextWrapping.Wrap;
        var body = FaqText(message, 13, primary: false, top: 8);
        body.TextWrapping = TextWrapping.Wrap;

        var action = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = actionText }, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = cancelText } };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(action, true);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(cancel, true);
        action.Click += (_, _) => Answer(true);
        cancel.Click += (_, _) => Answer(false);
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { action, cancel } };

        var card = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1E, 0x1E, 0x1E)), BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(24, 20, 24, 20), MaxWidth = 420,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Child = new StackPanel { Children = { heading, body, buttons } }
        };
        AddCardGlow(card, NeutralDialogGlow());
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        overlay = new Border { Background = new SolidColorBrush(ModalShade()), Child = card };
        overlay.MouseLeftButtonDown += (_, _) => Answer(false);
        overlay.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Answer(false);
        };
        Panel.SetZIndex(overlay, 110);
        Grid.SetRowSpan(overlay, 10);
        Grid.SetColumnSpan(overlay, 10);
        MainGrid.Children.Add(overlay);
        cancel.Focus();
    }

    private void EditorBrowseTrack_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "MP3 файлы|*.mp3|Все файлы|*.*" };
        if (dlg.ShowDialog() != true) return;
        bool musicChanged = !string.Equals(_editorMp3Path, dlg.FileName, StringComparison.OrdinalIgnoreCase);
        _editorMp3Path = dlg.FileName;
        if (musicChanged && !_editorRecording && _recordedNotes.Count > 0)
        {
            _recordedNotes = [];
            EditorResultBox.Visibility = Visibility.Collapsed;
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Музыка изменена, ноты записаны под прежний файл, запишите их заново.";
        }
        EditorTrackPath.Text = System.IO.Path.GetFileName(_editorMp3Path);
        EditorTrackPath.ToolTip = _editorMp3Path;
    }

    private void BpmAnalyzerLink_Click(object s, RoutedEventArgs e)
    {
        OpenUrl("https://tunebat.com/Analyzer");
    }

    private bool TryGetEditorBpm(out double bpm)
    {
        var text = EditorBpmBox.Text.Trim().Replace(',', '.');
        if (double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out bpm) &&
            bpm >= 40 &&
            bpm <= 240)
        {
            return true;
        }

        bpm = REFERENCE_BPM;
        return false;
    }

    private async void EditorStartBtn_Click(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_editorMp3Path) || !File.Exists(_editorMp3Path))
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Выберите MP3-файл.";
            return;
        }

        if (string.IsNullOrWhiteSpace(EditorTrackTitle.Text))
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Введите название трека.";
            return;
        }

        if (!TryGetEditorBpm(out _))
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Введите BPM числом от 40 до 240.";
            return;
        }

        EditorStartBtn.IsEnabled = false;
        EditorStatusBox.Visibility = Visibility.Visible;
        EditorCountdownBar.Visibility = Visibility.Visible;
        EditorResultBox.Visibility = Visibility.Collapsed;
        EditorRecordingBox.Visibility = Visibility.Collapsed;

        int countdownRun = ++_editorCountdownRun;
        for (int i = 3; i > 0; i--)
        {
            EditorStatusText.Text = $"Запись начнётся через {i}…";
            EditorCountdownBar.Value = 3 - i + 1;
            await Task.Delay(1000);
            if (countdownRun != _editorCountdownRun || !GameEditorView.IsVisible)
            {
                EditorStatusBox.Visibility = Visibility.Collapsed;
                EditorCountdownBar.Visibility = Visibility.Collapsed;
                EditorStartBtn.IsEnabled = true;
                return;
            }
        }

        EditorCountdownBar.Visibility = Visibility.Collapsed;
        EditorStatusBox.Visibility = Visibility.Collapsed;
        EditorRecordingBox.Visibility = Visibility.Visible;
        EditorNoteCount.Text = "0";

        _recordedNotes = new();
        _randomRecorder.Reset();
        _editorLevelSaved = false;
        _editorSavedDir = null;
        _editorRecording = true;
        _gameClock.Restart();

        _editorSession++;
        _editorPlayer.MediaEnded -= EditorPlayer_Ended;
        _editorPlayer.MediaFailed -= EditorPlayer_Failed;
        _editorPlayer.MediaEnded += EditorPlayer_Ended;
        _editorPlayer.MediaFailed += EditorPlayer_Failed;
        try
        {
            _editorPlayer.Volume = Math.Pow(_settings.GameVolume, 3);
            _editorPlayer.Open(new Uri(_editorMp3Path));
            _editorPlayer.Play();
        }
        catch (Exception ex)
        {
            _editorPlayer.MediaEnded -= EditorPlayer_Ended;
            _editorPlayer.MediaFailed -= EditorPlayer_Failed;
            _editorRecording = false;
            _gameClock.Stop();
            EditorRecordingBox.Visibility = Visibility.Collapsed;
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = $"Не удалось открыть MP3: {ex.Message}";
            EditorStartBtn.IsEnabled = true;
            return;
        }

        var editorStartTime = DateTime.Now;
        var trackTitle = EditorTrackTitle.Text.Trim();
        _discordEditorTimer?.Stop();
        _discordEditorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _discordEditorTimer.Tick += (_, _) => {
            _discord.SetLevelEditor(trackTitle, _recordedNotes.Count, editorStartTime);
        };
        _discordEditorTimer.Start();

        _discord.SetLevelEditor(trackTitle, 0, editorStartTime);

        EditorStartBtn.Visibility = Visibility.Collapsed;
        EditorStopBtn.Visibility = Visibility.Visible;
        PreviewKeyDown += Editor_KeyDown;
    }

    private void Editor_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
    {
        if (!_editorRecording) return;
        if (_settings.EditorRandomMode)
        {
            RecordRandomKey(e);
            return;
        }

        int lane = GetGameLane(e.Key);
        if (lane < 0) return;
        e.Handled = true;

        _recordedNotes.Add(new NoteEntry
        {
            Time = _gameClock.Elapsed.TotalSeconds,
            Lane = lane,
        });

        EditorNoteCount.Text = _recordedNotes.Count.ToString();
        FlashEditorLane(lane);
    }

    private void RecordRandomKey(System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) return;
        e.Handled = true;
        if (e.IsRepeat) return;

        var lanes = _randomRecorder.Add(_recordedNotes, _gameClock.Elapsed.TotalSeconds, (int)key);
        EditorNoteCount.Text = _recordedNotes.Count.ToString();
        foreach (int lane in lanes) FlashEditorLane(lane);
    }

    private void FlashEditorLane(int lane)
    {
        Border? keyBorder = lane switch
        {
            0 => EditorKeyA,
            1 => EditorKeyS,
            2 => EditorKeyK,
            3 => EditorKeyL,
            _ => null
        };

        if (keyBorder == null) return;
        var originalBg = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26));
        var flashColor = LaneColors[lane];
        keyBorder.Background = new SolidColorBrush(Color.FromArgb(80, flashColor.R, flashColor.G, flashColor.B));

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            keyBorder.Background = originalBg;
            timer.Stop();
        };
        timer.Start();
    }

    private readonly NetFix.Services.RandomLaneRecorder _randomRecorder = new();

    private void EditorModeKeys_Click(object sender, RoutedEventArgs e) => SetEditorRandomMode(false);

    private void EditorModeRandom_Click(object sender, RoutedEventArgs e) => SetEditorRandomMode(true);

    private void SetEditorRandomMode(bool random)
    {
        if (_editorRecording || _settings.EditorRandomMode == random) return;
        _settings.EditorRandomMode = random;
        SettingsService.Save(_settings);
        UpdateEditorModeVisual();
    }

    private void UpdateEditorModeVisual()
    {
        bool random = _settings.EditorRandomMode;
        EditorModeKeysBtn.Style = (Style)FindResource(random ? "OutlinePillButton" : "PillButton");
        EditorModeRandomBtn.Style = (Style)FindResource(random ? "PillButton" : "OutlinePillButton");
        EditorModeHint.Text = random
            ? "Любая клавиша ставит ноту в случайную дорожку. Две клавиши разом дают пару по краям."
            : "Каждая дорожка записывается своей клавишей.";
        EditorKeysHint.Text = random
            ? "Нажимайте любые клавиши в такт. Две сразу дадут пару по краям"
            : "Нажимайте клавиши в такт музыке";
    }

    private int GetGameLane(Key key)
    {
        string keyStr = key.ToString();
        if (keyStr.StartsWith("D") && keyStr.Length == 2)
            keyStr = keyStr[1..];

        if (keyStr.Equals(_settings.KeyLane0, StringComparison.OrdinalIgnoreCase)) return 0;
        if (keyStr.Equals(_settings.KeyLane1, StringComparison.OrdinalIgnoreCase)) return 1;
        if (keyStr.Equals(_settings.KeyLane2, StringComparison.OrdinalIgnoreCase)) return 2;
        if (keyStr.Equals(_settings.KeyLane3, StringComparison.OrdinalIgnoreCase)) return 3;

        return key switch
        {
            Key.Left => 0,
            Key.Down => 1,
            Key.Up => 2,
            Key.Right => 3,
            _ => -1
        };
    }

    private int _editorSession;

    private void EditorPlayer_Ended(object? s, EventArgs e)
    {
        int session = _editorSession;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (session == _editorSession && _editorRecording) StopEditorRecording();
        }));
    }

    private void EditorPlayer_Failed(object? s, ExceptionEventArgs e)
    {
        int session = _editorSession;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (session != _editorSession || !_editorRecording) return;
            StopEditorRecording();
            EditorResultBox.Visibility = Visibility.Collapsed;
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorCountdownBar.Visibility = Visibility.Collapsed;
            EditorStatusText.Text = $"Не удалось воспроизвести MP3: {e.ErrorException?.Message ?? "файл не читается"}";
            EditorStartBtn.IsEnabled = true;
            AppendLog($"Редактор: MP3 не воспроизвёлся: {e.ErrorException?.Message}", "error");
        }));
    }

    private void AudioFaqToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        AudioFaqPanel.Visibility = AudioFaqPanel.Visibility == Visibility.Collapsed
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OpenPowerShellCmd_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoExit -Command \"Enable-WindowsOptionalFeature -Online -FeatureName 'WindowsMediaPlayer'\"",
            UseShellExecute = true,
            Verb = "runas"
        });
    }

    private void EditorStopBtn_Click(object s, RoutedEventArgs e) => StopEditorRecording();

    private int _editorCountdownRun;

    private void StopEditorRecording()
    {
        _editorCountdownRun++;
        if (!_editorRecording && _editorPlayer.Source == null) return;

        _discordEditorTimer?.Stop();
        _discordEditorTimer = null;
        _discord.SetMainMenu();

        _editorRecording = false;
        _editorPlayer.Stop();
        _editorPlayer.MediaEnded -= EditorPlayer_Ended;
        _editorPlayer.MediaFailed -= EditorPlayer_Failed;
        PreviewKeyDown -= Editor_KeyDown;
        _gameClock.Stop();

        EditorStopBtn.Visibility = Visibility.Collapsed;
        EditorStartBtn.Visibility = Visibility.Visible;
        EditorRecordingBox.Visibility = Visibility.Collapsed;

        if (_recordedNotes.Count == 0)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Ни одной ноты не записано. Попробуйте ещё раз.";
            EditorStartBtn.IsEnabled = true;
            return;
        }

        EditorResultBox.Visibility = Visibility.Visible;
        EditorResultText.Text = $"Записано нот: {_recordedNotes.Count}. Можно сохранять.";
        EditorStartBtn.IsEnabled = true;
    }

    private void EditorSaveBtn_Click(object s, RoutedEventArgs e)
    {
        var title = EditorTrackTitle.Text.Trim();
        if (!TryGetEditorBpm(out var bpm))
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Введите BPM числом от 40 до 240.";
            return;
        }

        if (_recordedNotes.Count == 0)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Сначала запишите ноты, сохранять пока нечего.";
            return;
        }

        string safeTitle = string.Concat(title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        string existing = System.IO.Path.Combine(LevelsDir, safeTitle);
        if (safeTitle.Length > 0 && Directory.Exists(existing) && !string.Equals(existing, _editorSavedDir, StringComparison.OrdinalIgnoreCase))
        {
            ShowConfirmDialog(
                "Заменить существующий уровень?",
                $"Уровень «{title}» уже есть в «Моих треках». Если продолжить, его музыка и ноты будут заменены новыми.",
                ok => { if (ok) TrySaveEditorLevel(title, bpm); },
                confirmText: "Заменить",
                confirmIsDestructive: true);
            return;
        }

        TrySaveEditorLevel(title, bpm);
    }

    private bool _editorLevelSaved;
    private string? _editorSavedDir;

    private bool TrySaveEditorLevel(string title, double bpm)
    {
        string safeTitle = string.Concat(title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        if (safeTitle.Length == 0)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Введите название уровня.";
            return false;
        }
        try
        {
            if (string.IsNullOrEmpty(_editorMp3Path) || !File.Exists(_editorMp3Path))
                throw new FileNotFoundException("MP3-файл больше не найден, выберите его заново.");
            var dir = System.IO.Path.Combine(LevelsDir, safeTitle);
            Directory.CreateDirectory(dir);
            var map = new NoteMap
            {
                Title = title,
                TrackFile = "track.mp3",
                Bpm = bpm,
                Notes = _recordedNotes,
            };
            string mp3Target = System.IO.Path.Combine(dir, "track.mp3");
            string notesTarget = System.IO.Path.Combine(dir, "notes.json");
            string mp3Temp = mp3Target + ".tmp", notesTemp = notesTarget + ".tmp";
            try
            {
                File.Copy(_editorMp3Path, mp3Temp, overwrite: true);
                File.WriteAllText(notesTemp,
                    JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                File.Move(mp3Temp, mp3Target, overwrite: true);
                File.Move(notesTemp, notesTarget, overwrite: true);
            }
            finally
            {
                foreach (var leftover in new[] { mp3Temp, notesTemp })
                    try { if (File.Exists(leftover)) File.Delete(leftover); } catch (Exception cleanupEx) { AppendLog($"Временный файл уровня не удалён: {cleanupEx.Message}", "warn"); }
            }
            _editorLevelSaved = true;
            _editorSavedDir = dir;
            bool coverSaved = SaveEditorCover(dir);
            EditorResultText.Text = coverSaved
                ? $"Уровень «{title}» сохранён, он во вкладке «Мои треки»."
                : $"Уровень «{title}» сохранён, но свою обложку записать не удалось, будет автоматическая.";
            EditorResultBox.Visibility = Visibility.Visible;
            LoadUserLevels();
            return true;
        }
        catch (Exception ex)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorCountdownBar.Visibility = Visibility.Collapsed;
            EditorStatusText.Text = $"Не удалось сохранить уровень: {ex.Message}";
            AppendLog($"Сохранение уровня «{title}» не удалось: {ex.Message}", "error");
            return false;
        }
    }

    private void EditorExportBtn_Click(object s, RoutedEventArgs e)
    {
        var title = EditorTrackTitle.Text.Trim();
        if (!TryGetEditorBpm(out var bpm)) return;
        string safeTitle = string.Concat(title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        if (safeTitle.Length == 0)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Введите название уровня.";
            return;
        }
        if (_recordedNotes.Count == 0)
        {
            EditorStatusBox.Visibility = Visibility.Visible;
            EditorStatusText.Text = "Сначала запишите ноты, экспортировать пока нечего.";
            return;
        }
        var dir = System.IO.Path.Combine(LevelsDir, safeTitle);

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = safeTitle + "_export",
            DefaultExt = ".zip",
            Filter = "ZIP-архив|*.zip"
        };
        if (dlg.ShowDialog() != true) return;
        if (!TrySaveEditorLevel(title, bpm)) return;
        ExportLevelFolder(dir, dlg.FileName, title);
    }

    private async void CheckForUpdatesBackgroundAsync()
    {
        bool updateActivityFinished = false;
        AppendLog(UpdateSearchText, activityOnly: true, updateSearch: true);
        try
        {
            var (hasUpdate, newVersion, downloadUrl, error) = await NetFix.Services.UpdateService.CheckAsync();
            if (!string.IsNullOrEmpty(error))
                AppendLog("Не удалось проверить обновления NetFix", "warn", activityOnly: true, updateSearch: false);
            else if (hasUpdate && !string.IsNullOrEmpty(newVersion))
                AppendLog($"Найдено обновление NetFix {newVersion}", "update", activityOnly: true, updateSearch: false);
            else
                AppendLog("NetFix обновлён", "ok", activityOnly: true, updateSearch: false);
            updateActivityFinished = true;
            ShowStartupUpdateResultInSettings(hasUpdate, newVersion, downloadUrl, error);
            if (hasUpdate && !string.IsNullOrEmpty(newVersion))
            {
                var window = new NetFix.Views.UpdateWindow();
                window.Owner = this;
                window.ReduceMotion = _settings.MaxPerformance;
                window.InitWithUpdate(newVersion, downloadUrl);
                window.ShowDialog();
            }
        }
        catch (Exception ex)
        {
            UiLog($"Проверка обновлений NetFix: {ex.Message}");
            if (!updateActivityFinished)
                AppendLog("Не удалось проверить обновления NetFix", "warn", activityOnly: true, updateSearch: false);
        }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void ShowZapretWizard()
    {
        bool hasConfigs = ZapretConfigService.LoadCache() is { HasAnyConfigs: true };
        ShowConfigWindow(testMode: !hasConfigs, onClosed: _ => ContinueFixAfterConfigWindow());
    }

    private async void ContinueFixAfterConfigWindow()
    {
        try
        {
            if (!DiagnosticsEngine.CheckAppStatus().ZapretRunning) return;
            UpdateActiveApps();
            await Task.Delay(500);
            FixBtn_Click(FixBtn, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось продолжить настройку: {ex.Message}", "error");
        }
    }

    private async void StartTgWsProxyWithActivation()
    {
        try
        {
            if (!string.IsNullOrEmpty(_settings.TgWsProxyPath) && File.Exists(_settings.TgWsProxyPath))
            {
                if (TgWsProxySettingsService.IsRunning())
                {
                    AppendLog("TgWsProxy уже запущен", activityOnly: true);
                    return;
                }
                AppendLog("Запускаю TgWsProxy…", activityOnly: true);
                UserLauncher.Open(_settings.TgWsProxyPath);

                await ActivateTgWsProxyAsync();
                ReportTgWsProxyLaunchActivity();

            }
        }
        catch (Exception ex)
        {
            AppendLog($"Ошибка запуска TgWsProxy: {ex.Message}", "error", activityText: "Ошибка запуска TgWsProxy");
        }
    }

    private void BuildOnboardZapretChoice(StackPanel p)
    {
        AddOnboardTitle(p, "Компонент Zapret");
        AddOnboardSub(p, "У вас уже скачан архив zapret-discord-youtube?");
        AddOnboardBtn(p, "Указать папку с файлами", "#22c55e", () =>
        {
            var dlg = new OpenFileDialog { Title = "Выберите service.bat", Filter = "service.bat|service.bat|Все файлы|*.*" };
            if (dlg.ShowDialog() == true)
            {
                _settings.ZapretPath = dlg.FileName;
                SyncZapretGenerationToPath();
                SettingsService.Save(_settings);
                ZapretBox.Text = dlg.FileName;
                ShowOnboardScreen(9);
            }
        });
        AddOnboardBtn(p, "Скачать архив", "#2e2e2e", () => ShowOnboardScreen(5), foreground: "#888888");
    }

    private void BuildOnboardLetsDoIt(StackPanel p)
    {
        AddOnboardTitle(p, "Скачивание Zapret");
        AddOnboardSub(p, "Откройте страницу релиза на GitHub и скачайте свежий архив из блока Assets.");
        AddOnboardBtn(p, "Открыть страницу загрузки", "#3b82f6", () =>
        {
            OpenUrl("https://github.com/Flowseal/zapret-discord-youtube/releases/latest");
            ShowOnboardScreen(6);
        });
    }

    private void BuildOnboardDownloadArchive(StackPanel p)
    {
        AddOnboardTitle(p, "Загрузка архива");
        AddOnboardSub(p, "Скачайте файл .zip или .rar в блоке Assets внизу страницы.");
        AddOnboardBtn(p, "Архив скачан", "#3b82f6", () => ShowOnboardScreen(7));
    }

    private void BuildOnboardExtract(StackPanel p)
    {
        try
        {
            Directory.CreateDirectory(@"C:\Zapret");
            Process.Start("explorer.exe", @"C:\Zapret");
        }
        catch (Exception)
        {
        }

        AddOnboardTitle(p, "Распаковка файлов");
        AddOnboardSub(p, "Мы открыли папку C:\\Zapret. Распакуйте всё содержимое скачанного архива прямо в неё.");
        AddOnboardBtn(p, "Файлы на месте", "#3b82f6", () => ShowOnboardScreen(8));
    }

    private void BuildOnboardZapretSelectBat(StackPanel p)
    {
        AddOnboardTitle(p, "Привязка компонента");
        AddOnboardSub(p, "Выберите файл service.bat внутри папки C:\\Zapret.");
        AddOnboardBtn(p, "Выбрать service.bat", "#22c55e", () =>
        {
            var dlg = new OpenFileDialog { Title = "Выберите service.bat", Filter = "service.bat|service.bat|Все файлы|*.*", InitialDirectory = @"C:\Zapret" };
            if (dlg.ShowDialog() == true)
            {
                _settings.ZapretPath = dlg.FileName;
                SyncZapretGenerationToPath();
                SettingsService.Save(_settings);
                ZapretBox.Text = dlg.FileName;
                ShowOnboardScreen(9);
            }
        });
    }

    private void BuildOnboardZapretSuccess(StackPanel p)
    {
        AddOnboardTitle(p, "Zapret подключен");
        AddOnboardSub(p, "Файлы проверены, переходим ко второму компоненту.");
        AddOnboardBtn(p, "Далее", "#3b82f6", () => ShowOnboardScreen(10));
    }

    private void BuildOnboardTgWsChoice(StackPanel p)
    {
        AddOnboardTitle(p, "Компонент TgWsProxy");
        AddOnboardSub(p, "У вас уже скачан файл TgWsProxy.exe?");
        AddOnboardBtn(p, "Выбрать файл", "#22c55e", () =>
        {
            var dlg = new OpenFileDialog { Title = "Выберите файл TgWsProxy.exe", Filter = "TgWsProxy.exe|*TgWsProxy*.exe|Исполняемые файлы (*.exe)|*.exe|Все файлы|*.*" };
            if (dlg.ShowDialog() == true)
            {
                _settings.TgWsProxyPath = dlg.FileName;
                _settings.EnableTgWsProxy = true;
                SettingsService.Save(_settings);
                TgWsBox.Text = dlg.FileName;
                ShowOnboardScreen(15);
            }
        });
        AddOnboardBtn(p, "Скачать", "#2e2e2e", () => ShowOnboardScreen(11), foreground: "#888888");

        var skip = new Button
        {
            Style = (Style)FindResource("TextLinkButton"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
            Content = "Пропустить, прокси для Telegram не нужен"
        };
        skip.Click += (_, _) =>
        {
            _settings.EnableTgWsProxy = false;
            SettingsService.Save(_settings);
            LoadSettingsToPanel();
            ShowOnboardScreen(OnboardScreenDone);
        };
        p.Children.Add(skip);
    }

    private void BuildOnboardTgWsDownload(StackPanel p)
    {
        AddOnboardTitle(p, "Скачивание TgWsProxy");
        AddOnboardSub(p, "В блоке Assets на GitHub скачайте исполняемый файл TgWsProxy.exe (не архив).");
        AddOnboardBtn(p, "Скачать с GitHub", "#3b82f6", () =>
        {
            OpenUrl("https://github.com/Flowseal/tg-ws-proxy/releases/latest");
            ShowOnboardScreen(12);
        });
    }

    private void BuildOnboardTgWsMove(StackPanel p)
    {
        try { Process.Start("explorer.exe", @"C:\Zapret"); } catch {}

        AddOnboardTitle(p, "Размещение файла");
        AddOnboardSub(p, "Переместите скачанный TgWsProxy.exe в открытую папку C:\\Zapret.");
        AddOnboardBtn(p, "Файл перемещен", "#3b82f6", () => ShowOnboardScreen(13));
    }

    private void BuildOnboardTgWsSelectExe(StackPanel p)
    {
        AddOnboardTitle(p, "Привязка TgWsProxy");
        AddOnboardSub(p, "Укажите путь к TgWsProxy.exe в папке C:\\Zapret.");
        AddOnboardBtn(p, "Выбрать TgWsProxy.exe", "#22c55e", () =>
        {
            var dlg = new OpenFileDialog { Title = "Выберите TgWsProxy.exe", Filter = "TgWsProxy.exe|*TgWsProxy*.exe|Исполняемые файлы (*.exe)|*.exe|Все файлы|*.*", InitialDirectory = @"C:\Zapret" };
            if (dlg.ShowDialog() == true)
            {
                _settings.TgWsProxyPath = dlg.FileName;
                _settings.EnableTgWsProxy = true;
                SettingsService.Save(_settings);
                TgWsBox.Text = dlg.FileName;
                ShowOnboardScreen(15);
            }
        });
    }

    private void PlayEpicOnboardFinishAnimation()
    {
        var easeCubicIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        var easeCubicOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (_onboardRootGrid != null)
        {
            var contentTrans = new TranslateTransform(0, 0);
            _onboardRootGrid.RenderTransform = contentTrans;

            var fadeOutRoot = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = easeCubicIn
            };
            var moveOutRoot = new DoubleAnimation(0, 16, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = easeCubicIn
            };

            _onboardRootGrid.BeginAnimation(OpacityProperty, fadeOutRoot);
            contentTrans.BeginAnimation(TranslateTransform.YProperty, moveOutRoot);
        }

        var fadeOutLayer = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(130),
            EasingFunction = easeCubicOut
        };

        fadeOutLayer.Completed += (_, _) =>
        {
            OnboardLayer.Visibility = Visibility.Collapsed;
            OnboardLayer.Opacity = 1;
            OnboardLayer.RenderTransform = null;
            OnboardContent.Content = null;
            _onboardRootGrid = null;
            _onboardContentHost = null;

            PlayEpicMainEntranceAnimation(20);
        };

        OnboardLayer.BeginAnimation(OpacityProperty, fadeOutLayer);
    }

    private void PrepareMainEntranceState()
    {
        if (AuroraLayer != null)
        {
            AuroraLayer.BeginAnimation(OpacityProperty, null);
            AuroraLayer.Opacity = 0;
        }
        if (MainPageContainer != null)
        {
            MainPageContainer.BeginAnimation(OpacityProperty, null);
            MainPageContainer.Opacity = 1;
            MainPageContainer.RenderTransform = null;
        }
        if (AppHeaderBar != null)
        {
            AppHeaderBar.BeginAnimation(OpacityProperty, null);
            AppHeaderBar.Opacity = 1;
            AppHeaderBar.RenderTransform = null;
        }
        if (AppBottomBar != null)
        {
            AppBottomBar.BeginAnimation(OpacityProperty, null);
            AppBottomBar.Opacity = 1;
            AppBottomBar.RenderTransform = null;
        }
        if (AppBottomContent != null)
        {
            AppBottomContent.BeginAnimation(OpacityProperty, null);
            AppBottomContent.Opacity = 0;
            AppBottomContent.RenderTransform = new TranslateTransform(0, 12);
        }
        if (AppLogoTitle != null)
        {
            AppLogoTitle.BeginAnimation(OpacityProperty, null);
            AppLogoTitle.Opacity = 0;
            AppLogoTitle.RenderTransform = new TranslateTransform(-10, 0);
        }
        if (AppAuthorTitle != null)
        {
            AppAuthorTitle.BeginAnimation(OpacityProperty, null);
            AppAuthorTitle.Opacity = 0;
            AppAuthorTitle.RenderTransform = new TranslateTransform(-8, 0);
        }
        if (MainTitleBlock != null)
        {
            MainTitleBlock.BeginAnimation(OpacityProperty, null);
            MainTitleBlock.Opacity = 0;
            MainTitleBlock.RenderTransform = new TranslateTransform(0, 20);
        }
        if (MainCoreBlock != null)
        {
            MainCoreBlock.BeginAnimation(OpacityProperty, null);
            MainCoreBlock.Opacity = 0;
            MainCoreBlock.RenderTransform = new TranslateTransform(0, 22);
        }
        if (MainLogBlock != null)
        {
            MainLogBlock.BeginAnimation(OpacityProperty, null);
            MainLogBlock.Opacity = 1.0;
            MainLogBlock.Clip = null;
            MainLogBlock.RenderTransform = null;
        }
        if (SetupProgContainer != null)
        {
            SetupProgContainer.BeginAnimation(OpacityProperty, null);
            SetupProgContainer.Opacity = 0;
            SetupProgContainer.RenderTransform = new TranslateTransform(0, 18);
        }
        if (LogHeaderContainer != null)
        {
            LogHeaderContainer.BeginAnimation(OpacityProperty, null);
            LogHeaderContainer.Opacity = 0;
            LogHeaderContainer.RenderTransform = new TranslateTransform(0, 14);
        }
        if (LogBoxClipGeom != null)
        {
            LogBoxClipGeom.BeginAnimation(RectangleGeometry.RectProperty, null);
            LogBoxClipGeom.Rect = new Rect(0, 0, 1200, 0);
        }
        if (LogBoxWrapper != null)
        {
            LogBoxWrapper.BeginAnimation(OpacityProperty, null);
            LogBoxWrapper.Opacity = 1.0;
            LogBoxWrapper.RenderTransform = new TranslateTransform(0, 14);
        }

        UIElement?[] navButtons = [ServicesBtn, ModsNavBtn, FaqNavBtn, DiagNavBtn, GameNavBtn, SettingsBtn, MinBtn, CloseBtn];
        foreach (var btn in navButtons)
        {
            if (btn == null) continue;
            btn.BeginAnimation(OpacityProperty, null);
            btn.Opacity = 0;
            btn.RenderTransform = new TranslateTransform(14, 0);
        }

        UIElement?[] statusBeads = [NetDot, NetLbl, VpnStatusPanel, ZapretDot, ZapretLbl, TgWsDot, TgWsLbl];
        foreach (var bead in statusBeads)
        {
            if (bead == null) continue;
            bead.BeginAnimation(OpacityProperty, null);
            bead.Opacity = 0;
            bead.RenderTransform = new TranslateTransform(-8, 0);
        }

        if (IdleRingOuter != null)
        {
            IdleRingOuter.BeginAnimation(OpacityProperty, null);
            IdleRingOuter.Opacity = 0;
            IdleRingOuter.RenderTransform = new ScaleTransform(0.92, 0.92);
        }
        if (IdleRingInner != null)
        {
            IdleRingInner.BeginAnimation(OpacityProperty, null);
            IdleRingInner.Opacity = 0;
            IdleRingInner.RenderTransform = new ScaleTransform(0.94, 0.94);
        }

        UIElement?[] speedElements = [DownloadLbl, UploadLbl, PingLbl, RescanBtn];
        foreach (var elem in speedElements)
        {
            if (elem == null) continue;
            elem.BeginAnimation(OpacityProperty, null);
            elem.Opacity = 0;
            elem.RenderTransform = new TranslateTransform(12, 0);
        }
    }

    private bool _entranceRetried;

    private int _entranceGuardId;

    private void GuardMainEntrance()
    {
        int id = ++_entranceGuardId;
        var guard = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(4) };
        guard.Tick += (_, _) =>
        {
            guard.Stop();
            if (id != _entranceGuardId) return;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, CheckMainEntranceStuck);
        };
        guard.Start();
    }

    private void CheckMainEntranceStuck()
    {
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            bool curtainStuck = EntranceCurtain is not null && EntranceCurtain.Visibility == Visibility.Visible;
            bool contentHidden = MainPage.Visibility == Visibility.Visible && MainCoreBlock is not null && MainCoreBlock.Opacity < 0.5;
            if (!curtainStuck && !contentHidden)
            {
                _entranceRetried = false;
                return;
            }
            if (_entranceRetried)
            {
                _entranceRetried = false;
                AppendLog("Заставка входа снова зависла, показываю окно без анимации.", "warn");
                FinishMainEntranceNow();
                ForceFreshFrame();
                return;
            }
            _entranceRetried = true;
            AppendLog("Заставка входа зависла, показываю окно повторно.", "warn");
            ForceFreshFrame();
            PlayEpicMainEntranceAnimation(0);
        }
    }

    private void FinishMainEntranceNow()
    {
        if (EntranceCurtain is not null)
        {
            EntranceCurtain.BeginAnimation(OpacityProperty, null);
            EntranceCurtain.Opacity = 0;
            EntranceCurtain.Visibility = Visibility.Collapsed;
        }

        UIElement?[] shownElements =
        [
            AuroraLayer, AppLogoTitle, AppAuthorTitle, MainTitleBlock, MainCoreBlock,
            SetupProgContainer, LogHeaderContainer, AppBottomContent, LogBoxWrapper,
            NetDot, NetLbl, VpnStatusPanel, ZapretDot, ZapretLbl, TgWsDot, TgWsLbl,
            ServicesBtn, ModsNavBtn, FaqNavBtn, DiagNavBtn, GameNavBtn, SettingsBtn, MinBtn, CloseBtn,
            DownloadLbl, UploadLbl, PingLbl, RescanBtn
        ];
        foreach (var element in shownElements)
        {
            if (element is null) continue;
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
            element.RenderTransform = null;
        }

        if (IdleRingOuter is not null)
        {
            IdleRingOuter.BeginAnimation(OpacityProperty, null);
            IdleRingOuter.Opacity = 0.5;
            IdleRingOuter.RenderTransform = null;
        }
        if (IdleRingInner is not null)
        {
            IdleRingInner.BeginAnimation(OpacityProperty, null);
            IdleRingInner.Opacity = 0.2;
            IdleRingInner.RenderTransform = null;
        }
        if (LogBoxClipGeom is not null && LogBoxWrapper is not null && !double.IsNaN(LogBoxWrapper.Height))
        {
            LogBoxClipGeom.BeginAnimation(RectangleGeometry.RectProperty, null);
            LogBoxClipGeom.Rect = new Rect(0, 0, 1200, LogBoxWrapper.Height);
        }

        if (!_isEntranceAnimating) return;
        _isEntranceAnimating = false;
        CheckInternetOnStart();
        StartActiveAppsMonitor();
    }

    private void PlayEpicMainEntranceAnimation(int baseDelayMs = 0)
    {
        PrepareMainEntranceState();
        _isEntranceAnimating = true;
        GuardMainEntrance();
        PlayEntranceExtras(baseDelayMs);

        var easeQuint = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var easeCubicOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (EntranceCurtain != null && EntranceCurtain.Visibility == Visibility.Visible)
        {
            var curtainFade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(220))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs),
                EasingFunction = easeCubicOut
            };
            curtainFade.Completed += (_, _) =>
            {
                EntranceCurtain.Visibility = Visibility.Collapsed;
                EntranceCurtain.Opacity = 0;
            };
            EntranceCurtain.BeginAnimation(OpacityProperty, curtainFade);
        }

        if (AuroraLayer != null)
        {
            var auroraFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1400))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs),
                EasingFunction = easeCubicOut
            };
            AuroraLayer.BeginAnimation(OpacityProperty, auroraFade);
        }

        if (AppLogoTitle != null)
        {
            var logoTrans = new TranslateTransform(-10, 0);
            AppLogoTitle.RenderTransform = logoTrans;

            var logoFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(850))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 40),
                EasingFunction = easeCubicOut
            };
            var logoSlide = new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(950))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 40),
                EasingFunction = easeQuint
            };

            AppLogoTitle.BeginAnimation(OpacityProperty, logoFade);
            logoTrans.BeginAnimation(TranslateTransform.XProperty, logoSlide);
        }

        if (AppAuthorTitle != null)
        {
            var authorTrans = new TranslateTransform(-8, 0);
            AppAuthorTitle.RenderTransform = authorTrans;

            var authorFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(850))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 80),
                EasingFunction = easeCubicOut
            };
            var authorSlide = new DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(950))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 80),
                EasingFunction = easeQuint
            };

            AppAuthorTitle.BeginAnimation(OpacityProperty, authorFade);
            authorTrans.BeginAnimation(TranslateTransform.XProperty, authorSlide);
        }

        UIElement?[] statusBeads = [NetDot, NetLbl, VpnStatusPanel, ZapretDot, ZapretLbl, TgWsDot, TgWsLbl];
        int statusDelay = baseDelayMs + 120;
        foreach (var bead in statusBeads)
        {
            if (bead == null) continue;
            bead.Opacity = 0;
            var beadTrans = new TranslateTransform(-8, 0);
            bead.RenderTransform = beadTrans;

            var beadFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(750))
            {
                BeginTime = TimeSpan.FromMilliseconds(statusDelay),
                EasingFunction = easeCubicOut
            };
            var beadSlide = new DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(850))
            {
                BeginTime = TimeSpan.FromMilliseconds(statusDelay),
                EasingFunction = easeQuint
            };

            bead.BeginAnimation(OpacityProperty, beadFade);
            beadTrans.BeginAnimation(TranslateTransform.XProperty, beadSlide);
            statusDelay += 45;
        }

        UIElement?[] navButtons = [ServicesBtn, ModsNavBtn, FaqNavBtn, DiagNavBtn, GameNavBtn, SettingsBtn, MinBtn, CloseBtn];
        int navDelay = baseDelayMs + 140;
        foreach (var btn in navButtons)
        {
            if (btn == null) continue;
            btn.Opacity = 0;
            var btnTrans = new TranslateTransform(14, 0);
            btn.RenderTransform = btnTrans;

            var btnFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(950))
            {
                BeginTime = TimeSpan.FromMilliseconds(navDelay),
                EasingFunction = easeCubicOut
            };
            var btnSlide = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(1050))
            {
                BeginTime = TimeSpan.FromMilliseconds(navDelay),
                EasingFunction = easeQuint
            };

            btn.BeginAnimation(OpacityProperty, btnFade);
            btnTrans.BeginAnimation(TranslateTransform.XProperty, btnSlide);
            navDelay += 35;
        }

        if (MainTitleBlock != null)
        {
            var titleTrans = new TranslateTransform(0, 20);
            MainTitleBlock.RenderTransform = titleTrans;

            var titleFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1300))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 180),
                EasingFunction = easeCubicOut
            };
            var titleMoveUp = new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(1400))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 180),
                EasingFunction = easeQuint
            };

            MainTitleBlock.BeginAnimation(OpacityProperty, titleFadeIn);
            titleTrans.BeginAnimation(TranslateTransform.YProperty, titleMoveUp);
        }

        if (MainCoreBlock != null)
        {
            var coreTrans = new TranslateTransform(0, 22);
            MainCoreBlock.RenderTransform = coreTrans;

            var coreFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1350))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 320),
                EasingFunction = easeCubicOut
            };
            var coreMoveUp = new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(1450))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 320),
                EasingFunction = easeQuint
            };

            MainCoreBlock.BeginAnimation(OpacityProperty, coreFadeIn);
            coreTrans.BeginAnimation(TranslateTransform.YProperty, coreMoveUp);
        }

        if (IdleRingOuter != null)
        {
            var ringScale = new ScaleTransform(0.92, 0.92);
            IdleRingOuter.RenderTransformOrigin = new Point(0.5, 0.5);
            IdleRingOuter.RenderTransform = ringScale;
            IdleRingOuter.Opacity = 0;

            var ringFade = new DoubleAnimation(0.0, 0.5, TimeSpan.FromMilliseconds(1300))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 360),
                EasingFunction = easeCubicOut
            };
            var ringPop = new DoubleAnimation(0.92, 1.0, TimeSpan.FromMilliseconds(1400))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 360),
                EasingFunction = easeQuint
            };

            IdleRingOuter.BeginAnimation(OpacityProperty, ringFade);
            ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringPop);
            ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringPop);
        }

        if (IdleRingInner != null)
        {
            var ringScale = new ScaleTransform(0.94, 0.94);
            IdleRingInner.RenderTransformOrigin = new Point(0.5, 0.5);
            IdleRingInner.RenderTransform = ringScale;
            IdleRingInner.Opacity = 0;

            var ringFade = new DoubleAnimation(0.0, 0.2, TimeSpan.FromMilliseconds(1400))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 400),
                EasingFunction = easeCubicOut
            };
            var ringPop = new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(1500))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 400),
                EasingFunction = easeQuint
            };

            IdleRingInner.BeginAnimation(OpacityProperty, ringFade);
            ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringPop);
            ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringPop);
        }

        UIElement?[] speedElements = [DownloadLbl, UploadLbl, PingLbl, RescanBtn];
        int speedDelay = baseDelayMs + 420;
        foreach (var elem in speedElements)
        {
            if (elem == null) continue;
            elem.Opacity = 0;
            var elemTrans = new TranslateTransform(12, 0);
            elem.RenderTransform = elemTrans;

            var elemFade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(900))
            {
                BeginTime = TimeSpan.FromMilliseconds(speedDelay),
                EasingFunction = easeCubicOut
            };
            var elemSlide = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(1000))
            {
                BeginTime = TimeSpan.FromMilliseconds(speedDelay),
                EasingFunction = easeQuint
            };

            elem.BeginAnimation(OpacityProperty, elemFade);
            elemTrans.BeginAnimation(TranslateTransform.XProperty, elemSlide);
            speedDelay += 50;
        }

        if (SetupProgContainer != null)
        {
            var progTrans = new TranslateTransform(0, 18);
            SetupProgContainer.RenderTransform = progTrans;

            var progFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1300))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 480),
                EasingFunction = easeCubicOut
            };
            var progMoveUp = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(1400))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 480),
                EasingFunction = easeQuint
            };

            SetupProgContainer.BeginAnimation(OpacityProperty, progFadeIn);
            progTrans.BeginAnimation(TranslateTransform.YProperty, progMoveUp);
        }

        if (LogHeaderContainer != null)
        {
            var headTrans = new TranslateTransform(0, 14);
            LogHeaderContainer.RenderTransform = headTrans;

            var headFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1100))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 520),
                EasingFunction = easeCubicOut
            };
            var headMoveUp = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(1200))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 520),
                EasingFunction = easeQuint
            };

            LogHeaderContainer.BeginAnimation(OpacityProperty, headFadeIn);
            headTrans.BeginAnimation(TranslateTransform.YProperty, headMoveUp);
        }

        if (LogBoxClipGeom != null && LogBoxWrapper != null)
        {
            var boxTrans = new TranslateTransform(0, 14);
            LogBoxWrapper.RenderTransform = boxTrans;

            LogBoxClipGeom.BeginAnimation(RectangleGeometry.RectProperty,
                new RectAnimation(new Rect(0, 0, 1200, 0), new Rect(0, 0, 1200, LogBoxWrapper.Height), TimeSpan.FromMilliseconds(800))
                {
                    BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 560),
                    EasingFunction = easeQuint
                });
            boxTrans.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(850))
                {
                    BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 560),
                    EasingFunction = easeQuint
                });
        }

        if (AppBottomContent != null)
        {
            var footerTrans = new TranslateTransform(0, 12);
            AppBottomContent.RenderTransform = footerTrans;

            var footerFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(1100))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 550),
                EasingFunction = easeCubicOut
            };
            var footerSlideUp = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(1200))
            {
                BeginTime = TimeSpan.FromMilliseconds(baseDelayMs + 550),
                EasingFunction = easeQuint
            };

            footerFadeIn.Completed += (_, _) =>
            {
                _isEntranceAnimating = false;

                _ = Task.Run(async () =>
                {
                    await Task.Delay(120);
                    Dispatcher.Invoke(() =>
                    {
                        CheckInternetOnStart();
                        StartActiveAppsMonitor();
                    });
                });
            };

            AppBottomContent.BeginAnimation(OpacityProperty, footerFadeIn);
            footerTrans.BeginAnimation(TranslateTransform.YProperty, footerSlideUp);
        }
    }

    private static ControlTemplate CreateSimpleBtnTemplate()
    {
        var tmpl = new ControlTemplate(typeof(Button));
        var rootGrid = new FrameworkElementFactory(typeof(Grid));
        rootGrid.SetValue(Grid.ClipToBoundsProperty, true);

        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "BgBorder";
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        rootGrid.AppendChild(bd);

        var sheen = new FrameworkElementFactory(typeof(System.Windows.Shapes.Rectangle));
        sheen.Name = "Sheen";
        sheen.SetValue(UIElement.IsHitTestVisibleProperty, false);
        sheen.SetValue(UIElement.OpacityProperty, 0.0);
        sheen.SetValue(FrameworkElement.WidthProperty, 60.0);
        sheen.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        sheen.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);

        var sheenBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(NetFix.Services.ThemeService.Argb(0x00, 0xFF, 0xFF, 0xFF), 0.0),
                new GradientStop(NetFix.Services.ThemeService.Argb(0x60, 0xFF, 0xFF, 0xFF), 0.5),
                new GradientStop(NetFix.Services.ThemeService.Argb(0x00, 0xFF, 0xFF, 0xFF), 1.0)
            }
        };
        sheenBrush.Freeze();
        sheen.SetValue(System.Windows.Shapes.Shape.FillProperty, sheenBrush);

        rootGrid.AppendChild(sheen);

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        rootGrid.AppendChild(cp);

        tmpl.VisualTree = rootGrid;
        return tmpl;
    }

    private void AddOnboardLink(StackPanel p, string text, string url)
    {
        var btn = new Button
        {
            Content             = text,
            Background          = Brushes.Transparent,
            Foreground          = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6)),
            FontFamily          = new FontFamily("Segoe UI"),
            FontSize            = 12,
            BorderThickness     = new Thickness(0),
            Cursor              = Cursors.Hand,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin              = new Thickness(0, 4, 0, 0),
        };
        btn.Template = CreateTransparentBtnTemplate();
        btn.Click   += (_, _) => OpenUrl(url);
        p.Children.Add(btn);
    }

    private static ControlTemplate CreateTransparentBtnTemplate()
    {
        var tmpl = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tmpl.VisualTree = bd;
        return tmpl;
    }

    private async void UpgradeAutostartTask()
    {
        try
        {
            if (!_settings.AutostartApp || _settings.AutostartTaskUpgraded) return;
            string? exePath = await Task.Run(() => ReadAutostartTaskCommand("NetFix"));
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;
            bool ok = await Task.Run(() => CreateAutostartTaskFromXml("NetFix", exePath));
            if (!ok) return;
            _settings.AutostartTaskUpgraded = true;
            SettingsService.Save(_settings);
        }
        catch (Exception ex)
        {
            UiLog($"Автозапуск: обновление задачи не удалось: {ex.Message}");
        }
    }

    private static string? ReadAutostartTaskCommand(string taskName)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/query /tn \"{taskName}\" /xml")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            if (proc is null) return null;
            string output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(15000) || proc.ExitCode != 0) return null;
            var match = System.Text.RegularExpressions.Regex.Match(output, @"<Command>\s*""?([^<""]+?)""?\s*</Command>");
            return match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups[1].Value.Trim()) : null;
        }
        catch (Exception ex)
        {
            UiLog($"Автозапуск: задача не прочитана: {ex.Message}");
            return null;
        }
    }

    private static bool CreateAutostartTaskFromXml(string taskName, string? exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        string xmlPath = Path.Combine(Path.GetTempPath(), $"NetFix_autostart_{Guid.NewGuid():N}.xml");
        try
        {
            string user = System.Security.SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name) ?? "";
            string command = System.Security.SecurityElement.Escape(exePath) ?? "";
            string xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <Triggers>
                    <LogonTrigger>
                      <Enabled>true</Enabled>
                      <UserId>{user}</UserId>
                    </LogonTrigger>
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{user}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>false</StartWhenAvailable>
                    <Enabled>true</Enabled>
                    <Priority>7</Priority>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{command}</Command>
                      <Arguments>--autostart</Arguments>
                    </Exec>
                  </Actions>
                </Task>
                """;
            File.WriteAllText(xmlPath, xml, System.Text.Encoding.Unicode);
            using var proc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/create /tn \"{taskName}\" /xml \"{xmlPath}\" /f")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc is null) return false;
            if (!proc.WaitForExit(15000))
            {
                proc.Kill();
                return false;
            }
            UiLog($"Автозапуск: schtasks /xml вернул {proc.ExitCode}");
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            UiLog($"Автозапуск: задача из XML не создана: {ex.Message}");
            return false;
        }
        finally
        {
            try { if (File.Exists(xmlPath)) File.Delete(xmlPath); }
            catch (IOException ex) { UiLog($"Автозапуск: временный файл не удалён: {ex.Message}"); }
        }
    }

    private void SetAutostart(bool enable)
    {
        try
        {
            string taskName = "NetFix";
            string path = Environment.ProcessPath;

            if (enable)
            {
                if (!CreateAutostartTaskFromXml(taskName, path))
                {
                    var psi = new ProcessStartInfo("schtasks.exe",
                        $"/create /tn \"{taskName}\" /tr \"\\\"{path}\\\" --autostart\" /sc onlogon /rl highest /f")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc is not null && !proc.WaitForExit(15000))
                        proc.Kill();
                    else if (proc is { ExitCode: not 0 })
                        AppendLog("Не удалось включить автозапуск NetFix с Windows: Планировщик заданий вернул ошибку.", "error");
                }
            }
            else
            {
                var psi = new ProcessStartInfo("schtasks.exe",
                    $"/delete /tn \"{taskName}\" /f")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc is not null && !proc.WaitForExit(15000))
                    proc.Kill();
            }

            try
            {
                using var regKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                regKey?.DeleteValue("NetFix", false);
            }
            catch { }
        }
        catch (Exception ex)
        {
            ShowNotification("Автозапуск", $"Не удалось изменить автозапуск: {ex.Message}", isError: true);
        }
    }

    private static object CreateButtonContentWithIcon(string iconKey, string text, Brush iconBrush)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };

        var geometry = System.Windows.Application.Current.TryFindResource(iconKey) as PathGeometry;

        if (geometry == null && iconKey == "RefreshIcon")
        {
            geometry = Geometry.Parse("M21,11c-0.6,0-1,0.4-1,1c0,2.9-1.5,5.5-4,6.9c-3.8,2.2-8.7,0.9-10.9-2.9C2.9,12.2,4.2,7.3,8,5.1c3.3-1.9,7.3-1.2,9.8,1.4h-2.4c-0.6,0-1,0.4-1,1s0.4,1,1,1h4.5c0.6,0,1-0.4,1-1V3c0-0.6-0.4-1-1-1s-1,0.4-1,1v1.8C17,3,14.6,2,12,2C6.5,2,2,6.5,2,12s4.5,10,10,10c5.5,0,10-4.5,10-10C22,11.4,21.6,11,21,11z") as PathGeometry;
        }

        if (geometry == null)
        {
            return new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        }

        var path = new System.Windows.Shapes.Path
        {
            Data = geometry,
            Width = 12,
            Height = 12,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        if (iconKey == "PlayIcon" || iconKey == "RefreshIcon" || iconKey == "BoltIcon")
            path.Fill = iconBrush;
        else
            path.Stroke = iconBrush;

        if (iconKey != "PlayIcon" && iconKey != "RefreshIcon" && iconKey != "BoltIcon")
            path.StrokeThickness = 2;

        stack.Children.Add(path);
        stack.Children.Add(new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center
        });

        return stack;
    }

    private void InitNetworkMonitor()
    {
        var (rx, tx) = GetNetworkBytes();
        _lastBytesReceived = rx;
        _lastBytesSent = tx;

        DownloadLbl.Text = "-";
        UploadLbl.Text   = "-";
        PingLbl.Text     = "-";

        _netTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _netTimer.Tick += NetTimer_Tick;
        _netTimer.Start();

        _pingTimer = new DispatcherTimer { Interval = PingInterval };
        _pingTimer.Tick += async (s, e) => await UpdatePingAsync();
        _pingTimer.Start();

        this.StateChanged += (s, e) =>
        {
            if (this.WindowState == WindowState.Minimized)
            {
                StopConnectionAnalysis();
                _monitorTimer?.Stop();
                _netTimer?.Stop();
                _pingTimer?.Stop();
            }
            else
            {
                _monitorTimer?.Start();
                _netTimer?.Start();
                _pingTimer?.Start();
                if (DiagPage.Visibility == Visibility.Visible && DiagConnectionScreen.Visibility == Visibility.Visible)
                {
                    StartConnectionAnalysis();
                }
            }
        };

        RunStartupSpeedTest();
        Task.Run(async () => await UpdatePingAsync());
    }

    private static readonly HttpClient _speedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(16)
    };

    private async Task RunSpeedTestAsync()
    {
        _speedTestDone = false;
        _dlSamples.Clear();
        _ulSamples.Clear();

        Dispatcher.Invoke(() =>
        {
            DownloadLbl.Text = "-";
            UploadLbl.Text   = "-";
        });

        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var urls = Enumerable.Repeat("https://speedtest.selectel.ru/100MB", 4).ToArray();
            long totalDlBytes = 0;
            var dlCancel = new CancellationTokenSource(TimeSpan.FromSeconds(14));

            var sampleCts = new CancellationTokenSource();
            long prevBytes = 0;
            var sampleTask = Task.Run(async () =>
            {
                while (!sampleCts.Token.IsCancellationRequested)
                {
                    try { await Task.Delay(1000, sampleCts.Token); }
                    catch { break; }
                    long now = Interlocked.Read(ref totalDlBytes);
                    double instantMbps = (now - prevBytes) * 8.0 / 1_000_000.0;
                    prevBytes = now;
                    if (instantMbps > 0.1)
                    {
                        lock (_dlSamples) _dlSamples.Add(instantMbps);
                        double speed = CalcFinalSpeed(_dlSamples);
                        Dispatcher.Invoke(() => DownloadLbl.Text = $"{speed:0.0}");
                    }
                }
            });

            var dlTasks = urls.Select(async url =>
            {
                try
                {
                    _speedHttp.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
                    using var resp = await _speedHttp.GetAsync(
                        url + "?nocache=" + Guid.NewGuid(),
                        HttpCompletionOption.ResponseHeadersRead,
                        dlCancel.Token);
                    using var stream = await resp.Content.ReadAsStreamAsync(dlCancel.Token);
                    var pool = System.Buffers.ArrayPool<byte>.Shared;
                    var buf = pool.Rent(131072);
                    try
                    {
                        int read;
                        while ((read = await stream.ReadAsync(buf, 0, 131072, dlCancel.Token)) > 0)
                            Interlocked.Add(ref totalDlBytes, read);
                    }
                    finally { pool.Return(buf); }
                }
                catch (OperationCanceledException) { }
                catch { }
            }).ToArray();

            await Task.WhenAll(dlTasks);
            sampleCts.Cancel();
            try { await sampleTask; } catch { }

            sw.Stop();
            double dlSec = sw.Elapsed.TotalSeconds;
            _finalDownloadMbps = dlSec > 0
                ? totalDlBytes * 8.0 / dlSec / 1_000_000.0
                : CalcFinalSpeed(_dlSamples);
            Dispatcher.Invoke(() => DownloadLbl.Text = _finalDownloadMbps > 0
                ? $"{_finalDownloadMbps:0.0}" : "-");
        }
        catch { }

        try
        {
            sw.Restart();
            long totalUlBytes = 0;
            var ulCancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var ulSampleCts = new CancellationTokenSource();
            long prevUlBytes = 0;
            var ulSampleTask = Task.Run(async () =>
            {
                while (!ulSampleCts.Token.IsCancellationRequested)
                {
                    try { await Task.Delay(1000, ulSampleCts.Token); }
                    catch { break; }
                    long now = Interlocked.Read(ref totalUlBytes);
                    double instantMbps = (now - prevUlBytes) * 8.0 / 1_000_000.0;
                    prevUlBytes = now;
                    if (instantMbps > 0.1)
                    {
                        lock (_ulSamples) _ulSamples.Add(instantMbps);
                        double speed = CalcFinalSpeed(_ulSamples);
                        Dispatcher.Invoke(() => UploadLbl.Text = $"{speed:0.0}");
                    }
                }
            });

            var ulTasks = Enumerable.Range(0, 4).Select(async _ =>
            {
                try
                {
                    var pool = System.Buffers.ArrayPool<byte>.Shared;
                    int size = 4 * 1024 * 1024;
                    var data = pool.Rent(size);
                    try
                    {
                        Random.Shared.NextBytes(data);
                        while (!ulCancel.Token.IsCancellationRequested)
                        {
                            try
                            {
                                var content = new ByteArrayContent(data, 0, size);
                                var req = new HttpRequestMessage(HttpMethod.Post, "https://httpbin.org/post") { Content = content };
                                using var resp = await _speedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ulCancel.Token);
                                Interlocked.Add(ref totalUlBytes, size);
                            }
                            catch (OperationCanceledException) { break; }
                            catch { break; }
                        }
                    }
                    finally { pool.Return(data); }
                }
                catch { }
            }).ToArray();

            await Task.WhenAll(ulTasks);
            ulSampleCts.Cancel();
            try { await ulSampleTask; } catch { }

            sw.Stop();
            double ulSec = sw.Elapsed.TotalSeconds;
            _finalUploadMbps = ulSec > 0
                ? totalUlBytes * 8.0 / ulSec / 1_000_000.0
                : CalcFinalSpeed(_ulSamples);
        }
        catch { }

        _speedTestDone = true;
        Dispatcher.Invoke(() =>
        {
            DownloadLbl.Text = _finalDownloadMbps > 0 ? $"{_finalDownloadMbps:0.0}" : "-";
            UploadLbl.Text   = _finalUploadMbps > 0   ? $"{_finalUploadMbps:0.0}"   : "-";
        });

        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private async void NetTimer_Tick(object? sender, EventArgs e)
    {
        if (_settings.MaxPerformance)
        {
            _netTimer?.Stop();
            return;
        }

        long rx, tx;
        try
        {
            (rx, tx) = await Task.Run(GetNetworkBytes);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Замер сети пропущен: {ex.Message}");
            return;
        }
        _lastBytesReceived = rx;
        _lastBytesSent = tx;

        if (_speedTestDone)
            _netTimer.Stop();
    }

    private static (long rx, long tx) GetNetworkBytes()
    {
        long rx = 0, tx = 0;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
            if (ni.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) continue;
            if (ni.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)) continue;
            if (ni.Description.Contains("VPN", StringComparison.OrdinalIgnoreCase)) continue;

            var stats = ni.GetIPv4Statistics();
            rx += stats.BytesReceived;
            tx += stats.BytesSent;
        }
        return (rx, tx);
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        double mbps = (bytesPerSec * 8.0) / 1_000_000.0;
        return mbps >= 1 ? $"{mbps:0.0} Мбит/с" : $"{mbps * 1000:0} Кбит/с";
    }

    internal static long? LastLatencyMs { get; private set; }

    private static readonly object LatencyGate = new();
    private static Task<long?>? _latencyTask;

    internal static Task<long?> MeasureLatencyAsync()
    {
        lock (LatencyGate)
        {
            if (_latencyTask is null or { IsCompleted: true })
                _latencyTask = Task.Run(MeasureLatencyOnceAsync);
            return _latencyTask;
        }
    }

    private static async Task<long?> MeasureLatencyOnceAsync()
    {
        long? latency = await MeasureHttpLatencyAsync() ?? await MeasureIcmpLatencyAsync();
        LastLatencyMs = latency;
        return latency;
    }

    private const int IcmpAttempts = 2;
    private bool _pingRunning;

    private static async Task<long?> MeasureIcmpLatencyAsync()
    {
        using var ping = new System.Net.NetworkInformation.Ping();
        for (int i = 0; i < IcmpAttempts; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync("1.1.1.1", 2000);
                if (reply.Status == IPStatus.Success) return reply.RoundtripTime;
                await Task.Delay(200);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ICMP latency: {ex.Message}");
            }
        }
        return null;
    }

    private async Task UpdatePingAsync()
    {
        if (_pingRunning) return;
        _pingRunning = true;
        try
        {
            long? latency = await Task.Run(MeasureLatencyAsync);
            Dispatcher.Invoke(() =>
            {
                if (latency is not long value)
                {
                    PingLbl.Text = "-";
                    PingLbl.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xf0, 0xf0, 0xf0));
                    return;
                }

                PingLbl.Text = value.ToString();
                _discord.UpdatePing((int)value);
                PingLbl.Foreground = new SolidColorBrush(value < 100
                    ? NetFix.Services.ThemeService.Rgb(0xf0, 0xf0, 0xf0)
                    : NetFix.Services.ThemeService.Rgb(0xf5, 0x9e, 0x0b));
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Задержка не обновлена: {ex.Message}");
        }
        finally
        {
            _pingRunning = false;
        }
    }

    private static double CalcFinalSpeed(List<double> samples)
    {
        if (samples.Count == 0) return 0;

        var stable = samples.Count > 2 ? samples.Skip(2).ToList() : samples;
        if (stable.Count == 0) return 0;

        var sorted = stable.OrderByDescending(x => x).ToList();
        int takeCount = Math.Max(1, (int)(sorted.Count * 0.2));

        return sorted.Take(takeCount).Average();
    }

    private async void RescanBtn_Click(object sender, RoutedEventArgs e)
    {
        RescanBtn.IsEnabled = false;

        var rotateAnim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1))
        {
            RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1
        };
        var transform = new RotateTransform();
        RescanBtn.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        RescanBtn.RenderTransform = transform;
        transform.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);

        PingLbl.Text = "…";
        DownloadLbl.Text = "…";
        UploadLbl.Text = "…";

        await RunSpeedTestOnceAsync();
        await Task.Run(async () => await UpdatePingAsync());

        transform.BeginAnimation(RotateTransform.AngleProperty, null);
        RescanBtn.RenderTransform = null;
        RescanBtn.IsEnabled = true;
    }

    private int _listeningLane = -1;

    private void GameSettingsMenuBtn_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        GameMenuView.Visibility = Visibility.Collapsed;
        GameSettingsView.Visibility = Visibility.Visible;
        LoadKeyLabels();
        var wasLoaded = _settingsLoaded;
        _settingsLoaded = false;
        ComboEffectCB.IsChecked = _settings.DisableComboEffect;
        _settingsLoaded = wasLoaded;
    }

    private void LoadKeyLabels()
    {
        KeyLabelLane0.Text = _settings.KeyLane0;
        KeyLabelLane1.Text = _settings.KeyLane1;
        KeyLabelLane2.Text = _settings.KeyLane2;
        KeyLabelLane3.Text = _settings.KeyLane3;
        UpdateKeyHints();
    }

    private void UpdateKeyHints()
    {
        KeyHint0.Text = $"{_settings.KeyLane0} / ←";
        KeyHint1.Text = $"{_settings.KeyLane1} / ↓";
        KeyHint2.Text = $"{_settings.KeyLane2} / ↑";
        KeyHint3.Text = $"{_settings.KeyLane3} / →";
    }

    private void KeyBtn_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _listeningLane = int.Parse((string)((Border)sender).Tag);

        TextBlock[] labels = [KeyLabelLane0, KeyLabelLane1, KeyLabelLane2, KeyLabelLane3];
        Border[] btns = [KeyBtnLane0, KeyBtnLane1, KeyBtnLane2, KeyBtnLane3];

        for (int i = 0; i < btns.Length; i++)
        {
            btns[i].BorderThickness = new Thickness(0);
            labels[i].Text = i switch
            {
                0 => _settings.KeyLane0,
                1 => _settings.KeyLane1,
                2 => _settings.KeyLane2,
                3 => _settings.KeyLane3,
                _ => ""
            };
        }

        btns[_listeningLane].BorderThickness = new Thickness(1);
        btns[_listeningLane].BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.White);
        labels[_listeningLane].Text = "...";

        var blinkTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        bool visible = true;
        blinkTimer.Tick += (_, _) =>
        {
            if (_listeningLane < 0) { blinkTimer.Stop(); return; }
            visible = !visible;
            labels[_listeningLane].Opacity = visible ? 1.0 : 0.2;
        };
        blinkTimer.Start();

        GameSettingsView.Focus();
    }

    private void GameSettingsView_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_listeningLane < 0) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _listeningLane = -1;
            foreach (var b in new[] { KeyBtnLane0, KeyBtnLane1, KeyBtnLane2, KeyBtnLane3 }) b.BorderThickness = new Thickness(0);
            foreach (var l in new[] { KeyLabelLane0, KeyLabelLane1, KeyLabelLane2, KeyLabelLane3 }) l.Opacity = 1.0;
            return;
        }

        string keyStr = e.Key.ToString();
        if (keyStr.Length > 1 && !keyStr.StartsWith("D") && keyStr != "Space") return;
        if (keyStr.StartsWith("D") && keyStr.Length == 2) keyStr = keyStr[1..];

        string[] currentKeys = [_settings.KeyLane0, _settings.KeyLane1, _settings.KeyLane2, _settings.KeyLane3];
        int taken = Array.FindIndex(currentKeys, k => string.Equals(k, keyStr, StringComparison.OrdinalIgnoreCase));
        if (taken >= 0 && taken != _listeningLane)
        {
            string displaced = currentKeys[_listeningLane];
            switch (taken)
            {
                case 0: _settings.KeyLane0 = displaced; break;
                case 1: _settings.KeyLane1 = displaced; break;
                case 2: _settings.KeyLane2 = displaced; break;
                case 3: _settings.KeyLane3 = displaced; break;
            }
        }
        switch (_listeningLane)
        {
            case 0: _settings.KeyLane0 = keyStr; KeyLabelLane0.Text = keyStr; break;
            case 1: _settings.KeyLane1 = keyStr; KeyLabelLane1.Text = keyStr; break;
            case 2: _settings.KeyLane2 = keyStr; KeyLabelLane2.Text = keyStr; break;
            case 3: _settings.KeyLane3 = keyStr; KeyLabelLane3.Text = keyStr; break;
        }

        _listeningLane = -1;
        Border[] btns = [KeyBtnLane0, KeyBtnLane1, KeyBtnLane2, KeyBtnLane3];
        foreach (var b in btns) b.BorderThickness = new Thickness(0);

        SettingsService.Save(_settings);

        TextBlock[] labels = [KeyLabelLane0, KeyLabelLane1, KeyLabelLane2, KeyLabelLane3];
        foreach (var l in labels) l.Opacity = 1.0;

        UpdateKeyHints();
        e.Handled = true;
    }

    private void ResetKeysBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.KeyLane0 = "S";
        _settings.KeyLane1 = "D";
        _settings.KeyLane2 = "K";
        _settings.KeyLane3 = "L";
        SettingsService.Save(_settings);
        LoadKeyLabels();
    }

    private void GameStatsMenuBtn_Click(object sender, MouseButtonEventArgs e)
    {
        GameMenuView.Visibility = Visibility.Collapsed;
        GameStatsView.Visibility = Visibility.Visible;
        GameStatsView.Focus();
        PopulateStatsList();
    }

    private void StatsBackToMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        GameStatsView.Visibility = Visibility.Collapsed;
        GameMenuView.Visibility = Visibility.Visible;
    }

    private void StatsDetailBackBtn_Click(object sender, RoutedEventArgs e)
    {
        GameStatsDetailView.Visibility = Visibility.Collapsed;
        GameStatsView.Visibility = Visibility.Visible;
        GameStatsView.Focus();
    }

    private void GameStatsView_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) StatsBackToMenuBtn_Click(sender, e);
    }

    private void GameStatsDetailView_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) StatsDetailBackBtn_Click(sender, e);
    }

    private void PopulateStatsList()
    {
        StatsListPanel.Children.Clear();
        var history = _settings.TrackHistory;

        var query = history.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(_statsSearchText))
            query = query.Where(t =>
                t.TrackTitle.Contains(_statsSearchText, StringComparison.OrdinalIgnoreCase));

        query = _settings.StatsSortMode switch
        {
            "TitleAsc"        => query.OrderBy(t => t.TrackTitle),
            "LastPlayedDesc"  => query.OrderByDescending(t => t.LastPlayed),
            "LastPlayedAsc"   => query.OrderBy(t => t.LastPlayed),
            "TimesPlayedDesc" => query.OrderByDescending(t => t.TimesPlayed),
            "TimesPlayedAsc"  => query.OrderBy(t => t.TimesPlayed),
            "BestScoreDesc"   => query.OrderByDescending(t => t.BestScore),
            "BestAccuracyDesc"=> query.OrderByDescending(t => t.BestAccuracy),
            _                 => query.OrderByDescending(t => t.LastPlayed)
        };

        var filtered = query.ToList();

        if (filtered.Count == 0)
        {
            StatsEmptyState.Visibility = Visibility.Visible;
            return;
        }
        StatsEmptyState.Visibility = Visibility.Collapsed;

        foreach (var t in filtered)
        {
            var rankColor = GetRankColor(t.BestRank);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e)),
                BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x33, 0x33, 0x33)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand,
                Padding = new Thickness(16, 14, 16, 14)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var rankTb = new TextBlock
            {
                Text = t.BestRank,
                FontSize = 28,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI"),
                Foreground = new SolidColorBrush(rankColor),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                LineHeight = 28
            };
            Grid.SetColumn(rankTb, 0);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };

            var titleTb = new TextBlock
            {
                Text = t.TrackTitle,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = NetFix.Services.ThemeService.WhiteBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 4)
            };

            var subStack = new StackPanel { Orientation = Orientation.Horizontal };
            subStack.Children.Add(CreateMiniStat($"{t.BestAccuracy:F1}%", "#a855f7"));
            subStack.Children.Add(CreateSeparator());
            subStack.Children.Add(CreateMiniStat($"×{t.BestCombo}", "#3b82f6"));
            subStack.Children.Add(CreateSeparator());
            subStack.Children.Add(CreateMiniStat($"{t.TimesPlayed} игр", "#666"));

            infoStack.Children.Add(titleTb);
            infoStack.Children.Add(subStack);
            Grid.SetColumn(infoStack, 1);

            var rightStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            };

            rightStack.Children.Add(new TextBlock
            {
                Text = t.BestScore.ToString("N0"),
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = NetFix.Services.ThemeService.WhiteBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            });

            rightStack.Children.Add(new TextBlock
            {
                Text = t.LastPlayed.ToString("dd.MM.yy"),
                FontSize = 11,
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x66, 0x66, 0x66)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(rightStack, 2);

            grid.Children.Add(rankTb);
            grid.Children.Add(infoStack);
            grid.Children.Add(rightStack);
            card.Child = grid;

            card.MouseEnter += (s, _) =>
            {
                card.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x27, 0x27, 0x27));
                card.BorderBrush = new SolidColorBrush(rankColor);
            };
            card.MouseLeave += (s, _) =>
            {
                card.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e));
                card.BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x33, 0x33, 0x33));
            };

            var captured = t;
            NetFix.Services.SoundService.Wire(card, UIElement.MouseLeftButtonUpEvent);
            card.MouseLeftButtonUp += (_, _) => OpenStatsDetail(captured);

            StatsListPanel.Children.Add(card);
        }
    }

    private static TextBlock CreateMiniStat(string text, string colorHex)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = NetFix.Services.ThemeService.Brush(colorHex)
        };
    }

    private static Border CreateSeparator()
    {
        return new Border
        {
            Width = 3, Height = 3, CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x44, 0x44, 0x44)),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static Color GetRankColor(string rank) => rank switch
    {
        "S" => NetFix.Services.ThemeService.Rgb(0xFF, 0xD7, 0x00),
        "A" => NetFix.Services.ThemeService.Rgb(0x7C, 0xFC, 0x00),
        "B" => NetFix.Services.ThemeService.Rgb(0x00, 0xBF, 0xFF),
        "C" => NetFix.Services.ThemeService.Rgb(0xCC, 0xCC, 0xCC),
        "D" => NetFix.Services.ThemeService.Rgb(0xFF, 0xA5, 0x00),
        _   => NetFix.Services.ThemeService.Rgb(0xFF, 0x44, 0x44)
    };

    private void OpenStatsDetail(GameTrackStats t)
    {
        GameStatsView.Visibility = Visibility.Collapsed;
        GameStatsDetailView.Visibility = Visibility.Visible;
        GameStatsDetailView.Focus();

        RenderGameStatsDetail(t);
        StatsDetailTitle.Text = t.TrackTitle;
        StatsDetailPlays.Text = $"{t.TimesPlayed} ЗАПУСКОВ";
        StatsDetailDates.Text = $"Первая: {t.FirstPlayed:dd.MM.yyyy} · Последняя: {t.LastPlayed:dd.MM.yyyy}";

        StatsDetailPanel.Children.Clear();

        double lifeAcc = t.TotalNotes > 0 ? t.TotalHits * 100.0 / t.TotalNotes : 0;
        double hitRate = (t.TotalHits + t.TotalMisses) > 0
            ? t.TotalHits * 100.0 / (t.TotalHits + t.TotalMisses) : 0;

        AddSectionHeader("ЛИЧНЫЕ РЕКОРДЫ");

        var recordsGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        recordsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recordsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recordsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        recordsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddRecordCard(recordsGrid, 0, 0, "ЛУЧШИЙ РАНГ", t.BestRank, GetRankColor(t.BestRank));
        AddRecordCard(recordsGrid, 0, 1, "МАКС. ТОЧНОСТЬ", $"{t.BestAccuracy:F2}%", NetFix.Services.ThemeService.Rgb(0xa8, 0x55, 0xf7));
        AddRecordCard(recordsGrid, 1, 0, "ЛУЧШЕЕ КОМБО", $"×{t.BestCombo}", NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6));
        AddRecordCard(recordsGrid, 1, 1, "РЕКОРД ОЧКОВ", t.BestScore.ToString("N0"), NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0xff));

        StatsDetailPanel.Children.Add(recordsGrid);

        AddSectionHeader("ЗА ВСЕ ВРЕМЯ");

        AddDetailRow("Всего нажатий", t.TotalKeyPresses.ToString("N0"));
        AddDetailRow("Попаданий", $"{t.TotalHits:N0}", $"{hitRate:F1}% эффективность");
        AddDetailRow("Промахов", $"{t.TotalMisses:N0}", t.TotalMisses > 0 ? "#ef4444" : "#666");
        AddDetailRow("Lifetime Accuracy", $"{lifeAcc:F2}%", "отношение попаданий к нотам");

        AddSectionHeader("ПРОЧЕЕ");
        AddDetailRow("Худшая точность", $"{t.WorstAccuracy:F1}%", "#666");
        AddDetailRow("Мин. очки", t.MinScore == int.MaxValue ? "-" : t.MinScore.ToString("N0"), "#666");
    }

    private void AddSectionHeader(string text)
    {
        StatsDetailPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x66, 0x66, 0x66)),
            Margin = new Thickness(2, 8, 0, 8)
        });
    }

    private void AddRecordCard(Grid parent, int row, int col, string label, string value, Color accent)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1e, 0x1e, 0x1e)),
            BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x33, 0x33, 0x33)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(col == 0 ? 0 : 4, row == 0 ? 0 : 4, col == 1 ? 0 : 4, row == 1 ? 0 : 4)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88)),
            Margin = new Thickness(0, 0, 0, 4)
        });
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(accent)
        });

        card.Child = stack;
        Grid.SetRow(card, row);
        Grid.SetColumn(card, col);
        parent.Children.Add(card);
    }

    private void AddDetailRow(string label, string value, string? subOrColor = null)
    {
        bool isColor = subOrColor?.StartsWith("#") == true;

        var row = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1a, 0x1a, 0x1a)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 4)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftStack = new StackPanel();
        leftStack.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xaa, 0xaa, 0xaa)) });

        if (!isColor && subOrColor != null)
        {
            leftStack.Children.Add(new TextBlock
            {
                Text = subOrColor,
                FontSize = 10,
                Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x55, 0x55, 0x55))
            });
        }

        var valTb = new TextBlock
        {
            Text = value,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = isColor
                ? NetFix.Services.ThemeService.Brush(subOrColor!)
                : NetFix.Services.ThemeService.WhiteBrush
        };

        Grid.SetColumn(leftStack, 0);
        Grid.SetColumn(valTb, 1);
        grid.Children.Add(leftStack);
        grid.Children.Add(valTb);
        row.Child = grid;

        StatsDetailPanel.Children.Add(row);
    }

    private void SpawnDoubleStrikeEffect(Color comboColor)
    {
        double canvasW = GamePlayView.ActualWidth > 0 ? GamePlayView.ActualWidth : 800;
        double canvasH = GamePlayView.ActualHeight > 0 ? GamePlayView.ActualHeight : 500;
        double hitY = canvasH - 70;
        var rng = new Random();

        Color brightColor = Color.FromRgb(
            (byte)Math.Min(255, comboColor.R + 80),
            (byte)Math.Min(255, comboColor.G + 80),
            (byte)Math.Min(255, comboColor.B + 80));

        Color[] palette = [comboColor, brightColor, NetFix.Services.ThemeService.IsLight ? brightColor : NetFix.Services.ThemeService.Rgb(0xff, 0xff, 0xff)];

        var overlay = new Canvas
        {
            Width = canvasW, Height = canvasH,
            IsHitTestVisible = false,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 52)
        };
        overlay.Height = Math.Max(0, canvasH - 52);
        GamePlayView.Children.Add(overlay);

        var flash = new System.Windows.Shapes.Rectangle
        {
            Width = canvasW, Height = canvasH,
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush(
                Color.FromArgb(90, comboColor.R, comboColor.G, comboColor.B),
                Color.FromArgb(0, comboColor.R, comboColor.G, comboColor.B),
                90)
        };
        overlay.Children.Add(flash);
        var flashIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120));
        var flashOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(2000))
            { BeginTime = TimeSpan.FromMilliseconds(120) };
        flashOut.Completed += (_, _) => overlay.Children.Remove(flash);
        flash.BeginAnimation(UIElement.OpacityProperty, flashIn);
        flash.BeginAnimation(UIElement.OpacityProperty, flashOut);

        foreach (bool fromLeft in new[] { true, false })
        {
            var wave = new Ellipse
            {
                Width = 200, Height = 200,
                Stroke = new SolidColorBrush(Color.FromArgb(200, comboColor.R, comboColor.G, comboColor.B)),
                StrokeThickness = 3,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.3, 0.3)
            };
            double startX = fromLeft ? 0 : canvasW - 200;
            Canvas.SetLeft(wave, startX);
            Canvas.SetTop(wave, hitY - 100);
            overlay.Children.Add(wave);

            var sc = (ScaleTransform)wave.RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.3, 3.0, TimeSpan.FromMilliseconds(900))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            sc.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.3, 3.0, TimeSpan.FromMilliseconds(900))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            var waveAnim = new DoubleAnimationUsingKeyFrames();
            waveAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            waveAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
            waveAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
            waveAnim.Completed += (_, _) => overlay.Children.Remove(wave);
            wave.BeginAnimation(UIElement.OpacityProperty, waveAnim);
        }

        for (int p = 0; p < 10; p++)
            SpawnDoubleStrikeParticle(overlay, canvasW, hitY, rng, palette);

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            for (int p = 0; p < 10; p++)
                SpawnDoubleStrikeParticle(overlay, canvasW, hitY, rng, palette);
        };
        t.Start();

        var cleanup = new DoubleAnimation(1, 1, TimeSpan.FromMilliseconds(2800));
        cleanup.Completed += (_, _) => GamePlayView.Children.Remove(overlay);
        overlay.BeginAnimation(UIElement.OpacityProperty, cleanup);
    }

    private void SpawnDoubleStrikeParticle(System.Windows.Controls.Canvas overlay, double canvasW, double hitY, Random rng, Color[] palette)
    {
        double angle = rng.NextDouble() * 360;
        double rad = angle * Math.PI / 180.0;
        double dist = 60 + rng.Next(30, 120);
        double size = rng.Next(4, 11);
        double startX = canvasW * 0.2 + rng.NextDouble() * canvasW * 0.6;

        var particle = new System.Windows.Shapes.Ellipse
        {
            Width = size, Height = size,
            Fill = new System.Windows.Media.SolidColorBrush(palette[rng.Next(palette.Length)]),
            IsHitTestVisible = false,
            RenderTransform = new TranslateTransform()
        };
        System.Windows.Controls.Canvas.SetLeft(particle, startX);
        System.Windows.Controls.Canvas.SetTop(particle, hitY);
        overlay.Children.Add(particle);

        int dur = 900 + rng.Next(0, 400);
        var tt = (TranslateTransform)particle.RenderTransform;
        tt.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, Math.Cos(rad) * dist, TimeSpan.FromMilliseconds(dur))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        tt.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, Math.Sin(rad) * dist - 40, TimeSpan.FromMilliseconds(dur))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        var fadeAnim = new DoubleAnimationUsingKeyFrames();
        fadeAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fadeAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(dur))));
        fadeAnim.Completed += (_, _) => overlay.Children.Remove(particle);
        particle.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
    }

    private void DnsMenuBtn_Click(object s, RoutedEventArgs e)
    {
        HeaderMainView.Visibility = Visibility.Collapsed;
        HeaderDnsView.Visibility = Visibility.Visible;

        LoadDnsServers();
        OnDnsViewOpened();

        var slideOut = CreateServicesViewSlide(0, -ServicesPanelWidth);
        var slideIn = CreateServicesViewSlide(ServicesPanelWidth, 0);

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, slideOut);
        DnsViewTrans.BeginAnimation(TranslateTransform.XProperty, slideIn);
    }

    private string? _cachedRemoteHostsContent;
    private GameFilterMode? _savedGameFilterMode;
    private IPSetMode? _savedIPSetMode;
    private string? _savedYoutubeWsMode;

    private string GetZapretDirectoryPath()
    {
        if (!string.IsNullOrEmpty(_settings.ZapretPath))
        {
            if (File.Exists(_settings.ZapretPath))
                return System.IO.Path.GetDirectoryName(_settings.ZapretPath) ?? ZapretPaths.ActiveRoot;
            if (Directory.Exists(_settings.ZapretPath))
                return _settings.ZapretPath;
        }
        return ZapretPaths.ActiveRoot;
    }

    private static readonly SolidColorBrush ExtraStatusMutedBrush = CreateFrozenBrush(0xa1, 0xa1, 0xaa);
    private static readonly SolidColorBrush ExtraStatusActiveBrush = CreateFrozenBrush(0xf4, 0xf4, 0xf5);
    private static readonly SolidColorBrush ExtraStatusWarnBrush = CreateFrozenBrush(0xea, 0xb3, 0x08);
    private static readonly SolidColorBrush ExtraStatusUpdateBrush = CreateFrozenBrush(0xfb, 0x92, 0x3c);

    private static readonly System.Globalization.CultureInfo RuCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");

    private static void MoveSegmentThumb(Border thumb, TranslateTransform shift, int index)
    {
        bool animate = thumb.Tag is int previous && previous != index && thumb.ActualWidth > 0;
        thumb.Tag = index;
        double target = index * thumb.ActualWidth;
        if (!animate)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = target;
            return;
        }

        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.32)), new KeySpline(0.32, 0.72, 0, 1)));
        shift.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    private static void HideSegmentHover(Button btn)
    {
        if (btn.Template?.FindName("HoverLayer", btn) is not UIElement hover) return;
        hover.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.06)));

        void ReleaseHover(object sender, MouseEventArgs e)
        {
            btn.MouseLeave -= ReleaseHover;
            hover.BeginAnimation(OpacityProperty, null);
        }

        btn.MouseLeave += ReleaseHover;
    }

    private void SegmentThumb_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Border thumb || thumb.RenderTransform is not TranslateTransform shift) return;

        Grid labels = thumb == GfSegmentThumb ? GfSegmentLabels
            : thumb == ConnModeThumb ? ConnModeLabels
            : thumb == FixModeSegmentThumb ? FixModeSegmentLabels
            : thumb == JournalSegmentThumb ? JournalSegmentLabels
            : thumb == YoutubeWsThumb ? YoutubeWsLabels
            : thumb == BackgroundSegmentThumb ? BackgroundSegmentLabels
            : IpsetSegmentLabels;
        labels.Clip = new RectangleGeometry(new Rect(0, 0, thumb.ActualWidth, thumb.ActualHeight),
            thumb.CornerRadius.TopLeft, thumb.CornerRadius.TopLeft) { Transform = shift };

        if (thumb.Tag is not int index) return;
        shift.BeginAnimation(TranslateTransform.XProperty, null);
        shift.X = index * thumb.ActualWidth;
    }

    private void UpdateGameFilterUi(GameFilterMode mode)
    {
        MoveSegmentThumb(GfSegmentThumb, GfSegmentThumbShift, mode switch
        {
            GameFilterMode.TcpOnly => 1,
            GameFilterMode.UdpOnly => 2,
            GameFilterMode.All => 3,
            _ => 0
        });

        GameFilterStatusText.Text = mode switch
        {
            GameFilterMode.All => "TCP и UDP",
            GameFilterMode.TcpOnly => "только TCP",
            GameFilterMode.UdpOnly => "только UDP",
            _ => "выключен"
        };
        GameFilterStatusText.Foreground = mode == GameFilterMode.Disabled ? ExtraStatusMutedBrush : ExtraStatusActiveBrush;
    }

    private void UpdateIPSetUi(IPSetMode mode, int lineCount)
    {
        MoveSegmentThumb(IpsetSegmentThumb, IpsetSegmentThumbShift, mode switch
        {
            IPSetMode.Loaded => 1,
            IPSetMode.Any => 2,
            _ => 0
        });

        IPSetStatusText.Text = mode switch
        {
            IPSetMode.Loaded => lineCount > 0 ? $"по списку · {lineCount.ToString("N0", RuCulture)}" : "по списку",
            IPSetMode.Any => "все IP",
            _ => "выключен"
        };
        IPSetStatusText.Foreground = mode == IPSetMode.None ? ExtraStatusMutedBrush : ExtraStatusActiveBrush;
    }

    private void SetHostsStatus(string text, Brush brush)
    {
        ExtraHostsStatusText.Text = text;
        ExtraHostsStatusText.Foreground = brush;
        SetUpdatePillFilled(ExtraUpdateHostsBtn, ReferenceEquals(brush, ExtraStatusUpdateBrush));
    }

    private void SetUpdatePillFilled(Button button, bool filled) =>
        button.Style = (Style)FindResource(filled ? "PillButton" : "OutlinePillButton");

    private async Task LoadExtraFeaturesStateAsync()
    {
        var zapretDir = GetZapretDirectoryPath();

        LoadYoutubeWsState(zapretDir);

        var gfMode = ZapretOptionsService.GetGameFilterMode(zapretDir);
        UpdateGameFilterUi(gfMode);

        var ipsetMode = ZapretOptionsService.GetIPSetMode(zapretDir, out int lineCount);
        UpdateIPSetUi(ipsetMode, lineCount);

        if (ExtraRestartNoticeBorder.Visibility != Visibility.Visible || ExtraRestartNoticeBorder.Tag is "closing")
        {
            _savedGameFilterMode = null;
            _savedIPSetMode = null;
            _savedYoutubeWsMode = null;
        }

        var ipsetFile = System.IO.Path.Combine(zapretDir, "lists", "ipset-all.txt");
        if (File.Exists(ipsetFile))
        {
            var fi = new FileInfo(ipsetFile);
            var kb = fi.Length / 1024.0;
            IPSetDetailsText.Text = $"{lineCount.ToString("N0", RuCulture)} записей · {fi.LastWriteTime:dd.MM.yyyy}";
        }
        else
        {
            IPSetDetailsText.Text = "Файла нет, нажмите «Обновить»";
        }
        SetUpdatePillFilled(UpdateIPSetBtn, !File.Exists(ipsetFile));

        SetHostsStatus("Проверяю…", ExtraStatusMutedBrush);

        var (needsUpdate, remoteContent, statusMsg) = await ZapretOptionsService.CheckHostsStatusAsync();
        _cachedRemoteHostsContent = remoteContent;

        if (needsUpdate)
        {
            SetHostsStatus("Есть обновление", ExtraStatusUpdateBrush);
        }
        else
        {
            SetHostsStatus("Актуален", ExtraStatusMutedBrush);
        }
    }

    private void ExtraFeaturesBtn_Click(object s, RoutedEventArgs e)
    {
        HeaderMainView.Visibility = Visibility.Collapsed;
        HeaderExtraFeaturesView.Visibility = Visibility.Visible;

        _ = LoadExtraFeaturesStateAsync();

        var slideOut = CreateServicesViewSlide(0, -ServicesPanelWidth);
        var slideIn = CreateServicesViewSlide(ServicesPanelWidth, 0);

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, slideOut);
        ExtraFeaturesViewTrans.BeginAnimation(TranslateTransform.XProperty, slideIn);
    }

    private void GfMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        HideSegmentHover(btn);

        var zapretDir = GetZapretDirectoryPath();
        var currentGfMode = ZapretOptionsService.GetGameFilterMode(zapretDir);

        var mode = tag switch
        {
            "All" => GameFilterMode.All,
            "TcpOnly" => GameFilterMode.TcpOnly,
            "UdpOnly" => GameFilterMode.UdpOnly,
            _ => GameFilterMode.Disabled
        };

        if (mode == currentGfMode) return;

        CaptureExtraStateBeforeChange(zapretDir);
        ZapretOptionsService.SetGameFilterMode(zapretDir, mode);
        UpdateGameFilterUi(mode);
        RefreshExtraRestartNotice(zapretDir);
    }

    private async void IpsetMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        HideSegmentHover(btn);

        var zapretDir = GetZapretDirectoryPath();
        var currentIpsetMode = ZapretOptionsService.GetIPSetMode(zapretDir, out _);

        var mode = tag switch
        {
            "Loaded" => IPSetMode.Loaded,
            "Any" => IPSetMode.Any,
            _ => IPSetMode.None
        };

        if (mode == currentIpsetMode) return;

        CaptureExtraStateBeforeChange(zapretDir);

        btn.IsEnabled = false;
        try
        {
            await ZapretOptionsService.SetIPSetModeAsync(zapretDir, mode);
            var newMode = ZapretOptionsService.GetIPSetMode(zapretDir, out int lineCount);
            UpdateIPSetUi(newMode, lineCount);

            var ipsetFile = System.IO.Path.Combine(zapretDir, "lists", "ipset-all.txt");
            if (File.Exists(ipsetFile))
            {
                var fi = new FileInfo(ipsetFile);
                var kb = fi.Length / 1024.0;
                IPSetDetailsText.Text = $"{lineCount.ToString("N0", RuCulture)} записей · {fi.LastWriteTime:dd.MM.yyyy}";
            }

            RefreshExtraRestartNotice(zapretDir);
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private async void UpdateIPSetBtn_Click(object sender, RoutedEventArgs e)
    {
        var zapretDir = GetZapretDirectoryPath();

        CaptureExtraStateBeforeChange(zapretDir);

        UpdateIPSetBtn.IsEnabled = false;
        UpdateIPSetProgress.Visibility = Visibility.Visible;

        try
        {
            bool ok = await ZapretOptionsService.DownloadLatestIPSetAsync(zapretDir);
            if (ok)
            {
                var mode = ZapretOptionsService.GetIPSetMode(zapretDir, out int lineCount);
                UpdateIPSetUi(mode, lineCount);

                var ipsetFile = System.IO.Path.Combine(zapretDir, "lists", "ipset-all.txt");
                if (File.Exists(ipsetFile))
                {
                    var fi = new FileInfo(ipsetFile);
                    var kb = fi.Length / 1024.0;
                    IPSetDetailsText.Text = $"Обновлено · {lineCount.ToString("N0", RuCulture)} записей";
                }
                SetUpdatePillFilled(UpdateIPSetBtn, !File.Exists(ipsetFile));

                var st = DiagnosticsEngine.CheckAppStatus();
                if (st.ZapretRunning)
                {
                    SmoothToggle(ExtraRestartNoticeBorder, true);
                }
            }
            else
            {
                IPSetDetailsText.Text = "Не удалось загрузить с GitHub";
            }
        }
        finally
        {
            UpdateIPSetProgress.Visibility = Visibility.Collapsed;
            UpdateIPSetBtn.IsEnabled = true;
        }
    }

    private async void UpdateHostsBtn_Click(object sender, RoutedEventArgs e)
    {
        ExtraUpdateHostsBtn.IsEnabled = false;
        ExtraUpdateHostsProgress.Visibility = Visibility.Visible;

        try
        {
            string content = _cachedRemoteHostsContent ?? "";
            if (string.IsNullOrWhiteSpace(content))
            {
                var check = await ZapretOptionsService.CheckHostsStatusAsync();
                content = check.remoteContent;
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                SetHostsStatus("Не удалось загрузить", ExtraStatusWarnBrush);
                return;
            }

            var (ok, error) = await ZapretOptionsService.ApplyHostsUpdateAsync(content);
            if (ok)
            {
                SetHostsStatus("Актуален", ExtraStatusMutedBrush);
            }
            else
            {
                SetHostsStatus("Не удалось записать", ExtraStatusWarnBrush);
            }
        }
        finally
        {
            ExtraUpdateHostsProgress.Visibility = Visibility.Collapsed;
            ExtraUpdateHostsBtn.IsEnabled = true;
        }
    }

    private async void ExtraRestartServiceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseWhileServiceSwitching() || RefuseWhileBypassBusy()) return;
        ExtraRestartServiceBtn.IsEnabled = false;
        ExtraRestartServiceBtn.Content = "Перезапускаю…";

        try
        {
            await ZapretServiceController.StopAsync();
            await Task.Delay(500);

            var cache = ZapretConfigService.LoadCache();
            if (cache is null || string.IsNullOrEmpty(cache.CurrentConfig) || string.IsNullOrEmpty(_settings.ZapretPath))
            {
                AppendLog("Стратегия Zapret не выбрана. Выберите её: «Сервисы» → «Стратегия».", "warn");
                return;
            }

            bool started = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, cache.CurrentConfig);
            await Task.Delay(1500);
            UpdateActiveApps();
            if (!started)
            {
                AppendLog($"Zapret не перезапустился: {ZapretConfigService.LastApplyError ?? "причина в журнале работы"}", "error");
                return;
            }

            _savedGameFilterMode = null;
            _savedIPSetMode = null;
            _savedYoutubeWsMode = null;
            SmoothToggle(ExtraRestartNoticeBorder, false);
        }
        catch (Exception ex)
        {
            AppendLog($"Перезапуск Zapret не удался: {ex.Message}", "error");
        }
        finally
        {
            ExtraRestartServiceBtn.IsEnabled = true;
            ExtraRestartServiceBtn.Content = "Перезапустить";
        }
    }

    private async void ExtraRestartCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        ExtraRestartCancelBtn.IsEnabled = false;
        try
        {
            var zapretDir = GetZapretDirectoryPath();

            if (_savedYoutubeWsMode is not null)
            {
                ZapretYoutubeWs.SetMode(zapretDir, _savedYoutubeWsMode);
                UpdateYoutubeWsUi(_savedYoutubeWsMode);
            }

            if (_savedGameFilterMode.HasValue)
            {
                ZapretOptionsService.SetGameFilterMode(zapretDir, _savedGameFilterMode.Value);
                UpdateGameFilterUi(_savedGameFilterMode.Value);
            }

            if (_savedIPSetMode.HasValue)
            {
                await ZapretOptionsService.SetIPSetModeAsync(zapretDir, _savedIPSetMode.Value);
                var currentMode = ZapretOptionsService.GetIPSetMode(zapretDir, out int lineCount);
                UpdateIPSetUi(currentMode, lineCount);

                var ipsetFile = System.IO.Path.Combine(zapretDir, "lists", "ipset-all.txt");
                if (File.Exists(ipsetFile))
                {
                    var fi = new FileInfo(ipsetFile);
                    var kb = fi.Length / 1024.0;
                    IPSetDetailsText.Text = $"{lineCount.ToString("N0", RuCulture)} записей · {fi.LastWriteTime:dd.MM.yyyy}";
                }
            }

            _savedGameFilterMode = null;
            _savedIPSetMode = null;
            _savedYoutubeWsMode = null;
            SmoothToggle(ExtraRestartNoticeBorder, false);
        }
        finally
        {
            ExtraRestartCancelBtn.IsEnabled = true;
        }
    }

    private void ExtraFeaturesBackBtn_Click(object s, RoutedEventArgs e)
    {
        HeaderExtraFeaturesView.Visibility = Visibility.Collapsed;
        HeaderMainView.Visibility = Visibility.Visible;

        var slideIn = CreateServicesViewSlide(-ServicesPanelWidth, 0);
        var slideOut = CreateServicesViewSlide(0, ServicesPanelWidth);

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, slideIn);
        ExtraFeaturesViewTrans.BeginAnimation(TranslateTransform.XProperty, slideOut);
    }

    private void DnsBackBtn_Click(object s, RoutedEventArgs e)
    {
        ResetDnsTransientState();
        HeaderDnsView.Visibility = Visibility.Collapsed;
        HeaderMainView.Visibility = Visibility.Visible;

        var slideIn = CreateServicesViewSlide(-ServicesPanelWidth, 0);
        var slideOut = CreateServicesViewSlide(0, ServicesPanelWidth);

        MainViewTrans.BeginAnimation(TranslateTransform.XProperty, slideIn);
        DnsViewTrans.BeginAnimation(TranslateTransform.XProperty, slideOut);
    }

    private static NetworkInterface? GetActivePhysicalInterface() => DnsManagerService.GetActivePhysicalInterface();

    private static List<string> GetCurrentDnsAddresses() => DnsManagerService.GetCurrentDnsAddresses();

    internal void RefreshDnsServersList() => LoadDnsServers();

    private void ShowAddCustomDnsDialog()
    {
        var nameField = CreateDialogField("Название", "например: Мой AdGuard DNS", false, out var nameBox);
        var primaryField = CreateDialogField("Основной DNS", "IPv4 или IPv6", true, out var primaryBox);
        var secondaryField = CreateDialogField("Дополнительный DNS", "необязательно", true, out var secondaryBox);
        var dohField = CreateDialogField("DoH-адрес", "необязательно: https://…/dns-query", true, out var dohBox);
        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
            Visibility = Visibility.Collapsed
        };
        dohField.Margin = new Thickness(0);
        var fields = new StackPanel { Children = { nameField, primaryField, secondaryField, dohField, errorText } };

        bool Fail(string message, TextBox target)
        {
            errorText.Text = message;
            errorText.Visibility = Visibility.Visible;
            target.Focus();
            return false;
        }

        bool Validate()
        {
            string name = nameBox.Text.Trim();
            string primary = primaryBox.Text.Trim();
            string secondary = secondaryBox.Text.Trim();
            string doh = dohBox.Text.Trim();
            if (name.Length == 0) return Fail("Введите название.", nameBox);
            if (!DnsCatalogService.IsIpAddress(primary)) return Fail("Основной адрес должен быть корректным IP.", primaryBox);
            if (secondary.Length > 0 && !DnsCatalogService.IsIpAddress(secondary)) return Fail("Дополнительный адрес должен быть корректным IP.", secondaryBox);
            if (doh.Length > 0 && !DnsCatalogService.IsValidDohTemplate(doh)) return Fail("DoH-адрес должен выглядеть как https://имя/путь, без пробелов и кавычек.", dohBox);
            if (DnsManagerService.PredefinedDnsServers.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
                _settings.CustomDnsServers.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return Fail("Сервер с таким названием уже есть.", nameBox);
            return true;
        }

        ShowDialogCard(
            "Добавить свой DNS",
            "Укажите параметры собственного или корпоративного DNS-сервера.",
            "LucideGlobe",
            DialogTone.Normal,
            "Добавить",
            () =>
            {
                string name = nameBox.Text.Trim();
                _settings.CustomDnsServers.Add(new CustomDnsEntry
                {
                    Name = name,
                    Primary = primaryBox.Text.Trim(),
                    Secondary = secondaryBox.Text.Trim(),
                    DohTemplate = dohBox.Text.Trim()
                });
                SettingsService.Save(_settings);
                LoadDnsServers();
                ShowNotification("DNS добавлен", $"Сервер «{name}» добавлен в список.", false);
            },
            extra: fields,
            canClose: Validate);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => nameBox.Focus()));
    }

    private void ShowDeleteCustomDnsConfirmDialog(DnsServerInfo dns)
    {
        ShowDialogCard(
            "Удалить DNS-сервер?",
            $"Сервер «{dns.Name}» ({dns.Primary}) будет удалён из списка.",
            "LucideTriangleAlert",
            DialogTone.Error,
            "Удалить",
            () =>
            {
                _settings.CustomDnsServers.RemoveAll(x => x.Name == dns.Name && x.Primary == dns.Primary);
                SettingsService.Save(_settings);
                LoadDnsServers();
                ShowNotification("DNS удалён", $"Сервер «{dns.Name}» удалён из списка.", false);
            });
    }

    private record DnsResolveResult(bool Success, string Output, long ElapsedMs, List<string> Ips);

    private static async Task<DnsResolveResult> PerformDnsResolveAsync(string dnsIp, string domain, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var localIp = GetPhysicalAdapterIP();
            var localEp = localIp is not null ? new IPEndPoint(localIp, 0) : new IPEndPoint(IPAddress.Any, 0);

            using var udp = new UdpClient(localEp);
            udp.Client.SendTimeout = 2500;
            udp.Client.ReceiveTimeout = 2500;

            var txId = (ushort)Random.Shared.Next(0, 65536);
            var query = BuildDnsQuery(domain, txId);
            var serverEp = new IPEndPoint(IPAddress.Parse(dnsIp), 53);

            await udp.SendAsync(query, serverEp, token);

            var receiveTask = udp.ReceiveAsync(token);
            var result = await receiveTask.AsTask().WaitAsync(TimeSpan.FromSeconds(2.5), token);

            var ips = ParseDnsResponse(result.Buffer);
            sw.Stop();

            if (ips.Count == 0)
            {
                return new DnsResolveResult(false, "DNS-сервер вернул пустой ответ или не содержит записей типа A.", sw.ElapsedMilliseconds, []);
            }

            return new DnsResolveResult(true, string.Join("\n", ips), sw.ElapsedMilliseconds, ips);
        }
        catch (OperationCanceledException)
        {
            return new DnsResolveResult(false, "Время ожидания запроса (2.5 сек) истекло.", sw.ElapsedMilliseconds, []);
        }
        catch (Exception ex)
        {
            return new DnsResolveResult(false, $"Ошибка DNS: {ex.Message}", sw.ElapsedMilliseconds, []);
        }
    }

    private static IPAddress? GetPhysicalAdapterIP()
    {
        try
        {
            var activeInterface = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) &&
                    ni.GetIPProperties().GatewayAddresses.Any());

            if (activeInterface is not null)
            {
                var ipProp = activeInterface.GetIPProperties();
                var ipv4 = ipProp.UnicastAddresses
                    .FirstOrDefault(ua => ua.Address.AddressFamily == AddressFamily.InterNetwork);
                if (ipv4 is not null)
                {
                    return ipv4.Address;
                }
            }
        }
        catch { }
        return null;
    }

    private static byte[] BuildDnsQuery(string domain, ushort txId)
    {
        var buf = new List<byte>
        {
            (byte)(txId >> 8), (byte)(txId & 0xff),
            0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        };
        foreach (var part in domain.Split('.'))
        {
            buf.Add((byte)part.Length);
            buf.AddRange(Encoding.ASCII.GetBytes(part));
        }
        buf.Add(0);
        buf.AddRange([0x00, 0x01, 0x00, 0x01]);
        return [.. buf];
    }

    private static List<string> ParseDnsResponse(byte[] data)
    {
        var ips = new List<string>();
        try
        {
            int ancount = (data[6] << 8) | data[7];
            if (ancount == 0) return ips;
            int i = 12;
            while (i < data.Length && data[i] != 0) i += data[i] + 1;
            i += 5;
            for (int a = 0; a < ancount && i + 10 < data.Length; a++)
            {
                if ((data[i] & 0xc0) == 0xc0)
                {
                    i += 2;
                }
                else
                {
                    while (i < data.Length && data[i] != 0) i += data[i] + 1;
                    i++;
                }
                int rtype = (data[i] << 8) | data[i + 1];
                int rdlen = (data[i + 8] << 8) | data[i + 9];
                i += 10;
                if (rtype == 1 && rdlen == 4 && i + 4 <= data.Length)
                    ips.Add($"{data[i]}.{data[i+1]}.{data[i+2]}.{data[i+3]}");
                i += rdlen;
            }
        }
        catch { }
        return ips;
    }

    private record ServiceTestResult(bool Success, string Details);

    private static async Task<ServiceTestResult> TestServiceAccessAsync(string serviceName, string domain, string dnsIp, CancellationToken token)
    {
        var resolveResult = await PerformDnsResolveAsync(dnsIp, domain, token);
        if (!resolveResult.Success)
        {
            return new ServiceTestResult(false, $"Не удалось разрешить домен {domain}: {resolveResult.Output}");
        }

        if (resolveResult.Ips.Count == 0)
        {
            return new ServiceTestResult(false, $"В ответе DNS для {domain} не найдено IP-адресов.");
        }

        string firstIp = resolveResult.Ips[0];
        string ipListStr = string.Join(", ", resolveResult.Ips);

        try
        {
            var localIp = GetPhysicalAdapterIP();
            var localEp = localIp is not null ? new IPEndPoint(localIp, 0) : new IPEndPoint(IPAddress.Any, 0);

            using var tcp = new TcpClient(localEp);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(2.5));

            await tcp.ConnectAsync(firstIp, 443, cts.Token);
            return new ServiceTestResult(true, $"Успешно! {domain} -> [{ipListStr}]. Подключение к {firstIp}:443 установлено.");
        }
        catch (OperationCanceledException)
        {
            return new ServiceTestResult(false, $"Таймаут подключения (2.5 сек) к {firstIp}:443 ({domain}). IP: [{ipListStr}].");
        }
        catch (Exception ex)
        {
            return new ServiceTestResult(false, $"Ошибка подключения к {firstIp}:443 ({domain}): {ex.Message}. IP: [{ipListStr}].");
        }
    }

    private void ShowResetAllDnsConfirmDialog()
    {
        ShowDialogCard(
            "Сбросить настройки DNS?",
            "Все сетевые адаптеры вернутся на автоматическое получение DNS (DHCP), системный кэш DNS очистится, настройки DoH удалятся.",
            "LucideTriangleAlert",
            DialogTone.Warning,
            "Сбросить",
            async () =>
            {
                AppendLog("Сбрасываю настройки DNS…", "info");
                bool ok = await ApplyFullDnsResetAsync();
                if (!ok) return;
                LoadDnsServers();
                ShowFullDnsResetSuccessNotification();
            });
    }

    private async Task<bool> ApplyFullDnsResetAsync()
    {
        try
        {
            string psCommand =
                "Get-NetIPInterface -AddressFamily IPv4 | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -ResetServerAddresses -ErrorAction SilentlyContinue }; " +
                "Get-ChildItem 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Dnscache\\InterfaceSpecificParameters' -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item -Path \"$($_.PsPath)\\DohInterfaceSettings\" -Recurse -Force -ErrorAction SilentlyContinue }; " +
                "Get-DnsClientDohServerAddress -ErrorAction SilentlyContinue | Remove-DnsClientDohServerAddress -ErrorAction SilentlyContinue; " +
                "Clear-DnsClientCache";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{psCommand}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process is not null)
            {
                var stdErrTask = process.StandardError.ReadToEndAsync();
                var stdOutTask = process.StandardOutput.ReadToEndAsync();

                await process.WaitForExitAsync();
                var stdErr = await stdErrTask;
                var stdOut = await stdOutTask;

                if (process.ExitCode != 0)
                {
                    Dispatcher.Invoke(() => ShowNotification("Ошибка сброса", $"Не удалось сбросить настройки DNS (код {process.ExitCode}): {stdErr}", true));
                    return false;
                }
                return true;
            }
        }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => ShowNotification("Ошибка сброса", $"Исключение при сбросе DNS: {ex.Message}", true));
        }
        return false;
    }

    private void ShowFullDnsResetSuccessNotification()
    {
        ShowNotification("Настройки сброшены", "Все настройки DNS успешно возвращены к значениям по умолчанию (DHCP). Системный DNS-кэш очищен.", false);
    }

    private class DragAdorner : Adorner
    {
        private readonly UIElement _child;
        private double _leftOffset;
        private double _topOffset;

        public DragAdorner(UIElement adornedElement, UIElement child)
            : base(adornedElement)
        {
            _child = child;
            AddVisualChild(child);
            IsHitTestVisible = false;
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _child;

        protected override Size MeasureOverride(Size constraint)
        {
            _child.Measure(constraint);
            return _child.DesiredSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _child.Arrange(new Rect(_leftOffset, _topOffset, finalSize.Width, finalSize.Height));
            return finalSize;
        }

        public void UpdatePosition(double left, double top)
        {
            _leftOffset = left;
            _topOffset = top;
            InvalidateArrange();
        }
    }
}

public class BrushAnimation : AnimationTimeline
{
    public Brush? From { get; set; }
    public Brush? To { get; set; }

    public override Type TargetPropertyType => typeof(Brush);

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        if (animationClock == null || animationClock.CurrentProgress == null)
            return Brushes.Transparent;

        var fromBrush = From ?? (defaultOriginValue as Brush) ?? Brushes.Transparent;
        var toBrush = To ?? (defaultDestinationValue as Brush) ?? Brushes.Transparent;

        if (fromBrush is SolidColorBrush fromSolid && toBrush is SolidColorBrush toSolid)
        {
            var colorAnimation = new ColorAnimation(
                fromSolid.Color,
                toSolid.Color,
                Duration);
            colorAnimation.AccelerationRatio = AccelerationRatio;
            colorAnimation.DecelerationRatio = DecelerationRatio;
            colorAnimation.AutoReverse = AutoReverse;
            colorAnimation.RepeatBehavior = RepeatBehavior;

            var currentColor = (Color)colorAnimation.GetCurrentValue(fromSolid.Color, toSolid.Color, animationClock);
            return new SolidColorBrush(currentColor);
        }

        return toBrush;
    }

    protected override Freezable CreateInstanceCore() => new BrushAnimation();
}
