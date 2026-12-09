using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NetFix.Controls;

public static class MenuToggle
{
    private const long ReopenGuardMilliseconds = 500;
    private static FrameworkElement? _dismissedAnchor;
    private static long _dismissedAt;

    public static void Open(ContextMenu menu)
    {
        if (menu.PlacementTarget is FrameworkElement anchor && ClosedByThisPress(anchor)) return;
        Watch(menu);
        menu.IsOpen = true;
    }

    public static void Watch(ContextMenu menu)
    {
        Mouse.RemovePreviewMouseDownOutsideCapturedElementHandler(menu, OnPressOutside);
        Mouse.AddPreviewMouseDownOutsideCapturedElementHandler(menu, OnPressOutside);
    }

    public static bool ClosedByThisPress(FrameworkElement anchor)
    {
        if (_dismissedAnchor != anchor || Environment.TickCount64 - _dismissedAt >= ReopenGuardMilliseconds) return false;
        _dismissedAnchor = null;
        return true;
    }

    private static void OnPressOutside(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ContextMenu { PlacementTarget: FrameworkElement anchor }) return;
        if (!new Rect(anchor.RenderSize).Contains(e.GetPosition(anchor))) return;
        _dismissedAnchor = anchor;
        _dismissedAt = Environment.TickCount64;
    }
}
