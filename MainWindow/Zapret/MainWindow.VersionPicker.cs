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

namespace NetFix;

public partial class MainWindow
{
    private const int VERSION_PICKER_MAX_HEIGHT = 252;

    private static ZapretVersionOption CreateVersionOption(ZapretRelease release, int index, string? installed)
    {
        var (badge, kind) = release.Version == installed ? ("Установлена", "installed")
            : release.IsEmbedded ? ("Встроенная", "embedded")
            : index == 0 ? ("Последняя", "latest")
            : ("", "");
        var caption = release.IsEmbedded ? "в составе NetFix" : release.PublishedAt?.ToString("dd.MM.yyyy") ?? "";
        return new ZapretVersionOption(release, release.Version, caption, badge, kind, IsLatest: index == 0 && !release.IsEmbedded);
    }

    private void HideVersionPicker()
    {
        _versionGeneration = null;
        _pickerSelected = null;
        SmoothClear(VersionPickerHost);
    }

    private async Task ShowVersionPickerAsync(int generation)
    {
        try
        {
            if (_backupOperationRunning) return;
            if (_versionGeneration == generation && VersionPickerHost.Children.Count > 0)
            {
                HideVersionPicker();
                return;
            }
            _versionGeneration = generation;
            _pickerSelected = null;
            var name = PickerName(generation);

            VersionPickerHost.Children.Clear();
            var head = new Grid { Margin = new Thickness(8, 16, 0, 7), Height = 28 };
            head.Children.Add(new TextBlock
            {
                Text = $"ВЕРСИИ {name.ToUpperInvariant()}",
                FontFamily = (FontFamily)FindResource("FontText"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("BrushTextSecondary"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var close = new Button { Content = "Закрыть", Style = (Style)FindResource("TextLinkButton"), HorizontalAlignment = HorizontalAlignment.Right };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true);
            close.Click += (_, _) => HideVersionPicker();
            head.Children.Add(close);

            var body = new StackPanel();
            body.Children.Add(PickerMessage("Загружаю список версий…", ThemeBrush("BrushTextSecondary")));
            var card = new Border
            {
                Background = ThemeBrush("BrushSurface"),
                BorderBrush = ThemeBrush("BrushBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(4),
                Child = body
            };
            AddCardGlow(card, GrayTileGlow());
            SmoothShow(VersionPickerHost, head, card);
            PlayEnterAnimation(VersionPickerHost, 8, 0.2);
            VersionPickerHost.BringIntoView();

            var installed = generation == TGWS_PICKER ? InstalledTgWsProxyVersion() : InstalledZapretVersion(generation);
            if (_zapretReleases is null || _zapretReleases.Warning is not null || _zapretReleasesGeneration != generation)
            {
                _zapretReleasesGeneration = generation;
                _zapretReleases = generation == TGWS_PICKER
                    ? await AutoDownloadService.GetTgWsProxyReleasesAsync()
                    : await ZapretVersionService.GetAvailableAsync(generation: generation);
            }
            if (_versionGeneration != generation) return;

            var options = _zapretReleases.Releases
                .Select((release, index) => CreateVersionOption(release, index, installed))
                .ToList();
            _pickerSelected = options.FirstOrDefault(o => o.Version != installed) ?? options.FirstOrDefault();
            RenderVersionPicker(body, generation, name, options, installed, _zapretReleases.Warning);
        }
        catch (Exception ex)
        {
            UiLog($"Версии: не удалось открыть список: {ex.Message}");
            if (VersionPickerHost.Children.Count > 1 && VersionPickerHost.Children[1] is Border { Child: StackPanel failedBody })
            {
                failedBody.Children.Clear();
                failedBody.Children.Add(PickerMessage("Не удалось загрузить список версий. Повторите позже.", new SolidColorBrush(ComponentYellow)));
            }
        }
    }

    private static string PickerName(int generation) => generation switch
    {
        TGWS_PICKER => "TgWsProxy",
        ZapretPaths.GenerationV2 => "Zapret 2",
        _ => "Zapret 1"
    };

    private TextBlock PickerMessage(string text, Brush brush) => new()
    {
        Text = text,
        FontFamily = (FontFamily)FindResource("FontText"),
        FontSize = 12.5,
        Foreground = brush,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(12, 12, 12, 12)
    };

    private void RenderVersionPicker(StackPanel body, int generation, string name, IReadOnlyList<ZapretVersionOption> options,
        string? installed, string? warning)
    {
        body.Children.Clear();
        if (warning is not null)
            body.Children.Add(PickerMessage(warning, new SolidColorBrush(ComponentYellow)));

        if (options.Count == 0)
        {
            body.Children.Add(PickerMessage("Список версий недоступен", ThemeBrush("BrushTextSecondary")));
            return;
        }

        var list = new StackPanel();
        for (int i = 0; i < options.Count; i++)
        {
            if (i > 0)
                list.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 0, 10, 0) });
            list.Children.Add(CreatePickerRow(options[i], body, generation, name, options, installed, warning));
        }
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = VERSION_PICKER_MAX_HEIGHT,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = list
        });

