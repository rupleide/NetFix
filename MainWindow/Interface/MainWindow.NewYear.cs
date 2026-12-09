using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;
using Color = System.Windows.Media.Color;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow
{
    private const int NewYearLayerZIndex = 15;
    private const string SnowCapVisibilityKey = "NfSnowCapVisibility";

    private Controls.NewYearLayer? _newYearLayer;

    private const int NewYearSeasonStartMonth = 12;
    private const int NewYearSeasonStartDay = 15;
    private const int NewYearSeasonEndMonth = 1;
    private const int NewYearSeasonEndDay = 14;

    private void ApplyNewYearSeason()
    {
        var today = DateTime.Today;
        bool inSeason = (today.Month == NewYearSeasonStartMonth && today.Day >= NewYearSeasonStartDay)
            || (today.Month == NewYearSeasonEndMonth && today.Day <= NewYearSeasonEndDay);
        int season = today.Month == NewYearSeasonStartMonth ? today.Year : today.Year - 1;

        if (inSeason && _settings.NewYearSeasonStarted != season)
        {
            _settings.NewYearSeasonStarted = season;
            _settings.NewYearAtmosphere = true;
            SettingsService.Save(_settings);
            return;
        }

        if (!inSeason && _settings.NewYearSeasonStarted == season && _settings.NewYearSeasonEnded != season)
        {
            _settings.NewYearSeasonEnded = season;
            _settings.NewYearAtmosphere = false;
            SettingsService.Save(_settings);
        }
    }

    private void NewYearCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded) return;
        _settings.NewYearAtmosphere = NewYearCB.IsChecked == true;
        SettingsService.Save(_settings);
        ApplyNewYear();
    }

    private void ApplyNewYear()
    {
        bool enabled = _settings.NewYearAtmosphere;
        System.Windows.Application.Current.Resources[SnowCapVisibilityKey] = enabled ? Visibility.Visible : Visibility.Collapsed;

        if (_newYearLayer is null)
        {
            if (!enabled) return;
            _newYearLayer = new Controls.NewYearLayer { IsHitTestVisible = false };
            Grid.SetRowSpan(_newYearLayer, MainGrid.RowDefinitions.Count);
            Panel.SetZIndex(_newYearLayer, NewYearLayerZIndex);
            MainGrid.Children.Add(_newYearLayer);
        }

        _newYearLayer.Reduced = _settings.MaxPerformance || _settings.PerformanceMode;
        bool turningOn = enabled && !_newYearLayer.Running;
        _newYearLayer.Running = enabled;
        if (turningOn) PlayNewYearIntro(TimeSpan.Zero);
    }

    private void PlayNewYearIntro(TimeSpan delay)
    {
        if (_newYearLayer is not { Running: true }) return;
        _newYearLayer.PlayIntro(delay);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Controls.SnowCap.PlayIntro(delay));
    }

    private static readonly TimeSpan NewYearIconTurn = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan NewYearGlowPulse = TimeSpan.FromSeconds(2.2);
    private static readonly TimeSpan NewYearShimmerCycle = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan NewYearShimmerPass = TimeSpan.FromSeconds(1.6);

    private bool _newYearRowEffectStarted;

    private void StartNewYearRowEffect()
    {
        if (_newYearRowEffectStarted) return;
        _newYearRowEffectStarted = true;

        bool light = ThemeService.IsLight;
        var icy = light ? Color.FromRgb(0x25, 0x63, 0xEB) : Color.FromRgb(0x93, 0xC5, 0xFD);
        NewYearIconPath.Stroke = new SolidColorBrush(icy);

        var glow = new System.Windows.Shapes.Ellipse
        {
            Width = 36,
            Height = 36,
            Margin = new Thickness(-8, 0, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(light ? (byte)0x40 : (byte)0x55, icy.R, icy.G, icy.B), Color.FromArgb(0, icy.R, icy.G, icy.B))
        };
        if (NewYearIcon.Parent is Grid row) row.Children.Insert(0, glow);

        if (!_settings.MaxPerformance)
        {
            var turn = new RotateTransform();
            NewYearIcon.RenderTransformOrigin = new Point(0.5, 0.5);
            NewYearIcon.RenderTransform = turn;
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, NewYearIconTurn) { RepeatBehavior = RepeatBehavior.Forever });

            glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, NewYearGlowPulse)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        var baseColor = NewYearTitle.Foreground is SolidColorBrush solid ? solid.Color : Colors.White;
        var highlight = light ? Color.FromRgb(0x25, 0x63, 0xEB) : Color.FromRgb(0xBF, 0xDB, 0xFE);
        var shift = new TranslateTransform(-1.2, 0);
        var shimmer = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            RelativeTransform = shift,
            GradientStops =
            [
                new GradientStop(baseColor, 0),
                new GradientStop(baseColor, 0.38),
                new GradientStop(highlight, 0.5),
                new GradientStop(baseColor, 0.62),
                new GradientStop(baseColor, 1)
            ]
        };
        NewYearTitle.Foreground = shimmer;
        if (_settings.MaxPerformance) return;

        var pass = new DoubleAnimationUsingKeyFrames { Duration = NewYearShimmerCycle, RepeatBehavior = RepeatBehavior.Forever };
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pass.KeyFrames.Add(new SplineDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(NewYearShimmerPass), new KeySpline(0.32, 0.72, 0, 1)));
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(NewYearShimmerCycle)));
        shift.BeginAnimation(TranslateTransform.XProperty, pass);
    }
}
