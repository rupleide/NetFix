using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix.Views;

public partial class ZapretConfigWindow
{
    private static readonly Color ColorWorking = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color ColorPartial = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);
    private static readonly Color ColorNeutral = NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA);
    private static readonly Color ColorFavorite = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);

    private const double ColRadio = 36;
    private const double ColStar = 36;
    private const double ColStatus = 96;
    private const double ColPing = 66;
    private const double ColTests = 56;
    private const double NameLineHeight = 18;
    private const int NameTooltipLength = 36;
    private const double ColMore = 36;
    private const double RowSidePadding = 8;
    private const double NameIndent = 6;

    private enum ConfigFilter { All, Favorites, Partial }
    private enum ConfigSort { Ping, Tests, Name }

    private ConfigFilter _filter = ConfigFilter.All;
    private ConfigSort _sort = ConfigSort.Tests;
    private bool _tableGlowAttached;

    private readonly Dictionary<string, ConfigRow> _rows = [];
    private bool _rowsZapretRunning;

    private sealed class ConfigRow
    {
        public required Border Row { get; init; }
        public required Border SelectLayer { get; init; }
        public required Ellipse RadioRing { get; init; }
        public required Ellipse RadioDot { get; init; }
        public required Ellipse CurrentDot { get; init; }
        public required Controls.SideGlow Glow { get; init; }
        public required Button StarButton { get; init; }
    }

    private Brush ThemeBrush(string key) => (Brush)FindResource(key);

    private static void FadeTo(UIElement element, double to, double seconds)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = new CubicEase { EasingMode = to > element.Opacity ? EasingMode.EaseOut : EasingMode.EaseIn }
        };
        element.BeginAnimation(OpacityProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void PlayEnter(FrameworkElement element, double shift = 10, double seconds = 0.28)
    {
        var ease = new KeySpline(0.32, 0.72, 0, 1);
        var transform = new TranslateTransform(0, shift);
        element.RenderTransform = transform;
        element.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), ease) }
        });
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(shift, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), ease) }
        });
    }

    private Viewbox LucideIcon(string key, double size, Brush stroke, Brush? fill = null) => new()
    {
        Width = size,
        Height = size,
        IsHitTestVisible = false,
        Child = new Path
        {
            Data = (Geometry)FindResource(key),
            Width = 24,
            Height = 24,
            Stroke = stroke,
            Fill = fill,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        }
    };

    private static Border Badge(string text, Color accent) => new()
    {
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(9, 2, 9, 3),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B)),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(accent)
        }
    };

    private void ShowConfigList(bool animateEntrance = true)
    {
        if (_cache is null || !_cache.HasAnyConfigs) return;
        StopIndeterminateAnimation();
        StatusPanel.Visibility = Visibility.Collapsed;
        ProgressBarContainer.Visibility = Visibility.Collapsed;
        LogContainer.Visibility = Visibility.Collapsed;
        ListModeHost.Visibility = Visibility.Visible;

        if (_selectedConfig is null || !_cache.GetSelectableConfigs().Any(c => c.Name == _selectedConfig))
            _selectedConfig = _cache.CurrentConfig;

        if (!_tableGlowAttached)
        {
            Controls.CardGlow.Attach(TableCard, this);
            _tableGlowAttached = true;
        }

        RenderCurrentCard();
        RenderFilterPills();
        RenderTableHeader();
        RenderRows();

        if (animateEntrance) PlayEnter(ListModeHost);

        SetMainButton(SecondaryBtn, PrimaryBtn);
        SecondaryBtn.Content = "Применить";
        PrimaryBtn.Content = "Проверить конфиг";
        PrimaryBtn.Visibility = Visibility.Visible;
        CheckAllLink.Visibility = Visibility.Visible;
        GenevaLink.Visibility = Visibility.Visible;
    }

    private void HideListMode()
    {
        ListModeHost.Visibility = Visibility.Collapsed;
        CheckAllLink.Visibility = Visibility.Collapsed;
        GenevaLink.Visibility = Visibility.Collapsed;
    }

    private ZapretConfig? FindConfig(string? name) =>
        string.IsNullOrEmpty(name) || _cache is null ? null : _cache.GetSelectableConfigs().FirstOrDefault(c => c.Name == name);

    private void RenderCurrentCard()
    {
        var current = FindConfig(_cache?.CurrentConfig);
        bool running = IsZapretRunning();
        Color accent = current is null || !running ? ColorNeutral : current.IsValid || current.IsFromMod ? ColorWorking : ColorPartial;

        CurrentIconTile.Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B));
        CurrentIcon.Stroke = new SolidColorBrush(accent);
        CurrentBadge.Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B));
        CurrentBadgeText.Foreground = new SolidColorBrush(accent);

        if (current is null)
        {
            CurrentTitle.Text = "Конфиг не выбран";
            CurrentDetails.Text = "Выберите конфиг в списке и нажмите «Применить».";
            CurrentBadgeText.Text = "Нет";
            return;
        }

        CurrentTitle.Text = running ? "Сейчас работает" : "Выбран конфиг";
        var parts = new List<string> { current.DisplayName };
        if (!current.IsFromMod)
        {
            parts.Add(current.PingText);
            parts.Add($"{current.SuccessCount}/{current.TotalTests}");
        }
        string? tested = LastTestedText();
        if (tested is not null) parts.Add(tested);
        CurrentDetails.Text = string.Join(" · ", parts);
        CurrentBadgeText.Text = !running ? "Выключен" : current.IsValid || current.IsFromMod ? "Работает" : "Частично";
    }

    private static bool IsZapretRunning()
    {
        try { return DiagnosticsEngine.CheckAppStatus().ZapretRunning; }
        catch (Exception ex)
        {
            Console.WriteLine($"Статус Zapret не определён: {ex.Message}");
            return false;
        }
    }

    private string? LastTestedText()
    {
        if (_cache is null || !DateTime.TryParse(_cache.LastTested, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var tested))
            return null;
        var day = tested.Date;
        if (day == DateTime.Today) return $"проверено сегодня в {tested:HH:mm}";
        if (day == DateTime.Today.AddDays(-1)) return $"проверено вчера в {tested:HH:mm}";
        return $"проверено {tested:dd.MM}";
    }

    private void RenderFilterPills()
    {
        FilterPills.Children.Clear();
        void Pill(ConfigFilter filter, string text)
        {
            bool active = _filter == filter;
            var button = new Button
            {
                Style = (Style)FindResource(active ? "PillButton" : "OutlinePillButton"),
                Content = new TextBlock { Text = text },
                Margin = new Thickness(0, 0, 8, 0),
                MinWidth = 64
            };
            button.Click += (_, _) =>
            {
                if (_filter == filter) return;
                _filter = filter;
                RenderFilterPills();
                RenderRows();
                PlayEnter(RowsHost, 6, 0.22);
            };
            FilterPills.Children.Add(button);
        }
        Pill(ConfigFilter.All, "Все");
        Pill(ConfigFilter.Favorites, "Избранные");
        if (_cache?.PartialConfigs.Count > 0) Pill(ConfigFilter.Partial, "Частичные");
        SortLabel.Text = SortTitle(_sort);
    }

    private static string SortTitle(ConfigSort sort) => sort switch
    {
        ConfigSort.Tests => "По тестам",
        ConfigSort.Name => "По имени",
        _ => "По пингу"
    };

    private void SortBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ActionMenuBelow"),
            PlacementTarget = SortBtn,
            MinWidth = 180
        };
        foreach (var sort in new[] { ConfigSort.Ping, ConfigSort.Tests, ConfigSort.Name })
        {
            var item = new MenuItem { Style = (Style)FindResource("ActionMenuItem"), Header = MenuHeader(_sort == sort ? "LucideCheck" : null, SortTitle(sort)) };
            item.Click += (_, _) =>
            {
                if (_sort == sort) return;
                _sort = sort;
                SortLabel.Text = SortTitle(sort);
                RenderRows();
                PlayEnter(RowsHost, 6, 0.22);
            };
            menu.Items.Add(item);
        }
        NetFix.Controls.MenuToggle.Open(menu);
    }

    private UIElement MenuHeader(string? iconKey, string text, Brush? color = null)
    {
        var brush = color ?? ThemeBrush("BrushTextPrimary");
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var slot = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        if (iconKey is not null) slot.Children.Add(LucideIcon(iconKey, 15, brush));
        panel.Children.Add(slot);
        panel.Children.Add(new TextBlock { Text = text, Foreground = brush, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private List<ZapretConfig> VisibleConfigs()
    {
        if (_cache is null) return [];
        var favorites = _cache.FavoriteConfigs ?? [];
        IEnumerable<ZapretConfig> source = _cache.GetSelectableConfigs();
        source = _filter switch
        {
            ConfigFilter.Favorites => source.Where(c => favorites.Contains(c.Name)),
            ConfigFilter.Partial => source.Where(c => !c.IsValid && !c.IsFromMod),
            _ => source
        };
        var ordered = source.OrderByDescending(c => favorites.Contains(c.Name));
        ordered = _sort switch
        {
            ConfigSort.Tests => ordered.ThenByDescending(c => c.IsFromMod ? -1 : c.SuccessCount).ThenBy(c => c.PingSortKey),
            ConfigSort.Name => ordered.ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered.ThenByDescending(c => c.IsValid || c.IsFromMod).ThenBy(c => c.IsFromMod ? int.MaxValue : c.PingSortKey)
        };
        return ordered.ToList();
    }

    private Grid TableColumns()
    {
        var grid = new Grid { Margin = new Thickness(RowSidePadding, 0, RowSidePadding, 0) };
        foreach (var width in new[] { ColRadio, ColStar, double.NaN, ColStatus, ColPing, ColTests, ColMore })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(width) ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
        return grid;
    }

    private void RenderTableHeader()
    {
        TableHeader.Children.Clear();
        var grid = TableColumns();
        void Head(string text, int column, HorizontalAlignment alignment = HorizontalAlignment.Center)
        {
            var label = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = alignment,
                Margin = column == 2 ? new Thickness(NameIndent, 0, 0, 0) : new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("BrushTextSecondary")
            };
            Grid.SetColumn(label, column);
            grid.Children.Add(label);
        }
        Head("Конфиг", 2, HorizontalAlignment.Left);
        Head("Статус", 3);
        Head("Пинг", 4);
        Head("Тесты", 5);
        TableHeader.Children.Add(grid);
    }

    private void RenderRows()
    {
        RowsHost.Children.Clear();
        _rows.Clear();
        var configs = VisibleConfigs();
        _rowsZapretRunning = IsZapretRunning();
        foreach (var config in configs)
            RowsHost.Children.Add(BuildConfigRow(config));

        EmptyFilterText.Text = _filter == ConfigFilter.Favorites
            ? "Избранных конфигов пока нет. Нажмите звёздочку у конфига, чтобы он всегда был сверху."
            : "Здесь пока пусто.";
        EmptyFilterText.Visibility = configs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RowsScroll.ScrollToTop();
    }

    private Border BuildConfigRow(ZapretConfig config)
    {
        bool isCurrent = config.Name == _cache?.CurrentConfig;
        bool isSelected = config.Name == _selectedConfig;
        bool isFavorite = _cache?.FavoriteConfigs?.Contains(config.Name) == true;

        var hoverLayer = new Border { CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x0A, 0xFF, 0xFF, 0xFF)), Opacity = 0 };
        var selectLayer = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x0F, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Opacity = isSelected ? 1 : 0
        };

        var radioRing = new Ellipse
        {
            Width = 16,
            Height = 16,
            StrokeThickness = 1.5,
            Stroke = new SolidColorBrush(isSelected ? NetFix.Services.ThemeService.PrimaryFill : NetFix.Services.ThemeService.Argb(0x55, 0xFF, 0xFF, 0xFF))
        };
        var radioDot = new Ellipse { Width = 8, Height = 8, Fill = ThemeBrush("BrushTextPrimary"), Opacity = isSelected ? 1 : 0 };
        var radio = new Grid { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { radioRing, radioDot } };

        var star = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 28,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = isFavorite ? "Убрать из избранного" : "В избранное",
            Content = StarIcon(isFavorite)
        };
        star.Click += (_, e) =>
        {
            e.Handled = true;
            ToggleFavorite(config.Name);
        };
        star.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount >= 2) e.Handled = true; };

        var currentDot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = new SolidColorBrush(ColorWorking),
            Margin = new Thickness(0, 1, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Применён сейчас",
            Visibility = isCurrent ? Visibility.Visible : Visibility.Collapsed
        };
        var name = new TextBlock
        {
            Text = config.DisplayName,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = NameLineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = NameLineHeight * 2,
            ToolTip = config.DisplayName.Length > NameTooltipLength ? config.DisplayName : null,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeBrush("BrushTextPrimary")
        };
        var nameRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(currentDot, Dock.Left);
        nameRow.Children.Add(currentDot);
        nameRow.Children.Add(name);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(NameIndent, 0, 8, 0), Children = { nameRow } };
        string? subtitle = ConfigSubtitle(config);
        if (subtitle is not null)
        {
            texts.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = ThemeBrush("BrushTextSecondary")
            });
        }

        var status = config.IsFromMod ? Badge("Мод", ColorNeutral)
            : config.IsValid ? Badge("Работает", ColorWorking)
            : Badge("Частично", ColorPartial);
        status.HorizontalAlignment = HorizontalAlignment.Center;

        var ping = CellText(config.IsFromMod || config.AveragePing <= 0 ? "-" : $"{config.AveragePing} мс");
        var tests = CellText(config.IsFromMod ? "-" : $"{config.SuccessCount}/{config.TotalTests}");

        var more = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 28,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Действия",
            Content = LucideIcon("LucideEllipsis", 16, ThemeBrush("BrushTextPrimary"))
        };
        more.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount >= 2) e.Handled = true; };

        var row = new Border { Cursor = Cursors.Hand, Background = Brushes.Transparent, MinHeight = 50, Margin = new Thickness(0, 0, 0, 2) };
        more.Click += (_, e) =>
        {
            e.Handled = true;
            OpenRowMenu(config, more, row, hoverLayer);
        };

        var content = TableColumns();
        content.Margin = new Thickness(RowSidePadding, 7, RowSidePadding, 7);
        Grid.SetColumn(star, 1);
        Grid.SetColumn(texts, 2);
        Grid.SetColumn(status, 3);
        Grid.SetColumn(ping, 4);
        Grid.SetColumn(tests, 5);
        Grid.SetColumn(more, 6);
        content.Children.Add(radio);
        content.Children.Add(star);
        content.Children.Add(texts);
        content.Children.Add(status);
        content.Children.Add(ping);
        content.Children.Add(tests);
        content.Children.Add(more);

        var glow = new Controls.SideGlow { Inset = 0, Radius = 16, BarShift = 14, Tint = Controls.SideGlow.Running };
        glow.SetActive(isCurrent && _rowsZapretRunning);
        row.Child = new Grid { Children = { hoverLayer, selectLayer, glow, content } };
        row.MouseEnter += (_, _) => FadeTo(hoverLayer, 1, 0.075);
        row.MouseLeave += (_, _) => ReleaseRow(row, hoverLayer, config.Name);
        SoundService.Wire(row, UIElement.MouseLeftButtonDownEvent);
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                _selectedConfig = config.Name;
                SecondaryBtn_Click(row, e);
                return;
            }
            SelectConfig(config.Name);
        };

        _rows[config.Name] = new ConfigRow
        {
            Row = row,
            SelectLayer = selectLayer,
            RadioRing = radioRing,
            RadioDot = radioDot,
            CurrentDot = currentDot,
            Glow = glow,
            StarButton = star
        };
        return row;
    }

    private TextBlock CellText(string text) => new()
    {
        Text = text,
        FontSize = 13,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = ThemeBrush("BrushTextPrimary")
    };

    private Viewbox StarIcon(bool isFavorite)
    {
        var favorite = new SolidColorBrush(ColorFavorite);
        return isFavorite
            ? LucideIcon("LucideStar", 16, favorite, favorite)
            : LucideIcon("LucideStar", 16, ThemeBrush("BrushTextSecondary"));
    }

    private static string? ConfigSubtitle(ZapretConfig config)
    {
        if (config.IsFromMod) return $"Из мода «{config.ModName ?? "без названия"}»";
        if (!string.IsNullOrWhiteSpace(config.CustomName) && config.CustomName != config.Name) return config.Name;
        return null;
    }

    private void OpenRowMenu(ZapretConfig config, Button anchor, Border row, UIElement hoverLayer)
    {
        if (NetFix.Controls.MenuToggle.ClosedByThisPress(anchor)) return;
        bool isFavorite = _cache?.FavoriteConfigs?.Contains(config.Name) == true;
        _activeDialogConfigName = config.Name;
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ActionMenuBelow"),
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            HorizontalOffset = -150,
            MinWidth = 190
        };
        MenuItem Item(string icon, string text, Action action, Brush? color = null)
        {
            var item = new MenuItem { Style = (Style)FindResource("ActionMenuItem"), Header = MenuHeader(icon, text, color) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        bool dialogOpened = false;
        Item("LucideFlaskConical", "Проверить конфиг", () =>
        {
            SelectConfig(config.Name);
            _ = TestCurrentConfigAsync(config.Name);
        });
        Item("LucidePencil", "Переименовать", () =>
        {
            dialogOpened = true;
            ShowConfigEditDialog(config, onClosed: CloseRowDialog(row, hoverLayer, config.Name));
        });
        Item("LucideStar", isFavorite ? "Убрать из избранного" : "В избранное", () => ToggleFavorite(config.Name));
        if (!config.IsFromMod)
        {
            Item("LucideTrash", "Удалить из списка", () =>
            {
                dialogOpened = true;
                ShowConfigConfirmDelete(config.DisplayName, () => DeleteConfig(config.Name), onClosed: CloseRowDialog(row, hoverLayer, config.Name));
            });
        }
        menu.Closed += (_, _) =>
        {
            if (dialogOpened) return;
            _activeDialogConfigName = null;
            ReleaseRow(row, hoverLayer, config.Name);
        };
        NetFix.Controls.MenuToggle.Open(menu);
    }

    private void ReleaseRow(Border row, UIElement hoverLayer, string configName)
    {
        if (row.IsMouseOver || _activeDialogConfigName == configName) return;
        FadeTo(hoverLayer, 0, 0.1);
    }

    private Action CloseRowDialog(Border row, UIElement hoverLayer, string configName) => () =>
    {
        _activeDialogConfigName = null;
        ReleaseRow(row, hoverLayer, configName);
    };

    private void SelectConfig(string configName)
    {
        if (_selectedConfig == configName) return;
        if (_selectedConfig is not null && _rows.TryGetValue(_selectedConfig, out var previous))
            SetRowSelected(previous, false);
        _selectedConfig = configName;
        if (_rows.TryGetValue(configName, out var next))
            SetRowSelected(next, true);
    }

    private static void SetRowSelected(ConfigRow row, bool selected)
    {
        FadeTo(row.SelectLayer, selected ? 1 : 0, selected ? 0.12 : 0.1);
        FadeTo(row.RadioDot, selected ? 1 : 0, selected ? 0.12 : 0.1);
        var target = selected ? NetFix.Services.ThemeService.PrimaryFill : NetFix.Services.ThemeService.Argb(0x55, 0xFF, 0xFF, 0xFF);
        var ring = (SolidColorBrush)row.RadioRing.Stroke;
        ring.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromSeconds(0.12)));
    }

    private void ToggleFavorite(string configName)
    {
        if (_cache is null) return;
        bool added = !_cache.FavoriteConfigs.Remove(configName);
        if (added) _cache.FavoriteConfigs.Add(configName);
        ZapretConfigService.SaveCache(_cache);

        if (_filter == ConfigFilter.Favorites || !_rows.TryGetValue(configName, out var entry))
        {
            RenderRows();
            return;
        }
        entry.StarButton.Content = StarIcon(added);
        entry.StarButton.ToolTip = added ? "Убрать из избранного" : "В избранное";
        PlayEnter((FrameworkElement)entry.StarButton.Content, 3, 0.2);
        ReorderRows();
    }

    private void ReorderRows()
    {
        var order = VisibleConfigs();
        for (int target = 0; target < order.Count; target++)
        {
            if (!_rows.TryGetValue(order[target].Name, out var entry)) continue;
            int current = RowsHost.Children.IndexOf(entry.Row);
            if (current < 0 || current == target) continue;
            RowsHost.Children.RemoveAt(current);
            RowsHost.Children.Insert(Math.Min(target, RowsHost.Children.Count), entry.Row);
            PlayEnter(entry.Row, 6, 0.22);
        }
    }

    private void DeleteConfig(string configName)
    {
        _activeDialogConfigName = null;
        if (_cache is null) return;
        _cache.ValidConfigs.RemoveAll(c => c.Name == configName);
        _cache.PartialConfigs.RemoveAll(c => c.Name == configName);
        _cache.FavoriteConfigs.Remove(configName);
        if (_cache.CurrentConfig == configName)
            _cache.CurrentConfig = _cache.GetSelectableConfigs().FirstOrDefault(c => c.Name != configName)?.Name ?? "";
        if (_selectedConfig == configName)
            _selectedConfig = _cache.CurrentConfig;
        ZapretConfigService.SaveCache(_cache);
        if (!_cache.HasAnyConfigs)
        {
            HideListMode();
            ShowWarningNoCache();
            return;
        }
        if (_rows.TryGetValue(configName, out var entry))
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.14)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) =>
            {
                RowsHost.Children.Remove(entry.Row);
                _rows.Remove(configName);
                RenderCurrentCard();
                RenderFilterPills();
                if (RowsHost.Children.Count == 0) RenderRows();
            };
            entry.Row.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            RenderRows();
        }
    }

    private async Task AnimateConfigActivationAsync(string oldConfigName, string newConfigName)
    {
        if (!string.IsNullOrEmpty(oldConfigName) && oldConfigName != newConfigName && _rows.TryGetValue(oldConfigName, out var oldRow))
        {
            var dot = oldRow.CurrentDot;
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.12)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            fadeOut.Completed += (_, _) => dot.Visibility = Visibility.Collapsed;
            dot.BeginAnimation(OpacityProperty, fadeOut);
        }

        _rowsZapretRunning = IsZapretRunning();
        foreach (var (name, entry) in _rows)
            entry.Glow.SetActive(name == newConfigName && _rowsZapretRunning);

        if (_rows.TryGetValue(newConfigName, out var newRow))
        {
            newRow.CurrentDot.Visibility = Visibility.Visible;
            PlayEnter(newRow.CurrentDot, 4, 0.24);
        }
        RenderCurrentCard();
        PlayEnter(CurrentCard, 4, 0.24);

        await Task.Delay(900);
    }
}
