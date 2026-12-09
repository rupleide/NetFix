using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace NetFix;

public partial class MainWindow
{
    private const string TrackPackIdleText = "Скачается с Яндекс Диска, распакуется сам и появится в «Треках NetFix»";

    private bool _trackPackBusy;
    private string? _trackPackError;
    private readonly List<TextBlock> _trackPackStatusTexts = [];
    private readonly List<Button> _trackPackButtons = [];
    private readonly List<Border> _trackPackBars = [];

    private UIElement? TrackPackOffer(double topMargin)
    {
        if (TrackPackService.IsInstalled) return null;

        var tint = NetFix.Services.ThemeService.Rgb(0x81, 0x8C, 0xF8);
        var layout = new Grid { Margin = new Thickness(14, 14, 16, 14) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var watermark = FaqTintedIcon("LucideDisc3", 92, tint, 0.06);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Center;
        watermark.Margin = new Thickness(0, -20, 120, -20);
        watermark.IsHitTestVisible = false;
        Grid.SetColumn(watermark, 1);
        Grid.SetColumnSpan(watermark, 2);
        layout.Children.Add(watermark);

        layout.Children.Add(new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(14),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0),
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon("LucideDownload", 22, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        var titleRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        titleRow.Children.Add(FaqText("Архив с треками NetFix", 15, primary: true));
        var count = ModCountPill($"{TrackPackService.PackTrackCount} треков", tint);
        count.Margin = new Thickness(8, 0, 0, 0);
        count.VerticalAlignment = VerticalAlignment.Center;
        titleRow.Children.Add(count);
        text.Children.Add(titleRow);

        var status = FaqText(_trackPackBusy ? "Скачиваю…" : _trackPackError ?? TrackPackIdleText, 12.5, primary: false, top: 4);
        status.TextWrapping = TextWrapping.Wrap;
        if (_trackPackError is not null) status.Foreground = DiagRed;
        text.Children.Add(status);
        _trackPackStatusTexts.RemoveAll(t => !t.IsLoaded);
        _trackPackStatusTexts.Add(status);

        if (TrackPackService.BrowseUrl is { } browseUrl)
        {
            var peek = new Button
            {
                Style = (Style)FindResource("TextLinkButton"),
                Content = "Посмотреть содержимое архива",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-6, 2, 0, -4)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(peek, true);
            peek.Click += (_, _) => OpenTrackPackPage(browseUrl);
            text.Children.Add(peek);
        }
        Grid.SetColumn(text, 1);
        layout.Children.Add(text);

        var download = new Button
        {
            Style = (Style)FindResource("PillButton"),
            Content = new TextBlock { Text = _trackPackBusy ? "Загрузка…" : _trackPackError is null ? "Загрузить" : "Повторить" },
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 112,
            IsEnabled = !_trackPackBusy
        };
        WindowChrome.SetIsHitTestVisibleInChrome(download, true);
        download.Click += async (_, _) => await DownloadTrackPackAsync();
        Grid.SetColumn(download, 2);
        layout.Children.Add(download);
        _trackPackButtons.RemoveAll(b => !b.IsLoaded);
        _trackPackButtons.Add(download);

        var bar = new Border
        {
            Height = 2,
            CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(18, 0, 18, 4),
            Background = new SolidColorBrush(tint),
            RenderTransformOrigin = new System.Windows.Point(0, 0.5),
            RenderTransform = new ScaleTransform(0, 1),
            Opacity = _trackPackBusy ? 1 : 0,
            IsHitTestVisible = false
        };
        _trackPackBars.RemoveAll(b => !b.IsLoaded);
        _trackPackBars.Add(bar);

        var card = new Grid();
        card.Children.Add(layout);
        card.Children.Add(bar);
        return GlowGroup(card, topMargin);
    }

    private void OpenTrackPackPage(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось открыть ссылку на архив: {ex.Message}", "error");
        }
    }

    private async Task DownloadTrackPackAsync()
    {
        if (_trackPackBusy) return;
        _trackPackBusy = true;
        _trackPackError = null;
        SetTrackPackState("Скачиваю…", false, "Загрузка…");

        var progress = new Progress<double>(share =>
        {
            SetTrackPackState($"Скачиваю… {share * 100:0}%", false, "Загрузка…");
            foreach (var bar in _trackPackBars)
            {
                bar.Opacity = 1;
                if (bar.RenderTransform is ScaleTransform scale) scale.ScaleX = share;
            }
        });
        try
        {
            int count = await TrackPackService.InstallAsync(progress, CancellationToken.None);
            _builtInTrackCache = null;
            AppendLog($"Архив с треками установлен: {count} шт.", "success");
            ShowNotification("Треки загружены", $"Добавлено треков: {count}. Они в разделе «Треки NetFix».", isError: false);
        }
        catch (Exception ex)
        {
            _trackPackError = "Не получилось скачать. Проверьте интернет и попробуйте ещё раз";
            AppendLog($"Архив с треками не скачался: {ex.Message}", "error");
        }
        finally
        {
            _trackPackBusy = false;
            RefreshGameAfterTrackPack();
        }
    }

    private void SetTrackPackState(string status, bool enabled, string buttonText)
    {
        foreach (var text in _trackPackStatusTexts)
            text.Text = status;
        foreach (var button in _trackPackButtons)
        {
            button.IsEnabled = enabled;
            if (button.Content is TextBlock label) label.Text = buttonText;
        }
    }

    private void RefreshGameAfterTrackPack()
    {
        if (GameTrackSelectView.IsVisible) RenderTrackSelect();
        if (GameMenuView.IsVisible) RenderGameHome();
    }
}
