using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private enum ComponentKind { ZapretV2, ZapretV1, TgWsProxy }

    private enum ComponentState { Checking, UpToDate, UpdateAvailable, Pinned, NotInstalled, CheckFailed }

    private sealed record ComponentInfo(ComponentKind Kind, string Name, string IconKey, string? Installed, string? Latest,
        bool IsActive, ComponentState State);

    private const int TGWS_PICKER = 0;
    private int _componentsRefreshId;
    private int? _versionGeneration;
    private ZapretReleaseList? _zapretReleases;
    private int _zapretReleasesGeneration = ZapretPaths.GenerationV1;
    private ZapretVersionOption? _pickerSelected;

    private static readonly Color ComponentOrange = NetFix.Services.ThemeService.Rgb(0xFB, 0x92, 0x3C);
    private static readonly Color ComponentYellow = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);
    private static readonly Color ComponentNeutral = NetFix.Services.ThemeService.IsLight ? Color.FromRgb(0x52, 0x52, 0x5B) : Color.FromRgb(0xA1, 0xA1, 0xAA);

    private Brush ThemeBrush(string key) => (Brush)FindResource(key);

    private static string? InstalledZapretVersion(int generation) =>
        ZapretPaths.IsInstalled(generation)
            ? ComponentVersionService.GetInstalledZapretVersion(ZapretPaths.ServiceBatFor(generation)) ?? "?"
            : null;

    private static string? InstalledTgWsProxyVersion()
    {
        var path = SettingsService.Load().TgWsProxyPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            path = Path.Combine(ZapretPaths.RootV1, "TgWsProxy.exe");
        return File.Exists(path) ? ComponentVersionService.GetInstalledTgWsProxyVersion(path)?.TrimStart('v') ?? "?" : null;
    }

    private ComponentInfo[] BuildComponentList(string? v2Latest, string? v1Latest, string? tgLatest, bool checking)
    {
        var settings = SettingsService.Load();
        var v2Installed = InstalledZapretVersion(ZapretPaths.GenerationV2);
        var v1Installed = InstalledZapretVersion(ZapretPaths.GenerationV1);
        var tgInstalled = InstalledTgWsProxyVersion();

        ComponentState Resolve(string? installed, string? latest, bool pinned)
        {
            if (installed is null) return ComponentState.NotInstalled;
            if (checking) return ComponentState.Checking;
            if (latest is null) return ComponentState.CheckFailed;
            if (ComponentVersionService.IsNewerVersion(latest, installed)) return ComponentState.UpdateAvailable;
            return pinned ? ComponentState.Pinned : ComponentState.UpToDate;
        }

        return
        [
            new(ComponentKind.ZapretV2, "Zapret 2", "LucideLayers", v2Installed, v2Latest,
                ZapretPaths.Active == ZapretPaths.GenerationV2,
                Resolve(v2Installed, v2Latest, ComponentVersionService.IsZapretPinned(settings, v2Installed))),
            new(ComponentKind.ZapretV1, "Zapret 1", "LucideHistory", v1Installed, v1Latest,
                ZapretPaths.Active == ZapretPaths.GenerationV1,
                Resolve(v1Installed, v1Latest, ComponentVersionService.IsZapretPinned(settings, v1Installed))),
            new(ComponentKind.TgWsProxy, "TgWsProxy", "TelegramLogoIcon", tgInstalled, tgLatest, false,
                Resolve(tgInstalled, tgLatest, false))
        ];
    }

    private async Task RefreshComponentsAsync()
    {
        int id = ++_componentsRefreshId;
        RenderComponents(BuildComponentList(null, null, null, checking: true), animate: ComponentsContainer.Children.Count == 0);

        var v2Task = ZapretVersionService.GetLatestVersionAsync(ZapretPaths.GenerationV2);
        var v1Task = ZapretVersionService.GetLatestVersionAsync(ZapretPaths.GenerationV1);
        var tgTask = ComponentVersionService.GetLatestTgWsProxyVersionAsync();

        try
        {
            await Task.WhenAll(v2Task, v1Task, tgTask);
        }
        catch (Exception ex)
        {
            UiLog($"Компоненты: проверка версий не завершена: {ex.Message}");
        }

        if (id != _componentsRefreshId) return;
        RenderComponents(BuildComponentList(
            v2Task.IsCompletedSuccessfully ? v2Task.Result : null,
            v1Task.IsCompletedSuccessfully ? v1Task.Result : null,
            tgTask.IsCompletedSuccessfully ? tgTask.Result : null,
            checking: false), animate: false);
    }

    private void RenderComponents(IReadOnlyList<ComponentInfo> items, bool animate)
    {
        ComponentsContainer.Children.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0)
                ComponentsContainer.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 0, 10, 0) });
            var row = CreateComponentRow(items[i]);
            ComponentsContainer.Children.Add(row);
            if (animate)
                PlayEnterAnimation(row, 8, 0.2 + i * 0.05);
        }
    }

    private Grid CreateComponentRow(ComponentInfo info)
    {
        var (statusText, statusColor) = info.State switch
        {
            ComponentState.Checking => ("Проверяю…", ComponentNeutral),
            ComponentState.UpToDate => ("Актуально", BackupAccentGreen),
            ComponentState.UpdateAvailable => ("Есть обновление", ComponentOrange),
            ComponentState.Pinned => ("Версия закреплена", ComponentNeutral),
            ComponentState.NotInstalled => ("Не установлен", ComponentNeutral),
            _ => ("Не удалось проверить", ComponentYellow)
        };

        var versionText = info.State switch
        {
            ComponentState.UpdateAvailable => $"{info.Installed} → {info.Latest}",
            ComponentState.NotInstalled => info.Latest is null ? "" : $"доступна {info.Latest}",
            _ => info.Installed ?? ""
        };

        var row = new Grid { MinHeight = 62, Margin = new Thickness(10, 0, 10, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = CreateComponentIcon(info.IconKey, 22, ComponentNeutral);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(-1, 0, 0, 0);
        row.Children.Add(icon);

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(ComponentText(info.Name, 14.5, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary")));
        if (info.IsActive)
            title.Children.Add(CreateActiveBadge());

        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        status.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(statusColor),
            Margin = new Thickness(0, 1, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        status.Children.Add(ComponentText(statusText, 12.5, FontWeights.Normal, new SolidColorBrush(statusColor)));
        if (versionText.Length > 0)
            status.Children.Add(ComponentText($"  ·  {versionText}", 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary")));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 8, 8) };
        text.Children.Add(title);
        text.Children.Add(status);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var action = CreateComponentAction(info);
        if (action is not null)
        {
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
        }
        return row;
    }

    private FrameworkElement? CreateComponentAction(ComponentInfo info)
    {
        if (info.State == ComponentState.Checking) return null;

        int generation = info.Kind switch
        {
            ComponentKind.ZapretV2 => ZapretPaths.GenerationV2,
            ComponentKind.ZapretV1 => ZapretPaths.GenerationV1,
            _ => TGWS_PICKER
        };

        if (info.State is ComponentState.UpdateAvailable or ComponentState.NotInstalled)
        {
            var primary = CreateComponentButton(info.State == ComponentState.NotInstalled ? "Установить" : "Обновить", filled: true);
            primary.Click += (_, _) => RunComponentUpdate(info);

            var more = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 30,
                Height = 30,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Выбрать версию",
                Content = CreateComponentIcon("LucideEllipsis", 20, ComponentNeutral)
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(more, true);
            more.Click += (_, _) => _ = ShowVersionPickerAsync(generation);

            var pair = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pair.Children.Add(primary);
            pair.Children.Add(more);
            return pair;
        }

        if (info.State == ComponentState.CheckFailed && info.Kind == ComponentKind.TgWsProxy)
        {
            var retry = CreateComponentButton("Повторить", filled: false);
            retry.Click += (_, _) => _ = RefreshComponentsAsync();
            return retry;
        }

        var versions = CreateComponentButton("Версии", filled: false);
        versions.Click += (_, _) => _ = ShowVersionPickerAsync(generation);
        return versions;
    }

    private TextBlock ComponentText(string text, double size, FontWeight weight, Brush brush) => new()
    {
        Text = text,
        FontFamily = (FontFamily)FindResource("FontText"),
        FontSize = size,
        FontWeight = weight,
        Foreground = brush,
        VerticalAlignment = VerticalAlignment.Center
    };

    private Button CreateComponentButton(string text, bool filled)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 96,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource(filled ? "PillButton" : "OutlinePillButton")
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private Viewbox CreateComponentIcon(string key, double size, Color color)
    {
        var data = (Geometry)FindResource(key);
        if (!key.StartsWith("Lucide", StringComparison.Ordinal))
        {
            return new Viewbox
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new System.Windows.Shapes.Path
                {
                    Data = data,
                    Width = 20,
                    Height = 20,
                    Margin = new Thickness(2),
                    Stretch = Stretch.Uniform,
                    Fill = new SolidColorBrush(color)
                }
            };
        }
        return new Viewbox
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new System.Windows.Shapes.Path
            {
                Data = data,
                Width = 24,
                Height = 24,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            }
        };
    }

    private const double CloseGlyphEnterSeconds = 0.075;
    private const double CloseGlyphLeaveSeconds = 0.1;

    private Viewbox CreateCloseGlyph(Button button, double size)
    {
        var restColor = NetFix.Services.ThemeService.IsLight ? Color.FromRgb(0x52, 0x52, 0x5B) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        var glyph = CreateComponentIcon("LucideX", size, restColor);
        if (NetFix.Services.ThemeService.IsLight && glyph.Child is System.Windows.Shapes.Path path)
        {
            button.MouseEnter += (_, _) => FadeCloseGlyph(path, restColor, CloseHoverGlyphColor(), CloseGlyphEnterSeconds);
            button.MouseLeave += (_, _) => FadeCloseGlyph(path, CloseHoverGlyphColor(), restColor, CloseGlyphLeaveSeconds);
        }
        return glyph;
    }

    private Color CloseHoverGlyphColor()
    {
        var back = ((SolidColorBrush)ThemeBrush("BrushCloseHover")).Color;
        double luminance = 0.299 * back.R + 0.587 * back.G + 0.114 * back.B;
        return luminance < 160 ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0xB4, 0x23, 0x18);
    }

    private void CloseGlyph_Loaded(object sender, RoutedEventArgs e)
    {
        if (!NetFix.Services.ThemeService.IsLight || sender is not System.Windows.Shapes.Path { Tag: null } path) return;
        DependencyObject? parent = LogicalTreeHelper.GetParent(path);
        while (parent is not null and not Button)
            parent = LogicalTreeHelper.GetParent(parent);
        if (parent is not Button button) return;
        path.Tag = button;
        button.MouseEnter += (_, _) => FadeCloseGlyph(path, CloseRestColor(), CloseHoverGlyphColor(), CloseGlyphEnterSeconds);
        button.MouseLeave += (_, _) => FadeCloseGlyph(path, CloseHoverGlyphColor(), CloseRestColor(), CloseGlyphLeaveSeconds,
            () =>
            {
                if (!button.IsMouseOver) path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Nb_FFFFFFFF");
            });
    }

    private Color CloseRestColor() => ((SolidColorBrush)ThemeBrush("Nb_FFFFFFFF")).Color;

    private static void FadeCloseGlyph(System.Windows.Shapes.Path path, Color from, Color to, double seconds, Action? completed = null)
    {
        var brush = new SolidColorBrush(from);
        path.Stroke = brush;
        var animation = new System.Windows.Media.Animation.ColorAnimation(to, TimeSpan.FromSeconds(seconds));
        if (completed is not null) animation.Completed += (_, _) => completed();
        brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
    }

    private Border CreateActiveBadge()
    {
        var check = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource("LucideCheck"),
            Width = 24,
            Height = 24,
            Stroke = new SolidColorBrush(NetFix.Services.ThemeService.PrimaryFill),
            StrokeThickness = 3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        return new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.PrimaryFill),
            BorderThickness = new Thickness(1.5),
            ToolTip = "Активен",
            Child = new Viewbox { Width = 11, Height = 11, Child = check }
        };
    }

    private Border CreateComponentTag(string text, Color color, Thickness margin) => new()
    {
        Height = 20,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(8, 0, 8, 0),
        Margin = margin,
        Background = new SolidColorBrush(Color.FromArgb(0x22, color.R, color.G, color.B)),
        VerticalAlignment = VerticalAlignment.Center,
        Child = ComponentText(text, 11, FontWeights.SemiBold, new SolidColorBrush(color))
    };

    private async void RunComponentUpdate(ComponentInfo info)
    {
        try
        {
            if (_backupOperationRunning || _isInstalling) return;
            if (info.Kind == ComponentKind.TgWsProxy)
            {
                await RunBackupOperationAsync("Обновление TgWsProxy", showOnMainScreen: false,
                    log => AutoDownloadService.UpdateTgWsProxyAsync(log));
            }
            else
            {
                int generation = info.Kind == ComponentKind.ZapretV2 ? ZapretPaths.GenerationV2 : ZapretPaths.GenerationV1;
                await RunBackupOperationAsync($"Обновление {info.Name}", showOnMainScreen: true,
                    log => ZapretVersionService.UpdateToLatestAsync(generation, log));
            }
        }
        catch (Exception ex)
        {
            UiLog($"Компоненты: ошибка обновления {info.Name}: {ex.Message}");
        }
    }
}
