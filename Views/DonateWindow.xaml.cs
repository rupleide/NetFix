using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using Brush = System.Windows.Media.Brush;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace NetFix.Views;

public partial class DonateWindow : Window
{
    private const string SbpPhone = "8 995 478 80 89";
    private const string SbpBank = "Т-Банк";
    private const string TbankUrl = "https://www.tinkoff.ru/rm/r_eELpDmupvc.SCiWRkVJON/bgKkD30493";
    private const string TonUrl = "https://app.tonkeeper.com/transfer/UQCx8X4z86Jej2hc8l_IVni8e0Q8uDHhC8_PJ2zymxngVc2Q";

    private readonly DispatcherTimer _copyResetTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public DonateWindow()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, DonateCard);
        FillSbpDetails();
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            CopyPhoneIcon.Data = (Geometry)FindResource("LucideCopy");
            CopyPhoneIcon.Stroke = (Brush)FindResource("BrushTextPrimary");
        };
        CardGrid.SizeChanged += (_, e) =>
            CardGrid.Clip = new RectangleGeometry(new Rect(e.NewSize), 19, 19);
        Loaded += (_, _) =>
        {
            Controls.CardGlow.Attach(DonateCard, this, Controls.CardGlow.SurfacePeak);
            PlayEnter(ChoicePanel);
        };
    }

    private static bool HasSbpDetails => SbpPhone.Length > 0 && SbpBank.Length > 0;

    private void FillSbpDetails()
    {
        SbpPhoneText.Text = SbpPhone;
        SbpBankText.Text = SbpBank;
        SbpDetails.Visibility = HasSbpDetails ? Visibility.Visible : Visibility.Collapsed;
        SbpHint.Text = HasSbpDetails
            ? "В приложении своего банка выберите перевод по номеру телефона, введите номер и выберите банк получателя."
            : "Откроется страница Т-Банка: перевести можно с карты любого банка, в том числе через СБП.";
    }

    private void Window_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (SbpPanel.Visibility == Visibility.Visible) ShowPanel(ChoicePanel, SbpPanel);
        else Close();
    }

    private void Window_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase) return;
        DragMove();
    }

    private void CloseBtn_Click(object s, RoutedEventArgs e) => Close();

    private void SbpBtn_Click(object s, RoutedEventArgs e) => ShowPanel(SbpPanel, ChoicePanel);

    private void BackBtn_Click(object s, RoutedEventArgs e) => ShowPanel(ChoicePanel, SbpPanel);

    private void OpenTbankBtn_Click(object s, RoutedEventArgs e)
    {
        if (OpenUrl(TbankUrl)) Close();
    }

    private void TonBtn_Click(object s, RoutedEventArgs e)
    {
        if (OpenUrl(TonUrl)) Close();
    }

    private void CopyPhoneBtn_Click(object s, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(SbpPhone.Replace(" ", ""));
            CopyPhoneIcon.Data = (Geometry)FindResource("LucideCheck");
            CopyPhoneIcon.Stroke = (Brush)FindResource("BrushSuccess");
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch (Exception ex)
        {
            CopyPhoneBtn.ToolTip = $"Не удалось скопировать: {ex.Message}";
        }
    }

    private bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            var hint = SbpPanel.Visibility == Visibility.Visible ? SbpHint : ChoiceHint;
            hint.Text = $"Не удалось открыть ссылку: {ex.Message}";
            hint.Foreground = (Brush)FindResource("BrushDanger");
            return false;
        }
    }

    private void ShowPanel(FrameworkElement show, FrameworkElement hide)
    {
        hide.Visibility = Visibility.Collapsed;
        show.Visibility = Visibility.Visible;
        PlayEnter(show);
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
