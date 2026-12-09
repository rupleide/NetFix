using System.Drawing;
using System.Runtime.InteropServices;

namespace NetFix.Services;

public static class TaskbarArea
{
    private const uint GetState = 4;
    private const uint GetTaskbarPos = 5;
    private const int AutoHideFlag = 1;

    private enum Edge : uint { Left, Top, Right, Bottom }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public Edge Edge;
        public NativeRect Rect;
        public IntPtr Param;
    }

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

    public static Rectangle ExcludeAutoHidden(Rectangle screen, Rectangle area)
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        if (((int)SHAppBarMessage(GetState, ref data) & AutoHideFlag) == 0) return area;
        if (SHAppBarMessage(GetTaskbarPos, ref data) == IntPtr.Zero) return area;

        int width = data.Rect.Right - data.Rect.Left;
        int height = data.Rect.Bottom - data.Rect.Top;
        var center = new Point(data.Rect.Left + width / 2, data.Rect.Top + height / 2);
        if (!screen.Contains(center)) return area;

        return data.Edge switch
        {
            Edge.Bottom => Rectangle.FromLTRB(area.Left, area.Top, area.Right, Math.Min(area.Bottom, area.Bottom - height)),
            Edge.Top => Rectangle.FromLTRB(area.Left, Math.Max(area.Top, area.Top + height), area.Right, area.Bottom),
            Edge.Left => Rectangle.FromLTRB(Math.Max(area.Left, area.Left + width), area.Top, area.Right, area.Bottom),
            _ => Rectangle.FromLTRB(area.Left, area.Top, Math.Min(area.Right, area.Right - width), area.Bottom)
        };
    }
}
