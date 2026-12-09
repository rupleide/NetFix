using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NetFix.Controls;
using Button = System.Windows.Controls.Button;

namespace NetFix;

public partial class MainWindow
{
    private const string ActiveTabTag = "Active";
    private const double ActiveTabGlowPeak = 20;
    private const double LightActiveTabGlowPeak = 32;
    private bool _headerTabsQueued;

    private void TrackHeaderTabs()
    {
        foreach (var button in HeaderTabs())
            button.MouseEnter += (_, _) => PaintActiveTabGlow(button);
        foreach (var page in new FrameworkElement[] { ModsPage, FaqPage, DiagPage, GamePage })
            page.IsVisibleChanged += (_, _) => QueueHeaderTabsUpdate();
        if (NetFix.Services.ThemeService.IsLight) PaintLightSegments();
    }

    private void PaintLightSegments()
    {
        foreach (var thumb in new[] { ConnModeThumb, JournalSegmentThumb, FixModeSegmentThumb, GfSegmentThumb, IpsetSegmentThumb })
            thumb.SetResourceReference(Border.BackgroundProperty, "BrushPrimaryFill");
        foreach (var labels in new[] { ConnModeLabels, JournalSegmentLabels, FixModeSegmentLabels, GfSegmentLabels, IpsetSegmentLabels })
            foreach (var label in labels.Children.OfType<TextBlock>())
                label.SetResourceReference(TextBlock.ForegroundProperty, "BrushOnPrimary");
    }

    private Button[] HeaderTabs() => [ServicesBtn, ModsNavBtn, FaqNavBtn, DiagNavBtn, GameNavBtn];

    private void QueueHeaderTabsUpdate()
    {
        if (_headerTabsQueued) return;
        _headerTabsQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateHeaderTabs);
    }

    private void UpdateHeaderTabs()
    {
        _headerTabsQueued = false;
        var active = OpenHeaderTab();
        foreach (var button in HeaderTabs())
        {
            if (button == active) PaintActiveTabGlow(button);
            button.Tag = button == active ? ActiveTabTag : null;
        }
        UpdateDiscordSection();
    }

    private Button? OpenHeaderTab()
    {
        if (_servicesOpen) return ServicesBtn;
        if (GamePage.Visibility == Visibility.Visible && !_gameOverlayActive) return GameNavBtn;
        if (ModsPage.Visibility == Visibility.Visible) return ModsNavBtn;
        if (FaqPage.Visibility == Visibility.Visible) return FaqNavBtn;
        return DiagPage.Visibility == Visibility.Visible ? DiagNavBtn : null;
    }

    private static void PaintActiveTabGlow(Button button)
    {
        button.ApplyTemplate();
        if (button.Template.FindName("ActiveGlow", button) is not Border glow || glow.Background is not null || glow.ActualWidth < 1) return;
        bool light = NetFix.Services.ThemeService.IsLight;
        if (light) PaintLightActiveBar(button);
        var tint = light ? LightAccentColor : NetFix.Services.ThemeService.White;
        double scale = VisualTreeHelper.GetDpi(button).DpiScaleX;
        int width = (int)Math.Round(glow.ActualWidth * scale);
        int height = (int)Math.Round(glow.ActualHeight * scale);
        var brush = new ImageBrush(CardGlow.Build(width, height, tint, light ? LightActiveTabGlowPeak : ActiveTabGlowPeak, scale, 23, (x, y) =>
        {
            double dx = (x + 0.5 - width / 2.0) / (width * 0.7), dy = (height - y - 0.5) / (double)height;
            return Math.Sqrt(dx * dx + dy * dy);
        }, 1.2));
        glow.Background = brush;
        if (button.Template.FindName("HoverGlow", button) is Border hover) hover.Background = brush;
    }

    private static void PaintLightActiveBar(Button button)
    {
        if (button.Template.FindName("ActiveLayer", button) is Grid layer
            && layer.Children.OfType<Border>().LastOrDefault() is { } bar)
        {
            bar.Background = FrozenBrush(LightAccentColor);
            bar.Effect = null;
        }
    }
}
