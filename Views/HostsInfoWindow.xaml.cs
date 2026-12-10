using System.Diagnostics;
using NetFix.Services;
using System.Windows;
using System.Windows.Input;

namespace NetFix.Views;

public partial class HostsInfoWindow : Window
{
    private const string FlushCommand = "ipconfig /flushdns";

    public bool DontShowAgain { get; private set; }

    public HostsInfoWindow()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
        Controls.CardGlow.Attach(IntroCard, this);
        Controls.CardGlow.Attach(ProblemsCard, this);
        Controls.CardGlow.Attach(TipsCard, this);
        Controls.CardGlow.Attach(LinksCard, this);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void DontShowAgain_Click(object sender, RoutedEventArgs e)
    {
        DontShowAgain = true;
        Close();
    }

    private void FlushDns_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(FlushCommand);
            Process.Start(new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/k \"{FlushCommand}\"",
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = true
            });
            FlushHint.Text = "Команда выполнена в cmd и скопирована";
        }
        catch (Exception ex)
        {
            FlushHint.Text = $"Не удалось открыть cmd: {ex.Message}";
            FlushHint.Foreground = (System.Windows.Media.Brush)FindResource("BrushDanger");
        }
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string url }) return;
        if (!SecurityGuards.IsSafeHttpUrl(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Console.WriteLine($"Не удалось открыть {url}: {ex.Message}"); }
    }
}
