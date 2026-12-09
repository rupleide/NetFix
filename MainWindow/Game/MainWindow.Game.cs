using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow
{
    private static readonly SolidColorBrush RankGold = Freeze(new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08)));
    private static readonly SolidColorBrush RankFail = Freeze(new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44)));

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Color LaneTone(Color lane, byte darkAlpha, byte lightAlpha) =>
        Color.FromArgb(ThemeService.IsLight ? lightAlpha : darkAlpha, lane.R, lane.G, lane.B);

    private static Color LaneStripTone(Color lane, byte darkAlpha, double lightMix)
    {
        if (!ThemeService.IsLight) return Color.FromArgb(darkAlpha, lane.R, lane.G, lane.B);
        byte Mix(byte channel) => (byte)Math.Round(255 + (channel - 255) * lightMix);
        return Color.FromRgb(Mix(lane.R), Mix(lane.G), Mix(lane.B));
    }

    private static Color AnnounceInk(Color color)
    {
        if (!ThemeService.IsLight) return color;
        const double maxLuma = 0.4;
        double luma = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255;
        if (luma <= maxLuma) return color;
        double factor = maxLuma / luma;
        return Color.FromArgb(color.A, (byte)(color.R * factor), (byte)(color.G * factor), (byte)(color.B * factor));
    }

    private static Color AnnounceHalo(Color color) => ThemeService.IsLight ? Colors.White : color;

    private void InitGameScreens()
    {
        void Title(FrameworkElement view, string title)
        {
            view.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is not true) return;
                GameHeaderTitle.Text = title;
                GameHeaderActions.Children.Clear();
                GameHeaderActions.Visibility = Visibility.Collapsed;
                PlayEnterAnimation(view, 12, 0.28);
            };
        }
        Title(GameMenuView, "Игра");
        Title(GameTrackSelectView, "Выбор трека");
        Title(OsuModeView, "osu! режим");
        Title(GameStatsView, "Статистика");
        Title(GameStatsDetailView, "Статистика трека");
        Title(GameSettingsView, "Управление");
        Title(GameEditorView, "Создать уровень");
        Title(OszDifficultyView, "Сложность");

        GameMenuView.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RenderGameHome();
        };
        GamePlayView.IsVisibleChanged += (_, e) =>
        {
            bool playing = e.NewValue is true;
            GameCornerGlow.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
            GameHeaderTitle.MaxWidth = playing ? 250 : 340;
            if (playing)
            {
                GameHeaderActions.Children.Clear();
                GameHeaderActions.Visibility = Visibility.Collapsed;
                PlayEnterAnimation(GamePlayView, 12, 0.3);
            }
        };
        foreach (var box in new FrameworkElement[] { EditorStatusBox, EditorResultBox, EditorRecordingBox })
            box.IsVisibleChanged += (s, e) => { if (e.NewValue is true) PlayEnterAnimation((FrameworkElement)s, 6, 0.22); };
        CountdownOverlay.IsVisibleChanged += (_, e) =>
        {
            double target = e.NewValue is true ? 0.3 : 1;
            var fade = new System.Windows.Media.Animation.DoubleAnimation(target, TimeSpan.FromSeconds(e.NewValue is true ? 0.2 : 0.35));
            GameBackBtn.BeginAnimation(OpacityProperty, fade);
            GameHeaderTitle.BeginAnimation(OpacityProperty, fade);
            GameHUDPanel.BeginAnimation(OpacityProperty, fade);
            GameVolumePanel.BeginAnimation(OpacityProperty, fade);
        };
        BuildGameControlsScreen();
        GameSettingsView.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            RenderGameControls();
            var reset = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = "Сбросить по умолчанию" } };
            WindowChrome.SetIsHitTestVisibleInChrome(reset, true);
            reset.Click += (_, _) =>
            {
                _listeningLane = -1;
                ResetKeysBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                RenderGameControls();
            };
            GameHeaderActions.Children.Add(reset);
            GameHeaderActions.Visibility = Visibility.Visible;
        };
        GameSettingsView.AddHandler(KeyDownEvent, new System.Windows.Input.KeyEventHandler((_, _) => RenderGameControls()), handledEventsToo: true);
        BuildEditorCoverRow();
        BuildGameStatsScreens();
        BuildTrackSelectScreen();
        UseThinScrollBars(GameEditorScroll);
        GameEditorView.IsVisibleChanged += (_, e) =>
        {
            bool visible = e.NewValue is true;
            GameEditorActions.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                if (!_editorRecording && _editorLevelSaved)
                {
                    _editorLevelSaved = false;
                    _editorSavedDir = null;
                    _recordedNotes = [];
                    EditorResultBox.Visibility = Visibility.Collapsed;
                    EditorStatusBox.Visibility = Visibility.Collapsed;
                    EditorCountdownBar.Visibility = Visibility.Collapsed;
                }
                RenderGameEditorHelp();
                RenderEditorDifficulty();
                ApplyGlowToCards(GameEditorView);
            }
        };
        EditorTrackTitle.TextChanged += (_, _) =>
            EditorTitlePlaceholder.Visibility = EditorTrackTitle.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        GameStatsView.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RenderGameStatsList();
        };
        GamePage.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            SetCornerGlow(GameCornerGlow);
            if (GameMenuView.IsVisible) RenderGameHome();
        };
    }

    private void RefreshGameHeaderTitle()
    {
        (FrameworkElement View, string Title)[] views =
        [
            (GameMenuView, "Игра"), (GameTrackSelectView, "Выбор трека"), (OsuModeView, "osu! режим"),
            (GameStatsView, "Статистика"), (GameStatsDetailView, "Статистика трека"), (GameSettingsView, "Управление"),
            (GameEditorView, "Создать уровень"), (OszDifficultyView, "Сложность")
        ];
        foreach (var (view, title) in views)
        {
            if (view.Visibility != Visibility.Visible) continue;
            GameHeaderTitle.Text = title;
            return;
        }
        GameHeaderTitle.Text = "Игра";
    }

    private (NoteMap Map, TrackTab Tab)? FindTrackForTitle(string title)
    {
        if (UserLevelsList.ItemsSource is null) LoadUserLevels();
        if (OsuLevelsList.ItemsSource is null) LoadOsuLevelsList();
        foreach (var tab in new[] { TrackTab.NetFix, TrackTab.Mine, TrackTab.Osu })
        {
            var match = TracksFor(tab).FirstOrDefault(m => GameStatsQueries.BestRankFor([new GameTrackStats { TrackTitle = title, BestRank = "S" }], m.Title ?? "") is not null);
            if (match is not null) return (match, tab);
        }
        return null;
    }

    private void RenderGameHome()
    {
        GameHomeContent.Children.Clear();
        var subtitle = FaqText("Ритм-игра", 13, primary: false);
        subtitle.Margin = new Thickness(4, 0, 0, 12);
        GameHomeContent.Children.Add(subtitle);

        var history = _settings.TrackHistory ?? [];
        var recent = GameStatsQueries.Recent(history, 3);
        var catalog = new List<(NoteMap Map, TrackTab Tab)>();
        foreach (var played in recent)
        {
            if (FindTrackForTitle(played.TrackTitle) is { } found && catalog.All(c => c.Map != found.Map)) catalog.Add(found);
        }
        foreach (var tab in new[] { TrackTab.NetFix, TrackTab.Mine, TrackTab.Osu })
            foreach (var map in TracksFor(tab))
            {
                if (catalog.Count >= 12) break;
                if (catalog.All(c => c.Map != map)) catalog.Add((map, tab));
            }

        if (catalog.Count > 0)
            GameHomeContent.Children.Add(BuildTrackCarousel(catalog));
        else
            GameHomeContent.Children.Add(GlowGroup(new StackPanel { Children = { ConnNote("Треков пока нет. Загрузите свой трек или импортируйте карту osu! в разделе «Все треки».") } }));

        if (TrackPackOffer(12) is { } packOffer) GameHomeContent.Children.Add(packOffer);

        var sections = new UniformGrid { Columns = _gameOverlayActive ? 3 : 4, Margin = new Thickness(-5, 12, -5, 0) };
        sections.Children.Add(GameSectionTile("LucideDisc3", "Все треки", TracksCountLabel(), NetFix.Services.ThemeService.Rgb(0x81, 0x8C, 0xF8), () => OpenTrackSection(_trackTab)));
        sections.Children.Add(GameSectionTile("LucideChartNoAxesColumn", "Статистика", history.Count == 0 ? "Пока пусто" : $"Сыграно: {history.Count}", NetFix.Services.ThemeService.Rgb(0x2D, 0xD4, 0xBF), () => GameStatsMenuBtn_Click(this, null!)));
        if (!_gameOverlayActive)
            sections.Children.Add(GameSectionTile("LucidePencil", "Создать уровень", "Свои ноты", NetFix.Services.ThemeService.Rgb(0xFB, 0xBF, 0x24), () => EditorMenuBtn_Click(this, null!)));
        sections.Children.Add(GameSectionTile("LucideKeyboard", "Управление", $"{_settings.KeyLane0} {_settings.KeyLane1} {_settings.KeyLane2} {_settings.KeyLane3}", NetFix.Services.ThemeService.Rgb(0x38, 0xBD, 0xF8), () => GameSettingsMenuBtn_Click(this, null!)));
        GameHomeContent.Children.Add(sections);

        if (recent.Count == 0) return;
        GameHomeContent.Children.Add(FaqGroupHeader("ПОСЛЕДНИЕ ИГРЫ"));
        var list = new StackPanel();
        foreach (var track in recent)
        {
            if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
            var found = FindTrackForTitle(track.TrackTitle);
            list.Children.Add(GameStatsRow(track, () =>
            {
                GameStatsMenuBtn_Click(this, null!);
                OpenStatsDetail(track);
            }, found?.Map));
        }
        GameHomeContent.Children.Add(GlowGroup(list));
    }

    private string TracksCountLabel()
    {
        int total = TracksFor(TrackTab.NetFix).Count() + TracksFor(TrackTab.Mine).Count() + TracksFor(TrackTab.Osu).Count();
        return total == 0 ? "Пока пусто" : $"Треков: {total}";
    }

    private Button GameSectionTile(string icon, string title, string pill, Color tint, Action onClick)
    {
        var grid = new Grid();
        var watermark = FaqTintedIcon(icon, 56, tint, 0.08);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Top;
        watermark.Margin = new Thickness(0, 2, 2, 0);
        grid.Children.Add(watermark);
        var content = new StackPanel();
        content.Children.Add(new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(icon, 19, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var name = FaqText(title, 14, primary: true, top: 10);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(name);
        var badge = ModCountPill(pill, tint);
        badge.Margin = new Thickness(0, 5, 0, 0);
        content.Children.Add(badge);
        grid.Children.Add(content);
        var button = new Button { Style = (Style)FindResource("GameTileButton"), Tag = TileGlow(tint, 28), Content = grid, Padding = new Thickness(14, 12, 12, 12), Margin = new Thickness(5, 0, 5, 0) };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => onClick();
        return button;
    }

    private UIElement MiniTrackCard(NoteMap map, TrackTab tab)
    {
        var body = new StackPanel();
        body.Children.Add(CoverView(map, 64, 11));
        var title = FaqText(map.Title ?? "Трек", 12.5, primary: true, top: 6);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(2, 6, 2, 0);
        body.Children.Add(title);
        var meta = FaqText(tab switch { TrackTab.Osu => "osu!", TrackTab.Mine => "Мой трек", _ => "NetFix" }, 11.5, primary: false, top: 1);
        meta.Margin = new Thickness(2, 1, 2, 2);
        body.Children.Add(meta);

        var scale = new ScaleTransform(1, 1);
        var button = new Button
        {
            Style = (Style)FindResource("FaqTileButton"), Content = body, Padding = new Thickness(6), Margin = new Thickness(4),
            RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5), ToolTip = map.Title
        };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        void Grow(double to, double seconds)
        {
            var animation = new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromSeconds(seconds))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        button.MouseEnter += (_, _) =>
        {
            Panel.SetZIndex(button, 1);
            Grow(1.07, 0.16);
        };
        button.MouseLeave += (_, _) =>
        {
            Panel.SetZIndex(button, 0);
            Grow(1, 0.2);
        };
        button.Click += (_, _) =>
        {
            _trackTab = tab;
            PlayTrack(map);
        };
        return button;
    }

    private Border RankBadge(string rank, double size = 38)
    {
        var letter = FaqText(rank, size * 0.47, primary: true);
        letter.FontWeight = FontWeights.Bold;
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        letter.Foreground = rank switch
        {
            "S" or "SS" => RankGold,
            "F" => RankFail,
            _ => (Brush)FindResource("BrushTextPrimary")
        };
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3),
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)), Child = letter, VerticalAlignment = VerticalAlignment.Center
        };
    }

    private Button GameStatsRow(GameTrackStats track, Action onClick, NoteMap? coverMap = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        lead.Children.Add(RankBadge(track.BestRank));
        if (coverMap is not null)
        {
            var thumb = CoverView(coverMap, 38, 10);
            thumb.Width = 68;
            thumb.Margin = new Thickness(10, 0, 0, 0);
            lead.Children.Add(thumb);
        }
        grid.Children.Add(lead);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 12, 0) };
        var title = FaqText(track.TrackTitle, 14, primary: true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        text.Children.Add(FaqText($"{track.BestAccuracy:0.#}% · ×{track.BestCombo} · {NetFix.Services.GameStatsQueries.GamesWord(track.TimesPlayed)}", 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var score = FaqText(NetFix.Services.GameStatsQueries.FormatScore(track.BestScore), 14, primary: true);
        score.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(score);
        var date = FaqText(track.LastPlayed.ToString("dd.MM.yy"), 12, primary: false, top: 2);
        date.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(date);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var btn = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid, Padding = new Thickness(10, 8, 14, 8) };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private readonly StackPanel _gameControlsContent = new() { Margin = new Thickness(0, 16, 0, 24) };
    private bool _gameComboReverting;

    private void BuildGameControlsScreen()
    {
        foreach (UIElement child in GameSettingsView.Children) child.Visibility = Visibility.Collapsed;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(32, 0, 26, 0), Padding = new Thickness(0, 0, 6, 0), Content = _gameControlsContent };
        GameSettingsView.Children.Add(scroll);
    }

    private void RenderGameControls()
    {
        _gameControlsContent.Children.Clear();
        var hint = FaqText("Нажмите на дорожку и затем на новую клавишу", 13, primary: false);
        hint.Margin = new Thickness(4, 0, 0, 0);
        _gameControlsContent.Children.Add(hint);
        _gameControlsContent.Children.Add(FaqGroupHeader("ДОРОЖКИ"));

        string[] keys = [_settings.KeyLane0, _settings.KeyLane1, _settings.KeyLane2, _settings.KeyLane3];
        var lanes = new StackPanel();
        for (int lane = 0; lane < 4; lane++)
        {
            int index = lane;
            if (lanes.Children.Count > 0) lanes.Children.Add(FaqSeparator());
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(LaneColors[lane]), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bool listening = _listeningLane == lane;
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(FaqText($"Дорожка {lane + 1}", 14, primary: true));
            if (listening) name.Children.Add(FaqText("Нажмите букву, цифру или пробел · Esc - отмена", 12.5, primary: false, top: 2));
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);

            var keyText = FaqText(listening ? "…" : keys[lane], 14, primary: true);
            keyText.FontWeight = FontWeights.Bold;
            keyText.HorizontalAlignment = HorizontalAlignment.Center;
            keyText.VerticalAlignment = VerticalAlignment.Center;
            var badge = new Border
            {
                MinWidth = 40, Height = 30, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)),
                BorderBrush = listening ? NetFix.Services.ThemeService.WhiteBrush : (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1),
                Child = keyText, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var row = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid, ToolTip = "Нажмите, затем нажмите новую клавишу" };
            WindowChrome.SetIsHitTestVisibleInChrome(row, true);
            row.Click += (_, _) =>
            {
                _listeningLane = _listeningLane == index ? -1 : index;
                RenderGameControls();
                GameSettingsView.Focus();
            };
            lanes.Children.Add(row);
        }
        _gameControlsContent.Children.Add(GlowGroup(lanes));

        _gameControlsContent.Children.Add(FaqGroupHeader("ЭФФЕКТЫ"));
        var comboGrid = new Grid();
        comboGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        comboGrid.ColumnDefinitions.Add(new ColumnDefinition());
        comboGrid.Children.Add(FaqIcon("LucideZap", 20));
        var comboText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        comboText.Children.Add(FaqText("Комбо-эффект", 14, primary: true));
        comboText.Children.Add(FaqText("Яркая вспышка, когда нажаты три дорожки сразу", 12.5, primary: false, top: 2));
        Grid.SetColumn(comboText, 1);
        comboGrid.Children.Add(comboText);
        var combo = new CheckBox { Style = (Style)FindResource("SettingsSwitchRow"), Content = comboGrid, IsChecked = !_settings.DisableComboEffect };
        WindowChrome.SetIsHitTestVisibleInChrome(combo, true);
        combo.Checked += (_, _) =>
        {
            if (_gameComboReverting) return;
            _settings.DisableComboEffect = false;
            SettingsService.Save(_settings);
        };
        combo.Unchecked += (_, _) =>
        {
            if (_gameComboReverting) return;
            ShowConfirmDialog(
                "Отключить комбо-эффект?",
                "Эффект даёт яркую вспышку, когда вы одновременно нажимаете три дорожки, так игра зрелищнее.\n\nНа сложных уровнях с плотными нотами вспышка может сбивать концентрацию, тогда её стоит отключить.",
                ok =>
                {
                    if (ok)
                    {
                        _settings.DisableComboEffect = true;
                        SettingsService.Save(_settings);
                        return;
                    }
                    _gameComboReverting = true;
                    combo.IsChecked = true;
                    _gameComboReverting = false;
                },
                confirmText: "Отключить",
                confirmIsDestructive: true);
        };
        _gameControlsContent.Children.Add(GlowGroup(new StackPanel { Children = { combo } }));

        _gameControlsContent.Children.Add(FaqGroupHeader("СЛОЖНОСТЬ"));
        var extremeGrid = new Grid();
        extremeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        extremeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        extremeGrid.Children.Add(FaqIcon("LucideGauge", 20));
        var extremeText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        extremeText.Children.Add(FaqText("Экстремальный режим", 14, primary: true));
        extremeText.Children.Add(FaqText("Ноты летят в несколько раз быстрее, а музыка и моменты попаданий остаются прежними. Эффектов чуть больше", 12.5, primary: false, top: 2));
        ((TextBlock)extremeText.Children[1]).TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(extremeText, 1);
        extremeGrid.Children.Add(extremeText);
        var extreme = new CheckBox { Style = (Style)FindResource("SettingsSwitchRow"), Content = extremeGrid, IsChecked = _settings.ExtremeMode };
        WindowChrome.SetIsHitTestVisibleInChrome(extreme, true);
        extreme.Checked += (_, _) => { _settings.ExtremeMode = true; SettingsService.Save(_settings); };
        extreme.Unchecked += (_, _) => { _settings.ExtremeMode = false; SettingsService.Save(_settings); };
        _gameControlsContent.Children.Add(GlowGroup(new StackPanel { Children = { extreme } }));
    }

    private readonly StackPanel _gameStatsListContent = new() { Margin = new Thickness(0, 16, 0, 24) };
    private readonly StackPanel _gameStatsDetailContent = new() { Margin = new Thickness(0, 16, 0, 24) };
    private readonly StackPanel _gameStatsRows = new();
    private string _gameStatsQuery = "";

    private static readonly (string Mode, string Title)[] GameStatsSortModes =
    [
        ("LastPlayedDesc", "по дате"),
        ("BestScoreDesc", "по очкам"),
        ("TimesPlayedDesc", "по числу игр"),
        ("BestAccuracyDesc", "по точности"),
        ("TitleAsc", "по названию"),
    ];

    private void BuildGameStatsScreens()
    {
        GameStatsView.Margin = new Thickness(32, 0, 26, 0);
        GameStatsView.Padding = new Thickness(0, 0, 6, 0);
        GameStatsView.Content = _gameStatsListContent;
        UseThinScrollBars(GameStatsView);
        GameStatsDetailView.Margin = new Thickness(32, 0, 26, 0);
        GameStatsDetailView.Padding = new Thickness(0, 0, 6, 0);
        GameStatsDetailView.Content = _gameStatsDetailContent;
        UseThinScrollBars(GameStatsDetailView);

        var top = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(GameSearchBox("Поиск треков", query =>
        {
            _gameStatsQuery = query;
            RenderGameStatsRows();
        }));
        var sort = new Button { Style = (Style)FindResource("OutlinePillButton"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(sort, true);
        void UpdateSortText()
        {
            string title = GameStatsSortModes.FirstOrDefault(m => m.Mode == _settings.StatsSortMode).Title ?? "по дате";
            sort.Content = new TextBlock { Text = $"Сортировка: {title}" };
        }
        UpdateSortText();
        sort.Click += (_, _) =>
        {
            int index = Array.FindIndex(GameStatsSortModes, m => m.Mode == _settings.StatsSortMode);
            _settings.StatsSortMode = GameStatsSortModes[(index + 1) % GameStatsSortModes.Length].Mode;
            SettingsService.Save(_settings);
            UpdateSortText();
            RenderGameStatsRows();
        };
        Grid.SetColumn(sort, 1);
        top.Children.Add(sort);
        _gameStatsListContent.Children.Add(top);
        _gameStatsListContent.Children.Add(FaqGroupHeader("ТРЕКИ"));
        _gameStatsListContent.Children.Add(GlowGroup(_gameStatsRows));
    }

    private Border GameSearchBox(string placeholderText, Action<string> onChanged) =>
        CreateSearchBox(placeholderText, compact: false, onChanged);

    private void RenderGameStatsList() => RenderGameStatsRows();

    private void RenderGameStatsRows()
    {
        _gameStatsRows.Children.Clear();
        var history = _settings.TrackHistory ?? [];
        var tracks = GameStatsQueries.Sort(GameStatsQueries.Search(history, _gameStatsQuery), _settings.StatsSortMode);
        foreach (var track in tracks)
        {
            if (_gameStatsRows.Children.Count > 0) _gameStatsRows.Children.Add(FaqSeparator());
            _gameStatsRows.Children.Add(GameStatsRow(track, () => OpenStatsDetail(track), FindTrackForTitle(track.TrackTitle)?.Map));
        }
        if (tracks.Count == 0)
            _gameStatsRows.Children.Add(ConnNote(history.Count == 0 ? "Вы ещё не сыграли ни одного трека." : "Ничего не найдено."));
    }

    private void RenderGameStatsDetail(GameTrackStats t)
    {
        _gameStatsDetailContent.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        if (FindTrackForTitle(t.TrackTitle) is { } found)
        {
            var cover = CoverView(found.Map, 90, 14);
            cover.Width = 160;
            cover.Margin = new Thickness(0, 0, 18, 0);
            cover.BorderBrush = (Brush)FindResource("BrushBorder");
            cover.BorderThickness = new Thickness(1);
            head.Children.Add(cover);
        }
        var headText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = FaqText(t.TrackTitle, 22, primary: true);
        title.FontFamily = (System.Windows.Media.FontFamily)FindResource("FontAccent");
        title.FontWeight = FontWeights.Bold;
        title.TextWrapping = TextWrapping.Wrap;
        headText.Children.Add(title);
        headText.Children.Add(FaqText($"{GameStatsQueries.GamesWord(t.TimesPlayed)} · первая {t.FirstPlayed:dd.MM.yyyy} · последняя {t.LastPlayed:dd.MM.yyyy}", 12.5, primary: false, top: 6));
        Grid.SetColumn(headText, 1);
        head.Children.Add(headText);
        head.Margin = new Thickness(4, 0, 0, 0);
        _gameStatsDetailContent.Children.Add(head);

        _gameStatsDetailContent.Children.Add(FaqGroupHeader("ЛИЧНЫЕ РЕКОРДЫ"));
        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        tiles.Children.Add(GameRecordTile("LucideTrophy", "Лучший ранг", t.BestRank, t.BestRank switch { "S" or "SS" => RankGold, "F" => RankFail, _ => null }));
        tiles.Children.Add(GameRecordTile("LucideCrosshair", "Макс. точность", $"{t.BestAccuracy:0.##}%"));
        tiles.Children.Add(GameRecordTile("LucideLayers", "Лучшее комбо", $"×{t.BestCombo}"));
        tiles.Children.Add(GameRecordTile("LucideChartNoAxesColumn", "Рекорд очков", GameStatsQueries.FormatScore(t.BestScore)));
        _gameStatsDetailContent.Children.Add(tiles);

        _gameStatsDetailContent.Children.Add(FaqGroupHeader("ЗА ВСЁ ВРЕМЯ"));
        double efficiency = t.TotalKeyPresses > 0 ? t.TotalHits * 100.0 / t.TotalKeyPresses : 0;
        double lifetime = t.TotalNotes > 0 ? t.TotalHits * 100.0 / t.TotalNotes : 0;
        var rows = new StackPanel();
        rows.Children.Add(GameValueRow("LucideMouse", "Нажатий", null, GameStatsQueries.FormatScore(t.TotalKeyPresses)));
        rows.Children.Add(FaqSeparator());
        rows.Children.Add(GameValueRow("LucideTarget", "Попаданий", $"{efficiency:0.#}% нажатий попали в ноту", GameStatsQueries.FormatScore(t.TotalHits)));
        rows.Children.Add(FaqSeparator());
        rows.Children.Add(GameValueRow("LucideX", "Промахов", null, GameStatsQueries.FormatScore(t.TotalMisses), t.TotalMisses > 0 ? RankFail : null));
        rows.Children.Add(FaqSeparator());
        rows.Children.Add(GameValueRow("LucidePercent", "Точность за всё время", "Попадания от всех нот трека", $"{lifetime:0.##}%"));
        _gameStatsDetailContent.Children.Add(GlowGroup(rows));
        GameStatsDetailView.ScrollToTop();
    }

    private Border GameRecordTile(string icon, string label, string value, Brush? accent = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)),
            Child = new Grid { Children = { FaqIcon(icon, 22) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        text.Children.Add(FaqText(label, 12.5, primary: false));
        var number = FaqText(value, 20, primary: true, top: 2);
        number.FontWeight = FontWeights.Bold;
        if (accent is not null) number.Foreground = accent;
        text.Children.Add(number);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var tile = new Border
        {
            Background = (Brush)FindResource("BrushSurface"), BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(5, 0, 5, 10), Child = grid
        };
        AddCardGlow(tile, GrayTileGlow());
        return tile;
    }

    private Grid GameValueRow(string icon, string title, string? subtitle, string value, Brush? accent = null)
    {
        var row = new Grid { MinHeight = 48, Margin = new Thickness(10, 0, 14, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon(icon, 20));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
        text.Children.Add(FaqText(title, 14, primary: true));
        if (subtitle is not null) text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var number = FaqText(value, 14, primary: true);
        number.FontWeight = FontWeights.Bold;
        number.VerticalAlignment = VerticalAlignment.Center;
        if (accent is not null) number.Foreground = accent;
        Grid.SetColumn(number, 2);
        row.Children.Add(number);
        return row;
    }

    private void RenderGameEditorHelp()
    {
        string[] keys = [_settings.KeyLane0, _settings.KeyLane1, _settings.KeyLane2, _settings.KeyLane3];
        EditorKeyLabel0.Text = keys[0];
        EditorKeyLabel1.Text = keys[1];
        EditorKeyLabel2.Text = keys[2];
        EditorKeyLabel3.Text = keys[3];
        var help = new StackPanel();
        help.Children.Add(FaqQuestionItem(new FaqQuestion("Как создать уровень",
        [
            "Выберите MP3-файл, введите название и сложность: на лёгкой ноты падают медленно, на сложной - быстро.",
            "Нажмите «Начать запись» сверху: после отсчёта заиграет трек.",
            $"Нажимайте {string.Join(", ", keys)} или стрелки в такт музыке, каждое нажатие станет нотой на своей дорожке.",
            "Нажмите «Остановить», затем «Сохранить уровень», трек появится во вкладке «Мои треки». «Экспорт ZIP» - чтобы поделиться уровнем."
        ]), null));
        WrapWithGlow(EditorHowToHost, help, GrayTileGlow());
    }

    private static readonly (string Title, double Bpm, string Hint)[] EditorDifficulties =
    [
        ("Лёгкая", 140, "Ноты падают медленно"),
        ("Средняя", 200, "Обычная скорость нот"),
        ("Сложная", 240, "Ноты падают быстро"),
    ];

    private void RenderEditorDifficulty()
    {
        EditorDifficultyHost.Children.Clear();
        double current = double.TryParse(EditorBpmBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var bpm) ? bpm : 140;
        int selected = 0;
        for (int i = 1; i < EditorDifficulties.Length; i++)
            if (Math.Abs(EditorDifficulties[i].Bpm - current) < Math.Abs(EditorDifficulties[selected].Bpm - current)) selected = i;
        EditorBpmBox.Text = EditorDifficulties[selected].Bpm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        EditorDifficultyHint.Text = EditorDifficulties[selected].Hint;
        for (int i = 0; i < EditorDifficulties.Length; i++)
        {
            int index = i;
            var pill = new Button
            {
                Style = (Style)FindResource(i == selected ? "PillButton" : "OutlinePillButton"),
                Content = new TextBlock { Text = EditorDifficulties[i].Title },
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(pill, true);
            pill.Click += (_, _) =>
            {
                if (index == selected) return;
                EditorBpmBox.Text = EditorDifficulties[index].Bpm.ToString(System.Globalization.CultureInfo.InvariantCulture);
                RenderEditorDifficulty();
            };
            EditorDifficultyHost.Children.Add(pill);
        }
    }

    private System.Windows.Media.Imaging.BitmapSource? _editorCustomCover;
    private Border? _editorCoverPreview;
    private TextBlock? _editorCoverHint;
    private Button? _editorCoverAuto;
    private System.Windows.Threading.DispatcherTimer? _editorCoverTimer;

    private void BuildEditorCoverRow()
    {
        SetupEditorTitleBox();
        var titleRow = EditorTitleRow;
        if (titleRow.Parent is not StackPanel rows) return;

        var row = new Grid { MinHeight = 70, Margin = new Thickness(10, 0, 8, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon("LucideImage", 20));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(FaqText("Обложка", 14, primary: true));
        _editorCoverHint = FaqText("Нарисуется автоматически по названию", 12.5, primary: false, top: 2);
        text.Children.Add(_editorCoverHint);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        _editorCoverPreview = new Border
        {
            Width = 96, Height = 54, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1)
        };
        Grid.SetColumn(_editorCoverPreview, 2);
        row.Children.Add(_editorCoverPreview);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pick = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = "Своя картинка" } };
        _editorCoverAuto = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = "Авто" }, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
        WindowChrome.SetIsHitTestVisibleInChrome(pick, true);
        WindowChrome.SetIsHitTestVisibleInChrome(_editorCoverAuto, true);
        pick.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Обложка уровня", Filter = "Картинки (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
            if (dialog.ShowDialog() != true) return;
            ShowCoverCropper(dialog.FileName, cropped =>
            {
                _editorCustomCover = cropped;
                UpdateEditorCoverPreview();
            });
        };
        _editorCoverAuto.Click += (_, _) =>
        {
            _editorCustomCover = null;
            UpdateEditorCoverPreview();
        };
        buttons.Children.Add(pick);
        buttons.Children.Add(_editorCoverAuto);
        Grid.SetColumn(buttons, 3);
        row.Children.Add(buttons);

        int at = rows.Children.IndexOf(titleRow) + 1;
        rows.Children.Insert(at, new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 0, 10, 0) });
        rows.Children.Insert(at + 1, row);

        _editorCoverTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _editorCoverTimer.Tick += (_, _) =>
        {
            _editorCoverTimer.Stop();
            UpdateEditorCoverPreview();
        };
        EditorTrackTitle.LostKeyboardFocus += (_, _) =>
        {
            if (_editorCustomCover is null) UpdateEditorCoverPreview();
        };
        GameEditorView.IsVisibleChanged += (_, e) => { if (e.NewValue is true) UpdateEditorCoverPreview(); };
    }

    private void SetupEditorTitleBox()
    {
        var border = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x1A, 0xFF, 0xFF, 0xFF));
        var fill = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x0A, 0xFF, 0xFF, 0xFF));
        EditorTitleBox.BorderBrush = border;
        EditorTitleBox.Background = fill;
        void Refresh()
        {
            bool focused = EditorTrackTitle.IsKeyboardFocused;
            bool hover = EditorTitleBox.IsMouseOver;
            byte borderAlpha = focused ? (byte)0x52 : hover ? (byte)0x30 : (byte)0x1A;
            byte fillAlpha = focused ? (byte)0x12 : hover ? (byte)0x10 : (byte)0x0A;
            var duration = TimeSpan.FromSeconds(focused || hover ? 0.075 : 0.1);
            border.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(NetFix.Services.ThemeService.Argb(borderAlpha, 0xFF, 0xFF, 0xFF), duration));
            fill.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(NetFix.Services.ThemeService.Argb(fillAlpha, 0xFF, 0xFF, 0xFF), duration));
        }
        EditorTitleBox.MouseEnter += (_, _) => Refresh();
        EditorTitleBox.MouseLeave += (_, _) => Refresh();
        EditorTrackTitle.GotKeyboardFocus += (_, _) => Refresh();
        EditorTrackTitle.LostKeyboardFocus += (_, _) => Refresh();
        EditorTitleBox.MouseLeftButtonDown += (_, _) => EditorTrackTitle.Focus();
    }

    private void UpdateEditorCoverPreview()
    {
        if (_editorCoverPreview is null || _editorCoverHint is null || _editorCoverAuto is null) return;
        string title = EditorTrackTitle.Text.Trim();
        ImageSource image = _editorCustomCover ?? GenerateCover(title.Length > 0 ? title : "Новый уровень");
        _editorCoverPreview.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        _editorCoverHint.Text = _editorCustomCover is null ? "Нарисуется автоматически по названию" : "Своя картинка";
        _editorCoverAuto.Visibility = _editorCustomCover is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool SaveEditorCover(string dir)
    {
        try
        {
            if (_editorCustomCover is null)
            {
                foreach (var image in System.IO.Directory.EnumerateFiles(dir)
                    .Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png"))
                    System.IO.File.Delete(image);
                ForgetCoverKey(dir);
                return true;
            }
            WriteCoverFile(dir, _editorCustomCover);
            return true;
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось сохранить обложку уровня: {ex.Message}", "error");
            return false;
        }
    }
}
