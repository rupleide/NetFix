using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;

namespace NetFix.Views;

public partial class SiteCheckWindow : Window
{
    private static readonly Color Waiting = NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A);
    private static readonly Color Good = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color Bad = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    private readonly Dictionary<SiteTarget, (System.Windows.Shapes.Ellipse Dot, TextBlock Status)> _rows = [];
    private CancellationTokenSource? _cancel;

    public SiteCheckWindow()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        BuildRows();
        Loaded += (_, _) =>
        {
            Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
            PlayEnter(Body);
            _ = RunChecksAsync();
        };
        Closed += (_, _) => _cancel?.Cancel();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void Recheck_Click(object sender, RoutedEventArgs e) => _ = RunChecksAsync();

    private void BuildRows()
    {
        foreach (var site in SiteProbe.All)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Waiting), VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock
            {
                Text = site.Name,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("BrushTextPrimary"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var status = new TextBlock
            {
                Text = "проверяю…",
                FontSize = 12.5,
                Foreground = (Brush)FindResource("BrushTextSecondary"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var row = new Grid { Height = 44, Margin = new Thickness(14, 0, 14, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(status, 2);
            row.Children.Add(dot);
            row.Children.Add(name);
            row.Children.Add(status);
            Rows.Children.Add(row);
            _rows[site] = (dot, status);
        }
    }

    private void SetRow(SiteTarget site, Color color, string text)
    {
        var (dot, status) = _rows[site];
        dot.Fill = new SolidColorBrush(color);
        status.Text = text;
    }

    private async Task RunChecksAsync()
    {
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        RecheckBtn.IsEnabled = false;
        foreach (var site in SiteProbe.All) SetRow(site, Waiting, "проверяю…");
        SummaryText.Text = "Проверяю сайты, это займёт несколько секунд.";

        try
        {
            var tasks = SiteProbe.All.Select(async site =>
            {
                var result = await SiteProbe.ProbeAsync(site, cancel.Token);
                SetRow(site, result.Ok ? Good : Bad, result.Ok ? $"открывается · {result.Milliseconds} мс" : "не открывается");
                return result;
            });
            var results = await Task.WhenAll(tasks);
            int ok = results.Count(r => r.Ok);
            SummaryText.Text = ok == results.Length
                ? "Всё открывается."
                : ok == 0
                    ? "Ничего не открылось. Проверьте интернет и включите обход большой кнопкой."
                    : $"Открывается {ok} из {results.Length}. Если нужный сайт в списке красный, включите обход или смените стратегию.";
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_cancel, cancel)) RecheckBtn.IsEnabled = true;
        }
    }

    private static void PlayEnter(FrameworkElement element)
    {
        var ease = new KeySpline(0.32, 0.72, 0, 1);
        var shift = new TranslateTransform(0, 8);
        element.RenderTransform = shift;
        element.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(8, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
    }
}
