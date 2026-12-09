using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Controls;
using Button = System.Windows.Controls.Button;

namespace NetFix;

public partial class MainWindow
{
    private const int EntranceIconPopOffsetMs = 170;
    private const int EntranceCardStaggerMs = 80;
    private const int NewYearEntranceOffsetMs = 700;

    private int _entranceExtrasGeneration;

    private readonly record struct EntranceSpec(
        int DelayMs,
        int DurationMs,
        double FromX = 0,
        double FromY = 0,
        double FromScale = 1,
        bool Overshoot = false,
        double OvershootAmplitude = 0.55);

    private void PlayEntranceExtras(int baseDelayMs)
    {
        int generation = ++_entranceExtrasGeneration;

        RevealBackground(baseDelayMs, generation);
        RevealHeaderChrome(baseDelayMs, generation);
        RevealOrb(baseDelayMs, generation);
        RevealTitleLines(baseDelayMs, generation);
        RevealCards(baseDelayMs, generation);
        RevealLogBar(baseDelayMs, generation);
        RevealFooterChrome(baseDelayMs, generation);
        PlayNewYearIntro(TimeSpan.FromMilliseconds(baseDelayMs + NewYearEntranceOffsetMs));
    }

    private void RevealBackground(int baseDelayMs, int generation)
    {
        EntranceReveal(GlobeHost, new EntranceSpec(baseDelayMs + 60, 1900, FromScale: 1.08), generation);
    }

    private void RevealHeaderChrome(int baseDelayMs, int generation)
    {
        EntranceReveal(AppHeaderBar, new EntranceSpec(baseDelayMs, 700, FromY: -14), generation);

        int index = 0;
        foreach (var divider in Descendants<Border>(AppHeaderBar).Where(b => b is { Width: 1 }))
            EntranceReveal(divider, new EntranceSpec(baseDelayMs + 260 + index++ * 70, 600, FromY: -6), generation);
    }

    private void RevealOrb(int baseDelayMs, int generation)
    {
        if (FixBtn.Parent is FrameworkElement orbHost)
            EntranceReveal(orbHost, new EntranceSpec(baseDelayMs + 300, 1300, FromScale: 0.84, Overshoot: true, OvershootAmplitude: 0.35), generation, fade: false);

        EntranceReveal(ConnectedGlow, new EntranceSpec(baseDelayMs + 520, 1500, FromScale: 0.8), generation);
    }

    private void RevealTitleLines(int baseDelayMs, int generation)
    {
        int index = 0;
        foreach (var line in Descendants<VectorText>(MainTitleBlock))
            EntranceReveal(line, new EntranceSpec(baseDelayMs + 260 + index++ * 130, 1100, FromY: 12), generation);
    }

    private void RevealCards(int baseDelayMs, int generation)
    {
        if (StrategyCard.Parent is not System.Windows.Controls.Panel row) return;

        int cardIndex = 0;
        var cards = row.Children.OfType<FrameworkElement>()
            .Where(e => e is Button or Border && e.Visibility == Visibility.Visible)
            .OrderBy(Grid.GetColumn);
        foreach (var card in cards)
        {
            int cardDelay = baseDelayMs + 360 + cardIndex++ * EntranceCardStaggerMs;
            EntranceReveal(card, new EntranceSpec(cardDelay, 850, FromY: 24, FromScale: 0.94), generation);
            PopIcons(card, cardDelay + EntranceIconPopOffsetMs, generation);
        }
    }

    private void PopIcons(FrameworkElement owner, int delayMs, int generation)
    {
        foreach (var icon in Descendants<Viewbox>(owner).Where(v => v.Width <= 26))
            EntranceReveal(icon, new EntranceSpec(delayMs, 750, FromScale: 0.4, Overshoot: true), generation, fade: false);
        foreach (var glyph in Descendants<System.Windows.Shapes.Path>(owner).Where(p => p.Width <= 26 && !HasAncestor<Viewbox>(p, owner)))
            EntranceReveal(glyph, new EntranceSpec(delayMs, 750, FromScale: 0.4, Overshoot: true), generation, fade: false);
    }

    private void RevealLogBar(int baseDelayMs, int generation)
    {
        int delay = baseDelayMs + 640;
        EntranceReveal(MainLogBlock, new EntranceSpec(delay, 850, FromY: 18, FromScale: 0.97), generation);
        PopIcons(MainLogBlock, delay + EntranceIconPopOffsetMs, generation);
    }

    private void RevealFooterChrome(int baseDelayMs, int generation)
    {
        EntranceReveal(AppBottomBar, new EntranceSpec(baseDelayMs + 520, 700, FromY: 10), generation);
    }

    private void EntranceReveal(FrameworkElement element, EntranceSpec spec, int generation, bool fade = true)
    {
        element.BeginAnimation(OpacityProperty, null);

        var scale = new ScaleTransform(spec.FromScale, spec.FromScale);
        var move = new TranslateTransform(spec.FromX, spec.FromY);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(move);

        var previousOrigin = element.RenderTransformOrigin;
        var previousTransform = element.RenderTransform;
        element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        element.RenderTransform = group;
        if (fade) element.Opacity = 0;

        var begin = TimeSpan.FromMilliseconds(spec.DelayMs);
        var duration = TimeSpan.FromMilliseconds(spec.DurationMs);
        var settle = new QuinticEase { EasingMode = EasingMode.EaseOut };
        IEasingFunction popEase = spec.Overshoot
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = spec.OvershootAmplitude }
            : settle;

        void Finish()
        {
            if (generation != _entranceExtrasGeneration) return;
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
            element.RenderTransform = previousTransform;
            element.RenderTransformOrigin = previousOrigin;
        }

        DoubleAnimation Make(double from, double to, IEasingFunction ease, TimeSpan length) =>
            new(from, to, length) { BeginTime = begin, EasingFunction = ease };

        DoubleAnimation? last = null;

        if (fade)
        {
            last = Make(0, 1, new CubicEase { EasingMode = EasingMode.EaseOut }, duration);
            element.BeginAnimation(OpacityProperty, last);
        }
        if (spec.FromX != 0)
        {
            last = Make(spec.FromX, 0, settle, duration);
            move.BeginAnimation(TranslateTransform.XProperty, last);
        }
        if (spec.FromY != 0)
        {
            last = Make(spec.FromY, 0, settle, duration);
            move.BeginAnimation(TranslateTransform.YProperty, last);
        }
        if (spec.FromScale != 1)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Make(spec.FromScale, 1, popEase, duration));
            last = Make(spec.FromScale, 1, popEase, duration);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, last);
        }

        if (last is null)
        {
            Finish();
            return;
        }
        last.Completed += (_, _) => Finish();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    private static bool HasAncestor<T>(DependencyObject element, DependencyObject stopAt) where T : DependencyObject
    {
        for (var current = VisualTreeHelper.GetParent(element); current is not null && current != stopAt; current = VisualTreeHelper.GetParent(current))
            if (current is T) return true;
        return false;
    }
}
