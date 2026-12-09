using System.Windows.Media;

namespace NetFix.Controls;

internal static class FrameGate
{
    private const double SlotMilliseconds = 1000.0 / 90;

    public static bool IsDue(EventArgs e, ref long lastSlot)
    {
        if (e is not RenderingEventArgs args) return true;
        long slot = (long)(args.RenderingTime.TotalMilliseconds / SlotMilliseconds);
        if (slot == lastSlot) return false;
        lastSlot = slot;
        return true;
    }
}
