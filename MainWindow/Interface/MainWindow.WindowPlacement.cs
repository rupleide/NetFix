using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NetFix;

public partial class MainWindow
{
    private const int TitleBarPixels = 40;
    private const int MinVisibleTitleWidth = 120;
    private const int MinVisibleTitleHeight = 20;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeWindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeWindowRect rect);

    private void RestoreWindowPosition()
    {
        if (double.IsNaN(_settings.WindowLeft) || double.IsNaN(_settings.WindowTop)) return;

        Left = _settings.WindowLeft;
        Top = _settings.WindowTop;

        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
            BringBackIfOffScreen();
        else
            SourceInitialized += (_, _) => BringBackIfOffScreen();
    }

    private const double DefaultWindowWidth = 880;
    private const double DefaultWindowHeight = 680;

    private void ResetWindowSizeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;

        Width = DefaultWindowWidth;
        Height = DefaultWindowHeight;
        var primary = SystemParameters.WorkArea;
        Left = primary.Left + Math.Max(0, (primary.Width - Width) / 2);
        Top = primary.Top + Math.Max(0, (primary.Height - Height) / 2);

        if (_settings.RememberWindowSize)
            SaveWindowPosition();
    }

    private void BringBackIfOffScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var window)) return;

        var titleBar = System.Drawing.Rectangle.FromLTRB(window.Left, window.Top, window.Right, window.Top + TitleBarPixels);
        bool reachable = System.Windows.Forms.Screen.AllScreens.Any(screen =>
        {
            var visible = System.Drawing.Rectangle.Intersect(screen.WorkingArea, titleBar);
            return visible.Width >= MinVisibleTitleWidth && visible.Height >= MinVisibleTitleHeight;
        });
        if (reachable) return;

        var primary = SystemParameters.WorkArea;
        Left = primary.Left + Math.Max(0, (primary.Width - Width) / 2);
        Top = primary.Top + Math.Max(0, (primary.Height - Height) / 2);
    }
}
