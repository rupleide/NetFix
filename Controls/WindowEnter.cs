using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NetFix.Services;

namespace NetFix.Controls;

public static class WindowEnter
{
    private const double Shift = 10;
    private const double LeaveShift = 8;
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(0.24);
    private static readonly TimeSpan LeaveDuration = TimeSpan.FromSeconds(0.14);

    private static readonly ConditionalWeakTable<Window, object> LeavingWindows = [];

    public static bool IsLeaving(Window window) => LeavingWindows.TryGetValue(window, out _);

    public static void Attach(Window window, FrameworkElement shell, bool withSound = true)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(shell);
        var transform = new TranslateTransform();
        shell.RenderTransform = transform;
        bool leaving = false, left = false, closed = false;
        bool? result = null;

        void OnClosing(object? sender, CancelEventArgs e)
        {
            if (left) return;
            if (leaving)
            {
                e.Cancel = true;
                return;
            }
            if (e.Cancel || System.Windows.Application.Current?.Dispatcher.HasShutdownStarted == true) return;
            e.Cancel = true;
            leaving = true;
            LeavingWindows.AddOrUpdate(window, true);
            result = window.DialogResult;
            window.IsHitTestVisible = false;
            if (withSound) SoundService.Play(UiSound.PanelClose);

            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var fade = new DoubleAnimation(0, LeaveDuration) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                left = true;
                if (closed) return;
                if (result is null) window.Close();
                else window.DialogResult = result;
            };
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(LeaveShift, LeaveDuration) { EasingFunction = ease });
            shell.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        void PlayEnter()
        {
            if (leaving || closed) return;
            if (withSound) SoundService.Play(UiSound.PanelOpen);
            var ease = new KeySpline(0.32, 0.72, 0, 1);
            shell.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimationUsingKeyFrames
            {
                KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(Duration), ease) }
            });
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimationUsingKeyFrames
            {
                KeyFrames = { new DiscreteDoubleKeyFrame(Shift, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(Duration), ease) }
            });
            shell.Opacity = 1;
        }

        window.Loaded += (_, _) =>
        {
            window.Closing -= OnClosing;
            window.Closing += OnClosing;
            shell.Opacity = 0;
            window.Dispatcher.BeginInvoke(PlayEnter, DispatcherPriority.Background);
        };
        window.Closed += (_, _) => closed = true;
    }
}
