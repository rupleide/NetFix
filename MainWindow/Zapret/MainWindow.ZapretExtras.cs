using System.Windows;
using System.Windows.Controls;
using NetFix.Services;
using Button = System.Windows.Controls.Button;

namespace NetFix;

public partial class MainWindow
{
    private string[] _youtubeWsModeNames = [];

    private static (string Label, string Title, string Hint) DescribeYoutubeWsMode(string mode) => mode switch
    {
        ZapretYoutubeWs.Disabled => ("Выкл.", "Выключен", "Видео идёт обычной стратегией. Выберите, если с включённым режимом стало медленнее или пропали превью."),
        "ws-fake" => ("Fake", "ws-fake", "Другой способ того же режима. Пробуйте, если с Disorder видео не грузится."),
        ZapretYoutubeWs.DefaultMode => ("Disorder", "ws-disorder", "Стоит по умолчанию в самом Zapret. Начните с него."),
        "ws-disorder2" => ("Disorder 2", "ws-disorder2", "Пробуйте, если с Disorder плеер зависает, падает качество или не грузятся превью."),
        _ => (mode.StartsWith("ws-", StringComparison.Ordinal) ? mode[3..] : mode, mode, "Новый режим из установленной версии Zapret.")
    };

    private void LoadYoutubeWsState(string zapretDir)
    {
        bool supported = ZapretYoutubeWs.IsSupported(zapretDir);
        YoutubeWsSection.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
        if (!supported) return;

        BuildYoutubeWsSegments(ZapretYoutubeWs.GetModes(zapretDir).Select(m => m.Name).ToArray());
        UpdateYoutubeWsUi(ZapretYoutubeWs.GetMode(zapretDir));
    }

    private void BuildYoutubeWsSegments(string[] modes)
    {
        if (_youtubeWsModeNames.SequenceEqual(modes)) return;
        _youtubeWsModeNames = modes;

        foreach (var old in YoutubeWsGrid.Children.OfType<Button>().ToList())
            YoutubeWsGrid.Children.Remove(old);
        YoutubeWsGrid.ColumnDefinitions.Clear();
        YoutubeWsLabels.ColumnDefinitions.Clear();
        YoutubeWsLabels.Children.Clear();

        int labelsPosition = YoutubeWsGrid.Children.IndexOf(YoutubeWsLabels);
        for (int i = 0; i < modes.Length; i++)
        {
            var (label, title, hint) = DescribeYoutubeWsMode(modes[i]);
            YoutubeWsGrid.ColumnDefinitions.Add(new ColumnDefinition());
            YoutubeWsLabels.ColumnDefinitions.Add(new ColumnDefinition());

            var button = new Button
            {
                Content = label,
                Tag = modes[i],
                Style = (Style)FindResource("SegmentOption"),
                ToolTip = CreateSegmentToolTip(title, hint)
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += YoutubeWsMode_Click;
            Grid.SetColumn(button, i);
            YoutubeWsGrid.Children.Insert(labelsPosition + i, button);

            var text = new TextBlock
            {
                Text = label,
                FontFamily = (System.Windows.Media.FontFamily)FindResource("FontText"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "BrushOnPrimary");
            Grid.SetColumn(text, i);
            YoutubeWsLabels.Children.Add(text);
        }
        Grid.SetColumnSpan(YoutubeWsLabels, Math.Max(1, modes.Length));
    }

    private System.Windows.Controls.ToolTip CreateSegmentToolTip(string title, string hint)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("NfToolTipTitle") });
        panel.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("NfToolTipBody") });
        return new System.Windows.Controls.ToolTip { Style = (Style)FindResource("NfRichToolTip"), Content = panel };
    }

    private void UpdateYoutubeWsUi(string mode)
    {
        MoveSegmentThumb(YoutubeWsThumb, YoutubeWsThumbShift, Math.Max(0, Array.IndexOf(_youtubeWsModeNames, mode)));

        bool enabled = mode != ZapretYoutubeWs.Disabled;
        YoutubeWsStatusText.Text = enabled ? DescribeYoutubeWsMode(mode).Title : "выключен";
        YoutubeWsStatusText.Foreground = enabled ? ExtraStatusActiveBrush : ExtraStatusMutedBrush;
    }

    private void YoutubeWsMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode } button) return;
        HideSegmentHover(button);

        var zapretDir = GetZapretDirectoryPath();
        if (mode == ZapretYoutubeWs.GetMode(zapretDir)) return;

        CaptureExtraStateBeforeChange(zapretDir);
        if (!ZapretYoutubeWs.SetMode(zapretDir, mode))
        {
            YoutubeWsStatusText.Text = "не удалось сохранить";
            YoutubeWsStatusText.Foreground = ExtraStatusWarnBrush;
            return;
        }
        UpdateYoutubeWsUi(mode);
        RefreshExtraRestartNotice(zapretDir);
        MarkYoutubeWsModeTouched();
    }

    private void CaptureExtraStateBeforeChange(string zapretDir)
    {
        if (ExtraRestartNoticeBorder.Visibility == Visibility.Visible && ExtraRestartNoticeBorder.Tag is not "closing") return;

        _savedGameFilterMode = ZapretOptionsService.GetGameFilterMode(zapretDir);
        _savedIPSetMode = ZapretOptionsService.GetIPSetMode(zapretDir, out _);
        _savedYoutubeWsMode = ZapretYoutubeWs.IsSupported(zapretDir) ? ZapretYoutubeWs.GetMode(zapretDir) : null;
    }

    private void RefreshExtraRestartNotice(string zapretDir)
    {
        bool hasChanges =
            (_savedGameFilterMode.HasValue && ZapretOptionsService.GetGameFilterMode(zapretDir) != _savedGameFilterMode.Value)
            || (_savedIPSetMode.HasValue && ZapretOptionsService.GetIPSetMode(zapretDir, out _) != _savedIPSetMode.Value)
            || (_savedYoutubeWsMode is not null && ZapretYoutubeWs.GetMode(zapretDir) != _savedYoutubeWsMode);

        if (!hasChanges)
        {
            SmoothToggle(ExtraRestartNoticeBorder, false);
            _savedGameFilterMode = null;
            _savedIPSetMode = null;
            _savedYoutubeWsMode = null;
        }
        else if (DiagnosticsEngine.CheckAppStatus().ZapretRunning)
        {
            SmoothToggle(ExtraRestartNoticeBorder, true);
        }
    }
}