        body.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 4, 10, 0) });

        var selected = _pickerSelected;
        bool alreadyInstalled = selected is not null && selected.Version == installed;
        if (selected is { IsLatest: false } && !alreadyInstalled)
            body.Children.Add(CreateVersionWarning(generation == TGWS_PICKER
                ? "После установки старой версии TgWsProxy ваш Telegram может перестать подключаться."
                : "Это не последняя версия: напоминать об обновлении не буду, пока не нажмёте «Обновить»."));

        var install = CreateComponentButton(selected is null ? "Установить" : $"Установить {selected.Version}", filled: true);
        install.MinWidth = 112;
        install.IsEnabled = selected is not null && !alreadyInstalled && !_backupOperationRunning;
        install.Click += (_, _) => ConfirmVersionInstall(generation, name);
        var cancel = CreateComponentButton("Закрыть", filled: false);
        cancel.MinWidth = 96;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.Click += (_, _) => HideVersionPicker();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 10) };
        buttons.Children.Add(install);
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);
    }

    private Border CreateVersionWarning(string text)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = CreateComponentIcon("LucideTriangleAlert", 16, ComponentYellow);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 8, 0);
        row.Children.Add(icon);
        var label = ComponentText(text, 12, FontWeights.Normal, new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5)));
        label.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return new Border
        {
            Margin = new Thickness(8, 10, 8, 0),
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x1A, 0xEA, 0xB3, 0x08)),
            BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x4D, 0xEA, 0xB3, 0x08)),
            BorderThickness = new Thickness(1),
            Child = row
        };
    }

    private Button CreatePickerRow(ZapretVersionOption option, StackPanel body, int generation, string name,
        IReadOnlyList<ZapretVersionOption> options, string? installed, string? warning)
    {
        bool isSelected = _pickerSelected?.Version == option.Version;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (isSelected)
        {
            var check = CreateComponentIcon("LucideCheck", 18, NetFix.Services.ThemeService.White);
            check.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(check);
        }

        var text = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(ComponentText(option.Version, 14.5, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary")));
        if (option.Caption.Length > 0)
            text.Children.Add(ComponentText($"  ·  {option.Caption}", 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary")));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (option.Badge.Length > 0)
        {
            var color = option.BadgeKind switch
            {
                "installed" => BackupAccentGreen,
                "latest" => ComponentOrange,
                _ => ComponentNeutral
            };
            var badge = ComponentText(option.Badge, 12, FontWeights.SemiBold, new SolidColorBrush(color));
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);
        }

        var row = new Button { Style = (Style)FindResource("ServiceRowButton"), Content = grid, Height = 42 };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Click += (_, _) =>
        {
            _pickerSelected = option;
            RenderVersionPicker(body, generation, name, options, installed, warning);
        };
        return row;
    }

    private void ConfirmVersionInstall(int generation, string name)
    {
        if (_pickerSelected is not { Release: var release } option) return;

        bool isTg = generation == TGWS_PICKER;
        var pinNote = option.IsLatest || isTg
            ? ""
            : "\n\nЭто не последняя версия: напоминать об обновлении не буду, пока не нажмёте «Обновить».";
        var body = isTg
            ? "Файл TgWsProxy будет заменён выбранной версией. Если он работал, запущу его снова.\n\nПеред заменой будет сделана резервная копия."
            : $"Файлы {name} будут заменены. Ваши списки доменов, game filter, IPSet, стратегии модов и TgWsProxy сохранятся.\n\nПеред заменой будет сделана резервная копия, а если что-то пойдёт не так, прежнее состояние вернётся само.";
        ShowBackupConfirmDialog(
            $"Установить {name} {release.Version}?",
            body + pinNote,
            "Установить", BackupAccentBlue,
            () =>
            {
                UiLog($"Откат: подтверждена установка {name} {release.Version}");
                HideVersionPicker();
                _ = RunBackupOperationAsync($"Установка {name} {release.Version}", showOnMainScreen: !isTg,
                    log => isTg
                        ? AutoDownloadService.UpdateTgWsProxyAsync(log, release)
                        : ZapretVersionService.InstallAsync(release, pinVersion: !option.IsLatest, log, generation));
            });
    }
}
