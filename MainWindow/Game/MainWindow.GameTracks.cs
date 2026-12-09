using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private enum TrackTab { NetFix, Mine, Osu }

    private TrackTab _trackTab = TrackTab.NetFix;
    private string _trackQuery = "";
    private List<NoteMap>? _builtInTrackCache;
    private readonly StackPanel _trackSelectContent = new() { Margin = new Thickness(0, 16, 0, 24) };
    private readonly StackPanel _trackTabs = new() { Margin = new Thickness(0, 0, 0, 14) };
    private readonly StackPanel _trackBody = new();
    private readonly HashSet<string> _trackExpanded = [];
    private ScrollViewer? _trackScroll;

    private void BuildTrackSelectScreen()
    {
        foreach (UIElement child in GameTrackSelectView.Children) child.Visibility = Visibility.Collapsed;
        _trackScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(32, 0, 26, 0), Padding = new Thickness(0, 0, 6, 0), Content = _trackSelectContent
        };
        UseThinScrollBars(_trackScroll);
        GameTrackSelectView.Children.Add(_trackScroll);

        var warning = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 12) };
        warning.Children.Add(FaqIcon("LucideInfo", 16));
        var warningText = FaqText("В игре есть мигающие эффекты, она не рекомендуется людям со светочувствительной эпилепсией.", 12.5, primary: false);
        warningText.Margin = new Thickness(8, 0, 0, 0);
        warningText.VerticalAlignment = VerticalAlignment.Center;
        warning.Children.Add(warningText);
        _trackSelectContent.Children.Add(_trackTabs);
        _trackSelectContent.Children.Add(warning);
        _trackSearch = GameSearchBox("Поиск треков", query =>
        {
            if (query == _trackQuery) return;
            _trackQuery = query;
            RenderTrackBody();
            PlayEnterAnimation(_trackBody, 0, 0.18);
        });
        _trackSelectContent.Children.Add(_trackSearch);
        _trackSelectContent.Children.Add(_trackBody);

        GameTrackSelectView.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            LoadOsuLevelsList();
        };
    }

    private Border? _trackSearch;

    private List<NoteMap> TracksFor(TrackTab tab) => tab switch
    {
        TrackTab.NetFix => _builtInTrackCache ??= GetBuiltInTracks(),
        TrackTab.Mine => (UserLevelsList.ItemsSource as IEnumerable<NoteMap>)?.ToList() ?? [],
        _ => (OsuLevelsList.ItemsSource as IEnumerable<NoteMap>)?.ToList() ?? []
    };

    private void RenderTrackSelect()
    {
        if (!GameTrackSelectView.IsVisible) return;
        GameHeaderTitle.Text = "Выбор трека";
        GameHeaderActions.Children.Clear();
        var action = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = _trackTab == TrackTab.Osu ? "Импорт .osz" : "Загрузить трек" } };
        WindowChrome.SetIsHitTestVisibleInChrome(action, true);
        action.Click += (_, _) =>
        {
            if (_trackTab == TrackTab.Osu) ImportOszBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else ImportLevel_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        };
        GameHeaderActions.Children.Add(action);
        GameHeaderActions.Visibility = Visibility.Visible;
        RenderTrackSections();

        RenderTrackBody();
    }

    private static string TrackTabTitle(TrackTab tab) => tab switch
    {
        TrackTab.NetFix => "Треки NetFix",
        TrackTab.Mine => "Мои треки",
        _ => "osu!"
    };

    private void RenderTrackSections()
    {
        _trackTabs.Children.Clear();
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        void Section(TrackTab tab, string icon, string title, string subtitle)
        {
            bool selected = _trackTab == tab;
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            var iconBox = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
                Background = selected ? new SolidColorBrush(NetFix.Services.ThemeService.PrimaryFill) : new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26))
            };
            var glyph = FaqIcon(icon, 20);
            if (selected && glyph is Viewbox { Child: System.Windows.Shapes.Path path }) path.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.OnPrimary);
            iconBox.Child = new Grid { Children = { glyph }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(iconBox);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            text.Children.Add(FaqText(title, 14, primary: true));
            text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
            Grid.SetColumn(text, 1);
            content.Children.Add(text);

            var button = new Button { Style = (Style)FindResource("GameTileButton"), Tag = GrayTileGlow(), Content = content, Padding = new Thickness(14, 12, 12, 12) };
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += (_, _) =>
            {
                if (_trackTab == tab) return;
                _trackTab = tab;
                if (tab == TrackTab.Osu) CheckFfmpegStatus();
                RenderTrackSelect();
                _trackScroll?.ScrollToTop();
                PlayEnterAnimation(_trackBody, 10, 0.26);
            };
            var frame = new Grid { Margin = new Thickness(5, 0, 5, 0) };
            frame.Children.Add(button);
            if (selected)
                frame.Children.Add(new Border { CornerRadius = new CornerRadius(20), BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.PrimaryFill) { Opacity = 0x8C / 255.0 }, BorderThickness = new Thickness(1.5), IsHitTestVisible = false });
            grid.Children.Add(frame);
        }
        Section(TrackTab.NetFix, "LucideDisc3", "Треки NetFix", $"Встроенные · {TracksFor(TrackTab.NetFix).Count}");
        Section(TrackTab.Mine, "LucideAudioLines", "Мои треки", $"Свои уровни · {TracksFor(TrackTab.Mine).Count}");
        Section(TrackTab.Osu, "LucideTarget", "osu! режим", $"Карты 4K · {TracksFor(TrackTab.Osu).Count}");
        _trackTabs.Children.Add(grid);
    }

    private void OpenTrackSection(TrackTab tab)
    {
        _trackTab = tab;
        _trackQuery = "";
        if (_trackSearch?.Tag is System.Windows.Controls.TextBox searchBox) searchBox.Text = "";
        PlayMenuBtn_Click(this, null!);
        if (tab == TrackTab.Osu) CheckFfmpegStatus();
        RenderTrackSelect();
        _trackScroll?.ScrollToTop();
    }

    private void RenderTrackBody()
    {
        _trackBody.Children.Clear();
        if (_trackTab == TrackTab.Osu)
        {
            bool ffmpegOk = ResolveFfmpegPath() is not null;
            _trackBody.Children.Add(FaqGroupHeader("OSU!MANIA"));
            var info = new StackPanel();
            info.Children.Add(TrackInfoRow("LucideInfo", "Поддерживаются только карты osu!mania 4K", "Другие режимы и 5K-7K не откроются", null));
            info.Children.Add(FaqSeparator());
            Button? download = null;
            if (!ffmpegOk)
            {
                download = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = _ffmpegDownloading ? "Скачиваю…" : "Скачать" }, VerticalAlignment = VerticalAlignment.Center, IsEnabled = !_ffmpegDownloading };
                WindowChrome.SetIsHitTestVisibleInChrome(download, true);
                download.Click += (_, _) => DownloadFfmpegBtn_Click(DownloadFfmpegBtn, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            info.Children.Add(TrackInfoRow("LucideAudioLines", "ffmpeg", ffmpegOk ? "Установлен, звук карт конвертируется" : "Нужен, чтобы конвертировать звук карт", download, ffmpegOk ? DiagGreen : null));
            _trackBody.Children.Add(GlowGroup(info));
        }

        if (_trackTab == TrackTab.NetFix && TrackPackOffer(12) is { } packOffer) _trackBody.Children.Add(packOffer);

        var history = _settings.TrackHistory ?? [];
        var tracks = TracksFor(_trackTab)
            .Where(m => _trackQuery.Length == 0 || (m.Title?.Contains(_trackQuery, StringComparison.CurrentCultureIgnoreCase) ?? false))
            .ToList();
        if (tracks.Count >= 3 && _trackQuery.Length == 0)
        {
            var spotlight = BuildSectionCarousel(tracks.Take(15).Select(t => (t, _trackTab)).ToList());
            spotlight.Margin = new Thickness(0, 14, 0, 0);
            _trackBody.Children.Add(spotlight);
        }
        _trackBody.Children.Add(FaqGroupHeader(_trackTab switch { TrackTab.NetFix => $"ВСЕ ТРЕКИ · {tracks.Count}", TrackTab.Mine => $"ВСЕ МОИ ТРЕКИ · {tracks.Count}", _ => $"ВСЕ КАРТЫ · {tracks.Count}" }));
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(-5, 0, -5, 0) };
        for (int i = 0; i < tracks.Count; i++)
            cards.Children.Add(TrackCard(tracks[i], GameStatsQueries.BestRankFor(history, tracks[i].Title ?? ""), i));
        if (tracks.Count > 0)
        {
            _trackBody.Children.Add(cards);
        }
        var list = new StackPanel();
        if (tracks.Count == 0)
        {
            string empty = _trackQuery.Length > 0 ? "Ничего не найдено." : _trackTab switch
            {
                TrackTab.Mine => "Своих треков пока нет. Создайте уровень в меню игры или нажмите «Загрузить трек».",
                TrackTab.Osu => "Карт пока нет. Нажмите «Импорт .osz» и выберите карту osu!mania.",
                _ => "Треков NetFix пока нет. Нажмите «Загрузить», чтобы скачать архив с треками."
            };
            list.Children.Add(ConnNote(empty));
            _trackBody.Children.Add(GlowGroup(list));
        }

        if (_trackTab != TrackTab.NetFix)
        {
            _trackBody.Children.Add(FaqGroupHeader("ПОМОЩЬ"));
            var help = new StackPanel();
            help.Children.Add(_trackTab == TrackTab.Mine
                ? FaqQuestionItem(new FaqQuestion("Как загрузить свой трек",
                [
                    "Нажмите «Загрузить трек» и выберите ZIP-архив уровня NetFix, его делает «Экспорт ZIP» в редакторе уровней.",
                    "Свой уровень можно записать в меню игры: «Создать уровень».",
                    "Делитесь уровнями в комментариях Telegram-канала NetFix, лучшие попадут в игру."
                ]), null)
                : FaqQuestionItem(new FaqQuestion("Где взять карты osu!",
                [
                    "Карты лежат на сайте osu.ppy.sh/beatmapsets, включите фильтр «osu!mania» и «4K».",
                    "Скачайте файл .osz и нажмите «Импорт .osz». Если в карте несколько сложностей, NetFix предложит выбрать.",
                    "Для звука нужен ffmpeg, NetFix скачает его сам."
                ]), null));
            _trackBody.Children.Add(GlowGroup(help));
        }
    }

    private Grid TrackInfoRow(string icon, string title, string subtitle, Button? action, Brush? accent = null)
    {
        var row = new Grid { MinHeight = 52, Margin = new Thickness(10, 0, 10, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon(icon, 20));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 10, 6) };
        text.Children.Add(FaqText(title, 14, primary: true));
        var sub = FaqText(subtitle, 12.5, primary: false, top: 2);
        if (accent is not null) sub.Foreground = accent;
        text.Children.Add(sub);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (action is not null)
        {
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
        }
        return row;
    }

    private UIElement? _gameReturnView;

    private void PlayTrack(NoteMap map)
    {
        _gameReturnView = GameMenuView.IsVisible ? GameMenuView : GameTrackSelectView;
        var card = new Border { Tag = map };
        switch (_trackTab)
        {
            case TrackTab.NetFix:
                BuiltInTrackCard_Click(card, null!);
                break;
            case TrackTab.Mine:
                UserLevelCard_Click(card, null!);
                break;
            default:
                OsuLevelCard_Click(card, null!);
                break;
        }
    }

    private Border CoverView(NoteMap map, double height, double radius)
    {
        return new Border
        {
            Height = height, CornerRadius = new CornerRadius(radius),
            Background = new ImageBrush(TrackCover(map)) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center }
        };
    }

    private Grid CoverWithPlay(NoteMap map, double height, double radius, Action onPlay, out Action<bool, bool> setHover, bool large = false)
    {
        var grid = new Grid { Height = height };
        grid.Children.Add(CoverView(map, height, radius));
        var shade = new Border { CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0xA6, 0x00, 0x00, 0x00)), Opacity = 0, IsHitTestVisible = false };
        grid.Children.Add(shade);
        var play = new Button { Style = (Style)FindResource("PillButton"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, MinWidth = large ? 140 : 104 };
        if (large)
        {
            play.Height = 38;
            play.FontSize = 14.5;
        }
        var playContent = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = FaqIcon("LucidePlay", large ? 15 : 13);
        if (icon is Viewbox { Child: System.Windows.Shapes.Path path }) path.Stroke = new SolidColorBrush(NetFix.Services.ThemeService.OnPrimary);
        icon.Margin = new Thickness(0, 0, 6, 0);
        playContent.Children.Add(icon);
        playContent.Children.Add(new TextBlock { Text = "Играть", VerticalAlignment = VerticalAlignment.Center });
        play.Content = playContent;
        WindowChrome.SetIsHitTestVisibleInChrome(play, true);
        play.Click += (_, e) => { e.Handled = true; onPlay(); };
        grid.Children.Add(play);
        setHover = (hover, showButton) =>
        {
            var duration = TimeSpan.FromSeconds(hover ? 0.14 : 0.18);
            shade.BeginAnimation(OpacityProperty, new DoubleAnimation(hover ? 1 : 0, duration));
            play.IsHitTestVisible = hover && showButton;
            play.BeginAnimation(OpacityProperty, new DoubleAnimation(hover && showButton ? 1 : 0, duration));
        };
        return grid;
    }

    private Border TrackCard(NoteMap map, string? bestRank, int index)
    {
        bool canManage = _trackTab != TrackTab.NetFix;
        var body = new StackPanel();
        body.Children.Add(CoverWithPlay(map, 104, 12, () => PlayTrack(map), out var setHover));

        var title = FaqText(map.Title ?? "Без названия", 13.5, primary: true);
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextAlignment = TextAlignment.Center;
        title.Height = 38;
        title.Margin = new Thickness(6, 10, 6, 0);
        title.ToolTip = map.Title;
        body.Children.Add(title);
        string meta = _trackTab == TrackTab.Osu ? $"{map.Notes?.Count ?? 0} нот · 4K" : $"{map.Notes?.Count ?? 0} нот · {map.Bpm:0} BPM";
        var metaText = FaqText(meta, 12, primary: false, top: 2);
        metaText.HorizontalAlignment = HorizontalAlignment.Center;
        body.Children.Add(metaText);

        var bottom = new Grid { Height = 30, Margin = new Thickness(4, 4, 0, 0) };
        var info = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (bestRank is not null)
        {
            info.Children.Add(FaqText("Лучший: ", 12, primary: false));
            var rank = FaqText(bestRank, 12.5, primary: true);
            rank.FontWeight = FontWeights.Bold;
            rank.Foreground = bestRank switch { "S" or "SS" => RankGold, "F" => RankFail, _ => (Brush)FindResource("BrushTextPrimary") };
            info.Children.Add(rank);
        }
        bottom.Children.Add(info);

        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        if (canManage)
        {
            var more = SmallIconButton("LucideEllipsis", "Действия", () =>
            {
                info.Visibility = Visibility.Collapsed;
                actionsRow.Visibility = Visibility.Visible;
                PlayActionsReveal(actionsRow);
            });
            more.HorizontalAlignment = HorizontalAlignment.Right;
            bottom.Children.Add(more);

            var tag = new Button { Tag = map };
            actionsRow.Children.Add(SmallIconButton("LucideDownload", "Экспорт", () =>
            {
                if (_trackTab == TrackTab.Osu) ExportOsuLevel_Click(tag, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                else ExportUserLevel_Click(tag, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }));
            actionsRow.Children.Add(SmallIconButton("LucideFolderOpen", "Открыть папку", () =>
            {
                string dir = map.LevelDir ?? Path.Combine(_trackTab == TrackTab.Osu ? OsuLevelsDir : LevelsDir, map.Title ?? "");
                try
                {
                    if (Directory.Exists(dir))
                    {
                        var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                        start.ArgumentList.Add(dir);
                        System.Diagnostics.Process.Start(start);
                    }
                    else AppendLog($"Папка трека не найдена: {dir}", "warn");
                }
                catch (Exception ex)
                {
                    AppendLog($"Не удалось открыть папку: {ex.Message}", "error");
                }
            }));
            actionsRow.Children.Add(SmallIconButton("LucideImage", "Поставить свою обложку", () => PickTrackCover(map)));
            var delete = SmallIconButton("LucideTrash", "Удалить", () =>
            {
                if (_trackTab == TrackTab.Osu) DeleteOsuLevel_Click(tag, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                else DeleteUserLevel_Click(tag, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            });
            if (delete.Content is Viewbox { Child: System.Windows.Shapes.Path deletePath }) deletePath.Stroke = DiagRed;
            actionsRow.Children.Add(delete);
            actionsRow.Children.Add(SmallIconButton("LucideX", "Закрыть", () =>
            {
                actionsRow.IsHitTestVisible = false;
                var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromSeconds(0.1))
                {
                    EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
                };
                fade.Completed += (_, _) =>
                {
                    actionsRow.BeginAnimation(OpacityProperty, null);
                    actionsRow.Opacity = 1;
                    actionsRow.IsHitTestVisible = true;
                    actionsRow.Visibility = Visibility.Collapsed;
                    info.Visibility = Visibility.Visible;
                    PlayEnterAnimation(info, 6, 0.22);
                };
                actionsRow.BeginAnimation(OpacityProperty, fade);
            }));
            bottom.Children.Add(actionsRow);
            more.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = info });
        }
        body.Children.Add(bottom);

        var button = new Button { Style = (Style)FindResource("GameTileButton"), Tag = TrackTileGlow(map), Content = body, Padding = new Thickness(6, 6, 6, 6) };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => PlayTrack(map);
        button.MouseEnter += (_, _) => setHover(true, true);
        button.MouseLeave += (_, _) => setHover(false, false);
        return new Border { Margin = new Thickness(5, 0, 5, 10), Child = button };
    }

    private static void PlayActionsReveal(System.Windows.Controls.Panel row)
    {
        var spline = new System.Windows.Media.Animation.KeySpline(0.32, 0.72, 0, 1);
        for (int i = 0; i < row.Children.Count; i++)
        {
            if (row.Children[i] is not FrameworkElement item) continue;
            var begin = TimeSpan.FromMilliseconds(i * 28);
            var duration = TimeSpan.FromSeconds(0.24);
            var scale = new ScaleTransform(0.6, 0.6);
            item.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            item.RenderTransform = scale;
            item.Opacity = 0;
            var fade = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { BeginTime = begin };
            fade.KeyFrames.Add(new System.Windows.Media.Animation.SplineDoubleKeyFrame(1, duration, spline));
            var grow = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { BeginTime = begin };
            grow.KeyFrames.Add(new System.Windows.Media.Animation.SplineDoubleKeyFrame(1, duration, spline));
            item.BeginAnimation(OpacityProperty, fade);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }
    }

    private Button SmallIconButton(string icon, string tooltip, Action onClick)
    {
        bool closes = icon == "LucideX";
        var button = new Button
        {
            Style = (Style)FindResource(closes ? "CloseIconButton" : "IconButton"),
            Width = 28,
            Height = 28,
            ToolTip = tooltip
        };
        button.Content = closes ? CreateCloseGlyph(button, 15) : FaqIcon(icon, 15);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, e) => { e.Handled = true; onClick(); };
        return button;
    }

    private void PickTrackCover(NoteMap map)
    {
        if (map.LevelDir is null || !Directory.Exists(map.LevelDir)) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Обложка трека", Filter = "Картинки (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() != true) return;
        string levelDir = map.LevelDir;
        ShowCoverCropper(dialog.FileName, cropped =>
        {
            try
            {
                WriteCoverFile(levelDir, cropped);
                ForgetCover(map);
                RenderTrackBody();
            }
            catch (Exception ex)
            {
                AppendLog($"Не удалось поставить обложку: {ex.Message}", "error");
                ShowNotification("Обложка", $"Не получилось: {ex.Message}", isError: true);
            }
        });
    }

    private void WriteCoverFile(string levelDir, System.Windows.Media.Imaging.BitmapSource image)
    {
        string target = Path.Combine(levelDir, "cover.jpg");
        string temp = target + ".tmp";
        var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using (var stream = File.Create(temp))
            encoder.Save(stream);
        File.Move(temp, target, overwrite: true);
        foreach (var old in CoverFileNames.Select(n => Path.Combine(levelDir, n)).Where(p => File.Exists(p) && !p.Equals(target, StringComparison.OrdinalIgnoreCase)))
        {
            try { File.Delete(old); }
            catch (Exception ex) { AppendLog($"Старая обложка не удалена: {ex.Message}", "warn"); }
        }
        ForgetCoverKey(levelDir);
    }
}
