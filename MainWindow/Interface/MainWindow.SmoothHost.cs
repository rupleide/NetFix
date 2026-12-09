using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace NetFix;

public partial class MainWindow
{
    private const double SmoothHostOpenSeconds = 0.28;
    private const double SmoothHostCloseSeconds = 0.2;
    private static readonly ConditionalWeakTable<Panel, StrongBox<int>> HostGenerations = new();

    private static void SmoothShow(Panel host, params UIElement[] children)
    {
        ArgumentNullException.ThrowIfNull(host);
        double from = host.IsVisible ? host.ActualHeight : 0;
        host.BeginAnimation(FrameworkElement.HeightProperty, null);
        host.Height = double.NaN;
        host.ClipToBounds = true;
        host.Children.Clear();
        foreach (var child in children) host.Children.Add(child);
        double width = host.ActualWidth > 0 ? host.ActualWidth : host.Parent is FrameworkElement parent ? parent.ActualWidth : 0;
        host.Measure(new Size(Math.Max(1, width), double.PositiveInfinity));
        double to = host.DesiredSize.Height - host.Margin.Top - host.Margin.Bottom;
        AnimateHostHeight(host, from, to, SmoothHostOpenSeconds, PanelOpenSpline, onDone: null);
    }

    private static void SmoothClear(Panel host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Children.Count == 0) return;
        if (!host.IsVisible || host.ActualHeight <= 0)
        {
            host.BeginAnimation(FrameworkElement.HeightProperty, null);
            host.Children.Clear();
            host.Height = double.NaN;
            return;
        }
        host.ClipToBounds = true;
        foreach (UIElement child in host.Children)
            child.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(SmoothHostCloseSeconds * 0.7)));
        AnimateHostHeight(host, host.ActualHeight, 0, SmoothHostCloseSeconds, PanelCloseSpline, onDone: () => host.Children.Clear());
    }

    private static void SmoothToggle(FrameworkElement element, bool show)
    {
        ArgumentNullException.ThrowIfNull(element);
        bool shown = element.Visibility == Visibility.Visible && element.Tag is not "closing";
        if (show == shown) return;
        element.BeginAnimation(FrameworkElement.HeightProperty, null);
        element.ClipToBounds = true;
        double from = element.Visibility == Visibility.Visible ? element.ActualHeight : 0;
        double to = 0;
        if (show)
        {
            element.Tag = null;
            element.Height = double.NaN;
            element.Visibility = Visibility.Visible;
            double width = element.Parent is FrameworkElement parent ? parent.ActualWidth : element.ActualWidth;
            element.Measure(new Size(Math.Max(1, width), double.PositiveInfinity));
            to = element.DesiredSize.Height - element.Margin.Top - element.Margin.Bottom;
        }
        else
        {
            element.Tag = "closing";
        }
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(show ? SmoothHostOpenSeconds : SmoothHostCloseSeconds)), show ? PanelOpenSpline : PanelCloseSpline));
        animation.Completed += (_, _) =>
        {
            bool closing = element.Tag is "closing";
            if (closing == show) return;
            element.BeginAnimation(FrameworkElement.HeightProperty, null);
            element.Height = double.NaN;
            if (closing)
            {
                element.Visibility = Visibility.Collapsed;
                element.Tag = null;
            }
        };
        element.BeginAnimation(FrameworkElement.HeightProperty, animation);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromSeconds(show ? SmoothHostOpenSeconds : SmoothHostCloseSeconds)));
    }

    private static void AnimateHostHeight(Panel host, double from, double to, double seconds, KeySpline spline, Action? onDone)
    {
        var generation = HostGenerations.GetOrCreateValue(host);
        int token = ++generation.Value;
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), spline));
        animation.Completed += (_, _) =>
        {
            if (generation.Value != token) return;
            onDone?.Invoke();
            host.BeginAnimation(FrameworkElement.HeightProperty, null);
            host.Height = double.NaN;
        };
        host.BeginAnimation(FrameworkElement.HeightProperty, animation);
    }
}
